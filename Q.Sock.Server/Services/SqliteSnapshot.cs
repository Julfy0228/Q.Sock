using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;

namespace Q.Sock.Server.Services;

internal static class SqliteSnapshot
{
    internal static async Task<SqliteConnection> Create(ChatDbContext db, string path, CancellationToken token)
    {
        var copy = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        try
        {
            await copy.OpenAsync(token);
            await db.Database.OpenConnectionAsync(token);
            try { ((SqliteConnection)db.Database.GetDbConnection()).BackupDatabase(copy); }
            finally { await db.Database.CloseConnectionAsync(); }

            await using var command = copy.CreateCommand();
            command.CommandText = "PRAGMA journal_mode=DELETE";
            await command.ExecuteNonQueryAsync(token);
            return copy;
        }
        catch
        {
            await copy.DisposeAsync();
            throw;
        }
    }
}
