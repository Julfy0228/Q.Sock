using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Entities;

namespace Q.Sock.Server.Services;

internal sealed class SqliteBackupWorker(IDbContextFactory<ChatDbContext> factory, FileStoragePool objects,
    IConfiguration configuration, ILogger<SqliteBackupWorker> logger) : BackgroundService
{
    private const string StateKey = "storage.sqliteBackup";
    private const int Copies = 3;
    private sealed record State(int Slot, DateTimeOffset Created);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var hours = configuration.GetValue<int>("Storage:S3:BackupIntervalHours");
        if (hours == 0) return;
        if (!objects.Nodes.Any(n=>n.Options.Id=="legacy") || hours is < 1 or > 8760)
        {
            logger.LogError("SQLite backup requires an S3 bucket and an interval of 1–8760 hours");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var db = await factory.CreateDbContextAsync(stoppingToken);
                await BackupIfDue(db, DateTimeOffset.UtcNow, TimeSpan.FromHours(hours), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception failure)
            {
                logger.LogError(failure, "S3 SQLite backup failed. Retrying in five minutes");
                await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken);
                continue;
            }
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        }
    }

    internal async Task BackupIfDue(ChatDbContext db, DateTimeOffset now, TimeSpan interval, CancellationToken token)
    {
        var row = await db.Settings.FindAsync([StateKey], token);
        var previous = row is null ? null : JsonSerializer.Deserialize<State>(row.Json);
        if (previous != null && now - previous.Created < interval) return;
        var slot = (previous?.Slot ?? 0) % Copies + 1;
        var directory = Directory.CreateTempSubdirectory("qsock-snapshot-");
        try
        {
            var path = Path.Combine(directory.FullName, "chat.db");
            await using (var snapshot = await SqliteSnapshot.Create(db, path, token))
            {
                await using var check = snapshot.CreateCommand();
                check.CommandText = "PRAGMA quick_check";
                if (await check.ExecuteScalarAsync(token) is not "ok")
                    throw new InvalidDataException("SQLite snapshot failed quick_check");
            }

            await using var stream = File.OpenRead(path);
            var expected = await SHA256.HashDataAsync(stream, token);
            stream.Position = 0;
            await objects.PutBackup(slot, stream, token);
            using var remote = await objects.OpenBackup(slot, token);
            if (remote is null || remote.ContentLength != stream.Length ||
                !(await SHA256.HashDataAsync(remote.ResponseStream, token)).AsSpan().SequenceEqual(expected))
                throw new InvalidDataException("S3 SQLite backup failed verification");

            if (row is null) db.Settings.Add(row = new SettingEntity { Id = StateKey });
            row.Json = JsonSerializer.Serialize(new State(slot, now));
            await db.SaveChangesAsync(token);
            logger.LogInformation("Verified SQLite backup in S3 slot {Slot}", slot);
        }
        finally { directory.Delete(recursive: true); }
    }
}
