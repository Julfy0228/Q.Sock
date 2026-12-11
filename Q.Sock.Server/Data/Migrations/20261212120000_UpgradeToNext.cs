using Microsoft.EntityFrameworkCore.Migrations;

namespace Q.Sock.Server.Data.Migrations;

public partial class UpgradeToNext : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
        // Preserve data for features removed from the core, rather than silently deleting it.
        migration.Sql("""
            CREATE TABLE LegacySpaceFlags AS SELECT Id, Managed, DeletionRequested FROM Guilds;
            CREATE TABLE LegacySpaceMemberGroups AS SELECT GuildId AS SpaceId, UserId, GroupsJson FROM GuildMembers;
            CREATE TABLE LegacyChatFlags AS SELECT Id, Managed FROM Chats;
            CREATE TABLE LegacyUserFlags AS SELECT Id, IsStudent FROM AspNetUsers;
            CREATE TABLE LegacyCallSchedule AS SELECT Id, ChatId, OrganizerId, Title, Status, CreatedAtUtc,
                StartsAtUtc, DurationMinutes, Reminder, ReminderSent, ContactEmail, MaterialsJson, CalendarPublished FROM Calls;
            CREATE TABLE LegacyFriendships AS SELECT * FROM Friendships;
            """);
        // CourseLinks was created by MessengerFeatures, but some old installations
        // delegated that table to an integration. Handle both legacy shapes.
        migration.Sql("""
            CREATE TABLE IF NOT EXISTS CourseLinks (
                Id TEXT NOT NULL PRIMARY KEY, ConnectionId TEXT NOT NULL,
                ExternalCourseId INTEGER NOT NULL, GuildId TEXT NOT NULL,
                ChatId TEXT NOT NULL, RoomId TEXT NOT NULL, SyncedAtUtc TEXT NOT NULL);
            CREATE TABLE LegacyCourseLinks AS SELECT * FROM CourseLinks;
            DROP TABLE CourseLinks;
            CREATE TABLE LegacyExternalIdentities AS SELECT * FROM ExternalIdentities;
            DROP TABLE ExternalIdentities;
            CREATE TABLE LegacyLaunchNonces AS SELECT * FROM LaunchNonces;
            DROP TABLE LaunchNonces;
            """);
        migration.Sql("""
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

        // 20261206090000_NormalizeAccountNames
        migration.Sql("""
            UPDATE "AspNetUsers" SET "DisplayName" = "UserName" WHERE "DisplayName" = '';
            UPDATE "AspNetUsers" SET "UserName" = LOWER("UserName") WHERE "UserName" <> LOWER("UserName");
            """);

        // 20261206100000_RemoveFriendships
        migration.DropTable(name: "Friendships");

        // 20261206110000_ChatWorkspace
        migration.AddColumn<string>("Description", "Chats", type: "TEXT", nullable: false, defaultValue: "");
        migration.AddColumn<string>("Category", "Chats", type: "TEXT", nullable: false, defaultValue: "");
        migration.AddColumn<string>("Icon", "Chats", type: "TEXT", nullable: false, defaultValue: "");
        migration.AddColumn<string>("Kind", "Attachments", type: "TEXT", nullable: false, defaultValue: "file");
        migration.AddColumn<bool>("IsSystem", "Messages", type: "INTEGER", nullable: false, defaultValue: false);
        migration.AddColumn<DateTime>("PinnedAtUtc", "Messages", type: "TEXT", nullable: true);
        migration.AddColumn<string>("ForwardedFrom", "Messages", type: "TEXT", nullable: true);
        migration.Sql("""
            UPDATE "Attachments" SET "Kind" = CASE
                WHEN lower("ContentType") IN ('image/png','image/jpeg','image/webp','image/gif','image/avif') THEN 'image'
                WHEN lower("Name") LIKE '%.m4a' OR lower("Name") LIKE '%.opus' THEN 'voice'
                WHEN lower("ContentType") LIKE 'audio/%' THEN 'music'
                ELSE 'file' END;
            """);

        // 20261206130000_WorkspaceDetails
        migration.AddColumn<int>("ChannelPosition", "Chats", type: "INTEGER", nullable: false, defaultValue: 0);
        migration.AddColumn<DateTime>("RegisteredAtUtc", "AspNetUsers", type: "TEXT", nullable: true);
        migration.Sql("""
            CREATE TABLE ChannelSections (SpaceId TEXT NOT NULL REFERENCES Spaces(Id) ON DELETE CASCADE,
                Name TEXT NOT NULL, Position INTEGER NOT NULL, PRIMARY KEY (SpaceId, Name));
            INSERT INTO ChannelSections SELECT SpaceId, Category, ROW_NUMBER() OVER (PARTITION BY SpaceId ORDER BY Category)
                FROM Chats WHERE Category <> '' AND SpaceId IS NOT NULL GROUP BY SpaceId, Category;
            CREATE TRIGGER SectionInsert AFTER INSERT ON Chats WHEN NEW.Category <> '' AND NEW.SpaceId IS NOT NULL BEGIN
                INSERT OR IGNORE INTO ChannelSections SELECT NEW.SpaceId, NEW.Category, coalesce(max(Position),0)+1 FROM ChannelSections WHERE SpaceId=NEW.SpaceId; END;
            CREATE TRIGGER SectionUpdate AFTER UPDATE OF Category ON Chats WHEN NEW.Category <> '' AND NEW.SpaceId IS NOT NULL BEGIN
                INSERT OR IGNORE INTO ChannelSections SELECT NEW.SpaceId, NEW.Category, coalesce(max(Position),0)+1 FROM ChannelSections WHERE SpaceId=NEW.SpaceId; END;
            CREATE TEMP TABLE RoomRepair AS SELECT Id AS RoomId,
                upper(hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-4' || substr(hex(randomblob(2)),2) || '-8' || substr(hex(randomblob(2)),2) || '-' || hex(randomblob(6))) AS ChannelId
                FROM Chats r WHERE Type = 'room' AND NOT EXISTS
                (SELECT 1 FROM Chats c WHERE c.Id = r.DiscussionChannelId AND c.Type = 'channel' AND c.SpaceId = r.SpaceId);
            INSERT INTO Chats (Id, OwnerId, SpaceId, Type, Name, Icon, Description, Category)
                SELECT fix.ChannelId, r.OwnerId, r.SpaceId, 'channel', r.Name, '', '', r.Category FROM Chats r JOIN RoomRepair fix ON r.Id = fix.RoomId;
            INSERT INTO ChatParticipants (ChatId,UserId,Role,Active,CanWrite,CanSpeak,CanConnect,CanShare)
                SELECT fix.ChannelId,p.UserId,p.Role,p.Active,p.CanWrite,p.CanSpeak,p.CanConnect,p.CanShare
                FROM ChatParticipants p JOIN RoomRepair fix ON fix.RoomId=p.ChatId;
            UPDATE Chats SET DiscussionChannelId=(SELECT ChannelId FROM RoomRepair WHERE RoomId=Chats.Id)
                WHERE Id IN (SELECT RoomId FROM RoomRepair);
            DROP TABLE RoomRepair;
            CREATE TRIGGER RoomDiscussionInsert BEFORE INSERT ON Chats WHEN NEW.Type='room' AND NOT EXISTS
                (SELECT 1 FROM Chats WHERE Id=NEW.DiscussionChannelId AND SpaceId=NEW.SpaceId AND Type='channel')
                BEGIN SELECT RAISE(ABORT,'invalid room discussion'); END;
            CREATE TRIGGER RoomDiscussionUpdate BEFORE UPDATE OF DiscussionChannelId ON Chats WHEN NEW.Type='room' AND NOT EXISTS
                (SELECT 1 FROM Chats WHERE Id=NEW.DiscussionChannelId AND SpaceId=NEW.SpaceId AND Type='channel')
                BEGIN SELECT RAISE(ABORT,'invalid room discussion'); END;
            """);

        // 20261206153000_ProfileBanner
        migration.AddColumn<string>("BannerColor", "AspNetUsers", type: "TEXT", nullable: true);

        // 20261206153100_ProfileBannerImage
        migration.AddColumn<Guid>("BannerImageVersion", "AspNetUsers", type: "TEXT", nullable: true);
        migration.CreateTable(
            name: "UserProfileBanners",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                Data = table.Column<byte[]>(type: "BLOB", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UserProfileBanners", banner => banner.UserId);
                table.ForeignKey("FK_UserProfileBanners_AspNetUsers_UserId", banner => banner.UserId,
                    principalTable: "AspNetUsers", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
            });

        // 20261206153200_MessageReplies
        migration.AddColumn<Guid>("ReplyToMessageId", "Messages", type: "TEXT", nullable: true);

        // 20261206153700_CallAudioModeration
        migration.AddColumn<bool>("Deafened", "CallParticipants", type: "INTEGER", nullable: false, defaultValue: false);

        // 20261207110000_SpaceRoleAdministration
        migration.AddColumn<bool>("CanAdminister", "SpaceRoles", type: "INTEGER", nullable: false, defaultValue: false);

        // 20261207150000_CustomStatusAndTimelineIndex
        migration.AddColumn<string>("CustomStatus", "AspNetUsers", type: "TEXT", nullable: false, defaultValue: "");
        migration.Sql("""
            CREATE INDEX "IX_Messages_Timeline" ON "Messages" ("ChatId", julianday("SentAt"), "Id")
            WHERE "DeletedAtUtc" IS NULL;
            """);
    }

    protected override void Down(MigrationBuilder migration)
        => throw new NotSupportedException("UpgradeToNext cannot be reversed safely. Restore a backup of the original database.");
}
