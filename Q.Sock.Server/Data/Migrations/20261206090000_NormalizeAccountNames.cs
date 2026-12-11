using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Q.Sock.Server.Data.Migrations;

[DbContext(typeof(ChatDbContext))]
[Migration("20261206090000_NormalizeAccountNames")]
public sealed class NormalizeAccountNames : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            UPDATE "AspNetUsers" SET "DisplayName" = "UserName" WHERE "DisplayName" = '';
            UPDATE "AspNetUsers" SET "UserName" = LOWER("UserName") WHERE "UserName" <> LOWER("UserName");
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Usernames and display names may have been edited since normalization.
    }
}
