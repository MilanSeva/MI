using Autofac;
using Autofac.Extensions.DependencyInjection;
using MahantInv.Web.Infrastructure;
using MahantInv.Web.Infrastructure.Authorization;
using MahantInv.Web.Infrastructure.Audit;
using MahantInv.Web.Infrastructure.Data;
using MahantInv.Web.Infrastructure.Identity;
using MahantInv.Web.Infrastructure.Interfaces;
using MahantInv.Web.Infrastructure.SeedScripts;
using MahantInv.Web.Filters;
using MahantInv.Web.Service;
using MediatR;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.OpenApi.Models;
using Serilog;
using System;
using System.Collections.Generic;
using System.Reflection;

var builder = WebApplication.CreateBuilder(args);

//builder.WebHost.ConfigureKestrel(options =>
//{
//    options.ConfigureEndpointDefaults(io => io.Protocols = HttpProtocols.Http1AndHttp2);
//});

var services = builder.Services;
services.AddControllers(options =>
{
    options.Filters.Add<HttpGlobalExceptionFilter>();
});
services.AddControllers(options => { options.Filters.Add<HttpGlobalExceptionFilter>(); });
string connectionString = builder.Configuration.GetConnectionString("MahantInventoryDB");
// Every save goes through the audit interceptor (Infrastructure/Audit), which records who changed what
services.AddHttpContextAccessor();
services.AddSingleton<IAuditContextProvider, HttpAuditContextProvider>();
services.AddSingleton<AuditSaveChangesInterceptor>();
services.AddDbContext<MIDbContext>(
    (serviceProvider, options) =>
    {
        options.UseSqlite(connectionString, mh => mh.MigrationsHistoryTable("MigrationHistory"));
        options.EnableDetailedErrors(true);
        options.AddInterceptors(serviceProvider.GetRequiredService<AuditSaveChangesInterceptor>());
    });

services.AddControllersWithViews().AddNewtonsoftJson();

services.AddRazorPages();
services.AddIdentity<MIIdentityUser, MIIdentityRole>(options =>
{
    options.SignIn.RequireConfirmedAccount = true;
    options.Tokens.AuthenticatorTokenProvider = TokenOptions.DefaultAuthenticatorProvider;
    // Wrong passwords and wrong authenticator codes share this counter
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    options.Lockout.AllowedForNewUsers = true;
})
    .AddEntityFrameworkStores<MIDbContext>()
    .AddDefaultTokenProviders();

services.Configure<SmtpSettings>(builder.Configuration.GetSection(nameof(SmtpSettings)));
services.ConfigureApplicationCookie(options =>
{
    // Cookie settings
    options.Cookie.HttpOnly = true;
    options.ExpireTimeSpan = TimeSpan.FromDays(7);
    options.LoginPath = "/Identity/Account/Login";
    options.AccessDeniedPath = "/Identity/Account/AccessDenied";
    options.SlidingExpiration = true;
});
services.Configure<SecurityStampValidatorOptions>(options =>
{
    options.ValidationInterval = TimeSpan.FromMinutes(15);
});
services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie();
services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "My API", Version = "v1" });
    c.EnableAnnotations();
});

services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 2 * 1024 * 1024; // 2 MB
});



var MyAllowSpecificOrigins = "_myAllowSpecificOrigins";

builder.Services.AddCors(options =>
{
    options.AddPolicy(name: MyAllowSpecificOrigins,
        policy => { policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod(); });
});
builder.Host.UseSerilog(CreateSerilogLogger(builder.Configuration));

builder.Services.AddMediatR(options =>
options.RegisterServicesFromAssemblies(Assembly.GetExecutingAssembly())
);

