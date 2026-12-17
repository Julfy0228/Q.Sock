using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Q.Sock.Server.Data.Migrations;

[DbContext(typeof(ChatDbContext))]
[Migration("20261215011000_TrackInviteRegistrations")]
public sealed class TrackInviteRegistrations : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>("RegistrationInviteId", "AspNetUsers", type: "TEXT", nullable: true);
        migrationBuilder.CreateIndex("IX_AspNetUsers_RegistrationInviteId", "AspNetUsers", "RegistrationInviteId");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex("IX_AspNetUsers_RegistrationInviteId", "AspNetUsers");
        migrationBuilder.Sql("""ALTER TABLE "AspNetUsers" DROP COLUMN "RegistrationInviteId";""");
    }
}
