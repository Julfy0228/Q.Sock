using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Q.Sock.Server.Modules.Moodle.Migrations
{
    /// <inheritdoc />
    [DbContext(typeof(MoodleDbContext))]
    [Migration("20261207184507_MoodleIntegration")]
    public sealed class MoodleIntegration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MoodleCourses",
                columns: table => new
                {
                    SiteId = table.Column<string>(type: "TEXT", nullable: false),
                    ExternalId = table.Column<string>(type: "TEXT", nullable: false),
                    SpaceId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MoodleCourses", x => new { x.SiteId, x.ExternalId });
                    table.ForeignKey(
                        name: "FK_MoodleCourses_Spaces_SpaceId",
                        column: x => x.SpaceId,
                        principalTable: "Spaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MoodleEnrollments",
                columns: table => new
                {
                    SpaceId = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MoodleEnrollments", x => new { x.SpaceId, x.UserId });
                    table.ForeignKey(
                        name: "FK_MoodleEnrollments_SpaceMembers_SpaceId_UserId",
                        columns: x => new { x.SpaceId, x.UserId },
                        principalTable: "SpaceMembers",
                        principalColumns: new[] { "SpaceId", "UserId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MoodleIdentities",
                columns: table => new
                {
                    SiteId = table.Column<string>(type: "TEXT", nullable: false),
                    ExternalId = table.Column<string>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MoodleIdentities", x => new { x.SiteId, x.ExternalId });
                    table.ForeignKey(
                        name: "FK_MoodleIdentities_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MoodleLaunchCodes",
                columns: table => new
                {
                    Hash = table.Column<string>(type: "TEXT", nullable: false),
                    SpaceId = table.Column<Guid>(type: "TEXT", nullable: false),
                    RoomId = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MoodleLaunchCodes", x => x.Hash);
                    table.ForeignKey(
                        name: "FK_MoodleLaunchCodes_Chats_RoomId",
                        column: x => x.RoomId,
                        principalTable: "Chats",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MoodleLaunchCodes_SpaceMembers_SpaceId_UserId",
                        columns: x => new { x.SpaceId, x.UserId },
                        principalTable: "SpaceMembers",
                        principalColumns: new[] { "SpaceId", "UserId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MoodleRequestNonces",
                columns: table => new
                {
                    Nonce = table.Column<string>(type: "TEXT", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MoodleRequestNonces", x => x.Nonce);
                });

            migrationBuilder.CreateTable(
                name: "MoodleActivities",
                columns: table => new
                {
                    SiteId = table.Column<string>(type: "TEXT", nullable: false),
                    CourseId = table.Column<string>(type: "TEXT", nullable: false),
                    ExternalId = table.Column<string>(type: "TEXT", nullable: false),
                    RoomId = table.Column<Guid>(type: "TEXT", nullable: false),
                    DiscussionId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MoodleActivities", x => new { x.SiteId, x.CourseId, x.ExternalId });
                    table.ForeignKey(
                        name: "FK_MoodleActivities_Chats_RoomId",
                        column: x => x.RoomId,
                        principalTable: "Chats",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MoodleActivities_MoodleCourses_SiteId_CourseId",
                        columns: x => new { x.SiteId, x.CourseId },
                        principalTable: "MoodleCourses",
                        principalColumns: new[] { "SiteId", "ExternalId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MoodleActivities_RoomId",
                table: "MoodleActivities",
                column: "RoomId");

            migrationBuilder.CreateIndex(
                name: "IX_MoodleCourses_SpaceId",
                table: "MoodleCourses",
                column: "SpaceId");

            migrationBuilder.CreateIndex(
                name: "IX_MoodleIdentities_UserId",
                table: "MoodleIdentities",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_MoodleLaunchCodes_ExpiresAtUtc",
                table: "MoodleLaunchCodes",
                column: "ExpiresAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_MoodleLaunchCodes_RoomId",
                table: "MoodleLaunchCodes",
                column: "RoomId");

            migrationBuilder.CreateIndex(
                name: "IX_MoodleLaunchCodes_SpaceId_UserId",
                table: "MoodleLaunchCodes",
                columns: new[] { "SpaceId", "UserId" });

            migrationBuilder.CreateIndex(
                name: "IX_MoodleRequestNonces_ExpiresAtUtc",
                table: "MoodleRequestNonces",
                column: "ExpiresAtUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MoodleActivities");

            migrationBuilder.DropTable(
                name: "MoodleEnrollments");

            migrationBuilder.DropTable(
                name: "MoodleIdentities");

            migrationBuilder.DropTable(
                name: "MoodleLaunchCodes");

            migrationBuilder.DropTable(
                name: "MoodleRequestNonces");

            migrationBuilder.DropTable(
                name: "MoodleCourses");
        }
    }
}
