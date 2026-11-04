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
        public static async Task UpgradeAsync(MIDbContext context)
        {
            // Scripts/20261104_InventoryHistoryChangeNote.sql
            await AddColumnIfMissingAsync(context, "ProductInventoryHistory", "Change", "NUMERIC(10, 2)");
            await AddColumnIfMissingAsync(context, "ProductInventoryHistory", "Note", "VARCHAR(500)");

            // Date filters used by the dashboard and reports
            await AddIndexIfTableExistsAsync(context, "ProductUsages", "IX_ProductUsages_UsageDate", "\"UsageDate\"");
            await AddIndexIfTableExistsAsync(context, "Orders", "IX_Orders_StatusId_ReceivedDate", "\"StatusId\", \"ReceivedDate\"");
            await AddIndexIfTableExistsAsync(context, "ProductInventoryHistory", "IX_ProductInventoryHistory_ProductId", "\"ProductId\"");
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
