namespace Q.Sock.Server.Modules.Moodle;

internal sealed class MoodleIdentity
{
    public string SiteId { get; set; } = "";
    public string ExternalId { get; set; } = "";
    public Guid UserId { get; set; }
}

internal sealed class MoodleCourse
{
    public string SiteId { get; set; } = "";
    public string ExternalId { get; set; } = "";
    public Guid SpaceId { get; set; }
}

internal sealed class MoodleEnrollment
{
    public Guid SpaceId { get; set; }
    public Guid UserId { get; set; }
}

internal sealed class MoodleActivity
{
    public string SiteId { get; set; } = "";
    public string CourseId { get; set; } = "";
    public string ExternalId { get; set; } = "";
    public Guid RoomId { get; set; }
    public Guid DiscussionId { get; set; }
}

internal sealed class MoodleRequestNonce
{
    public string Nonce { get; set; } = "";
    public DateTime ExpiresAtUtc { get; set; }
}

internal sealed class MoodleLaunchCode
{
    public string Hash { get; set; } = "";
    public Guid SpaceId { get; set; }
    public Guid RoomId { get; set; }
    public Guid UserId { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
}
