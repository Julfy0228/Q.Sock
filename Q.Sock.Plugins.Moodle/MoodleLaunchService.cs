using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Entities;
using Q.Sock.Server.Services;

namespace Q.Sock.Server.Modules.Moodle;

internal sealed class MoodleLaunchService(
    MoodleDbContext db, MoodleOptions options, TimeProvider clock, MessengerService messenger,
    ILogger<MoodleLaunchService> logger)
{
    internal async Task<string> Issue(MoodleLaunch request, CancellationToken token)
    {
        MoodleValidation.CheckSite(request.SiteId, options);
        var courseId = MoodleValidation.Id(request.CourseId);
        var externalUserId = MoodleValidation.Id(request.UserId);
        var activityId = MoodleValidation.Id(request.ActivityId);
        var name = MoodleValidation.Name(request.ActivityName, 100);
        var now = clock.GetUtcNow().UtcDateTime;
        var code = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var course = await db.MoodleCourses.FindAsync([options.SiteId, courseId], token);
        var identity = await db.MoodleIdentities.FindAsync([options.SiteId, externalUserId], token);
        if (course is null || identity is null || !await HasEnrollment(course.SpaceId, identity.UserId, token))
            throw NoAccess();
        var (room, changed, created) = await EnsureRoom(course, activityId, name, token);
        if (!created && !await HasRoomAccess(room.Id, identity.UserId, token))
            throw NoAccess();

        await db.MoodleLaunchCodes.Where(entry => entry.ExpiresAtUtc <= now).ExecuteDeleteAsync(token);
        db.MoodleLaunchCodes.Add(new()
        {
            Hash = Hash(code),
            SpaceId = course.SpaceId,
            RoomId = room.Id,
            UserId = identity.UserId,
            ExpiresAtUtc = now.AddSeconds(60),
        });
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        if (changed)
        {
            try { await messenger.NotifySpaceMembershipChanged(course.SpaceId, Array.Empty<Guid>()); }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Комната {RoomId} сохранена без уведомления.", room.Id);
            }
        }
        return code;
    }

    internal async Task<(UserEntity User, Guid RoomId)> Redeem(string? code, CancellationToken token)
    {
        if (code is not { Length: 43 } ||
            !code.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_'))
            throw InvalidCode();
        var now = clock.GetUtcNow().UtcDateTime;
        var hash = Hash(code);
        var query = db.MoodleLaunchCodes.Where(entry => entry.Hash == hash && entry.ExpiresAtUtc > now);
        var launch = await query.AsNoTracking().SingleOrDefaultAsync(token);
        if (launch is null)
            throw InvalidCode();
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        if (await query.ExecuteDeleteAsync(token) != 1)
            throw InvalidCode();
        var hasAccess = await db.MoodleCourses.AnyAsync(course =>
            course.SiteId == options.SiteId && course.SpaceId == launch.SpaceId, token)
            && await HasEnrollment(launch.SpaceId, launch.UserId, token)
            && await HasRoomAccess(launch.RoomId, launch.UserId, token);
        await transaction.CommitAsync(token);
        if (!hasAccess)
            throw NoAccess();

        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(user =>
            user.Id == launch.UserId && !user.IsSuspended, token) ?? throw NoAccess();
        return (user, launch.RoomId);
    }

    private async Task<(ChatEntity Room, bool Changed, bool Created)> EnsureRoom(
        MoodleCourse course, string activityId, string name, CancellationToken token)
    {
        var mapping = await db.MoodleActivities.FindAsync([options.SiteId, course.ExternalId, activityId], token);
        if (mapping is null)
        {
            var space = (await db.Spaces.FindAsync([course.SpaceId], token))!;
            var discussion = NewChat(space, "channel", name);
            var room = NewChat(space, "room", name);
            room.DiscussionChannelId = discussion.Id;
            db.MoodleActivities.Add(new()
            {
                SiteId = options.SiteId,
                CourseId = course.ExternalId,
                ExternalId = activityId,
                RoomId = room.Id,
                DiscussionId = discussion.Id,
            });
            await AddParticipants(course.SpaceId, [room.Id, discussion.Id], token);
            return (room, true, true);
        }

        var existing = (await db.Chats.FindAsync([mapping.RoomId], token))!;
        var changed = existing.Name != name;
        existing.Name = name;
        if (existing.DiscussionChannelId is null)
        {
            var space = (await db.Spaces.FindAsync([course.SpaceId], token))!;
            var discussion = NewChat(space, "channel", name);
            existing.DiscussionChannelId = discussion.Id;
            mapping.DiscussionId = discussion.Id;
            await AddParticipants(course.SpaceId, [discussion.Id], token);
            changed = true;
        }
        else if (existing.DiscussionChannelId == mapping.DiscussionId &&
            await db.Chats.FindAsync([mapping.DiscussionId], token) is { } linked)
        {
            changed |= linked.Name != name;
            linked.Name = name;
        }
        return (existing, changed, false);
    }

    private ChatEntity NewChat(SpaceEntity space, string type, string name)
    {
        var chat = new ChatEntity { Id = Guid.NewGuid(), OwnerId = space.OwnerId, SpaceId = space.Id, Name = name, Type = type };
        db.Chats.Add(chat);
        return chat;
    }

    private async Task AddParticipants(Guid spaceId, Guid[] chatIds, CancellationToken token)
    {
        var members = await db.SpaceMembers.AsNoTracking().Where(member => member.SpaceId == spaceId && member.Active)
            .ToArrayAsync(token);
        foreach (var chatId in chatIds)
            db.ChatParticipants.AddRange(members.Select(member => new ChatParticipantEntity
            {
                ChatId = chatId,
                UserId = member.UserId,
                Role = member.Role,
            }));
    }

    private Task<bool> HasEnrollment(Guid spaceId, Guid userId, CancellationToken token) =>
        (from enrollment in db.MoodleEnrollments
         join member in db.SpaceMembers on
             new { enrollment.SpaceId, enrollment.UserId } equals new { member.SpaceId, member.UserId }
         join user in db.Users on member.UserId equals user.Id
         where enrollment.SpaceId == spaceId && enrollment.UserId == userId && member.Active && !user.IsSuspended
         select enrollment.UserId).AnyAsync(token);

    private Task<bool> HasRoomAccess(Guid roomId, Guid userId, CancellationToken token) =>
        db.ChatParticipants.AnyAsync(member => member.ChatId == roomId && member.UserId == userId && member.Active, token);

    private static string Hash(string code) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code)));
    private static ApiException InvalidCode() => new(410, "Ссылка для входа устарела. Откройте занятие в Moodle ещё раз.");
    private static ApiException NoAccess() => new(403, "В Moodle нет доступа к этому занятию.");
}
