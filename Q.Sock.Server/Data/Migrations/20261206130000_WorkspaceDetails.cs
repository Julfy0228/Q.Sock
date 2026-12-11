using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Q.Sock.Server.Data.Migrations;

[DbContext(typeof(ChatDbContext))]
[Migration("20261206130000_WorkspaceDetails")]
public sealed class WorkspaceDetails : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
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
    }

    protected override void Down(MigrationBuilder migration)
    {
        migration.Sql("""
            DROP TRIGGER RoomDiscussionInsert;
            DROP TRIGGER SectionInsert;
            DROP TRIGGER SectionUpdate;
            DROP TRIGGER RoomDiscussionUpdate;
            DROP TABLE ChannelSections;
            ALTER TABLE AspNetUsers DROP COLUMN RegisteredAtUtc;
            ALTER TABLE Chats DROP COLUMN ChannelPosition;
            """);
    }
}
