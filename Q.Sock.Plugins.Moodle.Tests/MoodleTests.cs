using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Q.Sock.Server.Modules.Moodle;
using Q.Sock.Server.Services;

namespace Q.Sock.Plugins.Moodle.Tests;

public sealed class MoodleTests : ServerFixture
{
    private static readonly MoodleOptions Options = new("test-moodle",
        Encoding.UTF8.GetBytes("only-a-test-shared-key-that-is-at-least-32-bytes"));
    private readonly TestClock clock = new();

    private MoodleCourseSync Sync => new(Db, Options, Messenger, NullLogger<MoodleCourseSync>.Instance);
    private MoodleLaunchService Launch => new(Db, Options, clock, Messenger, NullLogger<MoodleLaunchService>.Instance);
    private MoodleFeatureService Features => new(Db, Options, new AccessService(Server), clock);

    [Test]
    public async Task AssignsSubgroupAndRespectsAudienceExclusionAfterMoodleSync()
    {
        var snapshot = Snapshot(new("11", "teacher", "Преподаватель", "teacher"),
            new("22", "student", "Студент", "student")) with
        {
            Groups = [new("3", "Группа", ["22"])],
        };
        await Sync.Sync(snapshot, default);
        var teacher = await User("11");
        var student = await User("22");
        var spaceId = (await Db.MoodleCourses.SingleAsync()).SpaceId;
        await Launch.Issue(Activity("11"), default);
        var roomId = (await Db.MoodleActivities.SingleAsync()).RoomId;
        await Features.Assign(spaceId, teacher.Id, new("3", "2", [student.Id]), default);
        await Sync.Sync(snapshot, default);
        var audience = await Features.Recipients(spaceId, roomId, teacher.Id, new(["3:2"], []), default);

        Assert.That(audience, Is.EquivalentTo(new[] { student.Id }));
        Fails(403, () => Features.Assign(spaceId, student.Id, new("3", "1", [student.Id]), default));
        Fails(400, () => Features.Recipients(spaceId, roomId, teacher.Id, new(["3:2"], [student.Id]), default));
    }

    [Test]
    public async Task PlansDenominatorSeriesAndReturnsItsActivitiesToMoodle()
    {
        await Sync.Sync(Snapshot(new("11", "teacher", "Преподаватель", "teacher"),
            new("22", "student", "Студент", "student")), default);
        var teacher = await User("11");
        var student = await User("22");
        await Launch.Issue(Activity("11"), default);
        var course = await Db.MoodleCourses.SingleAsync();
        var room = await Db.MoodleActivities.SingleAsync();
        var start = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime.AddDays(7));
        var plan = new MoodleLessonRequest(room.RoomId, "Практика", start, new TimeOnly(10, 0), "UTC",
            90, "denominator", start, start.AddDays(28), null, true, ["https://example.test/lesson"]);

