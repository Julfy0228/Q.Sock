using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Q.Sock.Server.Data.Migrations;

[DbContext(typeof(ChatDbContext))]
[Migration("20261206153700_CallAudioModeration")]
public sealed class CallAudioModeration : Migration
{
    protected override void Up(MigrationBuilder migration) =>
        migration.AddColumn<bool>("Deafened", "CallParticipants", type: "INTEGER", nullable: false, defaultValue: false);

    protected override void Down(MigrationBuilder migration) =>
        migration.Sql("ALTER TABLE CallParticipants DROP COLUMN Deafened;");
}
