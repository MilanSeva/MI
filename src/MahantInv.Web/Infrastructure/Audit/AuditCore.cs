using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MahantInv.Web.Infrastructure.Audit
{
    public static class AuditCategories
    {
        public const string Data = "Data";
        public const string Security = "Security";
        public const string UserManagement = "UserManagement";
        public static readonly string[] All = { Data, Security, UserManagement };
    }

    public static class AuditActions
    {
        // Data
        public const string Created = "Created";
        public const string Updated = "Updated";
        public const string Deleted = "Deleted";
        // Security
        public const string SignedIn = "SignedIn";
        public const string SignInFailed = "SignInFailed";
        public const string SignInBlocked = "SignInBlocked";
        public const string SignedOut = "SignedOut";
        public const string MfaEnabled = "MfaEnabled";
        public const string PasswordChanged = "PasswordChanged";
        // User management (done by an Admin to another user)
        public const string UserCreated = "UserCreated";
        public const string PasswordReset = "PasswordReset";
        public const string MfaReset = "MfaReset";
        public const string StatusChanged = "StatusChanged";
        public const string RoleChanged = "RoleChanged";
        public const string PermissionsChanged = "PermissionsChanged";
    }

    public sealed record AuditChange(string Field, string Old, string New);

    /// <summary>Who is acting. UserId is null for the system and for unknown users.</summary>
    public sealed record AuditActor(string UserId, string UserName);

    /// <summary>An audit row before it is written.</summary>
    public sealed class AuditEntry
    {
        public DateTime Timestamp { get; init; } = DateTime.UtcNow;
        public string UserId { get; init; }
        public string UserName { get; init; }
        public string Category { get; init; }
        public string Action { get; init; }
        public string EntityType { get; init; }
        public string EntityId { get; set; }
        public string Summary { get; set; }
        public IReadOnlyList<AuditChange> Changes { get; init; }
        public string IpAddress { get; init; }
        public string CorrelationId { get; init; }
    }

    /// <summary>The request-side facts every audit row carries.</summary>
    public interface IAuditContextProvider
    {
        AuditActor CurrentActor { get; }
        string IpAddress { get; }
        string CorrelationId { get; }
    }

    public sealed class HttpAuditContextProvider : IAuditContextProvider
    {
        public const string SystemUserName = "System";
        private readonly IHttpContextAccessor _accessor;

        public HttpAuditContextProvider(IHttpContextAccessor accessor) => _accessor = accessor;

        public AuditActor CurrentActor
        {
            get
            {
                var user = _accessor.HttpContext?.User;
                if (user?.Identity?.IsAuthenticated != true) return new AuditActor(null, SystemUserName);
                // The two-factor cookie (between password and code) keeps the user id in Name, not NameIdentifier
                var id = user.FindFirstValue(ClaimTypes.NameIdentifier);
                return id == null ? new AuditActor(null, SystemUserName) : new AuditActor(id, user.Identity.Name);
            }
        }

        public string IpAddress => _accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

        public string CorrelationId => _accessor.HttpContext?.TraceIdentifier;
    }

    /// <summary>
    /// Inserts audit rows with plain SQL on the DbContext's own connection and transaction,
    /// so they commit (or roll back) with the change they describe and never re-enter SaveChanges.
    /// </summary>
    public static class AuditWriter
    {
        public const int MaxValueLength = 500;
        private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

        public static async Task WriteAsync(DbContext context, IReadOnlyCollection<AuditEntry> entries, CancellationToken cancellationToken = default)
        {
            if (entries.Count == 0) return;
            var connection = context.Database.GetDbConnection();
            bool opened = false;
            if (connection.State != ConnectionState.Open)
            {
                await connection.OpenAsync(cancellationToken);
                opened = true;
            }
            try
            {
                foreach (var entry in entries)
                {
                    using var command = connection.CreateCommand();
                    command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
                    command.CommandText = @"INSERT INTO ""AuditLogs""
(""Timestamp"", ""UserId"", ""UserName"", ""Category"", ""Action"", ""EntityType"", ""EntityId"", ""Summary"", ""Changes"", ""IpAddress"", ""CorrelationId"")
VALUES ($timestamp, $userId, $userName, $category, $action, $entityType, $entityId, $summary, $changes, $ip, $correlation)";
                    void Add(string name, object value)
                    {
                        var p = command.CreateParameter();
                        p.ParameterName = name;
                        p.Value = value ?? DBNull.Value;
                        command.Parameters.Add(p);
                    }
                    Add("$timestamp", entry.Timestamp);
                    Add("$userId", entry.UserId);
                    Add("$userName", Truncate(entry.UserName, 256));
                    Add("$category", entry.Category);
                    Add("$action", entry.Action);
                    Add("$entityType", entry.EntityType);
                    Add("$entityId", Truncate(entry.EntityId, 100));
                    Add("$summary", Truncate(entry.Summary, 500));
                    Add("$changes", entry.Changes is { Count: > 0 } ? JsonSerializer.Serialize(entry.Changes, Json) : null);
                    Add("$ip", Truncate(entry.IpAddress, 64));
                    Add("$correlation", Truncate(entry.CorrelationId, 100));
                    await command.ExecuteNonQueryAsync(cancellationToken);
                }
            }
            finally
            {
                if (opened) await connection.CloseAsync();
            }
        }

        public static IReadOnlyList<AuditChange> ParseChanges(string json) =>
            string.IsNullOrEmpty(json) ? Array.Empty<AuditChange>() : JsonSerializer.Deserialize<List<AuditChange>>(json, Json);

        public static string Truncate(string value, int max) =>
            value == null || value.Length <= max ? value : value.Substring(0, max - 1) + "…";
    }
}
