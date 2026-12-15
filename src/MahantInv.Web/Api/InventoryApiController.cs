using AutoMapper;
using MahantInv.Web.Infrastructure.Data;
using MahantInv.Web.Infrastructure.Entities;
using MahantInv.Web.Infrastructure.Utility;
using MahantInv.Web.Service;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using static MahantInv.Web.Infrastructure.Utility.Meta;

using MahantInv.Web.Infrastructure.Authorization;
using MahantInv.Web.Infrastructure.Utility;

namespace MahantInv.Web.Api
{
    public class StockAdjustRequest
    {
        public int ProductId { get; set; }
        public double? NewQuantity { get; set; }
        public string Reason { get; set; }
        public string Note { get; set; }
    }

    public class StockResetRequest
    {
        /// <summary>Must be "RESET" so the reset can't happen by accident.</summary>
        public string Confirm { get; set; }
        public string Note { get; set; }
    }

    // Roles are set per action: stacked [Authorize] attributes must all pass,
    // so a class-level role list would block ProductView from History
    [Authorize]
    public class InventoryApiController : BaseApiController
    {
        private readonly MIDbContext _context;
        private readonly IInventoryService _inventoryService;
        private readonly IDatabaseBackupService _backupService;
        private readonly ILogger<InventoryApiController> _logger;

        public InventoryApiController(MIDbContext context, IInventoryService inventoryService, IDatabaseBackupService backupService, ILogger<InventoryApiController> logger, IMapper mapper) : base(mapper)
        {
            _context = context;
            _inventoryService = inventoryService;
            _backupService = backupService;
            _logger = logger;
        }

        public static string NewAdjustRefNo() => "ADJ-" + Meta.Now.ToString("yyyyMMddHHmmssfff");

        private string UserId => User.FindFirst(ClaimTypes.NameIdentifier).Value;

        [HasPermission(Permissions.Product.Edit)]
        [HttpGet("inventory/reasons")]
        public IActionResult GetReasons() => Ok(StockAdjustReasons.All);

        [HasPermission(Permissions.Product.Edit)]
        [HttpPost("inventory/adjust")]
        public async Task<IActionResult> Adjust([FromBody] StockAdjustRequest request)
        {
            string reason = request.Reason?.Trim();
            string note = request.Note?.Trim();
            if (request.NewQuantity is null || request.NewQuantity < 0)
                return BadRequest(new { success = false, errors = new[] { "New stock must be 0 or more." } });
            if (!StockAdjustReasons.All.Contains(reason))
                return BadRequest(new { success = false, errors = new[] { "Select a reason." } });
            if (reason == StockAdjustReasons.Other && string.IsNullOrWhiteSpace(note))
                return BadRequest(new { success = false, errors = new[] { "Add a note when the reason is Other." } });
            if (!await _context.Products.AnyAsync(p => p.Id == request.ProductId))
                return BadRequest(new { success = false, errors = new[] { "Product not found." } });

            string fullNote = string.IsNullOrWhiteSpace(note) ? reason : $"{reason}: {note}";
            if (fullNote.Length > 500) fullNote = fullNote[..500];

            ProductInventory inventory = await _inventoryService.SetStockAsync(request.ProductId, request.NewQuantity.Value, NewAdjustRefNo(), fullNote, UserId);
            if (inventory == null)
                return Ok(new { success = true, changed = false, currentStock = request.NewQuantity.Value });

            await _context.SaveChangesAsync();
            return Ok(new { success = true, changed = true, currentStock = inventory.Quantity });
        }

        [HasPermission(Permissions.Product.View)]
        [HttpGet("inventory/history/{productId}")]
        public async Task<IActionResult> History(int productId)
        {
            var rows = await _context.ProductInventoryHistories
                .Where(h => h.ProductId == productId)
                .OrderByDescending(h => h.ModifiedAt).ThenByDescending(h => h.Id)
                .Take(1000)
                .Select(h => new
                {
                    h.Id,
                    h.ModifiedAt,
                    h.Change,
                    Balance = h.Quantity,
                    h.RefNo,
                    h.Note,
                    User = h.LastModifiedBy.UserName
                })
                .ToListAsync();

            // Rows from before the ledger had a Note: describe them from the sale or purchase they belong to
            var refNos = rows.Where(r => r.Note == null && r.RefNo != null).Select(r => r.RefNo).Distinct().ToList();
            var sales = await _context.ProductUsages.Where(u => refNos.Contains(u.RefNo))
                .Select(u => new { u.RefNo, u.Buyer, u.Quantity }).ToListAsync();
            var purchases = await _context.Orders.Where(o => refNos.Contains(o.RefNo))
                .Select(o => new { o.RefNo, o.ReceivedQuantity }).ToListAsync();

            var result = rows.Select(r =>
            {
                string description = r.Note;
                if (description == null)
                {
                    var sale = sales.FirstOrDefault(s => s.RefNo == r.RefNo);
                    var purchase = purchases.FirstOrDefault(p => p.RefNo == r.RefNo);
                    description = sale != null ? $"Sale {sale.Quantity:0.##}" + (string.IsNullOrWhiteSpace(sale.Buyer) ? "" : $" ({sale.Buyer})")
                        : purchase != null ? $"Purchase {purchase.ReceivedQuantity:0.##}"
                        : r.RefNo;
                }
                return new
                {
                    r.Id,
                    ModifiedAt = r.ModifiedAt.HasValue ? DateTime.SpecifyKind(r.ModifiedAt.Value, DateTimeKind.Utc) : (DateTime?)null,
                    r.Change,
                    r.Balance,
                    Description = description,
                    r.User
                };
            });
            return Ok(result);
        }

