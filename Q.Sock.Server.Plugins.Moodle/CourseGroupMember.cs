namespace Q.Sock.Server.Plugins.Moodle;

public sealed class CourseGroupMember
{
    public Guid GuildId { get; set; }
    public string GroupKey { get; set; } = "";
    public Guid UserId { get; set; }
    public string GroupName { get; set; } = "";
    public int? Subgroup { get; set; }
    public bool Active { get; set; }
}

public sealed record MoodleGroup(long Id, string Name);
