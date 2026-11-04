using AutoMapper;
using MahantInv.Web.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using static MahantInv.Web.Infrastructure.Utility.Meta;

namespace MahantInv.Web.Api
{
    /// <summary>
    /// Key indicators for the home dashboard, for the last N days compared with the N days before.
    /// Everything is aggregated in SQL and the result is cached briefly, so opening the home page stays cheap.
    /// </summary>
    [Authorize(Roles = Roles.Admin + "," + Roles.User)]
    public class DashboardApiController : BaseApiController
    {
        private static readonly int[] AllowedDays = { 7, 30, 90 };
        private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(60);
        private readonly MIDbContext _context;
        private readonly IMemoryCache _cache;

        public DashboardApiController(MIDbContext context, IMemoryCache cache, IMapper mapper) : base(mapper)
        {
            _context = context;
            _cache = cache;
        }

        [HttpGet("dashboard")]
        public async Task<IActionResult> Get(int days = 30, bool refresh = false)
        {
            if (!AllowedDays.Contains(days)) days = 30;
            string key = $"dashboard:{days}:{DateTime.Today:yyyyMMdd}";
            if (refresh || !_cache.TryGetValue(key, out object data))
            {
                data = await BuildAsync(days);
                _cache.Set(key, data, CacheFor);
            }
            return Ok(data);
        }

