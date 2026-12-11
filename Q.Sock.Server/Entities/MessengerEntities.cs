namespace Q.Sock.Server.Entities;

public sealed class SpaceEntity
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public string Name { get; set; } = "";
    public Guid? AvatarVersion { get; set; }
    public byte[]? AvatarData { get; set; }
}

public sealed class SpaceMemberEntity
{
    public Guid SpaceId { get; set; }
    public Guid UserId { get; set; }
    public string Role { get; set; } = "member";
    public bool Active { get; set; } = true;
}

public sealed class ChatEntity
{
    public Guid Id { get; set; }
    public Guid? SpaceId { get; set; }
    public Guid OwnerId { get; set; }
    public string Name { get; set; } = "";
    public string Type { get; set; } = "group";
    public Guid? DiscussionChannelId { get; set; }
    public string Description { get; set; } = "";
    public int ChannelPosition { get; set; }
    public string Category { get; set; } = "";
    public string Icon { get; set; } = "";
    public string? DirectKey { get; set; }
}

public sealed class ChatParticipantEntity
{
    public Guid ChatId { get; set; }
    public Guid UserId { get; set; }
    public string Role { get; set; } = "member";
    public bool CanWrite { get; set; } = true;
    public bool CanSpeak { get; set; } = true;
    public bool CanConnect { get; set; } = true;
    public bool CanShare { get; set; } = true;
    public bool Active { get; set; } = true;
}

public sealed class AttachmentEntity
{
    public Guid Id { get; set; }
    public Guid ChatId { get; set; }
    public Guid UploadedBy { get; set; }
    public Guid? MessageId { get; set; }
    public string Name { get; set; } = "";
    public string ContentType { get; set; } = "application/octet-stream";
    public string Kind { get; set; } = "file";
    public string StorageKey { get; set; } = "";
    public long Size { get; set; }
}

public sealed class MessageReceiptEntity
{
    public Guid MessageId { get; set; }
    public Guid UserId { get; set; }
    public DateTime ReadAtUtc { get; set; }
}

public sealed class CallEntity
{
    public Guid Id { get; set; }
    public Guid ChatId { get; set; }
    public Guid OrganizerId { get; set; }
    public string Title { get; set; } = "";
    public string Status { get; set; } = "live";
    public DateTime LastJoinIssuedAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class CallParticipantEntity
{
    public Guid CallId { get; set; }
    public Guid UserId { get; set; }
    public bool Removed { get; set; }
    public bool Muted { get; set; }
    public bool Deafened { get; set; }
    public bool CanShare { get; set; } = true;
}

public sealed class AuditEntity
{
    public long Id { get; set; }
    public Guid? ActorId { get; set; }
    public string Action { get; set; } = "";
    public string Target { get; set; } = "";
    public DateTime AtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class SettingEntity
{
    public string Id { get; set; } = "";
    public string Json { get; set; } = "{}";
}
