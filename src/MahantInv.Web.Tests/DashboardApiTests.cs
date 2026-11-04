using System.Text.Json;
using MahantInv.Web.Api;
using MahantInv.Web.Infrastructure.Data;
using MahantInv.Web.Infrastructure.Entities;
using MahantInv.Web.Infrastructure.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using static MahantInv.Web.Infrastructure.Utility.Meta;

namespace MahantInv.Web.Tests;

/// <summary>Runs the dashboard queries against SQLite (translation + numbers).</summary>
public sealed class DashboardApiTests : IDisposable
{
    private const string UserId = "user-1";
    private readonly SqliteConnection _connection;
    private readonly MIDbContext _context;

    public DashboardApiTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _context = new MIDbContext(new DbContextOptionsBuilder<MIDbContext>().UseSqlite(_connection).Options, null!);
        _context.Database.EnsureCreated();
        SchemaUpgrader.UpgradeAsync(_context).GetAwaiter().GetResult();
        Seed();
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    private void Seed()
    {
        _context.Users.Add(new MIIdentityUser { Id = UserId, UserName = "tester" });
        foreach (var status in new[] { OrderStatusTypes.Ordered, OrderStatusTypes.Received, OrderStatusTypes.Cancelled })
            _context.Set<OrderStatusType>().Add(new OrderStatusType { Id = status, Title = status });
        _context.Set<PaymentType>().Add(new PaymentType { Id = "Cash", Title = "Cash" });
        var category = new PartyCategory { Name = "General" };
        _context.Set<PartyCategory>().Add(category);
        var seller = new Party { Name = "Seller", Type = PartyTypes.Seller, Category = category, LastModifiedById = UserId };
        _context.Parties.Add(seller);

        Product NewProduct(string name, double stock, decimal reorder)
        {
            var p = new Product { Name = name, GujaratiName = name, Size = 1, UnitTypeCode = null, ReorderLevel = reorder, Enabled = true, LastModifiedById = UserId };
            p.ProductInventory.Quantity = stock;
            p.ProductInventory.LastModifiedById = UserId;
            return p;
        }
        var rice = NewProduct("Rice", 20, 5);
        var salt = NewProduct("Salt", 2, 5);    // low
        var oil = NewProduct("Oil", -3, 1);     // negative
        _context.Products.AddRange(rice, salt, oil);
        _context.SaveChanges();

        DateTime today = DateTime.Today;
        void Sale(Product p, double qty, int daysAgo) => _context.ProductUsages.Add(new ProductUsage
        { ProductId = p.Id, Quantity = qty, UsageDate = today.AddDays(-daysAgo), RefNo = Guid.NewGuid().ToString(), LastModifiedById = UserId });
        Sale(rice, 5, 0); Sale(rice, 5, 3); Sale(salt, 2, 10);   // current 30 days: 3 entries
        Sale(rice, 1, 40);                                        // previous 30 days: 1 entry

        Order NewOrder(Product p, string status, double qty, double amount, int daysAgo, string payment) => new Order
        {
            ProductId = p.Id, Quantity = qty, ReceivedQuantity = status == OrderStatusTypes.Received ? qty : null,
            StatusId = status, PaymentStatus = payment, SellerId = seller.Id, NetAmount = amount, RefNo = Guid.NewGuid().ToString(),
            OrderDate = DateOnly.FromDateTime(today.AddDays(-daysAgo - 2)),
            ReceivedDate = status == OrderStatusTypes.Received ? DateOnly.FromDateTime(today.AddDays(-daysAgo)) : null,
            LastModifiedById = UserId
        };
        var paidPart = NewOrder(rice, OrderStatusTypes.Received, 10, 1000, 1, PaymentStatuses.PartiallyPaid);
        paidPart.OrderTransactions.Add(new OrderTransaction { PartyId = seller.Id, PaymentTypeId = "Cash", Amount = 400 });
        _context.Orders.AddRange(
            paidPart,
            NewOrder(oil, OrderStatusTypes.Received, 4, 300, 5, PaymentStatuses.Paid),
            NewOrder(salt, OrderStatusTypes.Received, 50, 999, 45, PaymentStatuses.Paid),   // previous period
            NewOrder(salt, OrderStatusTypes.Ordered, 7, 200, 0, PaymentStatuses.Unpaid),    // pending, owed 200
            NewOrder(oil, OrderStatusTypes.Cancelled, 9, 900, 0, PaymentStatuses.Unpaid));  // ignored
        _context.SaveChanges();
    }

    [Fact]
    public async Task Builds_kpis_top_lists_and_daily_series()
    {
        var controller = new DashboardApiController(_context, new MemoryCache(new MemoryCacheOptions()), null!);
        var ok = Assert.IsType<OkObjectResult>(await controller.Get(30));
        var json = JsonSerializer.SerializeToElement(ok.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var k = json.GetProperty("kpis");

        Assert.Equal(3, k.GetProperty("sales").GetProperty("value").GetInt32());
        Assert.Equal(1, k.GetProperty("sales").GetProperty("previous").GetInt32());
        Assert.Equal(2, k.GetProperty("productsSold").GetProperty("value").GetInt32());   // Rice, Salt
        Assert.Equal(3, k.GetProperty("productsSold").GetProperty("active").GetInt32());
        Assert.Equal(2, k.GetProperty("purchases").GetProperty("value").GetInt32());
        Assert.Equal(1, k.GetProperty("purchases").GetProperty("previous").GetInt32());
        Assert.Equal(2, k.GetProperty("purchases").GetProperty("products").GetInt32());

        // No money anywhere in the payload
        string raw = json.GetRawText();
        Assert.DoesNotContain("amount", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("spend", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("payable", raw, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, k.GetProperty("pendingOrders").GetProperty("value").GetInt32());
        Assert.Equal(2, k.GetProperty("pendingOrders").GetProperty("oldestDays").GetInt32());
        Assert.Equal(1, k.GetProperty("lowStock").GetProperty("value").GetInt32());
        Assert.Equal(1, k.GetProperty("negativeStock").GetProperty("value").GetInt32());

        var topSold = json.GetProperty("topSold").EnumerateArray().ToList();
        Assert.Equal(new[] { "Rice", "Salt" }, topSold.Select(t => t.GetProperty("name").GetString()));
        Assert.Equal(10, topSold[0].GetProperty("quantity").GetDouble());

        var topPurchased = json.GetProperty("topPurchased").EnumerateArray().ToList();
        Assert.Equal(new[] { "Rice", "Oil" }, topPurchased.Select(t => t.GetProperty("name").GetString()));

        var daily = json.GetProperty("daily").EnumerateArray().ToList();
        Assert.Equal(30, daily.Count);
        Assert.Equal(3, daily.Sum(d => d.GetProperty("sales").GetInt32()));
        Assert.Equal(2, daily.Sum(d => d.GetProperty("purchases").GetInt32()));

        var reorder = json.GetProperty("needsReorder").EnumerateArray().Select(r => r.GetProperty("name").GetString()).ToList();
        Assert.Equal(new[] { "Oil", "Salt" }, reorder);
    }
}
