#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Q.Sock.Shared.Models;

public sealed class Profile
{
    public Guid Id { get; set; }
    public string CustomStatus { get; set; } = "";
    public string AboutMe { get; set; } = "";
    public string UserName { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public Guid? AvatarVersion { get; set; }
    public Guid? BannerImageVersion { get; set; }
    public UserRole Role { get; set; }
    public bool IsAdmin => Role == UserRole.Admin;
}

public sealed class UserPresenceInfo
{
    public Guid UserId { get; set; }
    public bool IsOnline { get; set; }
    public DateTime? LastSeenUtc { get; set; }
}

public sealed record PresenceChangedInfo(Guid UserId, bool IsOnline, DateTime ChangedAtUtc);

public sealed record ChatTypingInfo(Guid ChatId, Guid UserId, DateTime ExpiresAtUtc);

public sealed record NewChatMessageInfo(
    Guid Id, Guid SenderId, string Sender, Guid? SpaceId, string Title, string Preview, ChatMessage Message);

public sealed class ChatAvatarMember
{
    public Guid UserId { get; set; }
    public string Name { get; set; } = "";
    public Guid? AvatarVersion { get; set; }
}

public sealed class ChatInfo
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string Type { get; set; } = "group";
    public Guid? SpaceId { get; set; }
    public Guid? DiscussionChannelId { get; set; }
    public bool CanModerateMessages { get; set; }
    public bool CanWrite { get; set; }
    public string Description { get; set; } = "";
    public string Icon { get; set; } = "";
    public int ChannelPosition { get; set; }
    public string Category { get; set; } = "";
    public Guid? DirectUserId { get; set; }
    public Guid? AvatarVersion { get; set; }
    public bool CanManage { get; set; }
    public bool IsMediaPreview { get; set; }
    public string LastMessagePreview { get; set; } = "";
    public DateTimeOffset? LastMessageAt { get; set; }
    public int UnreadCount { get; set; }
    public ChatAvatarMember[] AvatarMembers { get; set; } = [];
}

public sealed class SpaceInfo
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public Guid? AvatarVersion { get; set; }
    public string Name { get; set; } = "";
    public bool CanManage { get; set; }
    public bool CanManageMembers { get; set; }
    public bool CanManageAdministrativeRoles { get; set; }
    public bool CanDelete { get; set; }
}

public sealed class SpaceRoleInfo
{
    public Guid Id { get; set; }
    public bool CanAdminister { get; set; }
    public bool SeparateSection { get; set; }
    public string Name { get; set; } = "";
    public string? MentionId { get; set; }
    public string? Color { get; set; }
    public string? Section { get; set; }
    public int Position { get; set; }
}

public sealed class MemberInfo
{
    public Guid UserId { get; set; }
    public string CustomStatus { get; set; } = "";
    public UserRole ServerRole { get; set; }
    public bool IsServerAdmin => ServerRole == UserRole.Admin;
    public string UserName { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Role { get; set; } = "member";
    public Guid? AvatarVersion { get; set; }
    public SpaceRoleInfo[] Roles { get; set; } = [];
    public bool CanWrite { get; set; }
    public bool CanSpeak { get; set; }
    public bool CanConnect { get; set; }
    public bool CanShare { get; set; }
}

public sealed class FileInfoDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string ContentType { get; set; } = "";
    public string Kind { get; set; } = "file";
    public long Size { get; set; }
}

public sealed class ChatMessage
{
    public Guid Id { get; set; }
    public Guid? ClientOperationId { get; set; }
    public Guid ChatId { get; set; }
    public Guid SenderId { get; set; }
    public string SenderName { get; set; } = "";
    public string? SenderRoleColor { get; set; }
    public Guid? AvatarVersion { get; set; }
    public string Text { get; set; } = "";
    public DateTime SentAtUtc { get; set; }
    public DateTime? EditedAtUtc { get; set; }
    public FileInfoDto[] Attachments { get; set; } = [];
    public bool IsSystem { get; set; }
    public DateTime? PinnedAtUtc { get; set; }
    public string? ForwardedFrom { get; set; }
    public MessageReplyInfo? ReplyTo { get; set; }
    public int ReadCount { get; set; }
}

public class ChatDetailsRequest
{
    [StringLength(200)]
    public string Description { get; set; } = "";

    [StringLength(16)]
    public string Icon { get; set; } = "";

