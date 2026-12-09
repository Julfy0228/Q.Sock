using BindingFlags = System.Reflection.BindingFlags;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.Headless.NUnit;
using NUnit.Framework;
using Q.Sock.Core;
using Q.Sock.Shared.Models;
using Q.Sock.Shared.Models.Auth;
using Q.Sock.UI;
using System.Net;
using System.Net.Http.Json;

namespace Q.Sock.Tests.UI;

[TestFixture]
[Category("UI")]
internal sealed class ConversationTests
{
    [Test]
    [AvaloniaTest]
    public void SwitchingChatsDoesNotLetSlowHistoryOverwriteCurrent()
    {
        var first = new ChatInfo { Id = Guid.NewGuid(), Name = "Первый" };
        var slow = new ChatInfo { Id = Guid.NewGuid(), Name = "Медленный" };
        var last = new ChatInfo { Id = Guid.NewGuid(), Name = "Последний" };
        using var traffic = new ChatResponses(slow.Id);
        var source = new MessengerClient("https://chat.test", traffic);
        source.Restore(new AuthResponse { AccessToken = "test", ExpiresAtUtc = DateTime.UtcNow.AddHours(1) });
        try
        {
            var view = new MessengerView(new Accounts());
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            var viewType = typeof(MessengerView);
            viewType.GetField("client", privateInstance)!.SetValue(view, source);
            var history = (StackPanel)viewType.GetField("messageList", privateInstance)!.GetValue(view)!;
            var select = viewType.GetMethod("SelectChat", privateInstance)!;
            Task Open(ChatInfo chat) => (Task)select.Invoke(view, [chat])!;

            PumpUntilCompleted(Open(first));
            Assert.That(history.Children.Count, Is.GreaterThan(0), "Первый чат должен показать историю.");

            var slowSelection = Open(slow);
            Assert.That(slowSelection.IsCompleted || history.Children.Count != 0, Is.False,
                "Под заголовком нового чата осталась история предыдущего.");

            PumpUntilCompleted(Open(last));
            var currentHistory = history.Children.ToArray();
            Assert.That(currentHistory.Length, Is.GreaterThan(0), "Последний чат должен показать историю.");

            traffic.Release();
            PumpUntilCompleted(slowSelection);
            Assert.That(history.Children.SequenceEqual(currentHistory), Is.True,
                "Запоздалый ответ подменил историю выбранного чата.");
        }
        finally
        {
            source.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    [Test]
    [AvaloniaTest]
    public void OutgoingMessageShowsPendingThenDeliveredState()
    {
        var first = new ChatInfo { Id = Guid.NewGuid(), Name = "Первый" };
        var slow = new ChatInfo { Id = Guid.NewGuid(), Name = "Медленный" };
        var last = new ChatInfo { Id = Guid.NewGuid(), Name = "Последний" };
        using var traffic = new ChatResponses(slow.Id);
        var source = new MessengerClient("https://chat.test", traffic);
        source.Restore(new AuthResponse { AccessToken = "test", ExpiresAtUtc = DateTime.UtcNow.AddHours(1) });
        try
        {
            var view = new MessengerView(new Accounts());
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            var viewType = typeof(MessengerView);
            viewType.GetField("client", privateInstance)!.SetValue(view, source);
            var history = (StackPanel)viewType.GetField("messageList", privateInstance)!.GetValue(view)!;
            var select = viewType.GetMethod("SelectChat", privateInstance)!;
            var author = new Profile { Id = Guid.NewGuid(), UserName = "author" };
            traffic.Author = author.Id;
            viewType.GetField("profile", privateInstance)!.SetValue(view, author);
            Task Open(ChatInfo chat) => (Task)select.Invoke(view, [chat])!;

            PumpUntilCompleted(Open(first));
            var slowSelection = Open(slow);
            PumpUntilCompleted(Open(last));
            traffic.Release();
            PumpUntilCompleted(slowSelection);

            var input = (TextBox)viewType.GetField("messageInput", privateInstance)!.GetValue(view)!;
            input.Text = "Отправляю сразу";
            var send = (Task)viewType.GetMethod("SendMessage", privateInstance)!.Invoke(view, null)!;

            var pending = Outgoing().Single();
            Assert.That(pending.Opacity, Is.LessThan(1), "До ответа должно быть видно одно полупрозрачное сообщение.");
            Assert.That(send.IsCompleted, Is.False, "До ответа должно быть видно одно полупрозрачное сообщение.");

            traffic.ConfirmSend();
            PumpUntilCompleted(send);
            var delivered = Outgoing().Single();
            Assert.That(delivered.Opacity == 1 && ((ChatMessage)delivered.Tag!).Id == traffic.SentId,
                "После ответа должна остаться одна доставленная запись.");

            IEnumerable<Border> Outgoing() => history.Children.OfType<Border>()
                .Where(row => row.Tag is ChatMessage message && message.SenderId == author.Id);
        }
        finally
        {
            source.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static void PumpUntilCompleted(Task operation)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!operation.IsCompleted && DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Yield();
        }
        if (!operation.IsCompleted)
            throw new TimeoutException("Интерфейс не завершил загрузку чата.");
        operation.GetAwaiter().GetResult();
    }

    private sealed class ChatResponses(Guid delayedChat) : HttpMessageHandler
    {
        private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource allowSend = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private ChatMessage? sent;
        public Guid Author { get; set; }
        public Guid SentId { get; } = Guid.NewGuid();

        public void Release() => release.SetResult();
        public void ConfirmSend() => allowSend.SetResult();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var parts = request.RequestUri!.AbsolutePath.Split('/');
            if (parts.Length == 5 && parts[4] == "messages" && Guid.TryParse(parts[3], out var chat))
            {
                if (request.Method == HttpMethod.Post)
                {
                    var submission = (await request.Content!.ReadFromJsonAsync<SendMessageRequest>(token))!;
                    await allowSend.Task.WaitAsync(token);
                    sent = new ChatMessage
                    {
                        Id = SentId,
                        ClientOperationId = submission.ClientOperationId,
                        ChatId = chat,
                        SenderId = Author,
                        SenderName = "author",
                        Text = submission.Text,
                        SentAtUtc = DateTime.UtcNow,
                    };
                    return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { id = SentId }) };
                }
                if (chat == delayedChat)
                    await release.Task.WaitAsync(token);
                if (sent?.ChatId == chat)
                    return new(HttpStatusCode.OK) { Content = JsonContent.Create(new[] { sent }) };
                return new(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new[] { new ChatMessage
                    {
                        Id = Guid.NewGuid(), ChatId = chat, SenderId = Guid.NewGuid(), SenderName = "Автор",
                        Text = chat.ToString(), SentAtUtc = DateTime.UtcNow,
                    } }),
                };
            }
            if (parts.Length == 5 && parts[4] == "members")
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(Array.Empty<MemberInfo>()) };
            return new(HttpStatusCode.NoContent);
        }
    }

    private sealed class Accounts : IAccountRepository
    {
        public Task<List<SavedAccount>> LoadAsync() => Task.FromResult(new List<SavedAccount>());
        public Task SaveAsync(IEnumerable<SavedAccount> accounts) => Task.CompletedTask;
        public Task<string> GetOrCreateDeviceIdAsync() => Task.FromResult("chat-switch-test");
    }
}
