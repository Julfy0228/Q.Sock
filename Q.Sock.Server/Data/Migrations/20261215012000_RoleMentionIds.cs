using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Q.Sock.Server.Data.Migrations;

[DbContext(typeof(ChatDbContext))]
[Migration("20261215012000_RoleMentionIds")]
public sealed class RoleMentionIds : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("MentionId", "SpaceRoles", type: "TEXT", nullable: true);
        migrationBuilder.CreateIndex("IX_SpaceRoles_SpaceId_MentionId", "SpaceRoles", new[] { "SpaceId", "MentionId" }, unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex("IX_SpaceRoles_SpaceId_MentionId", "SpaceRoles");
        migrationBuilder.Sql("""ALTER TABLE "SpaceRoles" DROP COLUMN "MentionId";""");
    }
}
