using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Services;

namespace Q.Sock.Server.Plugins.Moodle;

public sealed partial class MoodleModule
{
    private static void MapCourseGroupEndpoints(WebApplication app)
    {
        var routes = app.MapGroup("/api/modules/moodle/spaces/{guildId:guid}").RequireAuthorization();
        routes.MapGet("/groups", async (Guid guildId, HttpContext context, ChatDbContext db,
            MoodleDbContext integration, AccessService access) =>
        {
            var user = context.User.UserId();
            await access.User(user);
            if (!await db.GuildMembers.AnyAsync(member =>
                member.GuildId == guildId && member.UserId == user && member.Active))
                throw new ApiException(403, "Нет доступа к курсу.");
            var course = await Course(guildId, integration);
            var active = await db.ChatParticipants.Where(member => member.ChatId == course.RoomId
                && member.Active && member.CanConnect).Select(member => member.UserId).ToArrayAsync();
            var roster = await CourseRoster(guildId, integration, db);
            var eligible = active.ToHashSet();
            return roster.GroupBy(row => row.GroupKey)
                .Select(group => new
                {
                    key = group.Key,
                    name = group.First().GroupName,
                    members = group.Select(row => new
                    {
                        row.UserId, row.Subgroup, canConnect = eligible.Contains(row.UserId),
                    }),
                });
        });

        routes.MapPut("/subgroup", async (Guid guildId, SubgroupUpdate update, HttpContext context,
            ChatDbContext db, MoodleDbContext integration, AccessService access) =>
        {
            var user = context.User.UserId();
            await access.User(user);
            await access.ManageGuild(guildId, user);
            await Course(guildId, integration);
            await using var transaction = await integration.Database.BeginTransactionAsync();
            if (update.Subgroup is not (null or 1 or 2) || string.IsNullOrWhiteSpace(update.GroupKey))
                throw new ApiException(400, "Выберите учебную группу и подгруппу.");
            var users = (update.UserIds ?? []).Distinct().ToArray();
            if (users.Length == 0)
                throw new ApiException(400, "Выберите студентов.");
            var roster = await CourseRoster(guildId, integration, db);
            var students = roster.Where(row => row.GroupKey == update.GroupKey && row.IsStudent)
                .Select(row => row.UserId).ToHashSet();
            if (!users.All(students.Contains))
                throw new ApiException(400, "В списке есть участники вне этой учебной группы.");
            await integration.CourseGroupMembers.Where(row => row.GuildId == guildId && row.Active
                && row.GroupKey == update.GroupKey && users.Contains(row.UserId))
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Subgroup, update.Subgroup));
            await transaction.CommitAsync();
            return Results.NoContent();
        });

        routes.MapPost("/calls", async (CourseAudience audience, Guid guildId, HttpContext context,
            ChatDbContext db, MoodleDbContext integration, AccessService access, CallService calls) =>
        {
            var user = context.User.UserId();
            await access.ManageGuild(guildId, user);
            var course = await Course(guildId, integration);
            if (audience.Groups is not { Length: > 0 } || audience.Groups.Any(group =>
                group is null || group.Subgroup is not (null or 1 or 2) || string.IsNullOrWhiteSpace(group.Key)))
                throw new ApiException(400, "Выберите аудиторию звонка.");

            var roster = await CourseRoster(guildId, integration, db);
            var byGroup = roster.ToLookup(row => row.GroupKey);
            if (audience.Groups.Any(group => !byGroup.Contains(group.Key)))
                throw new ApiException(400, "Состав учебных групп изменился. Откройте список заново.");
            var recipients = audience.Groups.SelectMany(group => byGroup[group.Key].Where(row =>
                group.Subgroup is null || row.Subgroup == group.Subgroup))
                .Select(row => row.UserId).ToHashSet();
            recipients.ExceptWith(audience.ExcludedUserIds ?? []);
            return Results.Ok(await calls.StartWithRoomInvitations(user, course.RoomId, recipients));
        });
    }

    private static async Task<CourseLinkEntity> Course(Guid guildId, MoodleDbContext integration) =>
        await integration.CourseLinks.SingleOrDefaultAsync(link => link.GuildId == guildId)
            ?? throw new ApiException(404, "Учебный курс не найден.");

    private static async Task<RosterMember[]> CourseRoster(
        Guid guildId, MoodleDbContext integration, ChatDbContext db
    )
    {
        // Both contexts share the database. Read eligibility from the current messenger roster.
        var roster = await integration.CourseGroupMembers.AsNoTracking()
            .Where(row => row.GuildId == guildId && row.Active).ToArrayAsync();
        var roles = await db.GuildMembers.Where(member => member.GuildId == guildId && member.Active)
            .Join(db.Users.Where(user => !user.IsSuspended), member => member.UserId, user => user.Id,
                (member, _) => new { member.UserId, member.Role })
            .ToDictionaryAsync(member => member.UserId, member => member.Role);
        return roster.Where(row => roles.ContainsKey(row.UserId))
            .Select(row => new RosterMember(row.GroupKey, row.GroupName, row.UserId, row.Subgroup,
                roles[row.UserId] == "student")).ToArray();
    }

    private sealed record RosterMember(string GroupKey, string GroupName, Guid UserId, int? Subgroup, bool IsStudent);
    public sealed record SubgroupUpdate(string GroupKey, int? Subgroup, Guid[] UserIds);
    public sealed record GroupSelection(string Key, int? Subgroup);
    public sealed record CourseAudience(GroupSelection[] Groups, Guid[] ExcludedUserIds);
}
