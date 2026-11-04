using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace MahantInv.Web.Service
{
    public interface IDatabaseBackupService
    {
        /// <summary>Writes a consistent copy of the database to the backup folder and returns its full path.
        /// <paramref name="reason"/> becomes part of the file name (e.g. "daily", "before-reset").</summary>
        Task<string> BackupAsync(string reason, CancellationToken cancellationToken = default);

        /// <summary>True when a backup with this reason was already taken today (local time).</summary>
        bool HasBackupToday(string reason);
    }

    /// <summary>
    /// Copies the SQLite database with VACUUM INTO, which is safe while the app is running.
    /// Settings (appsettings "Backup" section): Folder (default "Backups"), KeepCount (default 30).
    /// </summary>
    public class DatabaseBackupService : IDatabaseBackupService
    {
        private static readonly SemaphoreSlim _lock = new(1, 1);
        private readonly string _connectionString;
        private readonly string _folder;
        private readonly int _keepCount;
        private readonly ILogger<DatabaseBackupService> _logger;

        public DatabaseBackupService(IConfiguration configuration, IHostEnvironment environment, ILogger<DatabaseBackupService> logger)
        {
            _connectionString = configuration.GetConnectionString("MahantInventoryDB");
            string folder = configuration["Backup:Folder"];
            _folder = Path.GetFullPath(string.IsNullOrWhiteSpace(folder) ? "Backups" : folder, environment.ContentRootPath);
            _keepCount = int.TryParse(configuration["Backup:KeepCount"], out int keep) && keep > 0 ? keep : 30;
            _logger = logger;
        }

        public async Task<string> BackupAsync(string reason, CancellationToken cancellationToken = default)
        {
            string safeReason = Regex.Replace(reason ?? "manual", "[^A-Za-z0-9-]", "-").ToLowerInvariant();
            await _lock.WaitAsync(cancellationToken);
            try
            {
                Directory.CreateDirectory(_folder);
                string file = Path.Combine(_folder, $"MahantInventory_{DateTime.Now:yyyyMMdd_HHmmss}_{safeReason}.db");

                await using (var connection = new SqliteConnection(_connectionString))
                {
                    await connection.OpenAsync(cancellationToken);
                    await using var command = connection.CreateCommand();
                    command.CommandText = "VACUUM INTO $file";
                    command.Parameters.AddWithValue("$file", file);
                    await command.ExecuteNonQueryAsync(cancellationToken);
                }

                PruneOldBackups();
                _logger.LogInformation("Database backup written to {File}", file);
                return file;
            }
            finally
            {
                _lock.Release();
            }
        }

        public bool HasBackupToday(string reason)
        {
            if (!Directory.Exists(_folder)) return false;
            return Directory.EnumerateFiles(_folder, $"MahantInventory_{DateTime.Now:yyyyMMdd}_*_{reason}.db").Any();
        }

        private void PruneOldBackups()
        {
            var old = new DirectoryInfo(_folder).GetFiles("MahantInventory_*.db")
                .OrderByDescending(f => f.Name)
                .Skip(_keepCount);
            foreach (FileInfo file in old)
            {
                try { file.Delete(); }
                catch (IOException e) { _logger.LogWarning(e, "Could not delete old backup {File}", file.FullName); }
            }
        }
    }

    /// <summary>Takes one "daily" backup per day: on startup if today's is missing, then checks hourly.</summary>
    public class DailyBackupHostedService : BackgroundService
    {
        private const string Reason = "daily";
        private readonly IServiceProvider _services;
        private readonly ILogger<DailyBackupHostedService> _logger;

        public DailyBackupHostedService(IServiceProvider services, ILogger<DailyBackupHostedService> logger)
        {
            _services = services;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
            do
            {
                try
                {
                    var backup = _services.GetRequiredService<IDatabaseBackupService>();
                    if (!backup.HasBackupToday(Reason))
                    {
                        await backup.BackupAsync(Reason, stoppingToken);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception e)
                {
                    _logger.LogError(e, "Daily database backup failed");
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
    }
}