    [StringLength(60)]
    public string Category { get; set; } = "";
}

public sealed record MessageReplyInfo(Guid Id, string? SenderName, string? Preview);

public sealed record DeleteMessagesRequest([Required, MinLength(1), MaxLength(200)] Guid[] MessageIds);
public sealed record PinMessagesRequest([Required, MinLength(1), MaxLength(200)] Guid[] MessageIds, bool Pin);
public sealed record PinMessagesResult(Guid[] PinnedIds, DateTime? PinnedAtUtc);

public sealed record ForwardMessageRequest(Guid ChatId, Guid ClientOperationId);

public sealed record MessagePage(ChatMessage[] Items, Guid? Previous, Guid? Next);

public sealed class MessageSearch
{
    public Guid? ChatId { get; set; }
    public Guid? SpaceId { get; set; }
    public Guid? AuthorId { get; set; }
    [StringLength(200)]
    public string? Text { get; set; }
    [StringLength(256)]
    public string? Mention { get; set; }
    [StringLength(20)]
    public string? Has { get; set; }
    public DateTimeOffset? After { get; set; }
    public DateTimeOffset? Before { get; set; }
    public bool Oldest { get; set; }
    public int Offset { get; set; }
}

public sealed class CreateChat : ChatDetailsRequest
{
    public string Name { get; set; } = "";
    public string Type { get; set; } = "group";
    public Guid? SpaceId { get; set; }
    public Guid? DiscussionChannelId { get; set; }
    public Guid[] UserIds { get; set; } = [];
}

public sealed class RoomDiscussionRequest
{
    public Guid? DiscussionChannelId { get; set; }
}

public sealed class CallMemberInfo
{
    public Guid UserId { get; set; }
    public string Name { get; set; } = "";
    public Guid? AvatarVersion { get; set; }
    public bool Muted { get; set; }
    public bool Deafened { get; set; }
    public bool MicrophoneLocked { get; set; }
    public bool SoundLocked { get; set; }
    public bool Camera { get; set; }
    public bool Sharing { get; set; }
    public bool CanShare { get; set; }
}

public sealed class NamedRequest
{
    public string Name { get; set; } = "";
}

public sealed class SendMessageRequest
{
    public string Text { get; set; } = "";
    public Guid ClientOperationId { get; set; }
    public Guid[] AttachmentIds { get; set; } = [];
    public Guid? ReplyToMessageId { get; set; }
}

public sealed class MemberUpdate
{
    public string Role { get; set; } = "member";
    public bool CanWrite { get; set; } = true;
    public bool CanSpeak { get; set; } = true;
    public bool CanConnect { get; set; } = true;
    public bool CanShare { get; set; } = true;
}

public sealed class CallRequest
{
    public Guid ChatId { get; set; }
    public Guid[] RingUserIds { get; set; } = [];
    public Guid[] ExcludedUserIds { get; set; } = [];
    public bool RingAll { get; set; } = true;
}

public sealed class CallInfo
{
    public Guid Id { get; set; }
    public Guid ChatId { get; set; }
    public string Title { get; set; } = "";
    public Guid OrganizerId { get; set; }
    public string? OrganizerName { get; set; }
    public Guid? OrganizerAvatarVersion { get; set; }
    public string Status { get; set; } = "live";
}

public enum RegistrationMode
{
    Closed = 0,
    Open = 1,
    InviteOnly = 2,
}

public sealed class ServerPolicy
{
    private RegistrationMode? registrationMode;
    private bool legacyAllowRegistration = true;

    // Legacy persisted policies and older clients remain readable.
    // An explicit mode wins regardless of JSON property order.
    public RegistrationMode RegistrationMode
    {
        get => registrationMode ?? (legacyAllowRegistration
            ? RegistrationMode.Open : RegistrationMode.Closed);
        set => registrationMode = value;
    }

    public bool AllowRegistration
    {
        get => RegistrationMode == RegistrationMode.Open;
        set => legacyAllowRegistration = value;
    }

    public int MaxUploadMb { get; set; } = 25;
}

public sealed class ServerInfo
{
    public string Name { get; set; } = "Q.Sock";
    public string LoginHint { get; set; } = "Логин и пароль этого сервера";
    public ServerPolicy Policy { get; set; } = new();
}

public sealed record CallJoinInfo(string Url, string Token)
{
    public bool CanModerateAudio { get; init; }
}
