using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Services;

namespace Q.Sock.Server.Modules.Moodle;

internal sealed class MoodleSpaceCreationPolicy(MoodleDbContext db, MoodleOptions options, MoodleFeatureService features)
    : ISpaceCreationPolicy
{
    public async Task EnsureCanCreate(Guid userId, CancellationToken token)
    {
        if (await features.GetPolicy(token) || await db.Users.AnyAsync(user => user.Id == userId && user.IsAdmin, token))
            return;
        var roles = await (from course in db.MoodleCourses
                           join enrollment in db.MoodleEnrollments on course.SpaceId equals enrollment.SpaceId
                           join member in db.SpaceMembers on
                               new { enrollment.SpaceId, enrollment.UserId } equals new { member.SpaceId, member.UserId }
                           where course.SiteId == options.SiteId && enrollment.UserId == userId && member.Active
                           select member.Role).Distinct().ToArrayAsync(token);
        if (roles.Contains("member") && !roles.Any(role => role is "moderator" or "owner"))
            throw new ApiException(403, "Создание пространств для студентов Moodle отключено.");
    }
}
