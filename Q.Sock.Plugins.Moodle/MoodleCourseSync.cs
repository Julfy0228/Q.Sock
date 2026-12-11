using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Entities;
using Q.Sock.Server.Services;

namespace Q.Sock.Server.Modules.Moodle;

internal sealed class MoodleCourseSync(
    MoodleDbContext db,
    MoodleOptions options,
    MessengerService messenger,
    ILogger<MoodleCourseSync> logger)
{
    internal async Task Sync(MoodleSync request, CancellationToken token)
    {
        MoodleValidation.CheckSite(request.SiteId, options);
        var courseId = MoodleValidation.Id(request.CourseId);
        var name = MoodleValidation.Name(request.Name, 100);
        var members = ValidateMembers(request.Members);

        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var mapping = await db.MoodleCourses.FindAsync([options.SiteId, courseId], token);
        // A course with no activities is sent as an empty enrollment list.
        if (mapping is null && members.Count == 0)
            return;

        var changed = new HashSet<Guid>();
        SpaceEntity space;
        ChatEntity[] chats;
        if (mapping is null)
        {
            var principal = await db.MoodleIdentities.FindAsync([options.SiteId, "0"], token);
            var ownerId = principal?.UserId ?? CreateIdentity("0", null, "Moodle", suspended: true);
            space = new() { Id = Guid.NewGuid(), OwnerId = ownerId, Name = name };
            db.Spaces.Add(space);
            db.MoodleCourses.Add(new() { SiteId = options.SiteId, ExternalId = courseId, SpaceId = space.Id });
            chats = [new() { Id = Guid.NewGuid(), SpaceId = space.Id, OwnerId = ownerId, Name = "Общий", Type = "channel" }];
            db.Chats.AddRange(chats);
        }
        else
        {
            space = (await db.Spaces.FindAsync([mapping.SpaceId], token))!;
            if (space.Name != name)
            {
                space.Name = name;
                await db.SpaceMembers.Where(member => member.SpaceId == space.Id && member.Active)
                    .Select(member => member.UserId).ForEachAsync(id => changed.Add(id), token);
            }
            chats = await db.Chats.Where(chat => chat.SpaceId == space.Id).ToArrayAsync(token);
        }

        var desired = await ResolveIdentities(members, token);
        await ReconcileEnrollment(space.Id, chats, desired, changed, token);
        await db.SaveChangesAsync(token);
        await MoodleFeatureService.SyncGroups(db, options.SiteId, space.Id, request.Groups, token);
        await transaction.CommitAsync(token);
        if (changed.Count > 0)
        {
            try { await messenger.NotifySpaceMembershipChanged(space.Id, changed.ToArray()); }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Синхронизация пространства {SpaceId} завершена без уведомления.", space.Id);
            }
        }
    }

    private async Task<Dictionary<Guid, string>> ResolveIdentities(Dictionary<string, MoodleMember> members,
        CancellationToken token)
    {
        var externalIds = members.Keys.ToArray();
        var identities = await db.MoodleIdentities.AsNoTracking().Where(identity =>
            identity.SiteId == options.SiteId && externalIds.Contains(identity.ExternalId))
            .ToDictionaryAsync(identity => identity.ExternalId, identity => identity.UserId, token);
        var newLogins = members.Where(pair => !identities.ContainsKey(pair.Key))
            .Select(pair => ValidLogin(pair.Value.Login)).Where(login => login != null)
            .Select(login => login!.ToUpperInvariant()).Distinct().ToArray();
        var usedLogins = (await db.Users.Where(user => user.NormalizedUserName != null
                && newLogins.Contains(user.NormalizedUserName))
            .Select(user => user.NormalizedUserName!).ToArrayAsync(token)).ToHashSet(StringComparer.Ordinal);

        var result = new Dictionary<Guid, string>();
        foreach (var (externalId, member) in members)
        {
            if (!identities.TryGetValue(externalId, out var userId))
            {
                var login = ValidLogin(member.Login);
                if (login != null && !usedLogins.Add(login.ToUpperInvariant()))
                    login = null;
                var displayName = MoodleValidation.TrimTo(member.DisplayName, 32);
                userId = CreateIdentity(externalId, login, displayName);
            }
            result.Add(userId, member.Role == "teacher" ? "moderator" : "member");
        }
        return result;
    }

    private Guid CreateIdentity(string externalId, string? login, string displayName, bool suspended = false)
    {
        var id = Guid.NewGuid();
        login ??= ("moodle" + id.ToString("N"))[..32];
        db.Users.Add(new()
        {
            Id = id,
            UserName = login,
            NormalizedUserName = login.ToUpperInvariant(),
            DisplayName = displayName.Length > 0 ? displayName : login,
            SecurityStamp = Guid.NewGuid().ToString("N"),
            IsSuspended = suspended,
        });
        db.MoodleIdentities.Add(new() { SiteId = options.SiteId, ExternalId = externalId, UserId = id });
        return id;
    }

    private async Task ReconcileEnrollment(Guid spaceId, ChatEntity[] chats, Dictionary<Guid, string> desired,
        HashSet<Guid> changed, CancellationToken token)
    {
        var previous = await db.MoodleEnrollments.Where(row => row.SpaceId == spaceId)
            .ToDictionaryAsync(row => row.UserId, token);
        var affected = desired.Keys.Concat(previous.Keys).Distinct().ToArray();
        var members = await db.SpaceMembers.Where(member => member.SpaceId == spaceId && affected.Contains(member.UserId))
            .ToDictionaryAsync(member => member.UserId, token);
        var chatIds = chats.Select(chat => chat.Id).ToArray();
        var participants = await db.ChatParticipants.Where(participant =>
            chatIds.Contains(participant.ChatId) && affected.Contains(participant.UserId))
            .ToDictionaryAsync(participant => (participant.ChatId, participant.UserId), token);

        foreach (var userId in affected)
        {
            var tracked = previous.TryGetValue(userId, out var enrollment);
            var enrolled = desired.TryGetValue(userId, out var role);
            role ??= "member";
            if (enrolled && !tracked)
                db.MoodleEnrollments.Add(new() { SpaceId = spaceId, UserId = userId });
            if (!enrolled && tracked)
                db.MoodleEnrollments.Remove(enrollment!);

            if (!members.TryGetValue(userId, out var member))
            {
                member = new() { SpaceId = spaceId, UserId = userId, Active = false };
                db.SpaceMembers.Add(member);
            }
            // A repeated snapshot does not undo a moderator's removal within Q.Sock.
            var active = enrolled && (!tracked || member.Active);
            if (member.Active != active || member.Role != role || tracked != enrolled)
                changed.Add(userId);
            member.Active = active;
            member.Role = role;

            foreach (var chat in chats)
            {
                if (!participants.TryGetValue((chat.Id, userId), out var participant))
                {
                    if (active)
                        db.ChatParticipants.Add(new() { ChatId = chat.Id, UserId = userId, Role = role });
                    continue;
                }
                participant.Active = active && (!tracked || participant.Active);
                participant.Role = role;
            }
        }
    }

    private static Dictionary<string, MoodleMember> ValidateMembers(MoodleMember?[]? members)
    {
        if (members is null || members.Length > 10_000)
            throw new ApiException(400, "Некорректный список участников Moodle.");
        var result = new Dictionary<string, MoodleMember>(members.Length, StringComparer.Ordinal);
        foreach (var member in members)
        {
            if (member is null || member.Role is not ("teacher" or "student")
                || !result.TryAdd(MoodleValidation.Id(member.Id), member))
                throw new ApiException(400, "Некорректный участник Moodle.");
        }
        return result;
    }

    private static string? ValidLogin(string? login) =>
        login is { Length: > 0 and <= 32 } && login.All(char.IsAsciiLetterOrDigit) ? login.ToLowerInvariant() : null;
}
