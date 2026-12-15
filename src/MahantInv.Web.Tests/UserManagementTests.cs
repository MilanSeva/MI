using System.Security.Claims;
using MahantInv.Web.Api;
using MahantInv.Web.Infrastructure.Audit;
using MahantInv.Web.Infrastructure.Authorization;
using MahantInv.Web.Infrastructure.Data;
using MahantInv.Web.Infrastructure.Dtos.User;
using MahantInv.Web.Infrastructure.Identity;
using MahantInv.Web.Infrastructure.SeedScripts;
using MahantInv.Web.Service;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using static MahantInv.Web.Infrastructure.Utility.Meta;
using P = MahantInv.Web.Infrastructure.Utility.Permissions;

namespace MahantInv.Web.Tests;

/// <summary>Users API, permission storage and the request-time access checks, against SQLite with the real Identity stores.</summary>
public sealed class UserManagementTests : IAsyncLifetime
{
    private const string StrongPassword = "Str0ng@Pass";
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private ServiceProvider _services = null!;
    private AsyncServiceScope _scope;
    private MIDbContext _context = null!;
    private UserManager<MIIdentityUser> _userManager = null!;
    private IUserAccessService _access = null!;
    private MIIdentityUser _admin = null!;

    public async Task InitializeAsync()
    {
        _connection.Open();
        var options = new DbContextOptionsBuilder<MIDbContext>().UseSqlite(_connection).Options;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddMemoryCache();
        services.AddScoped(_ => new MIDbContext(options, null!));
        services.AddIdentityCore<MIIdentityUser>()
            .AddRoles<MIIdentityRole>()
            .AddEntityFrameworkStores<MIDbContext>()
            .AddDefaultTokenProviders();
        services.AddScoped<IUserAccessService, UserAccessService>();
        _services = services.BuildServiceProvider();
        _scope = _services.CreateAsyncScope();

        _context = _scope.ServiceProvider.GetRequiredService<MIDbContext>();
        await _context.Database.EnsureCreatedAsync();
        var roleManager = _scope.ServiceProvider.GetRequiredService<RoleManager<MIIdentityRole>>();
        foreach (var role in new[] { Roles.Admin, Roles.User, Roles.ProductView, Roles.SellView })
        {
            await roleManager.CreateAsync(new MIIdentityRole(role));
        }
        await PermissionSeeder.SeedAsync(_context, backfillUsers: false);

        _userManager = _scope.ServiceProvider.GetRequiredService<UserManager<MIIdentityUser>>();
        _access = _scope.ServiceProvider.GetRequiredService<IUserAccessService>();
        _admin = await CreateUserAsync("boss", Roles.Admin);
    }