        Fails(403, () => Features.Plan(course.SpaceId, student.Id, plan, default));
        Assert.That(await Features.Plan(course.SpaceId, teacher.Id, plan, default), Is.EqualTo(2));
        var lessons = await Features.Lessons(course, student.Id, default);
        Assert.That(lessons.Select(lesson => DateOnly.FromDateTime(lesson.StartsAtUtc)),
            Is.EqualTo(new[] { start.AddDays(7), start.AddDays(21) }));
        Assert.That(await Features.Calendar(new(Options.SiteId, course.ExternalId), default), Has.Length.EqualTo(2));
    }

    [Test]
    public async Task StudentPolicyAffectsMoodleStudentsAndWritesToTheAuditLog()
    {
        await Sync.Sync(Snapshot(new("11", "teacher", "Преподаватель", "teacher"),
            new("22", "student", "Студент", "student")), default);
        var administrator = await AddUser("admin", admin: true);
        var local = await AddUser("local");
        var teacher = await User("11");
        var student = await User("22");
        var policy = new MoodleSpaceCreationPolicy(Db, Options, Features);

        Fails(403, () => Features.SetPolicy(student.Id, false, default));
        await Features.SetPolicy(administrator.Id, false, default);
        Fails(403, () => policy.EnsureCanCreate(student.Id, default));
        await policy.EnsureCanCreate(teacher.Id, default);
        await policy.EnsureCanCreate(local.Id, default);
        Assert.That(await Db.AuditLog.AnyAsync(row => row.ActorId == administrator.Id &&
            row.Action == "moodle.student-policy"), Is.True);
    }

    [Test]
    public async Task LoadsExistingCourseMappingsFromTheIntegratedRelease()
    {
        await Sync.Sync(Snapshot(new MoodleMember("11", "teacher", "Преподаватель", "teacher")), default);
        var spaceId = (await Db.MoodleCourses.SingleAsync()).SpaceId;
        await Db.GetService<IMigrator>().MigrateAsync("20261207184507_MoodleIntegration");
        await Db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
            SELECT "MigrationId", "ProductVersion" FROM "__QsockMoodleMigrations"
            WHERE "MigrationId" = '20261207184507_MoodleIntegration';
            DROP TABLE "__QsockMoodleMigrations";
            """);

        await Db.MigrateAsync(default);
        await Sync.Sync(Snapshot(new MoodleMember("11", "teacher", "Преподаватель", "teacher")), default);

        Assert.That((await Db.MoodleCourses.SingleAsync()).SpaceId, Is.EqualTo(spaceId));
        Assert.That(await Db.Database.GetAppliedMigrationsAsync(), Does.Contain("20261207184507_MoodleIntegration"));
    }

    [Test]
    public async Task SignedRequestsRejectChangesExpiredTimestampsAndReplays()
    {
        var requests = new MoodleRequests(Db, Options, clock);
        const string body = """{"siteId":"test-moodle","courseId":"1","name":"Курс","members":[]}""";
        const string path = "/api/modules/moodle/sync";
        var timestamp = clock.GetUtcNow().ToUnixTimeSeconds();
        var accepted = Request(path, timestamp, body);
        Assert.That((await requests.Read<MoodleSync>(accepted, default)).Name, Is.EqualTo("Курс"));
        accepted.Body.Position = 0;
        Fails(401, () => requests.Read<MoodleSync>(accepted, default));
        Fails(401, () => requests.Read<MoodleSync>(Request(path, timestamp - 121, body), default));
        Fails(401, () => requests.Read<MoodleSync>(Request(path, timestamp + 121, body), default));
        var tampered = Request(path, timestamp, body);
        tampered.Body = new MemoryStream(Encoding.UTF8.GetBytes(body.Replace("Курс", "Другой курс")));
        Fails(401, () => requests.Read<MoodleSync>(tampered, default));
        var differentRoute = Request(path, timestamp, body);
        differentRoute.Path = "/api/modules/moodle/launch";
        Fails(401, () => requests.Read<MoodleSync>(differentRoute, default));
        Assert.That(await Db.MoodleRequestNonces.CountAsync(), Is.EqualTo(1));
    }

    [Test]
    public async Task SyncIsIdempotentAndDoesNotBindAnExistingLocalAccount()
    {
        var local = await AddUser("teacher", admin: true);
        await Sync.Sync(Snapshot(new("11", "Teacher", "Преподаватель", "teacher"),
            new("22", "student", "Студент", "student")), default);
        var space = await Db.Spaces.SingleAsync();
        var channel = await Db.Chats.SingleAsync();
        var teacher = await User("11");
        var student = await User("22");
        var persistedTeacher = await Server.Users.AsNoTracking().SingleAsync(user => user.Id == teacher.Id);
        Assert.Multiple(() =>
        {
            Assert.That(teacher.Id, Is.Not.EqualTo(local.Id));
            Assert.That(teacher.UserName, Does.StartWith("moodle"));
            Assert.That(teacher.IsAdmin, Is.False);
            Assert.That(persistedTeacher.PasswordHash, Is.Null);
            Assert.That(channel.SpaceId, Is.EqualTo(space.Id));
        });
        Assert.That((await Db.SpaceMembers.FindAsync(space.Id, teacher.Id))!.Role, Is.EqualTo("moderator"));
        Assert.That((await Db.Users.FindAsync(space.OwnerId))!.IsSuspended, Is.True);

        Db.SpaceMembers.Add(new() { SpaceId = space.Id, UserId = local.Id });
        var participant = (await Db.ChatParticipants.FindAsync(channel.Id, teacher.Id))!;
        participant.CanWrite = false;
        await Db.SaveChangesAsync();
        var updated = Snapshot(new MoodleMember("11", "newlogin", "Новое имя", "student"));
        await Sync.Sync(updated, default);
        await Sync.Sync(updated, default);

        Assert.Multiple(() =>
        {
            Assert.That(participant.Role, Is.EqualTo("member"));
            Assert.That(participant.CanWrite, Is.False);
            Assert.That(teacher.DisplayName, Is.EqualTo("Преподаватель"));
        });
        Assert.That((await Db.SpaceMembers.FindAsync(space.Id, student.Id))!.Active, Is.False);
        Assert.That((await Db.SpaceMembers.FindAsync(space.Id, local.Id))!.Active, Is.True);
        Assert.That(await Db.Spaces.CountAsync(), Is.EqualTo(1));
        Assert.That(await Db.Users.CountAsync(), Is.EqualTo(4));
    }

    [Test]
    public async Task LaunchCreatesOnePersistentRoomAndConsumesCodesOnce()
    {
        await Sync.Sync(Snapshot(new("11", "teacher", "Преподаватель", "teacher"),
            new("22", "student", "Студент", "student")), default);
        var student = await User("22");
        var firstCode = await Launch.Issue(Activity("22"), default);
        var nextCode = await Launch.Issue(Activity("22") with { ActivityName = "Лабораторная № 2" }, default);
        var room = await Db.Chats.SingleAsync(chat => chat.Type == "room");
        var discussion = (await Db.Chats.FindAsync(room.DiscussionChannelId))!;

        Assert.Multiple(() =>
        {
            Assert.That(firstCode, Has.Length.EqualTo(43));
            Assert.That(room.Name, Is.EqualTo("Лабораторная № 2"));
            Assert.That(discussion.Name, Is.EqualTo(room.Name));
            Assert.That(discussion.Type, Is.EqualTo("channel"));
            Assert.That(discussion.SpaceId, Is.EqualTo(room.SpaceId));
        });
        var result = await Launch.Redeem(firstCode, default);
        Assert.That(result.User.Id, Is.EqualTo(student.Id));
        Assert.That(result.RoomId, Is.EqualTo(room.Id));
        Fails(410, () => Launch.Redeem(firstCode, default));
        clock.Advance(TimeSpan.FromSeconds(60));
        Fails(410, () => Launch.Redeem(nextCode, default));
    }

    [Test]
    public async Task UnenrollmentInvalidatesAlreadyIssuedCodeAndNewLaunches()
    {
        await Sync.Sync(Snapshot(new("11", "teacher", "Преподаватель", "teacher"),
            new("22", "student", "Студент", "student")), default);
        var code = await Launch.Issue(Activity("22"), default);
        await Sync.Sync(Snapshot(new MoodleMember("11", "teacher", "Преподаватель", "teacher")), default);
        Fails(403, () => Launch.Redeem(code, default));
        Fails(410, () => Launch.Redeem(code, default));
        Fails(403, () => Launch.Issue(Activity("22"), default));
        Assert.That(await Launch.Issue(Activity("11"), default), Has.Length.EqualTo(43));
    }

    [Test]
    public async Task SyncRejectsDifferentSitesAndPreservesLocalModeration()
    {
        var snapshot = Snapshot(new MoodleMember("22", "student", "Студент", "student"));
        Fails(403, () => Sync.Sync(snapshot with { SiteId = "other" }, default));
        Fails(400, () => Sync.Sync(snapshot with { Members = [snapshot.Members![0], snapshot.Members[0]] }, default));
        Assert.That(await Db.Spaces.CountAsync(), Is.Zero);
        await Sync.Sync(snapshot, default);
        var member = await Db.SpaceMembers.SingleAsync();
        member.Active = false;
        await Db.SaveChangesAsync();
        await Sync.Sync(snapshot, default);
        Assert.That(member.Active, Is.False);
        Fails(403, () => Launch.Issue(Activity("22"), default));
    }

    private Task<PluginUserRow> User(string externalId) =>
        (from user in Db.Users join identity in Db.MoodleIdentities on user.Id equals identity.UserId
         where identity.ExternalId == externalId select user).SingleAsync();

    private static MoodleSync Snapshot(params MoodleMember[] members) => new(Options.SiteId, "1", "Курс", members);

    private static MoodleLaunch Activity(string userId) => new(Options.SiteId, "1", userId, "12", "Лабораторная");

    private static HttpRequest Request(string path, long timestamp, string body)
    {
        var request = new DefaultHttpContext().Request;
        request.Path = path;
        request.ContentType = "application/json";
        request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        var nonce = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        var signed = Encoding.UTF8.GetBytes($"{timestamp}\n{nonce}\n{path}\n{body}");
        request.Headers["X-QSock-Timestamp"] = timestamp.ToString(System.Globalization.CultureInfo.InvariantCulture);
        request.Headers["X-QSock-Nonce"] = nonce;
        request.Headers["X-QSock-Signature"] = Convert.ToHexStringLower(HMACSHA256.HashData(Options.SharedSecret, signed));
        return request;
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan by) => now += by;
    }
}
