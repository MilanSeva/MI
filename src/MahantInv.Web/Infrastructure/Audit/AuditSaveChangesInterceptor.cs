using MahantInv.Web.Infrastructure.Entities;
using MahantInv.Web.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace MahantInv.Web.Infrastructure.Audit
{
    /// <summary>
    /// Records every create, update and delete of business data, field by field, without the
    /// controllers having to remember to log. Old values are captured before the save; rows are
    /// written after it (when new records have their ids), inside the same transaction when there is one.
    /// </summary>
    public sealed class AuditSaveChangesInterceptor : SaveChangesInterceptor
    {
        /// <summary>
        /// Not audited field by field: the log itself, sign-in plumbing that changes on every login
        /// (user management is logged as explicit events instead), user preferences, system
        /// notifications, and the stock ledger, which is already a history.
        /// </summary>
        private static readonly HashSet<Type> ExcludedTypes = new()
        {
            typeof(AuditLog),
            typeof(MIIdentityUser), typeof(MIIdentityRole), typeof(MIIdentityUserRole),
            typeof(IdentityUserClaim<string>), typeof(IdentityUserLogin<string>),
            typeof(IdentityUserToken<string>), typeof(IdentityRoleClaim<string>),
            typeof(Permission), typeof(RolePermission), typeof(UserPermission),
            typeof(Notification), typeof(DefaultFilter), typeof(ProductInventoryHistory),
        };

        /// <summary>Bookkeeping columns the row already says (who and when).</summary>
        private static readonly HashSet<string> IgnoredProperties = new(StringComparer.OrdinalIgnoreCase)
        {
            "LastModifiedById", "ModifiedAt", "CreatedAt", "ConcurrencyStamp"
        };

        /// <summary>Names people use for the tables, for the summary line.</summary>
        private static readonly Dictionary<string, string> FriendlyNames = new()
        {
            ["ProductUsage"] = "Sale",
            ["Order"] = "Purchase order",
            ["OrderTransaction"] = "Purchase payment",
            ["OrderDocument"] = "Purchase document",
            ["ProductInventory"] = "Stock",
            ["ProductStorage"] = "Product storage",
            ["ProductCategory"] = "Product category",
            ["ProductExpiry"] = "Product expiry",
            ["UnitType"] = "Unit type",
        };

        private sealed class Pending
        {
            public AuditEntry Entry;
            public EntityEntry Source;
            public bool IsAdded; // its id is only known after the save
        }

        private readonly ConditionalWeakTable<DbContext, List<Pending>> _pending = new();
        private readonly IAuditContextProvider _auditContext;
        private readonly ILogger<AuditSaveChangesInterceptor> _logger;

        public AuditSaveChangesInterceptor(IAuditContextProvider auditContext, ILogger<AuditSaveChangesInterceptor> logger)
        {
            _auditContext = auditContext;
            _logger = logger;
        }

        public static string FriendlyName(string entityType) =>
            entityType != null && FriendlyNames.TryGetValue(entityType, out var name) ? name : entityType;

        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        {
            CaptureAsync(eventData.Context, CancellationToken.None).GetAwaiter().GetResult();
            return base.SavingChanges(eventData, result);
        }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            await CaptureAsync(eventData.Context, cancellationToken);
            return await base.SavingChangesAsync(eventData, result, cancellationToken);
        }

        public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
        {
            FlushAsync(eventData.Context, CancellationToken.None).GetAwaiter().GetResult();
            return base.SavedChanges(eventData, result);
        }

        public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            await FlushAsync(eventData.Context, cancellationToken);
            return await base.SavedChangesAsync(eventData, result, cancellationToken);
        }

        public override void SaveChangesFailed(DbContextErrorEventData eventData)
        {
            if (eventData.Context != null) _pending.Remove(eventData.Context);
            base.SaveChangesFailed(eventData);
        }

        public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
        {
            if (eventData.Context != null) _pending.Remove(eventData.Context);
            return base.SaveChangesFailedAsync(eventData, cancellationToken);
        }

        private async Task CaptureAsync(DbContext context, CancellationToken cancellationToken)
        {
            if (context == null) return;
            context.ChangeTracker.DetectChanges();

            var actor = _auditContext.CurrentActor;
            var ip = _auditContext.IpAddress;
            var correlation = _auditContext.CorrelationId ?? Guid.NewGuid().ToString("N");
            var now = DateTime.UtcNow;

            var pending = new List<Pending>();
            foreach (var entry in context.ChangeTracker.Entries())
            {
                if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) continue;
                if (entry.Metadata.IsOwned() || ExcludedTypes.Contains(entry.Metadata.ClrType)) continue;

                // A delete may come from a stub holding only the key (Remove(new X { Id = 5 })): record what the row held
                var changes = entry.State == EntityState.Deleted
                    ? CollectChanges(entry, await entry.GetDatabaseValuesAsync(cancellationToken))
                    : CollectChanges(entry, null);
                if (entry.State == EntityState.Modified && changes.Count == 0
                    && entry.Properties.Any(p => p.IsModified && !p.Metadata.IsPrimaryKey()))
                {
                    // Saved with Update(entity) on an object built from the request: EF's "original" values are the
                    // new ones, so compare with what the database holds before this save instead
                    var databaseValues = await entry.GetDatabaseValuesAsync(cancellationToken);
                    if (databaseValues != null) changes = CollectChanges(entry, databaseValues);
                }
                if (entry.State == EntityState.Modified && changes.Count == 0) continue; // touched but nothing really changed

                string action = entry.State switch
                {
                    EntityState.Added => AuditActions.Created,
                    EntityState.Deleted => AuditActions.Deleted,
                    _ => AuditActions.Updated
                };
                var auditEntry = new AuditEntry
                {
                    Timestamp = now,
                    UserId = actor.UserId,
                    UserName = actor.UserName,
                    Category = AuditCategories.Data,
                    Action = action,
                    EntityType = entry.Metadata.ClrType.Name,
                    EntityId = entry.State == EntityState.Added ? null : KeyOf(entry),
                    Changes = changes,
                    IpAddress = ip,
                    CorrelationId = correlation,
                };
                pending.Add(new Pending { Entry = auditEntry, Source = entry, IsAdded = entry.State == EntityState.Added });
            }

            _pending.Remove(context);
            if (pending.Count > 0) _pending.Add(context, pending);
        }

        private async Task FlushAsync(DbContext context, CancellationToken cancellationToken)
        {
            if (context == null || !_pending.TryGetValue(context, out var pending)) return;
            _pending.Remove(context);
            try
            {
                foreach (var item in pending)
                {
                    if (item.IsAdded)
                    {
                        item.Entry.EntityId = KeyOf(item.Source);
                        // Keys and foreign keys of rows added in this save were temporary when captured
                        // (e.g. a product linked to a storage created in the same save): use the saved values
                        item.Entry.Changes = item.Entry.Changes?.Select(c =>
                        {
                            var property = item.Source.Metadata.FindProperty(c.Field);
                            return property != null && (property.IsKey() || property.IsForeignKey())
                                ? c with { New = Format(item.Source.Property(c.Field).CurrentValue) }
                                : c;
                        }).ToList();
                    }
                    item.Entry.Summary = Summarize(item.Entry, item.Source);
                }
                await AuditWriter.WriteAsync(context, pending.Select(p => p.Entry).ToList(), cancellationToken);
            }
            catch (Exception e)
            {
                // The business change is already saved: losing its audit row is bad, failing the user's request is worse
                _logger.LogError(e, "Could not write {Count} audit log rows", pending.Count);
            }
        }

        /// <param name="baseline">Values to compare with for updates; null means EF's original values.</param>
        private static List<AuditChange> CollectChanges(EntityEntry entry, PropertyValues baseline)
        {
            var changes = new List<AuditChange>();
            foreach (var property in entry.Properties)
            {
                var name = property.Metadata.Name;
                if (IgnoredProperties.Contains(name)) continue;
                switch (entry.State)
                {
                    case EntityState.Added:
                        if (property.Metadata.IsPrimaryKey()) continue; // shown as the record id
                        if (property.CurrentValue != null) changes.Add(new AuditChange(name, null, Format(property.CurrentValue)));
                        break;
                    case EntityState.Deleted:
                        if (property.Metadata.IsPrimaryKey()) continue; // shown as the record id
                        var deletedValue = baseline != null ? baseline[property.Metadata] : property.OriginalValue;
                        if (deletedValue != null) changes.Add(new AuditChange(name, Format(deletedValue), null));
                        break;
                    case EntityState.Modified:
                        if (!property.IsModified) continue;
                        var oldValue = Format(baseline != null ? baseline[property.Metadata] : property.OriginalValue);
                        var newValue = Format(property.CurrentValue);
                        if (oldValue != newValue) changes.Add(new AuditChange(name, oldValue, newValue));
                        break;
                }
            }
            return changes;
        }

        private static string KeyOf(EntityEntry entry)
        {
            var key = entry.Metadata.FindPrimaryKey();
            if (key == null) return null;
            return string.Join("/", key.Properties.Select(p => Format(entry.Property(p.Name).CurrentValue)));
        }

        /// <summary>"Updated Product #12 (Rice)": the friendly table name, the id and a name-like field when there is one.</summary>
        private static string Summarize(AuditEntry entry, EntityEntry source)
        {
            string label = null;
            foreach (var field in new[] { "Name", "Title", "Code", "Buyer" })
            {
                var change = entry.Changes?.FirstOrDefault(c => c.Field == field);
                label = change?.New ?? change?.Old;
                if (label == null && source != null && source.Metadata.FindProperty(field) != null)
                {
                    label = Format(source.Property(field).CurrentValue);
                }
                if (!string.IsNullOrWhiteSpace(label)) break;
            }
            if (string.IsNullOrWhiteSpace(label))
            {
                // Stock rows and the like have no name of their own: say which product they belong to
                var productId = entry.Changes?.FirstOrDefault(c => c.Field == "ProductId");
                var id = productId?.New ?? productId?.Old
                    ?? (source?.Metadata.FindProperty("ProductId") != null ? Format(source.Property("ProductId").CurrentValue) : null);
                if (id != null) label = "product #" + id;
            }
            var text = $"{entry.Action} {FriendlyName(entry.EntityType)} #{entry.EntityId}";
            return string.IsNullOrWhiteSpace(label) ? text : $"{text} ({AuditWriter.Truncate(label, 80)})";
        }

        public static string Format(object value) => value switch
        {
            null => null,
            string s => AuditWriter.Truncate(s, AuditWriter.MaxValueLength),
            DateTime d => d.ToString(d.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            DateTimeOffset d => d.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
            bool b => b ? "Yes" : "No",
            byte[] => "(binary)",
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => AuditWriter.Truncate(value.ToString(), AuditWriter.MaxValueLength)
        };
    }
}
