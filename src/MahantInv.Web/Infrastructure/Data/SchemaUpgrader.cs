using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;

namespace MahantInv.Web.Infrastructure.Data
{
    /// <summary>
    /// EnsureCreated builds new databases from the model but never alters existing ones.
    /// This adds columns introduced after the database was first created. Each step is idempotent.
    /// Keep in sync with the SQL scripts in /Scripts.
    /// </summary>
    public static class SchemaUpgrader
    {
        /// <returns>True when the permission tables were just created, i.e. existing users still need their permissions.</returns>
        public static async Task<bool> UpgradeAsync(MIDbContext context)
        {
            // Scripts/20261104_InventoryHistoryChangeNote.sql
            await AddColumnIfMissingAsync(context, "ProductInventoryHistory", "Change", "NUMERIC(10, 2)");
            await AddColumnIfMissingAsync(context, "ProductInventoryHistory", "Note", "VARCHAR(500)");

            // Date filters used by the dashboard and reports
            await AddIndexIfTableExistsAsync(context, "ProductUsages", "IX_ProductUsages_UsageDate", "\"UsageDate\"");
            await AddIndexIfTableExistsAsync(context, "Orders", "IX_Orders_StatusId_ReceivedDate", "\"StatusId\", \"ReceivedDate\"");
            await AddIndexIfTableExistsAsync(context, "ProductInventoryHistory", "IX_ProductInventoryHistory_ProductId", "\"ProductId\"");

            // Scripts/20261215_AuditLog.sql (table only; PermissionSeeder adds the AuditLog.View permission)
            await CreateAuditLogTableAsync(context);

            // Scripts/20261215_UserPermissions.sql (tables only; PermissionSeeder inserts the data)
            return await CreatePermissionTablesAsync(context);
        }

        private static async Task CreateAuditLogTableAsync(MIDbContext context)
        {
            if (await TableExistsAsync(context, "AuditLogs")) return;

            var connection = context.Database.GetDbConnection();
            using var create = connection.CreateCommand();
            create.CommandText = @"
CREATE TABLE IF NOT EXISTS ""AuditLogs"" (
    ""Id""            INTEGER NOT NULL CONSTRAINT ""PK_AuditLogs"" PRIMARY KEY AUTOINCREMENT,
    ""Timestamp""     TEXT    NOT NULL,
    ""UserId""        TEXT    NULL,
    ""UserName""      TEXT    NULL,
    ""Category""      TEXT    NOT NULL,
    ""Action""        TEXT    NOT NULL,
    ""EntityType""    TEXT    NULL,
    ""EntityId""      TEXT    NULL,
    ""Summary""       TEXT    NOT NULL,
    ""Changes""       TEXT    NULL,
    ""IpAddress""     TEXT    NULL,
    ""CorrelationId"" TEXT    NULL
);
CREATE INDEX IF NOT EXISTS ""IX_AuditLogs_Timestamp"" ON ""AuditLogs"" (""Timestamp"");
CREATE INDEX IF NOT EXISTS ""IX_AuditLogs_EntityType_EntityId"" ON ""AuditLogs"" (""EntityType"", ""EntityId"");
CREATE INDEX IF NOT EXISTS ""IX_AuditLogs_UserName"" ON ""AuditLogs"" (""UserName"");
CREATE INDEX IF NOT EXISTS ""IX_AuditLogs_CorrelationId"" ON ""AuditLogs"" (""CorrelationId"");";
            await create.ExecuteNonQueryAsync();
        }