        [Authorize(Roles = Roles.Admin)]
        [HttpPost("inventory/reset-all")]
        public async Task<IActionResult> ResetAll([FromBody] StockResetRequest request)
        {
            if (!string.Equals(request?.Confirm?.Trim(), "RESET", StringComparison.Ordinal))
                return BadRequest(new { success = false, errors = new[] { "Type RESET to confirm." } });

            string backupFile;
            try
            {
                backupFile = await _backupService.BackupAsync("before-reset");
            }
            catch (Exception e)
            {
                string GUID = Guid.NewGuid().ToString();
                _logger.LogError(e, GUID, null);
                return BadRequest(new { success = false, errors = new[] { "Backup failed, so stock was not reset. " + GUID } });
            }

            string note = string.IsNullOrWhiteSpace(request.Note) ? StockAdjustReasons.Reset : $"{StockAdjustReasons.Reset}: {request.Note.Trim()}";
            if (note.Length > 500) note = note[..500];
            int count = await _inventoryService.ResetAllStockAsync(note, UserId);
            return Ok(new { success = true, count, backup = Path.GetFileName(backupFile) });
        }

        [Authorize(Roles = Roles.Admin)]
        [HttpPost("inventory/backup")]
        public async Task<IActionResult> Backup()
        {
            string file = await _backupService.BackupAsync("manual");
            return Ok(new { success = true, backup = Path.GetFileName(file) });
        }

        // ---------------------------------------------------------------- reports

        /// <summary>Quantity sold per product per month (or ISO week) between two dates.</summary>
        [HasPermission(Permissions.Reports.View)]
        [HttpGet("reports/usage")]
        public async Task<IActionResult> UsageReport(DateTime? from, DateTime? to, string groupBy = "month")
        {
            DateTime end = (to ?? DateTime.Today).Date.AddDays(1);
            DateTime start = (from ?? DateTime.Today.AddMonths(-2).AddDays(1 - DateTime.Today.Day)).Date;
            bool weekly = string.Equals(groupBy, "week", StringComparison.OrdinalIgnoreCase);

            var usages = await _context.ProductUsages
                .Where(u => (u.UsageDate ?? u.ModifiedAt) >= start && (u.UsageDate ?? u.ModifiedAt) < end)
                .Select(u => new { u.ProductId, ProductName = u.Product.Name, u.Product.GujaratiName, Date = u.UsageDate ?? u.ModifiedAt, u.Quantity })
                .ToListAsync();

            string PeriodOf(DateTime d) => weekly
                ? $"{System.Globalization.ISOWeek.GetYear(d)}-W{System.Globalization.ISOWeek.GetWeekOfYear(d):00}"
                : d.ToString("yyyy-MM");

            var periods = usages.Select(u => PeriodOf(u.Date.Value)).Distinct().OrderBy(p => p).ToList();
            var rows = usages.GroupBy(u => new { u.ProductId, u.ProductName, u.GujaratiName })
                .Select(g => new
                {
                    g.Key.ProductId,
                    g.Key.ProductName,
                    g.Key.GujaratiName,
                    Total = g.Sum(u => u.Quantity ?? 0),
                    Periods = g.GroupBy(u => PeriodOf(u.Date.Value)).ToDictionary(p => p.Key, p => p.Sum(u => u.Quantity ?? 0))
                })
                .OrderByDescending(r => r.Total)
                .ToList();
            return Ok(new { from = start, to = end.AddDays(-1), periods, rows });
        }

