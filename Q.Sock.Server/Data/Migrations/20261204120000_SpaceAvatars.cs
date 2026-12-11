using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Q.Sock.Server.Data.Migrations;

[DbContext(typeof(ChatDbContext))]
[Migration("20261204120000_SpaceAvatars")]
public sealed class SpaceAvatars : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
        migration.AddColumn<byte[]>("AvatarData", "Guilds", type: "BLOB", nullable: true);
        migration.AddColumn<Guid>("AvatarVersion", "Guilds", type: "TEXT", nullable: true);
    }

    protected override void Down(MigrationBuilder migration)
    {
        migration.DropColumn("AvatarData", "Guilds");
        migration.DropColumn("AvatarVersion", "Guilds");
    }
}
