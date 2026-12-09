using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Controllers;

[ApiController, Authorize, Route("api/calls")]
public sealed class CallsController(
    ChatDbContext db,
    CallService calls,
    IConfiguration config,
    CallPresence presence,
    LiveKitService media
) : ControllerBase
{
    [HttpGet]
    public async Task<object> List()
    {
        var uid = User.UserId();
        return (
            await db
                .Calls.Where(x =>
                    x.Status != "ended"
                    && db.ChatParticipants.Any(p =>
                        p.ChatId == x.ChatId && p.UserId == uid && p.Active
                    )
                )
                .OrderByDescending(x => x.CreatedAtUtc)
                .ToArrayAsync()
        ).Select(CallService.Dto);
    }

    [HttpGet("{id:guid}")]
    public async Task<CallInfo> Get(Guid id)
    {
        var call = CallService.Dto(await calls.Get(id, User.UserId()));
        var organizer = await db.Users.Where(user => user.Id == call.OrganizerId && !user.IsSuspended)
            .Select(user => new { Name = user.DisplayName == "" ? user.UserName : user.DisplayName, user.AvatarVersion })
            .SingleOrDefaultAsync();
        call.OrganizerName = organizer?.Name;
        call.OrganizerAvatarVersion = organizer?.AvatarVersion;
        return call;
    }

    [HttpPost]
    public Task<CallInfo> Start(CallRequest r) => calls.Start(User.UserId(), r);

    [HttpGet("{id:guid}/members")]
    public async Task<object> Members(Guid id)
    {
        await calls.Get(id, User.UserId());
        var ids = presence
            .Peers.Values.Where(peer => peer.CallId == id)
            .Select(peer => peer.UserId)
            .Distinct()
            .ToArray();
        return await db
            .CallParticipants.Where(member => member.CallId == id && ids.Contains(member.UserId))
            .Join(
                db.Users,
                member => member.UserId,
                user => user.Id,
                (member, user) =>
                    new CallMemberInfo
                    {
                        UserId = member.UserId,
                        AvatarVersion = user.AvatarVersion,
                        Name = user.DisplayName == "" ? user.UserName! : user.DisplayName,
                        Muted = member.Muted,
                        CanShare = member.CanShare,
                    }
            )
            .ToArrayAsync();
    }

    [HttpGet("rooms/presence")]
    public async Task<Dictionary<Guid, CallMemberInfo[]>> RoomPresence()
    {
        var playerIds = presence.Peers.Values.Select(peer => (peer.CallId, peer.UserId)).Distinct().ToArray();
        if (playerIds.Length == 0)
            return [];
        var userId = User.UserId();
        var callIds = playerIds.Select(peer => peer.CallId).Distinct().ToArray();
        var rooms = await db.Calls.AsNoTracking()
            .Where(call => callIds.Contains(call.Id) && call.Status == "live" &&
                db.Chats.Any(chat => chat.Id == call.ChatId && chat.Type == "room") &&
                db.ChatParticipants.Any(member => member.ChatId == call.ChatId && member.UserId == userId && member.Active))
            .ToDictionaryAsync(call => call.Id, call => call.ChatId);
        var ids = playerIds.Where(peer => rooms.ContainsKey(peer.CallId)).Select(peer => peer.UserId).Distinct().ToArray();
        var users = await db.Users.AsNoTracking().Where(user => ids.Contains(user.Id) && !user.IsSuspended)
            .ToDictionaryAsync(user => user.Id, user => new CallMemberInfo
            {
                UserId = user.Id,
                Name = user.DisplayName == "" ? user.UserName! : user.DisplayName,
                AvatarVersion = user.AvatarVersion,
            });
        return playerIds.Where(peer => rooms.ContainsKey(peer.CallId) && users.ContainsKey(peer.UserId))
            .GroupBy(peer => rooms[peer.CallId])
            .ToDictionary(room => room.Key, room => room.Select(peer => users[peer.UserId])
                .OrderBy(member => member.Name).ToArray());
    }

    [HttpPost("{id:guid}/end")]
    public async Task<IActionResult> End(Guid id)
    {
        await calls.End(id, User.UserId());
        return NoContent();
    }

    [HttpPost("{id:guid}/media-token")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> MediaToken(Guid id, CancellationToken token)
    {
        var userId = User.UserId();
        if (!Guid.TryParse(User.FindFirst("sid")?.Value, out var sessionId))
            return Unauthorized();

        var call = await calls.Get(id, userId);
        if (call.Status != "live")
            throw new ApiException(409, "Звонок завершён.");
        if (!presence.Peers.Values.Any(peer => peer.CallId == id && peer.UserId == userId
            && peer.SessionId == sessionId))
            throw new ApiException(403, "Сначала подключитесь к звонку.");

        var access = await db.ChatParticipants.AsNoTracking().SingleOrDefaultAsync(
            member => member.ChatId == call.ChatId && member.UserId == userId, token);
        var participant = await db.CallParticipants.AsNoTracking().SingleOrDefaultAsync(
            member => member.CallId == id && member.UserId == userId, token);
        if (access is not { Active: true, CanConnect: true } || participant is not { Removed: false })
            throw new ApiException(403, "Подключение к звонку запрещено.");

        var credentials = media.Join(id, userId, sessionId,
            participant.Muted || !access.CanSpeak, false, participant.CanShare && access.CanShare);
        return Ok(credentials);
    }

    [HttpPost("{id:guid}/members/{target:guid}/{operation}")]
    public async Task<IActionResult> Moderate(Guid id, Guid target, string operation)
    {
        await calls.Moderate(id, User.UserId(), target, operation);
        return NoContent();
    }

    [HttpGet("ice")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public object Ice()
    {
        var servers = config.GetSection("WebRtc:IceServers").Get<IceServerOptions[]>() ?? [];
        if (TurnCredentials.Create(config, User.UserId(), DateTimeOffset.UtcNow) is { } turn)
            servers = [.. servers, turn];
        return new
        {
            transport = media.Configured ? "livekit" : "p2p",
            iceServers = servers,
            mediaState = true,
            iceTransportPolicy = config.GetValue<bool>("WebRtc:Turn:RelayOnly") &&
                servers.Any(server => server.Urls.Any(url => url.StartsWith("turn:", StringComparison.OrdinalIgnoreCase) ||
                    url.StartsWith("turns:", StringComparison.OrdinalIgnoreCase))) ? "relay" : "all",
        };
    }
}
