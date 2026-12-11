using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Q.Sock.Server.Data;

/// <summary>Bridges the last master schema to the squashed next migration history.</summary>
public static class LegacyDatabaseUpgrade
{
    private const string LegacyStart = "20260927141237_InitialIdentity";
    private const string LegacyLast = "20261204120000_SpaceAvatars";
    private const string Baseline = "20261206020139_InitialCreate";
    private static readonly string[] RequiredLegacyMigrations =
    [
        LegacyStart, "20260928060137_AddDeviceSessions",
        "20261024225035_MessengerSpaces", "20261024225223_MessengerFeatures",
        "20261027122716_DelegateCourseLinksToPlugin", "20261127071648_AvatarsAndRoomDiscussion",
        "20261201165323_SpaceRoles", LegacyLast,
    ];

    public static async Task PrepareAsync(ChatDbContext db, CancellationToken token = default)
    {
        var applied = (await db.Database.GetAppliedMigrationsAsync(token)).ToHashSet(StringComparer.Ordinal);
        if (applied.Contains(Baseline) || !applied.Contains(LegacyStart))
            return;

        if (!RequiredLegacyMigrations.All(applied.Contains))
            throw new InvalidOperationException("Сначала обновите базу до последней версии master. Переход с промежуточной схемы не поддерживается.");

        await using var tx = await db.Database.BeginTransactionAsync(token);
        var connection = db.Database.GetDbConnection();
        var transaction = tx.GetDbTransaction();

        async Task Execute(string sql)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync(token);
        }

        async Task<bool> Exists(string name)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = @name";
            var parameter = command.CreateParameter();
            parameter.ParameterName = "@name";
            parameter.Value = name;
            command.Parameters.Add(parameter);
            return await command.ExecuteScalarAsync(token) is not null;
        }

        // Preserve old feature data without keeping obsolete foreign keys or NOT NULL columns.
        // Archive names are fixed identifiers, never supplied by a caller.
        await Execute("""
            CREATE TABLE LegacySpaceFlags AS SELECT Id, Managed, DeletionRequested FROM Guilds;
            CREATE TABLE LegacySpaceMemberGroups AS SELECT GuildId AS SpaceId, UserId, GroupsJson FROM GuildMembers;
            CREATE TABLE LegacyChatFlags AS SELECT Id, Managed FROM Chats;
            CREATE TABLE LegacyUserFlags AS SELECT Id, IsStudent FROM AspNetUsers;
            CREATE TABLE LegacyCallSchedule AS SELECT Id, ChatId, OrganizerId, Title, Status, CreatedAtUtc,
                StartsAtUtc, DurationMinutes, Reminder, ReminderSent, ContactEmail, MaterialsJson, CalendarPublished FROM Calls;
            CREATE TABLE LegacyFriendships AS SELECT * FROM Friendships;
            """);

        foreach (var table in new[] { "CourseLinks", "ExternalIdentities", "LaunchNonces" })
        {
            if (await Exists(table))
                await Execute($"CREATE TABLE \"Legacy{table}\" AS SELECT * FROM \"{table}\"; DROP TABLE \"{table}\";");
        }

        await Execute("""
            ALTER TABLE Guilds RENAME TO Spaces;
            ALTER TABLE GuildMembers RENAME TO SpaceMembers;
            ALTER TABLE SpaceMembers RENAME COLUMN GuildId TO SpaceId;
            ALTER TABLE Chats RENAME COLUMN GuildId TO SpaceId;
            ALTER TABLE SpaceRoles RENAME COLUMN GuildId TO SpaceId;
            ALTER TABLE SpaceRoleAssignments RENAME COLUMN GuildId TO SpaceId;

            ALTER TABLE Spaces DROP COLUMN Managed;
            ALTER TABLE Spaces DROP COLUMN DeletionRequested;
            ALTER TABLE SpaceMembers DROP COLUMN GroupsJson;
            ALTER TABLE Chats DROP COLUMN Managed;
            ALTER TABLE AspNetUsers DROP COLUMN IsStudent;
            ALTER TABLE Calls DROP COLUMN StartsAtUtc;
            ALTER TABLE Calls DROP COLUMN DurationMinutes;
            ALTER TABLE Calls DROP COLUMN Reminder;
            ALTER TABLE Calls DROP COLUMN ReminderSent;
            ALTER TABLE Calls DROP COLUMN ContactEmail;
            ALTER TABLE Calls DROP COLUMN MaterialsJson;
            ALTER TABLE Calls DROP COLUMN CalendarPublished;
            ALTER TABLE Calls ADD COLUMN LastJoinIssuedAtUtc TEXT NOT NULL DEFAULT '0001-01-01 00:00:00';
            UPDATE Calls SET LastJoinIssuedAtUtc = CreatedAtUtc;

            DROP INDEX IF EXISTS IX_Guilds_OwnerId;
            DROP INDEX IF EXISTS IX_GuildMembers_UserId;
            DROP INDEX IF EXISTS IX_Chats_GuildId;
            DROP INDEX IF EXISTS IX_SpaceRoleAssignments_GuildId_RoleId;
            CREATE INDEX IX_Spaces_OwnerId ON Spaces(OwnerId);
            CREATE INDEX IX_SpaceMembers_UserId ON SpaceMembers(UserId);
            CREATE INDEX IX_Chats_SpaceId ON Chats(SpaceId);
            CREATE INDEX IX_SpaceRoleAssignments_SpaceId_RoleId ON SpaceRoleAssignments(SpaceId, RoleId);
            """);

        await using (var check = connection.CreateCommand())
        {
            check.Transaction = transaction;
            check.CommandText = "PRAGMA foreign_key_check";
            await using var reader = await check.ExecuteReaderAsync(token);
            if (await reader.ReadAsync(token))
                throw new InvalidOperationException($"Нарушена целостность базы при миграции: {reader.GetString(0)}.");
        }

        // The baseline already exists structurally. Subsequent EF migrations still run normally.
        // Keep the original history for diagnostics. A failed transaction leaves it untouched.
        await Execute("""
            INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion)
            VALUES ('20261206020139_InitialCreate', '10.0.12');
            """);
        await tx.CommitAsync(token);
    }
}
