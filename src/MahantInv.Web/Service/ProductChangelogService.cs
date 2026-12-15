using MahantInv.Web.Infrastructure.Audit;
using MahantInv.Web.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace MahantInv.Web.Service
{
    public sealed record ChangelogChange(string Field, string Old, string New);

    /// <summary>One row of a product's changelog: everything that changed in one save, by one user.</summary>
    public sealed class ChangelogEntry
    {
        public DateTime? Timestamp { get; set; } // UTC
        public string User { get; set; }
        /// <summary>Created, Updated, Deleted, Restored, Stock.</summary>
        public string Kind { get; set; }
        /// <summary>Why the stock moved: "Sale 2 (Buyer)", "Purchase 10", an adjustment note.</summary>
        public string Note { get; set; }
        public List<ChangelogChange> Changes { get; set; } = new();
        internal string CorrelationId { get; set; }
    }

    public interface IProductChangelogService
    {
        Task<List<ChangelogEntry>> GetAsync(int productId, int limit = 500);
    }

    /// <summary>
    /// A product's changelog, built from two sources:
    /// - the audit log: field changes of the product and of its storage / category links (from when auditing began);
    /// - the stock ledger (ProductInventoryHistory): every stock movement with its balance, including older ones.
    /// Changes saved together in one request are one entry.
    /// </summary>
    public sealed class ProductChangelogService : IProductChangelogService
    {
        private static readonly Dictionary<string, string> FieldNames = new()
        {
            ["Name"] = "Name",
            ["GujaratiName"] = "Gujarati name",
            ["Size"] = "Size",
            ["Description"] = "Description",
            ["UnitTypeCode"] = "Unit",
            ["ReorderLevel"] = "Reorder level",
            ["OrderBulkName"] = "Bulk name",
            ["OrderBulkQuantity"] = "Bulk quantity",
            ["IsDisposable"] = "Disposable",
            ["Company"] = "Company",
            ["Enabled"] = "Status",
            ["PicturePath"] = "Picture",
        };

        private readonly MIDbContext _context;

        public ProductChangelogService(MIDbContext context)
        {
            _context = context;
        }

        public async Task<List<ChangelogEntry>> GetAsync(int productId, int limit = 500)
        {
            var entries = new List<ChangelogEntry>();
            entries.AddRange(await ProductEditsAsync(productId, limit));
            entries.AddRange(await LinkChangesAsync(productId, limit));
            entries.AddRange(await StockMovementsAsync(productId, limit));
            return Group(entries).Take(limit).ToList();
        }

        // ------------------------------------------------------------ product fields

        private async Task<List<ChangelogEntry>> ProductEditsAsync(int productId, int limit)
        {
            string id = productId.ToString(CultureInfo.InvariantCulture);
            var rows = await _context.AuditLogs.AsNoTracking()
                .Where(a => a.EntityType == "Product" && a.EntityId == id)
                .OrderByDescending(a => a.Id).Take(limit)
                .Select(a => new { a.Timestamp, a.UserName, a.Action, a.Changes, a.CorrelationId })
                .ToListAsync();

            return rows.Select(r =>
            {
                var changes = AuditWriter.ParseChanges(r.Changes)
                    .Where(c => FieldNames.ContainsKey(c.Field))
                    .Select(FieldChange)
                    .ToList();
                string kind = r.Action;
                var status = changes.FirstOrDefault(c => c.Field == "Status");
                if (r.Action == AuditActions.Updated && status != null)
                    kind = status.New == "Deleted" ? AuditActions.Deleted : "Restored"; // products are soft-deleted
                return new ChangelogEntry
                {
                    Timestamp = DateTime.SpecifyKind(r.Timestamp, DateTimeKind.Utc),
                    User = r.UserName,
                    Kind = kind,
                    Changes = changes,
                    CorrelationId = r.CorrelationId
                };
            }).ToList();
        }

        private static ChangelogChange FieldChange(AuditChange c)
        {
            string field = FieldNames[c.Field];
            return c.Field switch
            {
                "Enabled" => new(field, StatusText(c.Old), StatusText(c.New)),
                // The picture is a file path: say it changed rather than showing paths
                "PicturePath" => new(field, c.Old == null ? null : "Previous picture", c.New == null ? null : "New picture"),
                _ => new(field, c.Old, c.New)
            };
        }

        private static string StatusText(string value) => value switch { "Yes" => "Active", "No" => "Deleted", _ => value };

        // ------------------------------------------------------------ storages and categories

        /// <summary>
        /// Storage and category links are separate rows, replaced on every save. Per save, compare the set of
        /// names before and after, and report it only when it really changed: "Storages: Godown A ⇒ Godown A, Shop".
        /// </summary>
        private async Task<List<ChangelogEntry>> LinkChangesAsync(int productId, int limit)
        {
            string id = productId.ToString(CultureInfo.InvariantCulture);
            string added = $"%{{\"field\":\"ProductId\",\"old\":null,\"new\":\"{id}\"}}%";
            string removed = $"%{{\"field\":\"ProductId\",\"old\":\"{id}\",\"new\":null}}%";
            var rows = await _context.AuditLogs.AsNoTracking()
                .Where(a => (a.EntityType == "ProductStorage" || a.EntityType == "ProductCategory")
                            && (a.Action == AuditActions.Created || a.Action == AuditActions.Deleted)
                            && (EF.Functions.Like(a.Changes, added) || EF.Functions.Like(a.Changes, removed)))
                .OrderByDescending(a => a.Id).Take(limit * 4)
                .Select(a => new { a.Id, a.Timestamp, a.UserName, a.Action, a.EntityType, a.Changes, a.CorrelationId })
                .ToListAsync();
            if (rows.Count == 0) return new();

            var storageNames = await _context.Storages.AsNoTracking().ToDictionaryAsync(s => s.Id.ToString(CultureInfo.InvariantCulture), s => s.Name);
            var categoryNames = await _context.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id.ToString(CultureInfo.InvariantCulture), c => c.Name);

            // Current links, to rebuild the "before" set of each save by walking back from today
            var currentStorages = (await _context.ProductStorages.AsNoTracking().Where(ps => ps.ProductId == productId)
                .Select(ps => ps.StorageId).ToListAsync()).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToHashSet();
            var currentCategories = (await _context.ProductCategories.AsNoTracking().Where(pc => pc.ProductId == productId)
                .Select(pc => pc.CategoryId).ToListAsync()).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToHashSet();

            var result = new List<ChangelogEntry>();
            foreach (var type in new[] { ("ProductStorage", "StorageId", "Storages", storageNames, currentStorages),
                                         ("ProductCategory", "CategoryId", "Categories", categoryNames, currentCategories) })
            {
                var (entityType, keyField, label, names, current) = type;
                var after = new HashSet<string>(current);
                // Newest save first; a save is one request (or one moment when there is no request id)
                var saves = rows.Where(r => r.EntityType == entityType)
                    .GroupBy(r => r.CorrelationId ?? r.Timestamp.ToString("O"))
                    .Select(g => g.OrderBy(r => r.Id).ToList())
                    .OrderByDescending(g => g.Max(r => r.Id));
                foreach (var save in saves)
                {
                    var before = new HashSet<string>(after);
                    foreach (var row in save)
                    {
                        var linked = AuditWriter.ParseChanges(row.Changes).FirstOrDefault(c => c.Field == keyField);
                        string linkedId = linked?.New ?? linked?.Old;
                        if (linkedId == null) continue;
                        if (row.Action == AuditActions.Created) before.Remove(linkedId); else before.Add(linkedId);
                    }
                    if (!before.SetEquals(after))
                    {
                        string Names(HashSet<string> ids) => ids.Count == 0 ? null
                            : string.Join(", ", ids.Select(i => names.TryGetValue(i, out var n) ? n : "#" + i).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase));
                        var first = save[0];
                        result.Add(new ChangelogEntry
                        {
                            Timestamp = DateTime.SpecifyKind(first.Timestamp, DateTimeKind.Utc),
                            User = first.UserName,
                            Kind = AuditActions.Updated,
                            Changes = { new ChangelogChange(label, Names(before), Names(after)) },
                            CorrelationId = first.CorrelationId
                        });
                    }
                    after = before;
                }
            }
            return result;
        }

        // ------------------------------------------------------------ stock

        private async Task<List<ChangelogEntry>> StockMovementsAsync(int productId, int limit)
        {
            var rows = await _context.ProductInventoryHistories.AsNoTracking()
                .Where(h => h.ProductId == productId)
                .OrderByDescending(h => h.ModifiedAt).ThenByDescending(h => h.Id)
                .Take(limit + 1) // one extra: the balance before the oldest movement shown
                .Select(h => new { h.Id, h.ModifiedAt, h.Quantity, h.Change, h.RefNo, h.Note, User = h.LastModifiedBy.UserName })
                .ToListAsync();
            if (rows.Count == 0) return new();

            // Older rows have no note: describe them from the sale or purchase they belong to
            var refNos = rows.Where(r => r.Note == null && r.RefNo != null).Select(r => r.RefNo).Distinct().ToList();
            var sales = await _context.ProductUsages.AsNoTracking().Where(u => refNos.Contains(u.RefNo))
                .Select(u => new { u.RefNo, u.Buyer, u.Quantity }).ToListAsync();
            var purchases = await _context.Orders.AsNoTracking().Where(o => refNos.Contains(o.RefNo))
                .Select(o => new { o.RefNo, o.ReceivedQuantity }).ToListAsync();

            // The request that moved the stock wrote an audit row for the stock record with the same RefNo:
            // its request id lets a movement join the other changes of that request (and nothing else)
            string id = productId.ToString(CultureInfo.InvariantCulture);
            var stockAudits = await _context.AuditLogs.AsNoTracking()
                .Where(a => a.EntityType == "ProductInventory" && a.EntityId == id && a.CorrelationId != null)
                .OrderByDescending(a => a.Id).Take(limit * 2)
                .Select(a => new { a.Changes, a.CorrelationId })
                .ToListAsync();
            var requestByRefNo = new Dictionary<string, string>();
            foreach (var audit in stockAudits)
            {
                var refNo = AuditWriter.ParseChanges(audit.Changes).FirstOrDefault(c => c.Field == "RefNo")?.New;
                if (refNo != null) requestByRefNo.TryAdd(refNo, audit.CorrelationId);
            }

            var result = new List<ChangelogEntry>();
            for (int i = 0; i < Math.Min(rows.Count, limit); i++)
            {
                var r = rows[i];
                double? balance = r.Quantity;
                double? previous = r.Change.HasValue && balance.HasValue
                    ? balance - r.Change
                    : i + 1 < rows.Count ? rows[i + 1].Quantity : null; // older rows have no Change column value
                if (previous.HasValue && balance.HasValue && Math.Abs(previous.Value - balance.Value) < 0.0000001
                    && r.Change.GetValueOrDefault() == 0)
                    continue; // nothing moved

                string note = r.Note;
                if (note == null)
                {
                    var sale = sales.FirstOrDefault(s => s.RefNo == r.RefNo);
                    var purchase = purchases.FirstOrDefault(p => p.RefNo == r.RefNo);
                    note = sale != null ? $"Sale {sale.Quantity:0.##}" + (string.IsNullOrWhiteSpace(sale.Buyer) ? "" : $" ({sale.Buyer})")
                        : purchase != null ? $"Purchase {purchase.ReceivedQuantity:0.##}"
                        : null;
                }
                result.Add(new ChangelogEntry
                {
                    // Ledger rows from very old imports have no real date
                    Timestamp = r.ModifiedAt.HasValue && r.ModifiedAt.Value.Year > 1 ? DateTime.SpecifyKind(r.ModifiedAt.Value, DateTimeKind.Utc) : null,
                    User = r.User,
                    Kind = "Stock",
                    Note = note,
                    CorrelationId = r.RefNo != null && requestByRefNo.TryGetValue(r.RefNo, out var request) ? request : null,
                    Changes = { new ChangelogChange("Stock", Number(previous), Number(balance)) }
                });
            }
            return result;
        }

        private static string Number(double? value) => value?.ToString("0.##", CultureInfo.InvariantCulture);

        // ------------------------------------------------------------ grouping

        /// <summary>
        /// Merge entries saved together (the same request id).
        /// Newest first; within an entry, product fields come before links and stock.
        /// </summary>
        private static IEnumerable<ChangelogEntry> Group(List<ChangelogEntry> entries)
        {
            var ordered = entries.OrderByDescending(e => e.Timestamp ?? DateTime.MinValue).ToList();
            var grouped = new List<ChangelogEntry>();
            foreach (var entry in ordered)
            {
                var target = grouped.FirstOrDefault(g => SavedTogether(g, entry));
                if (target == null)
                {
                    grouped.Add(entry);
                    continue;
                }
                target.Changes.AddRange(entry.Changes);
                target.Note ??= entry.Note;
                target.CorrelationId ??= entry.CorrelationId;
                target.Kind = Rank(entry.Kind) > Rank(target.Kind) ? entry.Kind : target.Kind;
            }
            return grouped;
        }

        /// <summary>Changes belong together only when one request saved them; separate actions stay separate rows.</summary>
        private static bool SavedTogether(ChangelogEntry group, ChangelogEntry entry) =>
            group.CorrelationId != null && group.CorrelationId == entry.CorrelationId;

        // Which kind names a merged entry: a creation or delete says more than a stock movement
        private static int Rank(string kind) => kind switch
        {
            AuditActions.Created => 4,
            AuditActions.Deleted => 3,
            "Restored" => 2,
            AuditActions.Updated => 1,
            _ => 0
        };
    }
}
