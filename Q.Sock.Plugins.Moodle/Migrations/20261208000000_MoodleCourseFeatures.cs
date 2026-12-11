using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Q.Sock.Server.Modules.Moodle.Migrations;

[DbContext(typeof(MoodleDbContext))]
[Migration("20261208000000_MoodleCourseFeatures")]
public sealed class MoodleCourseFeatures : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
        migration.CreateTable("MoodleGroupMembers", table => new
        {
            SpaceId = table.Column<Guid>(type: "TEXT", nullable: false),
            GroupId = table.Column<string>(type: "TEXT", nullable: false),
            UserId = table.Column<Guid>(type: "TEXT", nullable: false),
            GroupName = table.Column<string>(type: "TEXT", nullable: false),
            Subgroup = table.Column<int>(type: "INTEGER", nullable: true),
        }, constraints: table =>
        {
            table.PrimaryKey("PK_MoodleGroupMembers", row => new { row.SpaceId, row.GroupId, row.UserId });
            table.ForeignKey("FK_MoodleGroupMembers_MoodleEnrollments_SpaceId_UserId",
                row => new { row.SpaceId, row.UserId }, "MoodleEnrollments", new[] { "SpaceId", "UserId" },
                onDelete: ReferentialAction.Cascade);
        });
        migration.CreateIndex("IX_MoodleGroupMembers_SpaceId_UserId", "MoodleGroupMembers", new[] { "SpaceId", "UserId" });

        migration.CreateTable("MoodleLessons", table => new
        {
            Id = table.Column<Guid>(type: "TEXT", nullable: false),
            RoomId = table.Column<Guid>(type: "TEXT", nullable: false),
            OrganizerId = table.Column<Guid>(type: "TEXT", nullable: false),
            Title = table.Column<string>(type: "TEXT", nullable: false),
            StartsAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
            DurationMinutes = table.Column<int>(type: "INTEGER", nullable: false),
            ContactEmail = table.Column<string>(type: "TEXT", nullable: true),
            Materials = table.Column<string>(type: "TEXT", nullable: false),
            Reminder = table.Column<bool>(type: "INTEGER", nullable: false),
            ReminderSent = table.Column<bool>(type: "INTEGER", nullable: false),
        }, constraints: table =>
        {
            table.PrimaryKey("PK_MoodleLessons", row => row.Id);
            table.ForeignKey("FK_MoodleLessons_Chats_RoomId", row => row.RoomId, "Chats", "Id",
                onDelete: ReferentialAction.Cascade);
            table.ForeignKey("FK_MoodleLessons_AspNetUsers_OrganizerId", row => row.OrganizerId, "AspNetUsers", "Id",
                onDelete: ReferentialAction.Cascade);
        });
        migration.CreateIndex("IX_MoodleLessons_OrganizerId", "MoodleLessons", "OrganizerId");
        migration.CreateIndex("IX_MoodleLessons_ReminderSent_StartsAtUtc", "MoodleLessons", new[] { "ReminderSent", "StartsAtUtc" });
        migration.CreateIndex("IX_MoodleLessons_RoomId_StartsAtUtc", "MoodleLessons", new[] { "RoomId", "StartsAtUtc" });

        migration.CreateTable("MoodleStudentPolicies", table => new
        {
            SiteId = table.Column<string>(type: "TEXT", nullable: false),
            AllowSpaceCreation = table.Column<bool>(type: "INTEGER", nullable: false),
        }, constraints: table => table.PrimaryKey("PK_MoodleStudentPolicies", row => row.SiteId));
    }

    protected override void Down(MigrationBuilder migration)
    {
        migration.DropTable("MoodleGroupMembers");
        migration.DropTable("MoodleLessons");
        migration.DropTable("MoodleStudentPolicies");
    }
}
