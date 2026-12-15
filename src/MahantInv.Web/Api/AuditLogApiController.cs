using AutoMapper;
using MahantInv.Web.Infrastructure.Audit;
using MahantInv.Web.Infrastructure.Authorization;
using MahantInv.Web.Infrastructure.Data;
using MahantInv.Web.Infrastructure.Utility;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace MahantInv.Web.Api
{
    /// <summary>Read-only access to the audit log, for Admins and users granted AuditLog.View.</summary>
    [HasPermission(Permissions.AuditLog.View)]
    public class AuditLogApiController : BaseApiController
    {
        public const int MaxPageSize = 500;
        private readonly MIDbContext _context;

        public AuditLogApiController(MIDbContext context, IMapper mapper) : base(mapper)
        {
            _context = context;
        }

        public class AuditLogQuery
        {
            /// <summary>Inclusive, any offset (the browser sends its local midnight).</summary>
            public DateTimeOffset? From { get; set; }
            /// <summary>Exclusive.</summary>
            public DateTimeOffset? To { get; set; }
            public string UserName { get; set; }
            public string Category { get; set; }
            public string Action { get; set; }
            public string EntityType { get; set; }
            public string EntityId { get; set; }
            /// <summary>Matched against the summary and the changed values.</summary>
            public string Search { get; set; }
            public int Skip { get; set; }
            public int Take { get; set; } = 100;
            public bool Ascending { get; set; }
        }

        private static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

        private static string LikePattern(string text) =>
            "%" + text.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

        [HttpGet("auditlogs")]
        public async Task<IActionResult> Search([FromQuery] AuditLogQuery query)
        {
            var logs = _context.AuditLogs.AsNoTracking().AsQueryable();
            if (query.From.HasValue)
            {
                var from = query.From.Value.UtcDateTime;
                logs = logs.Where(a => a.Timestamp >= from);
            }
            if (query.To.HasValue)
            {
                var to = query.To.Value.UtcDateTime;
                logs = logs.Where(a => a.Timestamp < to);
            }
            if (!string.IsNullOrWhiteSpace(query.UserName)) logs = logs.Where(a => a.UserName == query.UserName);
            if (!string.IsNullOrWhiteSpace(query.Category)) logs = logs.Where(a => a.Category == query.Category);
            if (!string.IsNullOrWhiteSpace(query.Action)) logs = logs.Where(a => a.Action == query.Action);
            if (!string.IsNullOrWhiteSpace(query.EntityType)) logs = logs.Where(a => a.EntityType == query.EntityType);
            if (!string.IsNullOrWhiteSpace(query.EntityId)) logs = logs.Where(a => a.EntityId == query.EntityId.Trim());
            if (!string.IsNullOrWhiteSpace(query.Search))
            {
                var pattern = LikePattern(query.Search);
                logs = logs.Where(a => EF.Functions.Like(a.Summary, pattern, "\\")
                                    || EF.Functions.Like(a.Changes, pattern, "\\")
                                    || EF.Functions.Like(a.UserName, pattern, "\\"));
            }

            int total = await logs.CountAsync();
            logs = query.Ascending ? logs.OrderBy(a => a.Timestamp).ThenBy(a => a.Id) : logs.OrderByDescending(a => a.Timestamp).ThenByDescending(a => a.Id);
            int take = Math.Clamp(query.Take, 1, MaxPageSize);
            var rows = await logs.Skip(Math.Max(query.Skip, 0)).Take(take)
                .Select(a => new
                {
                    a.Id, a.Timestamp, a.UserName, a.Category, a.Action, a.EntityType, a.EntityId,
                    a.Summary, a.IpAddress, HasChanges = a.Changes != null
                })
                .ToListAsync();

            return Ok(new
            {
                total,
                items = rows.Select(a => new
                {
                    a.Id,
                    Timestamp = AsUtc(a.Timestamp),
                    a.UserName,
                    a.Category,
                    a.Action,
                    a.EntityType,
                    EntityLabel = AuditSaveChangesInterceptor.FriendlyName(a.EntityType),
                    a.EntityId,
                    a.Summary,
                    a.IpAddress,
                    a.HasChanges
                })
            });
        }

        /// <summary>One entry with its field changes and the other entries written by the same request.</summary>
        [HttpGet("auditlogs/{id:long}")]
        public async Task<IActionResult> Get(long id)
        {
            var log = await _context.AuditLogs.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);
            if (log == null) return NotFound(new { success = false, errors = new[] { "Audit entry not found" } });

            var related = string.IsNullOrEmpty(log.CorrelationId)
                ? new()
                : await _context.AuditLogs.AsNoTracking()
                    .Where(a => a.CorrelationId == log.CorrelationId && a.Id != log.Id)
                    .OrderBy(a => a.Id)
                    .Take(50)
                    .Select(a => new { a.Id, a.Action, a.Summary })
                    .ToListAsync();

            return Ok(new
            {
                log.Id,
                Timestamp = AsUtc(log.Timestamp),
                log.UserId,
                log.UserName,
                log.Category,
                log.Action,
                log.EntityType,
                EntityLabel = AuditSaveChangesInterceptor.FriendlyName(log.EntityType),
                log.EntityId,
                log.Summary,
                log.IpAddress,
                Changes = AuditWriter.ParseChanges(log.Changes),
                Related = related
            });
        }

        /// <summary>Values for the filter drop-downs.</summary>
        [HttpGet("auditlogs/filters")]
        public async Task<IActionResult> Filters()
        {
            var users = await _context.AuditLogs.AsNoTracking().Where(a => a.UserName != null)
                .Select(a => a.UserName).Distinct().OrderBy(n => n).ToListAsync();
            var entityTypes = await _context.AuditLogs.AsNoTracking().Where(a => a.EntityType != null)
                .Select(a => a.EntityType).Distinct().OrderBy(n => n).ToListAsync();
            var actions = await _context.AuditLogs.AsNoTracking()
                .Select(a => a.Action).Distinct().OrderBy(n => n).ToListAsync();
            return Ok(new
            {
                categories = AuditCategories.All,
                actions,
                users,
                entityTypes = entityTypes.Select(t => new { value = t, label = AuditSaveChangesInterceptor.FriendlyName(t) })
            });
        }
    }
}
