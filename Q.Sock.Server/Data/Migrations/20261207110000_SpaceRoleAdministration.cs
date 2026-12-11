using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Q.Sock.Server.Data.Migrations;

[DbContext(typeof(ChatDbContext))]
[Migration("20261207110000_SpaceRoleAdministration")]
public sealed class SpaceRoleAdministration : Migration
{
    protected override void Up(MigrationBuilder migration) =>
        migration.AddColumn<bool>("CanAdminister", "SpaceRoles", type: "INTEGER", nullable: false, defaultValue: false);

    protected override void Down(MigrationBuilder migration) =>
        migration.Sql("ALTER TABLE SpaceRoles DROP COLUMN CanAdminister;");
}