builder.Services.AddScoped<IUnitOfWork, EfUnitOfWork>();
builder.Services.AddTransient<IBuyersRepository, BuyersRepository>();
builder.Services.AddTransient<IOrdersRepository, OrdersRepository>();
builder.Services.AddTransient<IPartiesRepository, PartiesRepository>();
builder.Services.AddTransient<IProductInventoryRepository, ProductInventoryRepository>();
builder.Services.AddTransient<IProductsRepository, ProductsRepository>();
builder.Services.AddTransient<IProductUsageRepository, ProductUsageRepository>();
builder.Services.AddTransient<IStorageRepository, StorageRepository>();
builder.Services.AddTransient<ICategoryRepository, CategoryRepository>();
builder.Services.AddScoped<IEmailService, EmailService>();
builder.Services.AddSingleton<EmailQueue>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<EmailQueue>());
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<MfaService>();
builder.Services.AddScoped<IUserAccessService, UserAccessService>();
builder.Services.AddScoped<IClaimsTransformation, UserAccessClaimsTransformation>();
builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
builder.Services.AddSingleton<IAuthorizationHandler, PermissionHandler>();
builder.Services.Configure<GoogleCaptchaOptions>(builder.Configuration.GetSection(GoogleCaptchaOptions.Section));
builder.Services.AddHttpClient<GoogleCaptchaService>(client => client.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddScoped<IAdHocRepo, AdHocRepo>();
builder.Services.AddScoped<IInventoryService, InventoryService>();
builder.Services.AddScoped<IProductChangelogService, ProductChangelogService>();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<IDatabaseBackupService, DatabaseBackupService>();
builder.Services.AddHostedService<DailyBackupHostedService>();
builder.Services.AddScoped<IAuditService, AuditService>();
builder.Services.Configure<AuditLogOptions>(builder.Configuration.GetSection(AuditLogOptions.Section));
builder.Services.AddHostedService<AuditLogCleanupService>();
builder.Host.UseServiceProviderFactory(new AutofacServiceProviderFactory());
//builder.Host.ConfigureContainer<ContainerBuilder>(cb => cb.Populate(builder.Services));
// Register Autofac modules
builder.Host.ConfigureContainer<ContainerBuilder>(containerBuilder =>
{
    containerBuilder.RegisterModule(new DefaultInfrastructureModule(false));
});
services.AddAutoMapper(
    configAction => { },
    AppDomain.CurrentDomain.GetAssemblies());

var app = builder.Build();

app.UseSwagger();
app.UseSwaggerUI(s => s.EnableTryItOutByDefault());

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(s =>
    {
        s.SwaggerEndpoint("/swagger/v1/swagger.json", "VIA.Core.API");
        s.EnableTryItOutByDefault();
    }
    );
}

using (var scope = app.Services.CreateScope())
{
    var seedService = scope.ServiceProvider;
    var context = seedService.GetRequiredService<MIDbContext>();
    await context.Database.EnsureCreatedAsync();
    bool backfillUserPermissions = await SchemaUpgrader.UpgradeAsync(context);

    var userManager = seedService.GetRequiredService<UserManager<MIIdentityUser>>();
    var roleManager = seedService.GetRequiredService<RoleManager<MIIdentityRole>>();
    var mediator = seedService.GetRequiredService<IMediator>();
    await SeedData.Initialize(seedService, mediator, userManager, roleManager, backfillUserPermissions);
}

app.UseRouting();
app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseCookiePolicy();

app.UseAuthentication();
app.UseMiddleware<ActiveUserMiddleware>();
app.UseAuthorization();

app.MapRazorPages();
//app.MapControllers();

app.UseCors(MyAllowSpecificOrigins);


app.UseEndpoints(endpoints =>
{
    endpoints.MapControllerRoute(name: "default",
                    pattern: "{controller=Home}/{action=Index}/{id?}");
    endpoints.MapRazorPages();
});

app.Run();

//Serilog Configurations
Serilog.ILogger CreateSerilogLogger(IConfiguration configuration)
{
    return new LoggerConfiguration()
        .Enrich.FromLogContext()
        .ReadFrom.Configuration(configuration)
        .CreateLogger();
}

