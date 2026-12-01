using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Q.Sock.Server.Plugins.Moodle.Migrations
{
    /// <inheritdoc />
    public partial class CourseGroupRoster : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CourseGroupMembers",
                columns: table => new
                {
                    GuildId = table.Column<Guid>(type: "TEXT", nullable: false),
                    GroupKey = table.Column<string>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    GroupName = table.Column<string>(type: "TEXT", nullable: false),
                    Subgroup = table.Column<int>(type: "INTEGER", nullable: true),
                    Active = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CourseGroupMembers", x => new { x.GuildId, x.GroupKey, x.UserId });
                });
            migrationBuilder.Sql(
                """
                INSERT OR IGNORE INTO CourseGroupMembers (GuildId, GroupKey, UserId, GroupName, Active)
                SELECT members.GuildId, 'name:' || groups.value, members.UserId, groups.value, members.Active
                FROM GuildMembers AS members
                JOIN CourseLinks AS courses ON courses.GuildId = members.GuildId
                JOIN json_each(members.GroupsJson) AS groups
                WHERE groups.type = 'text' AND trim(groups.value) <> ''
                """
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CourseGroupMembers");
        }
    }
}