        private static async Task<bool> CreatePermissionTablesAsync(MIDbContext context)
        {
            if (await TableExistsAsync(context, "UserPermissions")) return false;

            var connection = context.Database.GetDbConnection();
            using var create = connection.CreateCommand();
            create.CommandText = @"
CREATE TABLE IF NOT EXISTS ""Permissions"" (
    ""Code""        TEXT    NOT NULL CONSTRAINT ""PK_Permissions"" PRIMARY KEY,
    ""Module""      TEXT    NOT NULL,
    ""Action""      TEXT    NOT NULL,
    ""Description"" TEXT    NULL,
    ""SortOrder""   INTEGER NOT NULL DEFAULT 0
);
CREATE TABLE IF NOT EXISTS ""RolePermissions"" (
    ""RoleId""         TEXT NOT NULL,
    ""PermissionCode"" TEXT NOT NULL,
    CONSTRAINT ""PK_RolePermissions"" PRIMARY KEY (""RoleId"", ""PermissionCode""),
    CONSTRAINT ""FK_RolePermissions_AspNetRoles_RoleId"" FOREIGN KEY (""RoleId"") REFERENCES ""AspNetRoles"" (""Id"") ON DELETE CASCADE,
    CONSTRAINT ""FK_RolePermissions_Permissions_PermissionCode"" FOREIGN KEY (""PermissionCode"") REFERENCES ""Permissions"" (""Code"") ON DELETE CASCADE
);
CREATE INDEX IF NOT EXISTS ""IX_RolePermissions_PermissionCode"" ON ""RolePermissions"" (""PermissionCode"");
CREATE TABLE IF NOT EXISTS ""UserPermissions"" (
    ""UserId""         TEXT NOT NULL,
    ""PermissionCode"" TEXT NOT NULL,
    CONSTRAINT ""PK_UserPermissions"" PRIMARY KEY (""UserId"", ""PermissionCode""),
    CONSTRAINT ""FK_UserPermissions_AspNetUsers_UserId"" FOREIGN KEY (""UserId"") REFERENCES ""AspNetUsers"" (""Id"") ON DELETE CASCADE,
    CONSTRAINT ""FK_UserPermissions_Permissions_PermissionCode"" FOREIGN KEY (""PermissionCode"") REFERENCES ""Permissions"" (""Code"") ON DELETE CASCADE
);
CREATE INDEX IF NOT EXISTS ""IX_UserPermissions_PermissionCode"" ON ""UserPermissions"" (""PermissionCode"");";
            await create.ExecuteNonQueryAsync();
            return true;
        }

        private static async Task<bool> TableExistsAsync(MIDbContext context, string table)
        {
            var connection = context.Database.GetDbConnection();
            if (connection.State != ConnectionState.Open)
            {
                await connection.OpenAsync();
            }
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $table";
            var parameter = command.CreateParameter();
            parameter.ParameterName = "$table";
            parameter.Value = table;
            command.Parameters.Add(parameter);
            return System.Convert.ToInt64(await command.ExecuteScalarAsync()) > 0;
        }

        private static async Task AddIndexIfTableExistsAsync(MIDbContext context, string table, string index, string columns)
        {
            var connection = context.Database.GetDbConnection();
            if (connection.State != ConnectionState.Open)
            {
                await connection.OpenAsync();
            }
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $table";
            var parameter = command.CreateParameter();
            parameter.ParameterName = "$table";
            parameter.Value = table;
            command.Parameters.Add(parameter);
            if (System.Convert.ToInt64(await command.ExecuteScalarAsync()) == 0) return;

            using var create = connection.CreateCommand();
            create.CommandText = $"CREATE INDEX IF NOT EXISTS \"{index}\" ON \"{table}\" ({columns})";
            await create.ExecuteNonQueryAsync();
        }

        private static async Task AddColumnIfMissingAsync(MIDbContext context, string table, string column, string type)
        {
            var connection = context.Database.GetDbConnection();
            if (connection.State != ConnectionState.Open)
            {
                await connection.OpenAsync();
            }

            var columns = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
            using (var command = connection.CreateCommand())
            {
                command.CommandText = $"PRAGMA table_info(\"{table}\")";
                using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    columns.Add(reader.GetString(1));
                }
            }

            if (columns.Count > 0 && !columns.Contains(column))
            {
                using var alter = connection.CreateCommand();
                alter.CommandText = $"ALTER TABLE \"{table}\" ADD COLUMN \"{column}\" {type}";
                await alter.ExecuteNonQueryAsync();
            }
        }
    }
}