        /// <summary>Products that still have stock but haven't sold in <paramref name="days"/> days.</summary>
        [HasPermission(Permissions.Reports.View)]
        [HttpGet("reports/slow-moving")]
        public async Task<IActionResult> SlowMoving(int days = 90)
        {
            DateTime cutoff = DateTime.Today.AddDays(-Math.Max(days, 1));
            var lastSales = await LastSaleDatesAsync();
            var products = await ProductsWithStockAsync();

            var rows = products
                .Where(p => p.Stock > 0)
                .Select(p =>
                {
                    DateTime? lastSale = lastSales.TryGetValue(p.Id, out var d) ? d : null;
                    return new
                    {
                        p.Id,
                        p.Name,
                        p.GujaratiName,
                        p.Stock,
                        LastSale = lastSale,
                        DaysSinceLastSale = lastSale.HasValue ? (int?)(DateTime.Today - lastSale.Value.Date).TotalDays : null
                    };
                })
                .Where(r => r.LastSale == null || r.LastSale < cutoff)
                .OrderByDescending(r => r.DaysSinceLastSale ?? int.MaxValue)
                .ToList();
            return Ok(rows);
        }

        /// <summary>
        /// Suggested order quantity from the average daily sale over the last <paramref name="days"/> days:
        /// enough to cover <paramref name="coverDays"/> days plus the reorder level, rounded up to the bulk quantity.
        /// </summary>
        [HasPermission(Permissions.Reports.View)]
        [HttpGet("reports/reorder")]
        public async Task<IActionResult> ReorderSuggestions(int days = 30, int coverDays = 30)
        {
            days = Math.Max(days, 1);
            coverDays = Math.Max(coverDays, 1);
            DateTime start = DateTime.Today.AddDays(-days + 1);
            var sold = await _context.ProductUsages
                .Where(u => (u.UsageDate ?? u.ModifiedAt) >= start)
                .GroupBy(u => u.ProductId)
                .Select(g => new { ProductId = g.Key, Quantity = g.Sum(u => u.Quantity) })
                .ToDictionaryAsync(g => g.ProductId ?? 0, g => g.Quantity ?? 0);
            var products = await ProductsWithStockAsync();

            var rows = products.Select(p =>
            {
                double soldQty = sold.TryGetValue(p.Id, out var q) ? q : 0;
                double avgDaily = soldQty / days;
                double reorderLevel = (double)(p.ReorderLevel ?? 0);
                double needed = avgDaily * coverDays + reorderLevel - p.Stock;
                double suggested = needed > 0 ? Math.Ceiling(needed) : 0;
                if (suggested > 0 && p.OrderBulkQuantity > 0)
                {
                    suggested = Math.Ceiling(suggested / p.OrderBulkQuantity.Value) * p.OrderBulkQuantity.Value;
                }
                return new
                {
                    p.Id,
                    p.Name,
                    p.GujaratiName,
                    p.Stock,
                    ReorderLevel = reorderLevel,
                    Sold = soldQty,
                    AvgPerDay = Math.Round(avgDaily, 2),
                    DaysLeft = avgDaily > 0 ? (double?)Math.Round(Math.Max(p.Stock, 0) / avgDaily, 1) : null,
                    p.OrderBulkName,
                    p.OrderBulkQuantity,
                    Suggested = suggested
                };
            })
            .Where(r => r.Suggested > 0)
            .OrderBy(r => r.DaysLeft ?? double.MaxValue)
            .ToList();
            return Ok(rows);
        }

        private async Task<Dictionary<int, DateTime>> LastSaleDatesAsync()
        {
            var lastSales = await _context.ProductUsages
                .GroupBy(u => u.ProductId)
                .Select(g => new { ProductId = g.Key, Last = g.Max(u => u.UsageDate ?? u.ModifiedAt) })
                .ToListAsync();
            return lastSales.Where(s => s.ProductId.HasValue && s.Last.HasValue)
                .ToDictionary(s => s.ProductId.Value, s => s.Last.Value);
        }

        private record ProductStock(int Id, string Name, string GujaratiName, double Stock, decimal? ReorderLevel, string OrderBulkName, int? OrderBulkQuantity);

        private async Task<List<ProductStock>> ProductsWithStockAsync()
        {
            var products = await _context.Products
                .Where(p => p.Enabled)
                .Select(p => new
                {
                    p.Id,
                    p.Name,
                    p.GujaratiName,
                    Stock = _context.ProductInventories.Where(pi => pi.ProductId == p.Id).Select(pi => (double?)pi.Quantity).FirstOrDefault(),
                    p.ReorderLevel,
                    p.OrderBulkName,
                    p.OrderBulkQuantity
                })
                .ToListAsync();
            return products.Select(p => new ProductStock(p.Id, p.Name, p.GujaratiName, p.Stock ?? 0, p.ReorderLevel, p.OrderBulkName, p.OrderBulkQuantity)).ToList();
        }
    }
}
