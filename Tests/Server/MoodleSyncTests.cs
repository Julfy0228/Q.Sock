using Microsoft.EntityFrameworkCore;
using NUnit.Framework;
using Q.Sock.Server.Data;
using Q.Sock.Server.Plugins.Moodle;
using Q.Sock.Server.Services;

namespace Q.Sock.Tests.Server;

[TestFixture]
[Category("Unit")]
internal sealed class MoodleSyncTests
{
    [Test]
    public async Task CourseSyncCreatesStructureAndRemovesAccessForDisappearedCourse()
    {
        await using var fixture = new ServerFixture();
        await fixture.Initialize();
        var db = fixture.Get<ChatDbContext>();
        var integration = fixture.Get<MoodleDbContext>();
        var connector = fixture.Get<MoodleService>();
        var connection = connector.Connection("fixture");
        var snapshot = new MoodleSnapshot
        {
            Users =
            [
                new() { Subject = "student", UserName = "student", IsStudent = true },
                new() { Subject = "teacher", UserName = "teacher" },
            ],
            Courses =
            [
                new()
                {
                    Id = 42,
                    Name = "Fixture course",
                    Members =
                    [
                        new() { Subject = "student", Role = "student", Groups = ["Group A"] },
                        new() { Subject = "teacher", Role = "teacher" },
                    ],
                },
            ],
        };

        await connector.Sync(connection, snapshot);

        var link = await integration.CourseLinks.AsNoTracking().SingleAsync();
        var student = await db.ExternalIdentities.Where(item => item.Subject == "student")
            .Select(item => item.UserId).SingleAsync();
        var teacher = await db.ExternalIdentities.Where(item => item.Subject == "teacher")
            .Select(item => item.UserId).SingleAsync();
        var guild = await db.Guilds.AsNoTracking().SingleAsync();
        var member = await db.GuildMembers.AsNoTracking().SingleAsync(item => item.UserId == student);

        Assert.That(guild.Managed && guild.OwnerId == teacher, "Преподаватель должен владеть пространством.");
        Assert.That(member.GroupsJson, Is.EqualTo("[\"Group A\"]"), "Группы ученика должны сохраниться.");
        Assert.That(member.Role, Is.EqualTo("student"), "Группы ученика должны сохраниться.");
        Assert.That((await db.Chats.AsNoTracking().SingleAsync(item => item.Id == link.ChatId)).Type, Is.EqualTo("channel"),
            "Для курса нужен текстовый канал.");
        Assert.That((await db.Chats.AsNoTracking().SingleAsync(item => item.Id == link.RoomId)).Type, Is.EqualTo("room"),
            "Для курса нужна голосовая комната.");

        await fixture.Get<AccessService>().Chat(link.RoomId, student);

        snapshot.Courses[0].Name = "Renamed course";
        await connector.Sync(connection, snapshot);
        Assert.That(await integration.CourseLinks.Select(item => item.Id).SingleAsync(), Is.EqualTo(link.Id),
            "Повтор импорта должен сохранить привязки.");
        Assert.That(await db.Users.CountAsync(), Is.EqualTo(2), "Повтор импорта не должен дублировать пользователей.");
        Assert.That(await db.Guilds.Select(item => item.Name).SingleAsync(), Is.EqualTo("Renamed course"),
            "Повтор импорта должен обновить существующий курс.");

        await connector.Sync(connection, new() { FullSnapshot = true });
        db.ChangeTracker.Clear();
        await ApiAssert.Status(403, () => fixture.Get<AccessService>().Chat(link.RoomId, student));
        Assert.That(await db.GuildMembers.CountAsync(item => item.Active), Is.EqualTo(0),
            "Пропавший курс должен закрыть доступ участникам.");
    }
}
