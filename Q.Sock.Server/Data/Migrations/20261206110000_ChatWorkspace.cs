using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Q.Sock.Server.Data.Migrations;

[DbContext(typeof(ChatDbContext))]
[Migration("20261206110000_ChatWorkspace")]
public sealed class ChatWorkspace : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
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
    }

    protected override void Down(MigrationBuilder migration)
    {
        migration.Sql("""
            ALTER TABLE "Messages" DROP COLUMN "ForwardedFrom";
            ALTER TABLE "Messages" DROP COLUMN "PinnedAtUtc";
            ALTER TABLE "Messages" DROP COLUMN "IsSystem";
            ALTER TABLE "Attachments" DROP COLUMN "Kind";
            ALTER TABLE "Chats" DROP COLUMN "Icon";
            ALTER TABLE "Chats" DROP COLUMN "Category";
            ALTER TABLE "Chats" DROP COLUMN "Description";
            """);
    }
}
