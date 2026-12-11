using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Q.Sock.Server.Data.Migrations;

[DbContext(typeof(ChatDbContext))]
[Migration("20261206153000_ProfileBanner")]
public sealed class ProfileBanner : Migration
{
    protected override void Up(MigrationBuilder migration) =>
        migration.AddColumn<string>("BannerColor", "AspNetUsers", type: "TEXT", nullable: true);
    protected override void Down(MigrationBuilder migration) =>
        migration.Sql("ALTER TABLE AspNetUsers DROP COLUMN BannerColor;");
}
