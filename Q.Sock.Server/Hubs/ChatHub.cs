using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Hubs;

[Authorize]
public sealed class ChatHub(MessengerService messenger, UserPresence presence,
    IDbContextFactory<ChatDbContext> factory) : Hub
{
    public override async Task OnConnectedAsync()
    {
        if (Guid.TryParse(Context.User?.FindFirst("sid")?.Value, out var sid))
            await Groups.AddToGroupAsync(Context.ConnectionId, SessionGroup(sid));
        var change = presence.Connect(Context.ConnectionId, Context.User!.UserId());
        if (change is not null)
            await messenger.NotifyPresence(change);
        await base.OnConnectedAsync();
    }

    public Task<Guid> SendChatMessage(Guid chatId, SendMessageRequest request) =>
        messenger.Send(chatId, Context.User!.UserId(), request);

    public Task SetTyping(Guid chatId) => messenger.Typing(chatId, Context.User!.UserId());

    public override async Task OnDisconnectedAsync(Exception? e)
    {
        var change = presence.Disconnect(Context.ConnectionId);
        if (Guid.TryParse(Context.User?.FindFirst("sid")?.Value, out var sid))
        {
            await using var db = await factory.CreateDbContextAsync();
            var now = DateTime.UtcNow;
            await db.DeviceSessions.Where(session => session.Id == sid && session.LastActivityAtUtc < now)
                .ExecuteUpdateAsync(setters => setters.SetProperty(session => session.LastActivityAtUtc, now));
        }
        if (change is not null)
            await messenger.NotifyPresence(change);
        await base.OnDisconnectedAsync(e);
    }

    public static string SessionGroup(Guid id) => $"session:{id}";
}

public sealed class ActiveSessionHubFilter(IDbContextFactory<ChatDbContext> factory) : IHubFilter
{
    public async ValueTask<object?> InvokeMethodAsync(
        HubInvocationContext context,
        Func<HubInvocationContext, ValueTask<object?>> next
    )
    {
        await using var db = await factory.CreateDbContextAsync();
        var uid = context.Context.User!.UserId();
        if (
            !Guid.TryParse(context.Context.User?.FindFirst("sid")?.Value, out var sid)
            || !await db.DeviceSessions.AnyAsync(x =>
                x.Id == sid
                && x.UserId == uid
                && x.RevokedAtUtc == null
                && x.ExpiresAtUtc > DateTime.UtcNow
            )
            || !await db.Users.AnyAsync(x => x.Id == uid && !x.IsSuspended)
        )
        {
            context.Context.Abort();
            throw new HubException("Сессия завершена.");
        }
        try
        {
            return await next(context);
        }
        catch (ApiException e)
        {
            throw new HubException(e.Message);
        }
    }
}
