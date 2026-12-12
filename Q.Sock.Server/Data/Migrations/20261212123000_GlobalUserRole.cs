using Microsoft.EntityFrameworkCore.Migrations;

namespace Q.Sock.Server.Data.Migrations;

public partial class GlobalUserRole : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.RenameColumn(name: "IsAdmin", table: "AspNetUsers", newName: "Role");

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.RenameColumn(name: "Role", table: "AspNetUsers", newName: "IsAdmin");
}
