using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Entities;
using Q.Sock.Server.Services;

namespace Q.Sock.Server.Modules.Moodle;

internal sealed record MoodleGroup(string? Id, string? Name, string[]? Members);
internal sealed record MoodleCalendarRequest(string? SiteId, string? CourseId);
internal sealed record MoodleSubgroupRequest(string? GroupId, string? Subgroup, Guid[]? UserIds);
internal sealed record MoodleAudienceRequest(string[]? Groups, Guid[]? ExcludedUserIds);
internal sealed record MoodlePolicyRequest(bool AllowSpaceCreation);

internal sealed class MoodleFeatureService(
    MoodleDbContext db, MoodleOptions options, AccessService access, TimeProvider clock)
{
    private IQueryable<MoodleCourse> AvailableCourses(Guid user) =>
        db.MoodleCourses.Where(course => course.SiteId == options.SiteId &&
            db.MoodleEnrollments.Any(enrollment => enrollment.SpaceId == course.SpaceId && enrollment.UserId == user) &&
            db.SpaceMembers.Any(member => member.SpaceId == course.SpaceId && member.UserId == user && member.Active));

    internal async Task<CourseRow[]> Courses(Guid user, CancellationToken token) =>
        await (from course in AvailableCourses(user)
               join space in db.Spaces.AsNoTracking() on course.SpaceId equals space.Id
               orderby space.Name
               select new CourseRow(space.Id, space.Name)).ToArrayAsync(token);

    internal async Task<MoodleCourse> Course(Guid spaceId, Guid user, CancellationToken token) =>
        await AvailableCourses(user).AsNoTracking().SingleOrDefaultAsync(course => course.SpaceId == spaceId, token)
        ?? throw new ApiException(404, "Учебный курс недоступен.");

    internal Task<bool> IsCourse(Guid? spaceId, Guid user, CancellationToken token) =>
        spaceId is null ? Task.FromResult(false) : AvailableCourses(user).AnyAsync(course => course.SpaceId == spaceId, token);

    internal async Task<bool> CanManage(Guid? spaceId, Guid user, CancellationToken token) =>
        spaceId is Guid id && await IsCourse(id, user, token)
        && ((await access.User(user)).IsAdmin || await access.SpaceManagers(user).ContainsAsync(id, token));

    internal async Task<Guid?> SpaceForChat(Guid chatId, CancellationToken token) =>
        await db.Chats.AsNoTracking().Where(chat => chat.Id == chatId).Select(chat => chat.SpaceId).FirstOrDefaultAsync(token);

    internal Task<RoomRow[]> Rooms(MoodleCourse course, Guid user, CancellationToken token) =>
        RoomQuery(course, user).OrderBy(room => room.Name)
            .Select(room => new RoomRow(room.Id, room.Name, room.DiscussionChannelId)).ToArrayAsync(token);

    internal Task<bool> HasRoom(Guid spaceId, Guid? roomId, Guid user, CancellationToken token) =>
        (from course in AvailableCourses(user)
         join activity in db.MoodleActivities on new { course.SiteId, CourseId = course.ExternalId }
             equals new { activity.SiteId, activity.CourseId }
         from participant in db.ChatParticipants
         where course.SpaceId == spaceId && (roomId == null || activity.RoomId == roomId) &&
            participant.ChatId == activity.RoomId && participant.UserId == user &&
            participant.Active && participant.CanConnect
         select participant).AnyAsync(token);

    private IQueryable<ChatEntity> RoomQuery(MoodleCourse course, Guid user) =>
        from activity in db.MoodleActivities
        join room in db.Chats on activity.RoomId equals room.Id
        join participant in db.ChatParticipants on room.Id equals participant.ChatId
        where activity.SiteId == course.SiteId && activity.CourseId == course.ExternalId &&
            participant.UserId == user && participant.Active
        select room;

    internal async Task<MoodleLesson[]> Lessons(MoodleCourse course, Guid user, CancellationToken token)
    {
        var rooms = RoomQuery(course, user).Select(room => room.Id);
        var cutoff = clock.GetUtcNow().UtcDateTime.AddDays(-1);
        return await db.MoodleLessons.AsNoTracking()
            .Where(lesson => rooms.Contains(lesson.RoomId) && lesson.StartsAtUtc >= cutoff)
            .OrderBy(lesson => lesson.StartsAtUtc).Take(1000).ToArrayAsync(token);
    }

    internal async Task<int> Plan(Guid spaceId, Guid user, MoodleLessonRequest request, CancellationToken token)
    {
        var course = await Course(spaceId, user, token);
        await access.ManageSpace(spaceId, user);
        if (!await RoomQuery(course, user).AnyAsync(room => room.Id == request.ActivityId, token))
            throw new ApiException(400, "Выберите голосовую комнату этого курса.");
        await access.ManageChat(request.ActivityId, user);
        var title = request.Title?.Trim();
        if (title is null || title.Length is < 1 or > 100)
            throw new ApiException(400, "Название занятия должно содержать от 1 до 100 символов.");
        var schedule = MoodleLessonSchedule.Dates(request, clock.GetUtcNow().UtcDateTime);
        var materials = JsonSerializer.Serialize(MoodleLessonSchedule.Materials(request.Materials));
        var contact = MoodleLessonSchedule.Contact(request.ContactEmail);
        db.MoodleLessons.AddRange(schedule.Select(date => new MoodleLesson
        {
            Id = Guid.NewGuid(), OrganizerId = user, RoomId = request.ActivityId,
            Title = title, StartsAtUtc = date, DurationMinutes = request.Minutes,
            Materials = materials, ContactEmail = contact, Reminder = request.Reminder,
        }));
        await db.SaveChangesAsync(token);
        return schedule.Length;
    }

    internal async Task<object[]> Calendar(MoodleCalendarRequest request, CancellationToken token)
    {
        MoodleValidation.CheckSite(request.SiteId, options);
        var courseId = MoodleValidation.Id(request.CourseId);
        var cutoff = clock.GetUtcNow().UtcDateTime.AddDays(-1);
        var rows = await (from activity in db.MoodleActivities.AsNoTracking()
                          join lesson in db.MoodleLessons.AsNoTracking() on activity.RoomId equals lesson.RoomId
                          where activity.SiteId == options.SiteId && activity.CourseId == courseId &&
                             lesson.StartsAtUtc >= cutoff
                          orderby lesson.StartsAtUtc
                          select new { activity.ExternalId, lesson.Id, lesson.Title, lesson.StartsAtUtc, lesson.DurationMinutes })
            .ToArrayAsync(token);
        return rows.Select(row => new
        {
            row.Id, row.Title, activityId = row.ExternalId,
            startsAt = new DateTimeOffset(DateTime.SpecifyKind(row.StartsAtUtc, DateTimeKind.Utc)).ToUnixTimeSeconds(),
            duration = row.DurationMinutes * 60,
        }).ToArray();
    }

    internal async Task<GroupRow[]> Groups(Guid spaceId, Guid user, CancellationToken token)
    {
        await Course(spaceId, user, token);
        return await (from assignment in db.MoodleGroupMembers.AsNoTracking()
                      join member in db.SpaceMembers on new { assignment.SpaceId, assignment.UserId }
                          equals new { member.SpaceId, member.UserId }
                      join account in db.Users on assignment.UserId equals account.Id
                      where assignment.SpaceId == spaceId && member.Active && !account.IsSuspended
                      orderby assignment.GroupName, account.DisplayName
                      select new GroupRow(assignment.GroupId, assignment.GroupName, assignment.UserId,
                          account.DisplayName == "" ? account.UserName! : account.DisplayName, assignment.Subgroup, member.Role))
            .ToArrayAsync(token);
    }

    internal async Task<RoleRow[]> Roles(Guid spaceId, Guid user, CancellationToken token)
    {
        await Course(spaceId, user, token);
        return await (from enrolled in db.MoodleEnrollments.AsNoTracking()
                      join member in db.SpaceMembers.AsNoTracking() on new { enrolled.SpaceId, enrolled.UserId }
                          equals new { member.SpaceId, member.UserId }
                      where enrolled.SpaceId == spaceId && member.Active
                      select new RoleRow(member.UserId, member.Role)).ToArrayAsync(token);
    }

    internal async Task Assign(Guid spaceId, Guid user, MoodleSubgroupRequest request, CancellationToken token)
    {
        await access.ManageSpace(spaceId, user);
        var subgroup = request.Subgroup switch
        {
            "1" => 1,
            "2" => 2,
            "none" => (int?)null,
            _ => throw new ApiException(400, "Выберите подгруппу."),
        };
        var group = MoodleValidation.Id(request.GroupId);
        var users = request.UserIds?.Distinct().ToArray() ?? [];
        if (users.Length is < 1 or > 10000)
            throw new ApiException(400, "Выберите студентов.");
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var roster = (await Groups(spaceId, user, token)).Where(member => member.GroupId == group && member.Role == "member")
            .Select(member => member.UserId).ToHashSet();
        if (!users.All(roster.Contains))
            throw new ApiException(400, "Некоторые участники больше не входят в выбранную группу.");
        await db.MoodleGroupMembers.Where(member => member.SpaceId == spaceId && member.GroupId == group && users.Contains(member.UserId))
            .ExecuteUpdateAsync(setters => setters.SetProperty(member => member.Subgroup, subgroup), token);
        await transaction.CommitAsync(token);
    }

    internal async Task<GroupRow[]> RoomAudience(Guid spaceId, Guid roomId, Guid user, CancellationToken token)
    {
        var course = await Course(spaceId, user, token);
        await access.ManageSpace(spaceId, user);
        var room = await access.ManageChat(roomId, user);
        if (room.Type != "room" || room.SpaceId != spaceId || !await HasRoom(course.SpaceId, roomId, user, token))
            throw new ApiException(404, "Учебная комната недоступна.");
        var valid = (await db.ChatParticipants.AsNoTracking()
            .Where(member => member.ChatId == roomId && member.UserId != user && member.Active && member.CanConnect)
            .Select(member => member.UserId).ToArrayAsync(token)).ToHashSet();
        return (await Groups(spaceId, user, token)).Where(member => valid.Contains(member.UserId)).ToArray();
    }

    internal async Task<HashSet<Guid>> Recipients(Guid spaceId, Guid roomId, Guid user, MoodleAudienceRequest request,
        CancellationToken token)
    {
        var roster = await RoomAudience(spaceId, roomId, user, token);
        var variants = AudienceGroups(roster);
        var keys = request.Groups?.Distinct(StringComparer.Ordinal).ToArray() ?? [];
        if (keys.Length > 3000 || (request.ExcludedUserIds?.Length ?? 0) > 10000)
            throw new ApiException(400, "Список получателей слишком большой.");
        var available = variants.ToDictionary(group => group.Id, StringComparer.Ordinal);
        if (keys.Any(key => key is null || !available.ContainsKey(key)))
            throw new ApiException(400, "Список учебных групп изменился. Откройте его заново.");
        var recipients = keys.SelectMany(key => available[key].Members.Select(member => member.UserId)).ToHashSet();
        recipients.ExceptWith(request.ExcludedUserIds ?? []);
        if (keys.Length > 0 && recipients.Count == 0)
            throw new ApiException(400, "В выбранных группах нет получателей.");
        return recipients;
    }

    internal static AudienceRow[] AudienceGroups(GroupRow[] roster) =>
        roster.GroupBy(row => (row.GroupId, row.GroupName))
            .SelectMany(group => new[] { (int?)null, 1, 2 }.Select(subgroup => new AudienceRow(
                $"{group.Key.GroupId}:{subgroup ?? 0}",
                subgroup.HasValue ? $"{group.Key.GroupName} · {subgroup}-я подгруппа" : group.Key.GroupName,
                group.Where(row => subgroup is null || row.Subgroup == subgroup).ToArray())))
            .Where(group => group.Members.Length > 0).ToArray();

    internal async Task<bool> GetPolicy(CancellationToken token) =>
        await db.MoodleStudentPolicies.AsNoTracking().Where(policy => policy.SiteId == options.SiteId)
            .Select(policy => (bool?)policy.AllowSpaceCreation).SingleOrDefaultAsync(token) ?? true;

    internal async Task SetPolicy(Guid actor, bool allowed, CancellationToken token)
    {
        await access.Admin(actor);
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        if (await db.MoodleStudentPolicies.FindAsync([options.SiteId], token) is not { } policy)
        {
            policy = new() { SiteId = options.SiteId };
            db.MoodleStudentPolicies.Add(policy);
        }
        policy.AllowSpaceCreation = allowed;
        db.AuditLog.Add(new() { ActorId = actor, Action = "moodle.student-policy", Target = options.SiteId });
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
    }

    internal static async Task SyncGroups(MoodleDbContext db, string siteId, Guid spaceId, MoodleGroup[]? groups,
        CancellationToken token)
    {
        if (groups is null)
            return;
        if (groups.Length > 2000)
            throw new ApiException(400, "Список учебных групп слишком большой.");
        var existing = await db.MoodleGroupMembers.Where(member => member.SpaceId == spaceId)
            .ToDictionaryAsync(member => (member.GroupId, member.UserId), token);
        var users = await (from enrolled in db.MoodleEnrollments
                           join identity in db.MoodleIdentities on enrolled.UserId equals identity.UserId
                           where enrolled.SpaceId == spaceId && identity.SiteId == siteId
                           select identity).ToDictionaryAsync(identity => identity.ExternalId, identity => identity.UserId, token);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var total = 0;
        foreach (var group in groups)
        {
            if (group is null || group.Members is null || (total += group.Members.Length) > 50000)
                throw new ApiException(400, "Некорректный состав учебной группы.");
            var groupId = MoodleValidation.Id(group.Id);
            if (!seen.Add(groupId))
                throw new ApiException(400, "Группа передана несколько раз.");
            var name = MoodleValidation.Name(group.Name, 100);
            foreach (var externalId in group.Members.Distinct(StringComparer.Ordinal))
            {
                if (!users.TryGetValue(MoodleValidation.Id(externalId), out var userId))
                    continue;
                if (existing.Remove((groupId, userId), out var current))
                    current.GroupName = name;
                else
                    db.MoodleGroupMembers.Add(new() { SpaceId = spaceId, GroupId = groupId, GroupName = name, UserId = userId });
            }
        }
        db.MoodleGroupMembers.RemoveRange(existing.Values);
        await db.SaveChangesAsync(token);
    }

    internal sealed record CourseRow(Guid SpaceId, string Title);
    internal sealed record RoomRow(Guid RoomId, string Title, Guid? DiscussionId);
    internal sealed record GroupRow(string GroupId, string GroupName, Guid UserId, string Name, int? Subgroup, string Role);
    internal sealed record RoleRow(Guid UserId, string Role);
    internal sealed record AudienceRow(string Id, string Title, GroupRow[] Members);
}
