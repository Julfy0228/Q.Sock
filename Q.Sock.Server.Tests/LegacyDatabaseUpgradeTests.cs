using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Q.Sock.Server.Data;
using Q.Sock.Server.Entities;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Tests;

public sealed class LegacyDatabaseUpgradeTests
{
    [Test]
    public async Task MasterDatabaseUpgradesWithoutLosingMessengerData()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await connection.OpenAsync();
        await using var db = new ChatDbContext(new DbContextOptionsBuilder<ChatDbContext>().UseSqlite(connection).Options);
        // These are the unchanged migrations shipped with v0.2.1.
        await db.GetService<IMigrator>().MigrateAsync("20261204120000_SpaceAvatars");
        Assert.That(await db.Database.GetAppliedMigrationsAsync(), Has.Exactly(8).Items);

        async Task Execute(string sql)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        }
        async Task<long> Count(string sql)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            return Convert.ToInt64(await command.ExecuteScalarAsync());
        }

        await Execute("""
            INSERT INTO AspNetUsers (Id, UserName, NormalizedUserName, DisplayName, PasswordHash, IsAdmin,
                IsStudent, IsSuspended, UniversityLogin, EmailConfirmed, PhoneNumberConfirmed,
                TwoFactorEnabled, LockoutEnabled, AccessFailedCount, AvatarData)
            VALUES ('11111111-1111-4111-8111-111111111111', 'LegacyUser', 'LEGACYUSER', 'Legacy',
                'test-hash', 1, 1, 0, 'old-login', 0, 0, 0, 0, 0, X'010203');
            INSERT INTO Guilds (Id, OwnerId, Name, Managed, DeletionRequested, AvatarData)
            VALUES ('22222222-2222-4222-8222-222222222222', '11111111-1111-4111-8111-111111111111',
                'Legacy space', 1, 0, X'0405');
            INSERT INTO GuildMembers (GuildId, UserId, Role, GroupsJson, Active)
            VALUES ('22222222-2222-4222-8222-222222222222', '11111111-1111-4111-8111-111111111111',
                'owner', '["group"]', 1);
            INSERT INTO SpaceRoles (GuildId, Id, Name, SeparateSection, Position)
            VALUES ('22222222-2222-4222-8222-222222222222', '33333333-3333-4333-8333-333333333333', 'Role', 1, 0);
            INSERT INTO SpaceRoleAssignments (GuildId, UserId, RoleId)
            VALUES ('22222222-2222-4222-8222-222222222222', '11111111-1111-4111-8111-111111111111',
                '33333333-3333-4333-8333-333333333333');
            INSERT INTO Chats (Id, GuildId, OwnerId, Name, Type, Managed)
            VALUES ('44444444-4444-4444-8444-444444444444', '22222222-2222-4222-8222-222222222222',
                '11111111-1111-4111-8111-111111111111', 'Channel', 'channel', 1);
            INSERT INTO ChatParticipants (ChatId, UserId, Role, CanWrite, CanSpeak, CanConnect, CanShare, Active)
            VALUES ('44444444-4444-4444-8444-444444444444', '11111111-1111-4111-8111-111111111111',
                'owner', 1, 1, 1, 1, 1);
            INSERT INTO Messages (Id, SenderId, Text, SentAt, ChatId)
            VALUES ('55555555-5555-4555-8555-555555555555', '11111111-1111-4111-8111-111111111111',
                'Original message', '2026-12-01 10:00:00+00:00', '44444444-4444-4444-8444-444444444444');
            INSERT INTO Attachments (Id, ChatId, UploadedBy, MessageId, Name, ContentType, StorageKey, Size)
            VALUES ('66666666-6666-4666-8666-666666666666', '44444444-4444-4444-8444-444444444444',
                '11111111-1111-4111-8111-111111111111', '55555555-5555-4555-8555-555555555555',
                'image.png', 'image/png', 'legacy-file', 123);
            INSERT INTO MessageReceipts (MessageId, UserId, ReadAtUtc)
            VALUES ('55555555-5555-4555-8555-555555555555', '11111111-1111-4111-8111-111111111111', '2026-12-01 10:01:00');
            INSERT INTO Calls (Id, ChatId, OrganizerId, Title, Status, CreatedAtUtc, StartsAtUtc, DurationMinutes,
                Reminder, ReminderSent, MaterialsJson, CalendarPublished)
            VALUES ('77777777-7777-4777-8777-777777777777', '44444444-4444-4444-8444-444444444444',
                '11111111-1111-4111-8111-111111111111', 'Lesson', 'scheduled', '2026-12-01 10:00:00',
                '2026-12-05 10:00:00', 90, 1, 0, '[]', 1);
            INSERT INTO DeviceSessions (Id, UserId, DeviceId, DeviceName, RefreshTokenHash, CreatedAtUtc, LastActivityAtUtc, ExpiresAtUtc)
            VALUES ('88888888-8888-4888-8888-888888888888', '11111111-1111-4111-8111-111111111111',
                'device', 'Legacy device', 'test-token-hash', '2026-12-01 10:00:00', '2026-12-01 10:00:00', '2027-01-01 00:00:00');
            """);

        await db.GetService<IMigrator>().MigrateAsync("20261212130000_RegistrationInvites");
        await Execute("""
            INSERT INTO Attachments (Id, ChatId, UploadedBy, MessageId, Name, ContentType, StorageKey, Size, Kind)
            VALUES ('66666666-6666-4666-8666-666666666667', '44444444-4444-4444-8444-444444444444',
                '11111111-1111-4111-8111-111111111111', '55555555-5555-4555-8555-555555555555',
                'animated.GIF', 'application/octet-stream', 'legacy-gif', 456, 'file'),
            ('66666666-6666-4666-8666-666666666668', '44444444-4444-4444-8444-444444444444',
                '11111111-1111-4111-8111-111111111111', '55555555-5555-4555-8555-555555555555',
                'explicit.gif', 'image/gif', 'explicit-file', 789, 'file'),
            ('66666666-6666-4666-8666-666666666669', '44444444-4444-4444-8444-444444444444',
                '11111111-1111-4111-8111-111111111111', '55555555-5555-4555-8555-555555555555',
                'photo.JPG', 'application/octet-stream', 'legacy-jpeg', 100, 'file'),
            ('66666666-6666-4666-8666-666666666670', '44444444-4444-4444-8444-444444444444',
                '11111111-1111-4111-8111-111111111111', '55555555-5555-4555-8555-555555555555',
                'photo-as-file.jpeg', 'image/jpeg', 'jpeg-file', 200, 'file');
            """);
        await db.GetService<IMigrator>().MigrateAsync("20261215013000_MessageBodyObjects");
        await Execute("UPDATE Messages SET BodyVersion = 'd83c9e6d-7701-450a-9884-c2e8a12afc22'");
        await db.Database.MigrateAsync();
        Assert.That(await Count("SELECT COUNT(*) FROM pragma_table_info('Messages') WHERE name='BodyVersion'"), Is.Zero);
        var user = await db.Users.SingleAsync();
        var space = await db.Spaces.SingleAsync();
        var chat = await db.Chats.SingleAsync();
        Assert.Multiple(() =>
        {
            Assert.That(user.UserName, Is.EqualTo("legacyuser"));
            Assert.That(user.PasswordHash, Is.EqualTo("test-hash"));
            Assert.That(user.Role, Is.EqualTo(UserRole.Admin));
            Assert.That(user.RegisteredAtUtc, Is.EqualTo(new DateTime(2026, 12, 1, 10, 0, 0)));
            Assert.That(user.AvatarData, Is.EqualTo(new byte[] { 1, 2, 3 }));
            Assert.That(space.Name, Is.EqualTo("Legacy space"));
            Assert.That(space.AvatarData, Is.EqualTo(new byte[] { 4, 5 }));
            Assert.That(chat.SpaceId, Is.EqualTo(space.Id));
        });
        Assert.That((await db.Messages.SingleAsync()).Text, Is.EqualTo("Original message"));
        Assert.That((await db.Attachments.SingleAsync(a=>a.StorageKey=="legacy-file")).Kind, Is.EqualTo("image"));
        var gif = await db.Attachments.SingleAsync(a=>a.StorageKey=="legacy-gif");
        Assert.That(gif.Kind, Is.EqualTo("image"));
        Assert.That(gif.ContentType, Is.EqualTo("image/gif"));
        Assert.That(gif.Size, Is.EqualTo(456));
        Assert.That((await db.Attachments.SingleAsync(a=>a.StorageKey=="explicit-file")).Kind, Is.EqualTo("file"));
        var jpeg = await db.Attachments.SingleAsync(a => a.StorageKey == "legacy-jpeg");
        Assert.That(jpeg.Kind, Is.EqualTo("image"));
        Assert.That(jpeg.ContentType, Is.EqualTo("image/jpeg"));
        Assert.That((await db.Attachments.SingleAsync(a => a.StorageKey == "jpeg-file")).Kind, Is.EqualTo("file"));
        Assert.That(await db.MessageReceipts.CountAsync(), Is.EqualTo(1));
        Assert.That(await db.SpaceRoleAssignments.CountAsync(), Is.EqualTo(1));
        Assert.That(await db.DeviceSessions.CountAsync(), Is.EqualTo(1));
        Assert.That(await Count("SELECT COUNT(*) FROM LegacyCallSchedule WHERE DurationMinutes=90 AND Title='Lesson'"), Is.EqualTo(1));
        Assert.That(await Count("SELECT COUNT(*) FROM LegacySpaceMemberGroups WHERE GroupsJson='[\"group\"]'"), Is.EqualTo(1));
        Assert.That(await Count("SELECT COUNT(*) FROM pragma_foreign_key_check"), Is.Zero);

        db.Spaces.Add(new SpaceEntity { Id = Guid.NewGuid(), OwnerId = user.Id, Name = "New space" });
        await db.SaveChangesAsync();
        await db.Database.MigrateAsync();
        Assert.That(await db.Spaces.CountAsync(), Is.EqualTo(2));
        Assert.That(await db.Database.GetPendingMigrationsAsync(), Is.Empty);
        Assert.That(await db.Database.GetAppliedMigrationsAsync(), Is.EqualTo(db.Database.GetMigrations()));
        Assert.That(await db.Database.GetPendingMigrationsAsync(), Is.Empty);
        Assert.That(await db.RegistrationInvites.CountAsync(), Is.Zero);
    }
}
