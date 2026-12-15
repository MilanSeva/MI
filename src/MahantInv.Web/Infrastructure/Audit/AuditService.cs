using MahantInv.Web.Infrastructure.Data;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MahantInv.Web.Infrastructure.Audit
{
    /// <summary>Writes events that are not row changes: sign-ins, sign-outs and what Admins do to users.</summary>
    public interface IAuditService
    {
        /// <param name="actor">Who did it; defaults to the signed-in user. Pass it during sign-in, before the cookie exists.</param>
        Task LogAsync(string category, string action, string summary,
            string entityType = null, string entityId = null,
            IReadOnlyList<AuditChange> changes = null, AuditActor actor = null);
    }

    public sealed class AuditService : IAuditService
    {
        private readonly MIDbContext _context;
        private readonly IAuditContextProvider _auditContext;
        private readonly ILogger<AuditService> _logger;

        public AuditService(MIDbContext context, IAuditContextProvider auditContext, ILogger<AuditService> logger)
        {
            _context = context;
            _auditContext = auditContext;
            _logger = logger;
        }

        public async Task LogAsync(string category, string action, string summary,
            string entityType = null, string entityId = null,
            IReadOnlyList<AuditChange> changes = null, AuditActor actor = null)
        {
            actor ??= _auditContext.CurrentActor;
            try
            {
                await AuditWriter.WriteAsync(_context, new[]
                {
                    new AuditEntry
                    {
                        UserId = actor.UserId,
                        UserName = actor.UserName,
                        Category = category,
                        Action = action,
                        EntityType = entityType,
                        EntityId = entityId,
                        Summary = summary,
                        Changes = changes,
                        IpAddress = _auditContext.IpAddress,
                        CorrelationId = _auditContext.CorrelationId,
                    }
                });
            }
            catch (Exception e)
            {
                // Never fail a sign-in or an Admin action because its audit row could not be written
                _logger.LogError(e, "Could not write audit log row {Action}: {Summary}", action, summary);
            }
        }
    }

    public sealed class AuditLogOptions
    {
        public const string Section = "AuditLog";
        /// <summary>Rows older than this are deleted once a day. 0 keeps everything.</summary>
        public int RetentionDays { get; set; } = 365;
    }

    /// <summary>Deletes audit rows older than AuditLog:RetentionDays, once a day.</summary>
    public sealed class AuditLogCleanupService : BackgroundService
    {
        private readonly IServiceProvider _services;
        private readonly IOptionsMonitor<AuditLogOptions> _options;
        private readonly ILogger<AuditLogCleanupService> _logger;

        public AuditLogCleanupService(IServiceProvider services, IOptionsMonitor<AuditLogOptions> options, ILogger<AuditLogCleanupService> logger)
        {
            _services = services;
            _options = options;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromDays(1));
            do
            {
                try
                {
                    int days = _options.CurrentValue.RetentionDays;
                    if (days > 0)
                    {
                        using var scope = _services.CreateScope();
                        var context = scope.ServiceProvider.GetRequiredService<MIDbContext>();
                        var cutoff = DateTime.UtcNow.AddDays(-days);
                        int deleted = await context.AuditLogs.Where(a => a.Timestamp < cutoff).ExecuteDeleteAsync(stoppingToken);
                        if (deleted > 0) _logger.LogInformation("Deleted {Count} audit log rows older than {Days} days", deleted, days);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception e)
                {
                    _logger.LogError(e, "Audit log clean-up failed");
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
    }
}
