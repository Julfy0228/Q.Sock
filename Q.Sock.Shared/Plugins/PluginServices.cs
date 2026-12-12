using Q.Sock.Shared.Models;

namespace Q.Sock.Shared.Plugins;

public sealed record PluginChat(Guid Id, Guid? SpaceId, string Type);

public interface IPluginAccess
{
    Task<UserRole> GetUserRole(Guid userId);
    async Task<bool> IsAdmin(Guid userId) => await GetUserRole(userId) == UserRole.Admin;
    Task<bool> CanManageSpace(Guid spaceId, Guid userId, CancellationToken token = default);
    Task RequireAdmin(Guid userId);
    Task RequireChat(Guid chatId, Guid userId);
    Task RequireSpaceManagement(Guid spaceId, Guid userId);
    Task<PluginChat> RequireChatManagement(Guid chatId, Guid userId);
}

public interface IPluginMessenger
{
    Task NotifySpaceMembershipChanged(Guid spaceId, Guid[] affectedUsers);
    Task NotifyMessage(Guid chatId, NewChatMessageInfo message);
}

public interface IPluginCalls
{
    Task<CallInfo> StartWithRoomInvitations(Guid user, Guid roomId, IReadOnlySet<Guid> recipients);
}

// A host-specific request context is a generic parameter rather than a framework dependency.
public interface IPluginAuthentication<TRequestContext>
{
    Task CreateBrowserSessionAsync(TRequestContext context, Guid userId, string deviceId, string deviceName);
}
