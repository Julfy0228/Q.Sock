using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Entities;

namespace Q.Sock.Server.Modules.Moodle;

internal sealed partial class MoodleDbContext
{
    internal DbSet<MoodleGroupMember> MoodleGroupMembers => Set<MoodleGroupMember>();
    internal DbSet<MoodleLesson> MoodleLessons => Set<MoodleLesson>();
    internal DbSet<MoodleStudentPolicy> MoodleStudentPolicies => Set<MoodleStudentPolicy>();

    static partial void ConfigureCourseFeatures(ModelBuilder builder)
    {
        builder.Entity<MoodleGroupMember>(entity =>
        {
            entity.HasKey(member => new { member.SpaceId, member.GroupId, member.UserId });
            entity.HasOne<MoodleEnrollment>().WithMany().HasForeignKey(member =>
                new { member.SpaceId, member.UserId }).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<MoodleLesson>(entity =>
        {
            entity.HasKey(lesson => lesson.Id);
            entity.HasIndex(lesson => new { lesson.RoomId, lesson.StartsAtUtc });
            entity.HasIndex(lesson => new { lesson.ReminderSent, lesson.StartsAtUtc });
            entity.HasOne<ChatEntity>().WithMany().HasForeignKey(lesson => lesson.RoomId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<UserEntity>().WithMany().HasForeignKey(lesson => lesson.OrganizerId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<MoodleStudentPolicy>().HasKey(policy => policy.SiteId);
    }
}

internal sealed class MoodleGroupMember
{
    public Guid SpaceId { get; set; }
    public string GroupId { get; set; } = "";
    public string GroupName { get; set; } = "";
    public Guid UserId { get; set; }
    public int? Subgroup { get; set; }
}

internal sealed class MoodleLesson
{
    public Guid Id { get; set; }
    public Guid RoomId { get; set; }
    public Guid OrganizerId { get; set; }
    public string Title { get; set; } = "";
    public DateTime StartsAtUtc { get; set; }
    public int DurationMinutes { get; set; }
    public string? ContactEmail { get; set; }
    public string Materials { get; set; } = "[]";
    public bool Reminder { get; set; }
    public bool ReminderSent { get; set; }
}

internal sealed class MoodleStudentPolicy
{
    public string SiteId { get; set; } = "";
    public bool AllowSpaceCreation { get; set; } = true;
}
