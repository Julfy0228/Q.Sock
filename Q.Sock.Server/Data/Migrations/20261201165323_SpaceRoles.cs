using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Q.Sock.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class SpaceRoles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SpaceRoles",
                columns: table => new
                {
                    GuildId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    Color = table.Column<string>(type: "TEXT", nullable: true),
                    SeparateSection = table.Column<bool>(type: "INTEGER", nullable: false),
                    Position = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SpaceRoles", x => new { x.GuildId, x.Id });
                    table.ForeignKey(
                        name: "FK_SpaceRoles_Guilds_GuildId",
                        column: x => x.GuildId,
                        principalTable: "Guilds",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SpaceRoleAssignments",
                columns: table => new
                {
                    GuildId = table.Column<Guid>(type: "TEXT", nullable: false),
                    RoleId = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SpaceRoleAssignments", x => new { x.GuildId, x.UserId, x.RoleId });
                    table.ForeignKey(
                        name: "FK_SpaceRoleAssignments_GuildMembers_GuildId_UserId",
                        columns: x => new { x.GuildId, x.UserId },
                        principalTable: "GuildMembers",
                        principalColumns: new[] { "GuildId", "UserId" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SpaceRoleAssignments_SpaceRoles_GuildId_RoleId",
                        columns: x => new { x.GuildId, x.RoleId },
                        principalTable: "SpaceRoles",
                        principalColumns: new[] { "GuildId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SpaceRoleAssignments_GuildId_RoleId",
                table: "SpaceRoleAssignments",
                columns: new[] { "GuildId", "RoleId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SpaceRoleAssignments");

            migrationBuilder.DropTable(
                name: "SpaceRoles");
        }
    }
}
