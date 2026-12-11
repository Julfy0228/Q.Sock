using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Q.Sock.Server.Data.Migrations;

[DbContext(typeof(ChatDbContext))]
[Migration("20261206153200_MessageReplies")]
public sealed class MessageReplies : Migration
{
    protected override void Up(MigrationBuilder migration) =>
        migration.AddColumn<Guid>("ReplyToMessageId", "Messages", type: "TEXT", nullable: true);

    protected override void Down(MigrationBuilder migration) =>
        migration.Sql("ALTER TABLE Messages DROP COLUMN ReplyToMessageId;");
}
