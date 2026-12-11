using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Q.Sock.Server.Data.Migrations;

[DbContext(typeof(ChatDbContext))]
[Migration("20261206153100_ProfileBannerImage")]
public sealed class ProfileBannerImage : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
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
    }

    protected override void Down(MigrationBuilder migration)
    {
        migration.DropTable("UserProfileBanners");
        migration.Sql("ALTER TABLE AspNetUsers DROP COLUMN BannerImageVersion;");
    }
}
