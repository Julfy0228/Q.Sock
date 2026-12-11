using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Q.Sock.Server.Data.Migrations;

[DbContext(typeof(ChatDbContext))]
[Migration("20261206100000_RemoveFriendships")]
public sealed class RemoveFriendships : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "Friendships");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Friendships",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                FromId = table.Column<Guid>(type: "TEXT", nullable: false),
                ToId = table.Column<Guid>(type: "TEXT", nullable: false),
                PairKey = table.Column<string>(type: "TEXT", nullable: false),
                Status = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Friendships", x => x.Id);
                table.ForeignKey(
                    name: "FK_Friendships_AspNetUsers_FromId",
                    column: x => x.FromId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_Friendships_AspNetUsers_ToId",
                    column: x => x.ToId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Friendships_FromId",
            table: "Friendships",
            column: "FromId");

        migrationBuilder.CreateIndex(
            name: "IX_Friendships_PairKey",
            table: "Friendships",
            column: "PairKey",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Friendships_ToId",
            table: "Friendships",
            column: "ToId");
    }
}