    public async Task DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _services.DisposeAsync();
        _connection.Dispose();
    }

    private async Task<MIIdentityUser> CreateUserAsync(string name, string role)
    {
        var user = new MIIdentityUser { UserName = name, Email = name + "@example.com", EmailConfirmed = true, IsActive = true };
        Assert.True((await _userManager.CreateAsync(user, StrongPassword)).Succeeded);
        await _userManager.AddToRoleAsync(user, role);
        return user;
    }

    private UsersApiController Controller(MIIdentityUser actingAs) => new(_userManager, null!, _context, _access, NullLogger<UsersApiController>.Instance,
        new AuditService(_context, new FixedAuditContext(new AuditActor(actingAs.Id, actingAs.UserName)), NullLogger<AuditService>.Instance))
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, actingAs.Id),
                    new Claim(ClaimTypes.Name, actingAs.UserName),
                }, "test"))
            }
        }
    };

    private async Task<UserDetailDto> DetailAsync(string id) =>
        Assert.IsType<UserDetailDto>(Assert.IsType<OkObjectResult>(await Controller(_admin).GetUser(id)).Value);

    private static void AssertFailed(IActionResult result, string containing)
    {
        var bad = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Contains(containing, System.Text.Json.JsonSerializer.Serialize(bad.Value));
    }

    // ---------------------------------------------------------------- Users API

    [Fact]
    public async Task Creating_a_user_gives_them_the_role_defaults()
    {
        var result = await Controller(_admin).SaveUser(new AddUserDto
        {
            UserName = "kitchen", Email = "kitchen@example.com", Role = Roles.ProductView,
            Password = StrongPassword, ConfirmPassword = StrongPassword
        });
        Assert.IsType<OkObjectResult>(result);

        var user = await _userManager.FindByNameAsync("kitchen");
        var detail = await DetailAsync(user!.Id);
        Assert.Equal(Roles.ProductView, detail.Role);
        Assert.Equal(new[] { P.Product.View }, detail.Permissions);
    }

    [Fact]
    public async Task Admin_can_grant_product_view_and_edit_without_sell()
    {
        var clerk = await CreateUserAsync("clerk", Roles.User);
        var result = await Controller(_admin).UpdatePermissions(clerk.Id,
            new UpdatePermissionsDto { Permissions = new() { P.Product.View, P.Product.Edit } });
        Assert.IsType<OkObjectResult>(result);

        var access = await _access.GetAsync(clerk.Id);
        Assert.Contains(P.Product.View, access!.Permissions);
        Assert.Contains(P.Product.Edit, access.Permissions);
        Assert.DoesNotContain(P.Sell.Add, access.Permissions);
        Assert.DoesNotContain(P.Sell.Edit, access.Permissions);
    }

    [Fact]
    public async Task Admin_actions_on_users_are_audited()
    {
        var clerk = await CreateUserAsync("clerk", Roles.ProductView);
        _context.UserPermissions.Add(new Infrastructure.Entities.UserPermission { UserId = clerk.Id, PermissionCode = P.Product.View });
        await _context.SaveChangesAsync(); // the starting point, written directly so it is not audited
        var api = Controller(_admin);
        await api.UpdatePermissions(clerk.Id, new UpdatePermissionsDto { Permissions = new() { P.Sell.Add } });
        await api.ChangeStatus(clerk.Id, new ChangeStatusDto { IsActive = false });

        var logs = _context.AuditLogs.AsNoTracking().OrderBy(a => a.Id).ToList();
        Assert.Equal(new[] { AuditActions.PermissionsChanged, AuditActions.StatusChanged }, logs.Select(l => l.Action));
        Assert.All(logs, l =>
        {
            Assert.Equal(AuditCategories.UserManagement, l.Category);
            Assert.Equal("boss", l.UserName);
            Assert.Equal(clerk.Id, l.EntityId);
        });
        var permissionChanges = AuditWriter.ParseChanges(logs[0].Changes);
        Assert.Contains(new AuditChange(P.Sell.Add, null, "Granted"), permissionChanges);
        Assert.Contains(new AuditChange(P.Product.View, "Granted", null), permissionChanges);
        Assert.Equal("Changed permissions of clerk: 1 granted, 1 removed", logs[0].Summary);
        Assert.Equal(new AuditChange("Status", "Active", "Inactive"), Assert.Single(AuditWriter.ParseChanges(logs[1].Changes)));

        // The log shows the username of the user an entry is about, not their id
        var page = System.Text.Json.JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(
            await new AuditLogApiController(_context, null!).Search(new AuditLogApiController.AuditLogQuery())).Value);
        Assert.All(page.GetProperty("items").EnumerateArray(), i => Assert.Equal("clerk", i.GetProperty("EntityName").GetString()));
        var detail = System.Text.Json.JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(await new AuditLogApiController(_context, null!).Get(logs[0].Id)).Value);
        Assert.Equal("clerk", detail.GetProperty("EntityName").GetString());
    }

    [Fact]
    public void Role_drop_downs_carry_the_role_name_as_their_value()
    {
        var options = MahantInv.Web.Controllers.HomeController.RoleOptions().ToList();
        Assert.Equal(new[] { Roles.Admin, Roles.User, Roles.ProductView, Roles.SellView }, options.Select(o => o.Value));
        Assert.All(options, o => Assert.Equal(o.Value, o.Text));
    }

    [Fact]
    public async Task Unknown_permissions_are_rejected()
    {
        var clerk = await CreateUserAsync("clerk", Roles.User);
        AssertFailed(await Controller(_admin).UpdatePermissions(clerk.Id,
            new UpdatePermissionsDto { Permissions = new() { "Everything.Forever" } }), "Unknown permission");
    }

    [Fact]
    public async Task Admin_permissions_cannot_be_trimmed()
    {
        var other = await CreateUserAsync("other-admin", Roles.Admin);
        AssertFailed(await Controller(_admin).UpdatePermissions(other.Id,
            new UpdatePermissionsDto { Permissions = new() { P.Product.View } }), "Admins have every permission");
    }

    [Fact]
    public async Task Changing_role_applies_defaults_and_admin_holds_everything()
    {
        var clerk = await CreateUserAsync("clerk", Roles.User);
        var api = Controller(_admin);

        Assert.IsType<OkObjectResult>(await api.ChangeRole(clerk.Id, new ChangeRoleDto { Role = Roles.SellView, ApplyRoleDefaults = true }));
        var detail = await DetailAsync(clerk.Id);
        Assert.Equal(Roles.SellView, detail.Role);
        Assert.Equal(new[] { P.Sell.Add }, detail.Permissions);

        Assert.IsType<OkObjectResult>(await api.ChangeRole(clerk.Id, new ChangeRoleDto { Role = Roles.Admin }));
        var access = await _access.GetAsync(clerk.Id);
        Assert.True(access!.IsAdmin);
        Assert.Equal(P.AllCodes.Count, access.Permissions.Count);
        Assert.Empty(_context.UserPermissions.Where(up => up.UserId == clerk.Id));
    }

    [Fact]
    public async Task Changing_role_can_keep_current_permissions()
    {
        var clerk = await CreateUserAsync("clerk", Roles.User);
        var api = Controller(_admin);
        await api.UpdatePermissions(clerk.Id, new UpdatePermissionsDto { Permissions = new() { P.Reports.View } });

        Assert.IsType<OkObjectResult>(await api.ChangeRole(clerk.Id, new ChangeRoleDto { Role = Roles.ProductView, ApplyRoleDefaults = false }));
        Assert.Equal(new[] { P.Reports.View }, (await DetailAsync(clerk.Id)).Permissions);
    }

    [Fact]
    public async Task Admin_cannot_demote_or_deactivate_themselves()
    {
        await CreateUserAsync("second-admin", Roles.Admin); // so "last admin" is not the reason
        var api = Controller(_admin);
        AssertFailed(await api.ChangeRole(_admin.Id, new ChangeRoleDto { Role = Roles.User }), "own Admin role");
        AssertFailed(await api.ChangeStatus(_admin.Id, new ChangeStatusDto { IsActive = false }), "own account");
    }

    [Fact]
    public async Task The_last_active_admin_cannot_be_demoted_or_deactivated()
    {
        var other = await CreateUserAsync("other-admin", Roles.Admin);
        var api = Controller(other);
        // "boss" becomes the only other admin once "other-admin" is inactive
        Assert.IsType<OkObjectResult>(await Controller(_admin).ChangeStatus(other.Id, new ChangeStatusDto { IsActive = false }));
        AssertFailed(await api.ChangeRole(_admin.Id, new ChangeRoleDto { Role = Roles.User }), "last active Admin");
        AssertFailed(await api.ChangeStatus(_admin.Id, new ChangeStatusDto { IsActive = false }), "last active Admin");
    }

    [Fact]
    public async Task Deactivating_takes_effect_immediately_and_can_be_undone()
    {
        var clerk = await CreateUserAsync("clerk", Roles.User);
        Assert.True((await _access.GetAsync(clerk.Id))!.IsActive); // warms the cache

        var api = Controller(_admin);
        Assert.IsType<OkObjectResult>(await api.ChangeStatus(clerk.Id, new ChangeStatusDto { IsActive = false }));
        Assert.False((await _access.GetAsync(clerk.Id))!.IsActive);

        Assert.IsType<OkObjectResult>(await api.ChangeStatus(clerk.Id, new ChangeStatusDto { IsActive = true }));
        Assert.True((await _access.GetAsync(clerk.Id))!.IsActive);
    }

    [Fact]
    public async Task Admin_can_set_a_new_password_and_it_unlocks_the_account()
    {
        var clerk = await CreateUserAsync("clerk", Roles.User);
        await _userManager.SetLockoutEndDateAsync(clerk, DateTimeOffset.UtcNow.AddMinutes(15));

        var result = await Controller(_admin).ChangePassword(clerk.Id,
            new AdminChangePasswordDto { NewPassword = "N3w@Passw0rd", ConfirmPassword = "N3w@Passw0rd" });
        Assert.IsType<OkObjectResult>(result);

        var reloaded = await _userManager.FindByIdAsync(clerk.Id);
        Assert.True(await _userManager.CheckPasswordAsync(reloaded!, "N3w@Passw0rd"));
        Assert.False(await _userManager.IsLockedOutAsync(reloaded!));
    }

    [Fact]
    public async Task Reset_mfa_clears_the_authenticator()
    {
        var clerk = await CreateUserAsync("clerk", Roles.User);
        clerk.IsMfaEnabled = true;
        clerk.TwoFactorEnabled = true;
        await _userManager.UpdateAsync(clerk);

        Assert.IsType<OkObjectResult>(await Controller(_admin).ResetMFA(clerk.Id));
        var reloaded = await _userManager.FindByIdAsync(clerk.Id);
        Assert.False(reloaded!.IsMfaEnabled);
        Assert.False(reloaded.TwoFactorEnabled);
    }

    [Fact]
    public async Task The_hidden_system_account_cannot_be_managed()
    {
        var hidden = await CreateUserAsync("msystem", Roles.Admin);
        Assert.IsType<NotFoundObjectResult>(await Controller(_admin).GetUser(hidden.Id));
        Assert.IsType<NotFoundObjectResult>(await Controller(_admin).ChangeStatus(hidden.Id, new ChangeStatusDto { IsActive = false }));
    }

    [Fact]
    public async Task Users_api_is_admin_only()
    {
        var attribute = typeof(UsersApiController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Single();
        Assert.Equal(Roles.Admin, attribute.Roles);
    }

    // ---------------------------------------------------------------- request-time checks

    private static ClaimsPrincipal CookiePrincipal(string userId, params string[] staleRoles)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId) };
        claims.AddRange(staleRoles.Select(r => new Claim(ClaimTypes.Role, r)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, IdentityConstants.ApplicationScheme));
    }

    [Fact]
    public async Task Claims_come_from_the_database_not_the_cookie()
    {
        var clerk = await CreateUserAsync("clerk", Roles.ProductView);
        await Controller(_admin).UpdatePermissions(clerk.Id, new UpdatePermissionsDto { Permissions = new() { P.Product.View, P.Product.Edit } });

        // The cookie still says Admin (e.g. issued before a demotion)
        var transformed = await new UserAccessClaimsTransformation(_access).TransformAsync(CookiePrincipal(clerk.Id, Roles.Admin));

        Assert.False(transformed.IsInRole(Roles.Admin));
        Assert.True(transformed.IsInRole(Roles.ProductView));
        Assert.True(transformed.HasPermission(P.Product.Edit));
        Assert.False(transformed.HasPermission(P.Sell.Add));
        Assert.False(transformed.HasClaim(c => c.Type == PermissionClaimTypes.Inactive));
        Assert.Equal("/Product/Index", transformed.GetLandingUrl());
    }

    [Fact]
    public async Task Inactive_or_deleted_users_are_marked_for_sign_out()
    {
        var clerk = await CreateUserAsync("clerk", Roles.User);
        await Controller(_admin).ChangeStatus(clerk.Id, new ChangeStatusDto { IsActive = false });
        var transform = new UserAccessClaimsTransformation(_access);

        var inactive = await transform.TransformAsync(CookiePrincipal(clerk.Id, Roles.User));
        Assert.True(inactive.HasClaim(c => c.Type == PermissionClaimTypes.Inactive));
        Assert.Empty(inactive.GetPermissions());

        var deleted = await transform.TransformAsync(CookiePrincipal("no-such-user"));
        Assert.True(deleted.HasClaim(c => c.Type == PermissionClaimTypes.Inactive));
    }

    [Fact]
    public async Task Permission_policy_passes_when_any_listed_permission_is_held()
    {
        var provider = new PermissionPolicyProvider(Options.Create(new AuthorizationOptions()));
        var policy = await provider.GetPolicyAsync(new HasPermissionAttribute(P.Product.View, P.Sell.Add).Policy!);
        var requirement = Assert.Single(policy!.Requirements.OfType<PermissionRequirement>());

        async Task<bool> Allowed(params string[] held)
        {
            var user = new ClaimsPrincipal(new ClaimsIdentity(held.Select(h => new Claim(PermissionClaimTypes.Permission, h)), "test"));
            var context = new AuthorizationHandlerContext(new[] { requirement }, user, null);
            await new PermissionHandler().HandleAsync(context);
            return context.HasSucceeded;
        }

        Assert.True(await Allowed(P.Sell.Add));
        Assert.True(await Allowed(P.Product.View));
        Assert.False(await Allowed(P.Product.Edit));
        Assert.False(await Allowed());
    }

    [Fact]
    public async Task Save_endpoints_need_add_for_new_and_edit_for_existing()
    {
        var clerk = await CreateUserAsync("clerk", Roles.User);
        await Controller(_admin).UpdatePermissions(clerk.Id, new UpdatePermissionsDto { Permissions = new() { P.Party.View, P.Party.Edit } });
        var principal = await new UserAccessClaimsTransformation(_access).TransformAsync(CookiePrincipal(clerk.Id));
        var api = new PartyApiController(null!, null!, NullLogger<PartyApiController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = principal } }
        };

        var denied = Assert.IsType<ObjectResult>(await api.SavePayer(new Infrastructure.Entities.Party { Id = 0, Name = "New party" }));
        Assert.Equal(StatusCodes.Status403Forbidden, denied.StatusCode);
    }
}
