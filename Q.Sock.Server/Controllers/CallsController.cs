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
    CallPresence presence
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
        var call = await calls.Get(id, User.UserId());
        var ids = presence.Rooms.GetValueOrDefault(id) ?? [];
        var members = await db
            .CallParticipants.Where(member => member.CallId == id && !member.Removed && ids.Contains(member.UserId))
            .Join(db.ChatParticipants.Where(member => member.ChatId == call.ChatId
                    && member.Active && member.CanConnect),
                callMember => callMember.UserId,
                chatMember => chatMember.UserId,
                (callMember, chatMember) => new
                {
                    callMember.UserId,
                    MicrophoneLocked = callMember.Muted || callMember.Deafened || !chatMember.CanSpeak,
                    SoundLocked = callMember.Deafened,
                    CanShare = callMember.CanShare && chatMember.CanShare,
                })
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
                        MicrophoneLocked = member.MicrophoneLocked,
                        SoundLocked = member.SoundLocked,
                        CanShare = member.CanShare,
                    }
            )
            .ToArrayAsync();
        return members.Select(member => WithMedia(member, id));
    }

    [HttpGet("rooms/presence")]
    public async Task<Dictionary<Guid, CallMemberInfo[]>> RoomPresence()
    {
        var playerIds = presence.Rooms.SelectMany(room => room.Value.Select(user => (CallId: room.Key, UserId: user))).ToArray();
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
            .ToDictionary(room => room.Key, room => room.Select(peer => WithMedia(users[peer.UserId], peer.CallId))
                .OrderBy(member => member.Name).ToArray());
    }

    private CallMemberInfo WithMedia(CallMemberInfo member, Guid callId)
    {
        var state = presence.Media.GetValueOrDefault((callId, member.UserId));
        return new CallMemberInfo
        {
            UserId = member.UserId,
            Name = member.Name,
            AvatarVersion = member.AvatarVersion,
            CanShare = member.CanShare,
            Muted = member.MicrophoneLocked || state?.Muted == true,
            Deafened = member.SoundLocked || state?.Deafened == true,
            MicrophoneLocked = member.MicrophoneLocked || state?.MicrophoneLocked == true,
            SoundLocked = member.SoundLocked || state?.SoundLocked == true,
            Camera = state?.Camera == true,
            Sharing = state?.Sharing == true,
        };
    }

    [HttpPost("{id:guid}/end")]
    public async Task<IActionResult> End(Guid id)
    {
        await calls.End(id, User.UserId());
        return NoContent();
    }

    [HttpPost("{id:guid}/members/{target:guid}/{operation}")]
    public async Task<IActionResult> Moderate(Guid id, Guid target, string operation)
    {
        await calls.Moderate(id, User.UserId(), target, operation);
        return NoContent();
    }

    [HttpPost("{id:guid}/join")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public Task<CallJoinInfo> Join(Guid id, CancellationToken token) => calls.Join(id, User, token);

    [HttpPost("{id:guid}/leave")]
    public async Task<IActionResult> Leave(Guid id, CancellationToken token)
    {
        await calls.Leave(id, User, token);
        return NoContent();
    }
}
