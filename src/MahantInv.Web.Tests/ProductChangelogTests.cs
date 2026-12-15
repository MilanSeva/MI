using MahantInv.Web.Infrastructure.Audit;
using MahantInv.Web.Infrastructure.Data;
using MahantInv.Web.Infrastructure.Entities;
using MahantInv.Web.Infrastructure.Identity;
using MahantInv.Web.Service;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace MahantInv.Web.Tests;

/// <summary>A product's changelog: field edits, storage/category changes and stock, grouped per save.</summary>
public sealed class ProductChangelogTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly FixedAuditContext _auditContext = new(new AuditActor("u-1", "alice"));
    private readonly MIDbContext _context;
    private readonly MIIdentityUser _alice = new() { Id = "u-1", UserName = "alice", NormalizedUserName = "ALICE" };
    private readonly Product _product;
    private int _request;

    public ProductChangelogTests()
    {
        _connection.Open();
        var interceptor = new AuditSaveChangesInterceptor(_auditContext, NullLogger<AuditSaveChangesInterceptor>.Instance);
        var options = new DbContextOptionsBuilder<MIDbContext>().UseSqlite(_connection).AddInterceptors(interceptor).Options;
        _context = new MIDbContext(options, null!);
        _context.Database.EnsureCreated();

        _context.Users.Add(_alice);
        _context.UnitTypes.Add(new UnitType { Code = "KG", Name = "Kilogram" });
        _context.Storages.AddRange(new Storage { Name = "Godown", Enabled = true }, new Storage { Name = "Shop", Enabled = true });
        _product = new Product { Name = "Rice", GujaratiName = "ચોખા", Size = 1, UnitTypeCode = "KG", ReorderLevel = 5, Enabled = true };
        _context.Products.Add(_product);
        Save();
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    /// <summary>Each save is its own request, like separate clicks in the app.</summary>
    private void Save()
    {
        _auditContext.CorrelationId = "req-" + ++_request;
        _context.SaveChanges();
    }

    private Task<List<ChangelogEntry>> Changelog() => new ProductChangelogService(_context).GetAsync(_product.Id);

    private int StorageId(string name) => _context.Storages.Single(s => s.Name == name).Id;

    [Fact]
    public async Task Fields_changed_in_one_save_are_one_entry()
    {
        _product.Name = "Basmati rice";
        _product.ReorderLevel = 8;
        Save();

        var entries = await Changelog();
        var edit = entries[0];
        Assert.Equal("Updated", edit.Kind);
        Assert.Equal("alice", edit.User);
        Assert.NotNull(edit.Timestamp);
        Assert.Equal(2, edit.Changes.Count);
        Assert.Contains(new ChangelogChange("Name", "Rice", "Basmati rice"), edit.Changes);
        Assert.Contains(new ChangelogChange("Reorder level", "5", "8"), edit.Changes);

        Assert.Equal("Created", entries[^1].Kind);
        Assert.Contains(new ChangelogChange("Name", null, "Rice"), entries[^1].Changes);
    }

    [Fact]
    public async Task Soft_delete_and_restore_are_named()
    {
        _product.Enabled = false;
        Save();
        _product.Enabled = true;
        Save();

        var entries = await Changelog();
        Assert.Equal("Restored", entries[0].Kind);
        Assert.Equal(new ChangelogChange("Status", "Deleted", "Active"), Assert.Single(entries[0].Changes));
        Assert.Equal("Deleted", entries[1].Kind);
    }

    [Fact]
    public async Task Storage_changes_show_names_and_unchanged_resaves_show_nothing()
    {
        // How the product screen saves: remove every link and add the chosen ones again
        _context.ProductStorages.Add(new ProductStorage { ProductId = _product.Id, StorageId = StorageId("Godown") });
        Save();
        _context.ProductStorages.RemoveRange(_context.ProductStorages.Where(ps => ps.ProductId == _product.Id));
        _context.ProductStorages.Add(new ProductStorage { ProductId = _product.Id, StorageId = StorageId("Godown") });
        Save(); // same set: not a change
        _context.ProductStorages.RemoveRange(_context.ProductStorages.Where(ps => ps.ProductId == _product.Id));
        _context.ProductStorages.AddRange(new ProductStorage { ProductId = _product.Id, StorageId = StorageId("Godown") },
                                          new ProductStorage { ProductId = _product.Id, StorageId = StorageId("Shop") });
        Save();

        var storageEntries = (await Changelog()).Where(e => e.Changes.Any(c => c.Field == "Storages")).ToList();
        Assert.Equal(2, storageEntries.Count);
        Assert.Equal(new ChangelogChange("Storages", "Godown", "Godown, Shop"), storageEntries[0].Changes.Single());
        Assert.Equal(new ChangelogChange("Storages", null, "Godown"), storageEntries[1].Changes.Single());
    }

    [Fact]
    public async Task A_storage_created_while_editing_the_product_is_named()
    {
        _context.ProductStorages.Add(new ProductStorage { ProductId = _product.Id, Storage = new Storage { Name = "New room", Enabled = true } });
        Save();

        var entry = (await Changelog()).First(e => e.Changes.Any(c => c.Field == "Storages"));
        Assert.Equal(new ChangelogChange("Storages", null, "New room"), entry.Changes.Single());
    }

    [Fact]
    public async Task Stock_movements_show_old_and_new_balance_with_the_reason()
    {
        var day = DateTime.UtcNow.AddDays(-3);
        _context.ProductInventoryHistories.AddRange(
            new ProductInventoryHistory { ProductId = _product.Id, Quantity = 10, Change = 10, Note = "Purchase 10", ModifiedAt = day, LastModifiedById = _alice.Id },
            new ProductInventoryHistory { ProductId = _product.Id, Quantity = 7, Change = -3, Note = "Sale 3 (Ramesh)", ModifiedAt = day.AddHours(1), LastModifiedById = _alice.Id },
            // An old row from before the ledger kept the movement: the previous balance comes from the row before it
            new ProductInventoryHistory { ProductId = _product.Id, Quantity = 6, ModifiedAt = day.AddHours(2), LastModifiedById = _alice.Id });
        Save();

        var stock = (await Changelog()).Where(e => e.Kind == "Stock").ToList();
        Assert.Equal(3, stock.Count);
        Assert.Equal(new ChangelogChange("Stock", "7", "6"), stock[0].Changes.Single());
        Assert.Equal(new ChangelogChange("Stock", "10", "7"), stock[1].Changes.Single());
        Assert.Equal("Sale 3 (Ramesh)", stock[1].Note);
        Assert.Equal(new ChangelogChange("Stock", "0", "10"), stock[2].Changes.Single());
        Assert.All(stock, s => Assert.Equal("alice", s.User));
    }

    /// <summary>A stock movement as the services write it: the stock record and a ledger row with the same RefNo.</summary>
    private void MoveStock(double balance, double change, string note)
    {
        string refNo = Guid.NewGuid().ToString();
        var inventory = _context.ProductInventories.Find(_product.Id);
        if (inventory == null) _context.ProductInventories.Add(inventory = new ProductInventory { ProductId = _product.Id, LastModifiedById = _alice.Id });
        inventory.Quantity = balance;
        inventory.RefNo = refNo;
        _context.ProductInventoryHistories.Add(new ProductInventoryHistory
        {
            ProductId = _product.Id, Quantity = balance, Change = change, RefNo = refNo, Note = note, ModifiedAt = DateTime.UtcNow, LastModifiedById = _alice.Id
        });
    }

    [Fact]
    public async Task A_field_edit_and_a_stock_change_in_one_request_are_one_entry()
    {
        _product.Size = 5;
        MoveStock(4, 4, "Adjusted");
        Save();

        var entry = (await Changelog())[0];
        Assert.Equal("Updated", entry.Kind);
        Assert.Contains(new ChangelogChange("Size", "1", "5"), entry.Changes);
        Assert.Contains(new ChangelogChange("Stock", "0", "4"), entry.Changes);
        Assert.Equal("Adjusted", entry.Note);
    }

    [Fact]
    public async Task Separate_actions_stay_separate_however_close_in_time()
    {
        _product.Company = "Acme";
        Save();
        MoveStock(10, 10, "Purchase 10");
        Save();
        MoveStock(8, -2, "Sale 2");
        Save();

        var entries = await Changelog();
        Assert.Equal(new[] { "Stock", "Stock", "Updated", "Created" }, entries.Select(e => e.Kind));
        Assert.Equal(new ChangelogChange("Stock", "10", "8"), entries[0].Changes.Single());
        Assert.Equal(new ChangelogChange("Company", null, "Acme"), entries[2].Changes.Single());
    }

    [Fact]
    public async Task Other_products_do_not_appear()
    {
        var other = new Product { Name = "Oil", GujaratiName = "તેલ", Size = 1, UnitTypeCode = "KG", ReorderLevel = 1, Enabled = true };
        _context.Products.Add(other);
        Save();
        _context.ProductStorages.Add(new ProductStorage { ProductId = other.Id, StorageId = StorageId("Shop") });
        _context.ProductInventoryHistories.Add(new ProductInventoryHistory { ProductId = other.Id, Quantity = 2, Change = 2, ModifiedAt = DateTime.UtcNow });
        Save();

        var entries = await Changelog();
        Assert.Single(entries); // only Rice's creation
        Assert.Equal("Created", entries[0].Kind);
    }
}
