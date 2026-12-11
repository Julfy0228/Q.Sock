using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Q.Sock.Server.Entities;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Modules.Moodle;

internal sealed class MoodleReminderService(IServiceScopeFactory scopes, MoodleOptions options,
    TimeProvider clock, ILogger<MoodleReminderService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30), clock);
        while (await timer.WaitForNextTickAsync(token))
        {
            try { await SendDue(token); }
            catch (Exception exception) when (!token.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Не удалось отправить напоминания о занятиях. Попытка повторится.");
            }
        }
    }

    private async Task SendDue(CancellationToken token)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MoodleDbContext>();
        var messenger = scope.ServiceProvider.GetRequiredService<MessengerService>();
        var now = clock.GetUtcNow().UtcDateTime;
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var pending = await (from lesson in db.MoodleLessons
                             join room in db.Chats on lesson.RoomId equals room.Id
                             join channel in db.Chats on room.DiscussionChannelId equals channel.Id
                             join activity in db.MoodleActivities on room.Id equals activity.RoomId
                             join course in db.MoodleCourses on new { activity.SiteId, ExternalId = activity.CourseId }
                                 equals new { course.SiteId, course.ExternalId }
                             where activity.SiteId == options.SiteId && lesson.Reminder && !lesson.ReminderSent &&
                                 lesson.StartsAtUtc >= now && lesson.StartsAtUtc <= now.AddMinutes(10) &&
                                 db.MoodleEnrollments.Any(enrollment => enrollment.SpaceId == course.SpaceId)
                             orderby lesson.StartsAtUtc
                             select new { lesson, room.OwnerId, channel.Id, channel.Name, course.SpaceId })
            .Take(100).ToArrayAsync(token);
        var notices = new List<(Guid ChatId, NewChatMessageInfo Message)>();
        foreach (var row in pending)
        {
            var message = new MessageEntity
            {
                Id = Guid.NewGuid(), SenderId = row.OwnerId, ChatId = row.Id, SentAt = now, IsSystem = true,
                Text = $"Скоро занятие «{row.lesson.Title}».",
            };
            db.Messages.Add(message);
            row.lesson.ReminderSent = true;
            notices.Add((row.Id, new NewChatMessageInfo(message.Id, row.OwnerId, "Moodle", row.SpaceId, row.Name,
                message.Text, new ChatMessage
                {
                    Id = message.Id, ChatId = row.Id, SenderId = row.OwnerId, SenderName = "Moodle",
                    Text = message.Text, SentAtUtc = now, IsSystem = true,
                })));
        }
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        foreach (var notice in notices)
            await messenger.NotifyChat(notice.ChatId, "message", notice.Message);
    }
}
