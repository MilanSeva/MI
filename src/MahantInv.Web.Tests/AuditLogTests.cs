using System.Security.Claims;
using System.Text.Json;
using MahantInv.Web.Api;
using MahantInv.Web.Infrastructure.Audit;
using MahantInv.Web.Infrastructure.Authorization;
using MahantInv.Web.Infrastructure.Data;
using MahantInv.Web.Infrastructure.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using static MahantInv.Web.Infrastructure.Utility.Meta;
using P = MahantInv.Web.Infrastructure.Utility.Permissions;

namespace MahantInv.Web.Tests;

/// <summary>Audit context with a fixed user, IP and request id.</summary>
internal sealed class FixedAuditContext : IAuditContextProvider
{
    public FixedAuditContext(AuditActor actor, string correlationId = "req-1")
    {
        CurrentActor = actor;
        CorrelationId = correlationId;
    }
    public AuditActor CurrentActor { get; set; }
    public string IpAddress => "10.0.0.7";
    public string CorrelationId { get; set; }
}

/// <summary>The automatic data-change trail, explicit events and the read API, against SQLite.</summary>
public sealed class AuditLogTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly FixedAuditContext _auditContext = new(new AuditActor("u-1", "alice"));
    private readonly MIDbContext _context;

    public AuditLogTests()
    {
        _connection.Open();
        var interceptor = new AuditSaveChangesInterceptor(_auditContext, NullLogger<AuditSaveChangesInterceptor>.Instance);
        var options = new DbContextOptionsBuilder<MIDbContext>().UseSqlite(_connection).AddInterceptors(interceptor).Options;
        _context = new MIDbContext(options, null!);
        _context.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    private List<AuditLog> Logs() => _context.AuditLogs.AsNoTracking().OrderBy(a => a.Id).ToList();

    // ---------------------------------------------------------------- automatic data trail

    [Fact]
    public async Task Create_update_and_delete_are_recorded_with_old_and_new_values()
    {
        var storage = new Storage { Name = "Godown A", Enabled = true };
        _context.Storages.Add(storage);
        await _context.SaveChangesAsync();

        storage.Name = "Godown B";
        await _context.SaveChangesAsync();

        _context.Storages.Remove(storage);
        await _context.SaveChangesAsync();

        var logs = Logs();
        Assert.Equal(new[] { AuditActions.Created, AuditActions.Updated, AuditActions.Deleted }, logs.Select(l => l.Action));
        Assert.All(logs, l =>
        {
            Assert.Equal(AuditCategories.Data, l.Category);
            Assert.Equal("Storage", l.EntityType);
            Assert.Equal(storage.Id.ToString(), l.EntityId); // the new id is filled in after the insert
            Assert.Equal("alice", l.UserName);
            Assert.Equal("u-1", l.UserId);
            Assert.Equal("10.0.0.7", l.IpAddress);
        });

        Assert.Equal($"Created Storage #{storage.Id} (Godown A)", logs[0].Summary);
        Assert.Contains(AuditWriter.ParseChanges(logs[0].Changes), c => c.Field == "Name" && c.Old == null && c.New == "Godown A");

        var update = Assert.Single(AuditWriter.ParseChanges(logs[1].Changes)); // only the field that changed
        Assert.Equal(new AuditChange("Name", "Godown A", "Godown B"), update);

        Assert.Contains(AuditWriter.ParseChanges(logs[2].Changes), c => c.Field == "Name" && c.Old == "Godown B" && c.New == null);
    }

    [Fact]
    public async Task Updates_from_request_objects_are_compared_with_the_database()
    {
        var storage = new Storage { Name = "Godown A", Enabled = true };
        _context.Storages.Add(storage);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        // What the APIs do: a new object from the request body, saved with Update(entity)
        _context.Storages.Update(new Storage { Id = storage.Id, Name = "Godown B", Enabled = true });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        // A delete from a stub that holds only the key
        _context.Storages.Remove(new Storage { Id = storage.Id });
        await _context.SaveChangesAsync();

        var logs = Logs();
        Assert.Equal(new AuditChange("Name", "Godown A", "Godown B"), Assert.Single(AuditWriter.ParseChanges(logs[1].Changes)));
        Assert.Contains(new AuditChange("Name", "Godown B", null), AuditWriter.ParseChanges(logs[2].Changes));
        Assert.Equal($"Deleted Storage #{storage.Id} (Godown B)", logs[2].Summary);
    }

    [Fact]
    public async Task Saving_without_a_real_change_writes_nothing()
    {
        var storage = new Storage { Name = "Godown A", Enabled = true };
        _context.Storages.Add(storage);
        await _context.SaveChangesAsync();

        _context.Entry(storage).Property(s => s.Name).IsModified = true; // touched, same value
        await _context.SaveChangesAsync();

        Assert.Single(Logs());
    }

    [Fact]
    public async Task Preferences_and_the_log_itself_are_not_audited()
    {
        _context.DefaultFilters.Add(new DefaultFilter { Code = "Product", Name = "Mine", Description = "d", FilterData = "{}" });
        await _context.SaveChangesAsync();
        Assert.Empty(Logs());
    }

    [Fact]
    public async Task A_rolled_back_transaction_leaves_no_audit_rows()
    {
        await using (var transaction = await _context.Database.BeginTransactionAsync())
        {
            _context.Storages.Add(new Storage { Name = "Temp", Enabled = true });
            await _context.SaveChangesAsync();
            await transaction.RollbackAsync();
        }
        _context.ChangeTracker.Clear();
        Assert.Empty(Logs());
        Assert.Empty(_context.Storages);
    }

    [Fact]
    public async Task One_request_shares_a_correlation_id()
    {
        _auditContext.CorrelationId = "sale-42";
        _context.Storages.Add(new Storage { Name = "A", Enabled = true });
        _context.Storages.Add(new Storage { Name = "B", Enabled = true });
        await _context.SaveChangesAsync();

        Assert.All(Logs(), l => Assert.Equal("sale-42", l.CorrelationId));
    }

    [Fact]
    public async Task Background_work_is_recorded_as_system()
    {
        _auditContext.CurrentActor = new AuditActor(null, HttpAuditContextProvider.SystemUserName);
        _context.Storages.Add(new Storage { Name = "Seeded", Enabled = true });
        await _context.SaveChangesAsync();

        var log = Assert.Single(Logs());
        Assert.Null(log.UserId);
        Assert.Equal("System", log.UserName);
    }

    // ---------------------------------------------------------------- explicit events

    [Fact]
    public async Task Explicit_events_record_the_given_actor()
    {
        var audit = new AuditService(_context, _auditContext, NullLogger<AuditService>.Instance);
        await audit.LogAsync(AuditCategories.Security, AuditActions.SignInFailed, "Sign-in failed: wrong password",
            "User", "u-9", actor: new AuditActor("u-9", "bob"));

        var log = Assert.Single(Logs());
        Assert.Equal("bob", log.UserName);
        Assert.Equal(AuditCategories.Security, log.Category);
        Assert.Equal(AuditActions.SignInFailed, log.Action);
        Assert.Null(log.Changes);
    }

    [Fact]
    public void Http_context_provider_reads_the_signed_in_user()
    {
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, "u-5"), new Claim(ClaimTypes.Name, "carol")
            }, "test")),
            TraceIdentifier = "trace-1"
        };
        var provider = new HttpAuditContextProvider(new HttpContextAccessor { HttpContext = http });
        Assert.Equal(new AuditActor("u-5", "carol"), provider.CurrentActor);
        Assert.Equal("trace-1", provider.CorrelationId);

        var anonymous = new HttpAuditContextProvider(new HttpContextAccessor { HttpContext = new DefaultHttpContext() });
        Assert.Equal(new AuditActor(null, "System"), anonymous.CurrentActor);
    }

    // ---------------------------------------------------------------- read API and access

    private async Task SeedSampleAsync()
    {
        var audit = new AuditService(_context, _auditContext, NullLogger<AuditService>.Instance);
        _context.Storages.Add(new Storage { Name = "Rice store", Enabled = true });
        await _context.SaveChangesAsync();
        await audit.LogAsync(AuditCategories.Security, AuditActions.SignedIn, "Signed in", actor: new AuditActor("u-2", "bob"));
        await audit.LogAsync(AuditCategories.UserManagement, AuditActions.RoleChanged, "Changed role of bob to User", "User", "u-2",
            new[] { new AuditChange("Role", "Admin", "User") });
    }

    private static JsonElement Json(IActionResult result) =>
        JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(result).Value);

    [Fact]
    public async Task Search_filters_pages_and_returns_newest_first()
    {
        await SeedSampleAsync();
        var api = new AuditLogApiController(_context, null!);

        var all = Json(await api.Search(new AuditLogApiController.AuditLogQuery()));
        Assert.Equal(3, all.GetProperty("total").GetInt32());
        Assert.Equal(AuditActions.RoleChanged, all.GetProperty("items")[0].GetProperty("Action").GetString());

        var bob = Json(await api.Search(new AuditLogApiController.AuditLogQuery { UserName = "bob" }));
        Assert.Equal(1, bob.GetProperty("total").GetInt32()); // his own sign-in; alice did the storage and the role change

        var security = Json(await api.Search(new AuditLogApiController.AuditLogQuery { Category = AuditCategories.Security }));
        Assert.Equal(1, security.GetProperty("total").GetInt32());

        var search = Json(await api.Search(new AuditLogApiController.AuditLogQuery { Search = "rice" }));
        Assert.Equal("Storage", search.GetProperty("items")[0].GetProperty("EntityType").GetString());

        var byValue = Json(await api.Search(new AuditLogApiController.AuditLogQuery { Search = "Admin" })); // matches the old value
        Assert.Equal(AuditActions.RoleChanged, byValue.GetProperty("items")[0].GetProperty("Action").GetString());

        var page = Json(await api.Search(new AuditLogApiController.AuditLogQuery { Skip = 1, Take = 1 }));
        Assert.Equal(3, page.GetProperty("total").GetInt32());
        Assert.Equal(1, page.GetProperty("items").GetArrayLength());

        var future = Json(await api.Search(new AuditLogApiController.AuditLogQuery { From = DateTimeOffset.UtcNow.AddDays(1) }));
        Assert.Equal(0, future.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Detail_includes_changes_and_same_request_entries()
    {
        await SeedSampleAsync();
        var api = new AuditLogApiController(_context, null!);
        var roleChange = _context.AuditLogs.Single(a => a.Action == AuditActions.RoleChanged);

        var detail = Json(await api.Get(roleChange.Id));
        var change = Assert.Single(detail.GetProperty("Changes").EnumerateArray());
        Assert.Equal("Admin", change.GetProperty("Old").GetString());
        Assert.Equal(2, detail.GetProperty("Related").GetArrayLength()); // the other two rows share "req-1"

        Assert.IsType<NotFoundObjectResult>(await api.Get(999));
    }

    [Fact]
    public void Viewing_needs_the_audit_permission_which_no_role_but_admin_gets()
    {
        var attribute = typeof(AuditLogApiController).GetCustomAttributes(typeof(HasPermissionAttribute), true).Cast<HasPermissionAttribute>().Single();
        Assert.Equal(HasPermissionAttribute.PolicyPrefix + P.AuditLog.View, attribute.Policy);

        Assert.Contains(P.AuditLog.View, P.RoleDefaults[Roles.Admin]);
        Assert.DoesNotContain(P.AuditLog.View, P.RoleDefaults[Roles.User]);
        Assert.DoesNotContain(P.AuditLog.View, P.RoleDefaults[Roles.ProductView]);
        Assert.DoesNotContain(P.AuditLog.View, P.RoleDefaults[Roles.SellView]);
    }
}
