using System.Security.Claims;
using System.Text.Json;
using MahantInv.Web.Api;
using MahantInv.Web.Infrastructure.Data;
using MahantInv.Web.Infrastructure.Entities;
using MahantInv.Web.Infrastructure.Identity;
using MahantInv.Web.Service;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace MahantInv.Web.Tests;

/// <summary>Runs the history/adjust/report actions against SQLite so the LINQ queries are actually translated.</summary>
public sealed class InventoryApiTests : IDisposable
{
    private const string UserId = "user-1";
    private readonly SqliteConnection _connection;
    private readonly MIDbContext _context;
    private readonly InventoryApiController _controller;
    private int _rice, _salt, _oil;

    public InventoryApiTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _context = new MIDbContext(new DbContextOptionsBuilder<MIDbContext>().UseSqlite(_connection).Options, null!);
        _context.Database.EnsureCreated();
        Seed();

        _controller = new InventoryApiController(_context, new InventoryService(_context), null!, NullLogger<InventoryApiController>.Instance, null!)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, UserId) }, "test"))
                }
            }
        };
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    private void Seed()
    {
        _context.Users.Add(new MIIdentityUser { Id = UserId, UserName = "tester" });
        Product NewProduct(string name, double stock, decimal reorder, int? bulk)
        {
            var p = new Product { Name = name, GujaratiName = name, Size = 1, ReorderLevel = reorder, OrderBulkQuantity = bulk, Enabled = true, LastModifiedById = UserId };
            p.ProductInventory.Quantity = stock;
            p.ProductInventory.LastModifiedById = UserId;
            return p;
        }
        var rice = NewProduct("Rice", 10, 5, 25);
        var salt = NewProduct("Salt", 8, 0, null);
        var oil = NewProduct("Oil", 0, 2, null);
        _context.Products.AddRange(rice, salt, oil);
        _context.SaveChanges();
        (_rice, _salt, _oil) = (rice.Id, salt.Id, oil.Id);

        DateTime today = DateTime.Today;
        // Rice sells 2 a day for the last 30 days; Salt last sold 200 days ago; Oil never sold
        for (int d = 0; d < 30; d++)
            _context.ProductUsages.Add(new ProductUsage { ProductId = _rice, Quantity = 2, UsageDate = today.AddDays(-d), RefNo = $"r{d}", LastModifiedById = UserId, Buyer = "Shop" });
        _context.ProductUsages.Add(new ProductUsage { ProductId = _salt, Quantity = 1, UsageDate = today.AddDays(-200), RefNo = "s1", LastModifiedById = UserId });
        // A legacy history row (no Note/Change) that belongs to a sale
        _context.ProductInventoryHistories.Add(new ProductInventoryHistory { ProductId = _rice, Quantity = 12, RefNo = "r0", LastModifiedById = UserId, ModifiedAt = DateTime.UtcNow.AddDays(-1) });
        _context.SaveChanges();
    }

    private static JsonElement Json(IActionResult result)
    {
        var ok = Assert.IsType<OkObjectResult>(result);
        return JsonSerializer.SerializeToElement(ok.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }

    [Fact]
    public async Task Adjust_validates_and_writes_history_with_reason()
    {
        Assert.IsType<BadRequestObjectResult>(await _controller.Adjust(new StockAdjustRequest { ProductId = _rice, NewQuantity = 4, Reason = "" }));
        Assert.IsType<BadRequestObjectResult>(await _controller.Adjust(new StockAdjustRequest { ProductId = _rice, NewQuantity = -1, Reason = "Damaged" }));
        Assert.IsType<BadRequestObjectResult>(await _controller.Adjust(new StockAdjustRequest { ProductId = _rice, NewQuantity = 4, Reason = "Other" }));

        var json = Json(await _controller.Adjust(new StockAdjustRequest { ProductId = _rice, NewQuantity = 4, Reason = "Damaged", Note = "rats" }));
        Assert.True(json.GetProperty("changed").GetBoolean());
        Assert.Equal(4, json.GetProperty("currentStock").GetDouble());

        var history = Json(await _controller.History(_rice)).EnumerateArray().ToList();
        Assert.Equal(2, history.Count);
        Assert.Equal("Damaged: rats", history[0].GetProperty("description").GetString());
        Assert.Equal(-6, history[0].GetProperty("change").GetDouble());
        Assert.Equal("tester", history[0].GetProperty("user").GetString());
        // Legacy row is described from the sale it belongs to
        Assert.Equal("Sale 2 (Shop)", history[1].GetProperty("description").GetString());
    }

    [Fact]
    public async Task Usage_report_groups_by_month_per_product()
    {
        DateTime today = DateTime.Today;
        var json = Json(await _controller.UsageReport(today.AddDays(-29), today));
        var rows = json.GetProperty("rows").EnumerateArray().ToList();
        var rice = Assert.Single(rows);
        Assert.Equal("Rice", rice.GetProperty("productName").GetString());
        Assert.Equal(60, rice.GetProperty("total").GetDouble());
        Assert.Equal(60, rice.GetProperty("periods").EnumerateObject().Sum(p => p.Value.GetDouble()));

        var weekly = Json(await _controller.UsageReport(today.AddDays(-29), today, "week"));
        Assert.All(weekly.GetProperty("periods").EnumerateArray(), p => Assert.Matches(@"^\d{4}-W\d{2}$", p.GetString()));
    }

    [Fact]
    public async Task Slow_moving_lists_stocked_products_without_recent_sales()
    {
        var rows = Json(await _controller.SlowMoving(90)).EnumerateArray().ToList();
        var salt = Assert.Single(rows); // Rice sells daily, Oil has no stock
        Assert.Equal(_salt, salt.GetProperty("id").GetInt32());
        Assert.Equal(200, salt.GetProperty("daysSinceLastSale").GetInt32());
    }

    [Fact]
    public async Task Reorder_suggests_quantity_rounded_to_bulk()
    {
        var rows = Json(await _controller.ReorderSuggestions(30, 30)).EnumerateArray().ToList();
        // Rice: 2/day * 30 + reorder 5 - stock 10 = 55 -> rounded up to bulk 25 = 75
        var rice = rows.Single(r => r.GetProperty("id").GetInt32() == _rice);
        Assert.Equal(75, rice.GetProperty("suggested").GetDouble());
        Assert.Equal(5, rice.GetProperty("daysLeft").GetDouble());
        // Oil: no sales but below reorder level 2 -> 2
        var oil = rows.Single(r => r.GetProperty("id").GetInt32() == _oil);
        Assert.Equal(2, oil.GetProperty("suggested").GetDouble());
        Assert.DoesNotContain(rows, r => r.GetProperty("id").GetInt32() == _salt);
    }
}
