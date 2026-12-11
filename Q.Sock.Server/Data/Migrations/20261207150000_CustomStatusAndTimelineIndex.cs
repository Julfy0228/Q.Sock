using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Q.Sock.Server.Data.Migrations;

[DbContext(typeof(ChatDbContext))]
[Migration("20261207150000_CustomStatusAndTimelineIndex")]
public sealed class CustomStatusAndTimelineIndex : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
        migration.AddColumn<string>("CustomStatus", "AspNetUsers", type: "TEXT", nullable: false, defaultValue: "");
        migration.Sql("""
            CREATE INDEX "IX_Messages_Timeline" ON "Messages" ("ChatId", julianday("SentAt"), "Id")
            WHERE "DeletedAtUtc" IS NULL;
            """);
    }

    protected override void Down(MigrationBuilder migration)
    {
        migration.Sql("""DROP INDEX "IX_Messages_Timeline";""");
        migration.Sql("""ALTER TABLE "AspNetUsers" DROP COLUMN "CustomStatus";""");
    }
}
