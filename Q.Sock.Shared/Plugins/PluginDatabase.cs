using System.Data.Common;
using Q.Sock.Shared.Models;

namespace Q.Sock.Shared.Plugins;

/// <summary>Trusted server plugins can share the host database connection.
/// The host owns the connection; plugins must not dispose it.
/// Row contracts below describe the supported relational projection, not the complete server model.</summary>
public interface IPluginDatabase
{
    DbConnection Connection { get; }
}

public sealed class PluginUserRow
{
    public Guid Id { get; set; }
    public string UserName { get; set; } = "";
    public string? NormalizedUserName { get; set; }
    public string DisplayName { get; set; } = "";
    public string CustomStatus { get; set; } = "";
    public string UniversityLogin { get; set; } = "";
    public string? SecurityStamp { get; set; }
    public string? ConcurrencyStamp { get; set; } = Guid.NewGuid().ToString();
    public DateTime? RegisteredAtUtc { get; set; } = DateTime.UtcNow;
    public UserRole Role { get; set; }
    public bool IsSuspended { get; set; }
    public int AccessFailedCount { get; set; }
    public bool EmailConfirmed { get; set; }
    public bool PhoneNumberConfirmed { get; set; }
    public bool TwoFactorEnabled { get; set; }
    public bool LockoutEnabled { get; set; }
}

public sealed class PluginSpaceRow
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public string Name { get; set; } = "";
}

public sealed class PluginSpaceMemberRow
{
    public Guid SpaceId { get; set; }
    public Guid UserId { get; set; }
    public string Role { get; set; } = "member";
    public bool Active { get; set; } = true;
}

public sealed class PluginChatRow
{
    public Guid Id { get; set; }
    public Guid? SpaceId { get; set; }
    public Guid OwnerId { get; set; }
    public string Name { get; set; } = "";
    public string Type { get; set; } = "group";
    public Guid? DiscussionChannelId { get; set; }
    public string? DirectKey { get; set; }
    public string Description { get; set; } = "";
    public string Category { get; set; } = "";
    public string Icon { get; set; } = "";
    public int ChannelPosition { get; set; }
}

public sealed class PluginChatParticipantRow
{
    public Guid ChatId { get; set; }
    public Guid UserId { get; set; }
    public string Role { get; set; } = "member";
    public bool Active { get; set; } = true;
    public bool CanWrite { get; set; } = true;
    public bool CanSpeak { get; set; } = true;
    public bool CanConnect { get; set; } = true;
    public bool CanShare { get; set; } = true;
}

public sealed class PluginMessageRow
{
    public Guid Id { get; set; }
    public Guid SenderId { get; set; }
    public Guid? ChatId { get; set; }
    public string Text { get; set; } = "";
    public DateTimeOffset SentAt { get; set; }
    public bool IsSystem { get; set; }
}

public sealed class PluginAuditRow
{
    public long Id { get; set; }
    public Guid? ActorId { get; set; }
    public string Action { get; set; } = "";
    public string Target { get; set; } = "";
    public DateTime AtUtc { get; set; } = DateTime.UtcNow;
}
