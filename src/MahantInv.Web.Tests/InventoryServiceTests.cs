using MahantInv.Web.Infrastructure.Data;
using MahantInv.Web.Infrastructure.Entities;
using MahantInv.Web.Infrastructure.Identity;
using MahantInv.Web.Service;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace MahantInv.Web.Tests;

/// <summary>Stock rules, run against a real (in-memory) SQLite database so constraints apply.</summary>
public sealed class InventoryServiceTests : IDisposable
{
    private const string UserId = "user-1";
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<MIDbContext> _options;

    public InventoryServiceTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _options = new DbContextOptionsBuilder<MIDbContext>().UseSqlite(_connection).Options;
        using var context = NewContext();
        context.Database.EnsureCreated();
        context.Users.Add(new MIIdentityUser { Id = UserId, UserName = "tester" });
        context.SaveChanges();
    }

    public void Dispose() => _connection.Dispose();

    private MIDbContext NewContext() => new(_options, null!);

    private int AddProduct(double stock, string name = "Rice")
    {
        using var context = NewContext();
        var product = new Product
        {
            Name = name,
            GujaratiName = name,
            Size = 1,
            ReorderLevel = 0,
            Enabled = true,
            LastModifiedById = UserId,
            ModifiedAt = DateTime.UtcNow,
        };
        product.ProductInventory.Quantity = stock;
        product.ProductInventory.RefNo = "seed";
        product.ProductInventory.LastModifiedById = UserId;
        context.Products.Add(product);
        context.SaveChanges();
        return product.Id;
    }

    private (double stock, List<ProductInventoryHistory> history) Read(int productId)
    {
        using var context = NewContext();
        double stock = context.ProductInventories.Where(pi => pi.ProductId == productId).Select(pi => pi.Quantity).SingleOrDefault();
        var history = context.ProductInventoryHistories.Where(h => h.ProductId == productId).OrderBy(h => h.Id).ToList();
        return (stock, history);
    }

    [Fact]
    public async Task Sale_reduces_stock_and_appends_history()
    {
        int id = AddProduct(10);
        using (var context = NewContext())
        {
            await new InventoryService(context).ChangeStockAsync(id, -3, "sale-1", "Sale", UserId);
            await context.SaveChangesAsync();
        }

        var (stock, history) = Read(id);
        Assert.Equal(7, stock);
        var row = Assert.Single(history);
        Assert.Equal(-3, row.Change);
        Assert.Equal(7, row.Quantity);
        Assert.Equal("sale-1", row.RefNo);
        Assert.Equal(UserId, row.LastModifiedById);
    }

    [Fact]
    public async Task Selling_more_than_stock_goes_negative_and_a_later_purchase_brings_it_back()
    {
        int id = AddProduct(2);
        using (var context = NewContext())
        {
            var service = new InventoryService(context);
            var inventory = await service.ChangeStockAsync(id, -5, "sale-1", "Sale", UserId);
            Assert.Equal(-3, inventory.Quantity);
            await context.SaveChangesAsync();
            await service.ChangeStockAsync(id, 10, "order-1", "Purchase received", UserId);
            await context.SaveChangesAsync();
        }

        var (stock, history) = Read(id);
        Assert.Equal(7, stock);
        Assert.Equal(new double?[] { -3, 7 }, history.Select(h => h.Quantity));
    }

    [Fact]
    public async Task Product_without_stock_row_starts_from_zero()
    {
        int id = AddProduct(0);
        using (var context = NewContext())
        {
            context.ProductInventories.RemoveRange(context.ProductInventories.Where(pi => pi.ProductId == id));
            context.SaveChanges();
        }
        using (var context = NewContext())
        {
            await new InventoryService(context).ChangeStockAsync(id, -1, "sale-1", "Sale", UserId);
            await context.SaveChangesAsync();
        }
        var (stock, history) = Read(id);
        Assert.Equal(-1, stock);
        Assert.Equal(-1, Assert.Single(history).Change);
    }

    [Fact]
    public async Task Reversing_a_sale_appends_a_row_and_keeps_the_original()
    {
        int id = AddProduct(10);
        using (var context = NewContext())
        {
            var service = new InventoryService(context);
            await service.ChangeStockAsync(id, -3, "sale-1", "Sale", UserId);
            await context.SaveChangesAsync();
            await service.ChangeStockAsync(id, 3, "sale-1", "Sale deleted", UserId);
            await context.SaveChangesAsync();
        }

        var (stock, history) = Read(id);
        Assert.Equal(10, stock);
        Assert.Equal(new double?[] { -3, 3 }, history.Select(h => h.Change));
        Assert.Equal(new double?[] { 7, 10 }, history.Select(h => h.Quantity));
        Assert.Equal(new[] { "Sale", "Sale deleted" }, history.Select(h => h.Note));
    }

    [Fact]
    public async Task SetStock_records_the_difference_and_skips_no_change()
    {
        int id = AddProduct(10);
        using (var context = NewContext())
        {
            var service = new InventoryService(context);
            Assert.NotNull(await service.SetStockAsync(id, 4, "ADJ-1", "Damaged", UserId));
            await context.SaveChangesAsync();
            Assert.Null(await service.SetStockAsync(id, 4, "ADJ-2", "Damaged", UserId));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.SetStockAsync(id, -1, "ADJ-3", "x", UserId));
        }

        var (stock, history) = Read(id);
        Assert.Equal(4, stock);
        var row = Assert.Single(history);
        Assert.Equal(-6, row.Change);
        Assert.Equal("Damaged", row.Note);
    }

    [Fact]
    public async Task SetStock_works_when_the_product_is_already_tracked()
    {
        // ProductApiController.InlineEdit loads the product with FindAsync before changing stock
        int id = AddProduct(10);
        using (var context = NewContext())
        {
            var product = await context.Products.FindAsync(id);
            product!.Description = "edited";
            await new InventoryService(context).SetStockAsync(id, 12, "ADJ-1", "Count correction", UserId);
            await context.SaveChangesAsync();
        }
        Assert.Equal(12, Read(id).stock);
    }

    [Fact]
    public async Task ResetAll_zeroes_every_nonzero_stock_with_one_history_row_each()
    {
        int a = AddProduct(5, "A");
        int b = AddProduct(0, "B");
        int c = AddProduct(-2, "C");
        int count;
        using (var context = NewContext())
        {
            count = await new InventoryService(context).ResetAllStockAsync("Stock reset", UserId);
        }

        Assert.Equal(2, count);
        Assert.Equal(-5, Assert.Single(Read(a).history).Change);
        Assert.Empty(Read(b).history);
        Assert.Equal(2, Assert.Single(Read(c).history).Change);
        Assert.All(new[] { a, b, c }, id => Assert.Equal(0, Read(id).stock));
    }

    [Fact]
    public async Task SchemaUpgrader_adds_missing_history_columns_once()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        using (var create = connection.CreateCommand())
        {
            // The table as it was before Change/Note existed
            create.CommandText = "CREATE TABLE ProductInventoryHistory (Id INTEGER PRIMARY KEY, ProductId INTEGER, Quantity NUMERIC, RefNo VARCHAR(50), LastModifiedById VARCHAR(450), ModifiedAt DATETIME)";
            create.ExecuteNonQuery();
        }
        using var context = new MIDbContext(new DbContextOptionsBuilder<MIDbContext>().UseSqlite(connection).Options, null!);

        await SchemaUpgrader.UpgradeAsync(context);
        await SchemaUpgrader.UpgradeAsync(context);

        var columns = new List<string>();
        using (var pragma = connection.CreateCommand())
        {
            pragma.CommandText = "PRAGMA table_info(ProductInventoryHistory)";
            using var reader = pragma.ExecuteReader();
            while (reader.Read()) columns.Add(reader.GetString(1));
        }
        Assert.Contains("Change", columns);
        Assert.Contains("Note", columns);
    }
}
