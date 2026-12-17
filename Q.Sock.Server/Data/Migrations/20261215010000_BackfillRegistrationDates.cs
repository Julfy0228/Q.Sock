using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Q.Sock.Server.Data.Migrations;

[DbContext(typeof(ChatDbContext))]
[Migration("20261215010000_BackfillRegistrationDates")]
public sealed class BackfillRegistrationDates : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        UPDATE "AspNetUsers" AS user
        SET "RegisteredAtUtc" = COALESCE((
            SELECT MAX(strftime('%Y-%m-%d %H:%M:%f', message."SentAt"))
            FROM "Messages" AS message
            WHERE message."SenderId" = user."Id" AND NOT message."IsSystem"
        ), strftime('%Y-%m-%d %H:%M:%f', 'now'))
        WHERE user."RegisteredAtUtc" IS NULL;
        """);

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Preserve dates because original and backfilled values are indistinguishable.
    }
}