        private async Task<object> BuildAsync(int days)
        {
            DateTime today = DateTime.Today;
            DateTime start = today.AddDays(1 - days);          // current period: start .. today
            DateTime prevStart = start.AddDays(-days);         // previous period: prevStart .. start-1
            DateTime end = today.AddDays(1);
            DateOnly startD = DateOnly.FromDateTime(start), prevStartD = DateOnly.FromDateTime(prevStart), endD = DateOnly.FromDateTime(end);

            // ---- Sales: entries per day over both periods (one grouped query)
            var salesPerDay = await _context.ProductUsages
                .Where(u => (u.UsageDate ?? u.ModifiedAt) >= prevStart && (u.UsageDate ?? u.ModifiedAt) < end)
                .GroupBy(u => (u.UsageDate ?? u.ModifiedAt).Value.Date)
                .Select(g => new { Day = g.Key, Count = g.Count() })
                .ToListAsync();

            var topSold = await _context.ProductUsages
                .Where(u => (u.UsageDate ?? u.ModifiedAt) >= start && (u.UsageDate ?? u.ModifiedAt) < end)
                .GroupBy(u => u.ProductId)
                .Select(g => new { ProductId = g.Key, Quantity = g.Sum(u => u.Quantity ?? 0), Entries = g.Count() })
                .OrderByDescending(g => g.Quantity)
                .ToListAsync();

            // ---- Purchases received over both periods (one row per order; small)
            var received = await _context.Orders
                .Where(o => o.StatusId == OrderStatusTypes.Received && o.ReceivedDate >= prevStartD && o.ReceivedDate < endD)
                .Select(o => new { o.ProductId, o.ReceivedDate, o.ReceivedQuantity, o.NetAmount })
                .ToListAsync();
            var receivedNow = received.Where(o => o.ReceivedDate >= startD).ToList();
            var receivedPrev = received.Where(o => o.ReceivedDate < startD).ToList();

            // ---- Open purchases and what is still owed on them
            var unpaid = await _context.Orders
                .Where(o => o.StatusId != OrderStatusTypes.Cancelled && o.PaymentStatus != PaymentStatuses.Paid)
                .Select(o => new { o.NetAmount, Paid = o.OrderTransactions.Sum(t => (double)t.Amount) })
                .ToListAsync();
            var pending = await _context.Orders
                .Where(o => o.StatusId == OrderStatusTypes.Ordered)
                .GroupBy(o => 1)
                .Select(g => new { Count = g.Count(), Oldest = g.Min(o => o.OrderDate) })
                .FirstOrDefaultAsync();

            // ---- Stock position of active products
            var stock = await _context.Products
                .Where(p => p.Enabled)
                .Select(p => new
                {
                    p.Id,
                    p.Name,
                    p.Size,
                    p.UnitTypeCode,
                    p.ReorderLevel,
                    Stock = _context.ProductInventories.Where(pi => pi.ProductId == p.Id).Select(pi => (double?)pi.Quantity).FirstOrDefault() ?? 0
                })
                .ToListAsync();
            var products = stock.ToDictionary(p => p.Id);
            var topPurchased = receivedNow.GroupBy(o => o.ProductId)
                .Select(g => new { ProductId = g.Key, Quantity = g.Sum(o => o.ReceivedQuantity ?? 0), Amount = g.Sum(o => o.NetAmount ?? 0), Orders = g.Count() })
                .OrderByDescending(g => g.Quantity).Take(10).ToList();
            // Products deleted since they were sold/bought aren't in the active list; fetch their names in one query
            var missing = topSold.Take(10).Select(t => t.ProductId).Concat(topPurchased.Select(t => t.ProductId))
                .Where(id => id.HasValue && !products.ContainsKey(id.Value)).Select(id => id.Value).Distinct().ToList();
            var otherNames = missing.Count == 0 ? new Dictionary<int, string>()
                : await _context.Products.Where(p => missing.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name);
            string Unit(int? id) => id.HasValue && products.TryGetValue(id.Value, out var p) && p.UnitTypeCode != null
                ? $"{p.Size:0.##} {p.UnitTypeCode}".Trim() : "";
            string Name(int? id) => !id.HasValue ? "Unknown"
                : products.TryGetValue(id.Value, out var p) ? p.Name
                : otherNames.GetValueOrDefault(id.Value) ?? $"#{id}";

            var low = stock.Where(p => p.ReorderLevel.HasValue && p.Stock >= 0 && p.Stock < (double)p.ReorderLevel.Value).ToList();
            var negative = stock.Where(p => p.Stock < 0).ToList();

            // ---- Daily series for the trend chart (every day present, zero-filled)
            var salesByDay = salesPerDay.ToDictionary(d => d.Day.Date, d => d.Count);
            var purchasesByDay = receivedNow.GroupBy(o => o.ReceivedDate.Value).ToDictionary(g => g.Key, g => g.Count());
            var daily = Enumerable.Range(0, days).Select(i => start.AddDays(i)).Select(d => new
            {
                Date = d.ToString("yyyy-MM-dd"),
                Sales = salesByDay.GetValueOrDefault(d),
                Purchases = purchasesByDay.GetValueOrDefault(DateOnly.FromDateTime(d))
            }).ToList();

            int salesNow = salesPerDay.Where(d => d.Day >= start).Sum(d => d.Count);
            int salesPrev = salesPerDay.Where(d => d.Day < start).Sum(d => d.Count);

            return new
            {
                days,
                from = start.ToString("yyyy-MM-dd"),
                to = today.ToString("yyyy-MM-dd"),
                generatedAt = DateTime.Now,
                kpis = new
                {
                    sales = new { value = salesNow, previous = salesPrev, products = topSold.Count },
                    purchaseSpend = new
                    {
                        value = Math.Round(receivedNow.Sum(o => o.NetAmount ?? 0), 2),
                        previous = Math.Round(receivedPrev.Sum(o => o.NetAmount ?? 0), 2),
                        orders = receivedNow.Count
                    },
                    payables = new
                    {
                        value = Math.Round(unpaid.Sum(o => Math.Max((o.NetAmount ?? 0) - o.Paid, 0)), 2),
                        orders = unpaid.Count(o => (o.NetAmount ?? 0) - o.Paid > 0.009)
                    },
                    pendingOrders = new
                    {
                        value = pending?.Count ?? 0,
                        oldestDays = pending?.Oldest is DateOnly oldest ? today.DayNumber() - oldest.DayNumber : (int?)null
                    },
                    lowStock = new { value = low.Count },
                    negativeStock = new { value = negative.Count }
                },
                topSold = topSold.Take(10).Select(t => new { name = Name(t.ProductId), unit = Unit(t.ProductId), quantity = t.Quantity, entries = t.Entries }),
                topPurchased = topPurchased.Select(t => new { name = Name(t.ProductId), unit = Unit(t.ProductId), quantity = t.Quantity, amount = Math.Round(t.Amount, 2), orders = t.Orders }),
                daily,
                // Most urgent first: negative stock, then furthest below reorder level
                needsReorder = negative.Concat(low)
                    .OrderBy(p => p.Stock - (double)(p.ReorderLevel ?? 0))
                    .Take(8)
                    .Select(p => new { name = p.Name, unit = Unit(p.Id), stock = p.Stock, reorderLevel = p.ReorderLevel })
            };
        }
    }

    internal static class DateTimeDayNumber
    {
        public static int DayNumber(this DateTime d) => DateOnly.FromDateTime(d).DayNumber;
    }
}
