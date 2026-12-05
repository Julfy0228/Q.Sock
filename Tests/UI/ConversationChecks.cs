using System.Net;
using System.Net.Http.Json;
using BindingFlags = System.Reflection.BindingFlags;
using Avalonia.Controls;
using Avalonia.Threading;
using Q.Sock.Core;
using Q.Sock.Shared.Models;
using Q.Sock.Shared.Models.Auth;
using Q.Sock.UI;

namespace Q.Sock.Tests.UI;

internal static class ConversationChecks
{
    internal static void Run()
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
            if (history.Children.Count == 0)
                throw new InvalidOperationException("Первый чат должен показать историю.");

            var slowSelection = Open(slow);
            if (slowSelection.IsCompleted || history.Children.Count != 0)
                throw new InvalidOperationException("Под заголовком нового чата осталась история предыдущего.");

            PumpUntilCompleted(Open(last));
            var currentHistory = history.Children.ToArray();
            if (currentHistory.Length == 0)
                throw new InvalidOperationException("Последний чат должен показать историю.");

            traffic.Release();
            PumpUntilCompleted(slowSelection);
            if (!history.Children.SequenceEqual(currentHistory))
                throw new InvalidOperationException("Запоздалый ответ подменил историю выбранного чата.");

            var author = new Profile { Id = Guid.NewGuid(), UserName = "author" };
            traffic.Author = author.Id;
            viewType.GetField("profile", privateInstance)!.SetValue(view, author);
            var input = (TextBox)viewType.GetField("messageInput", privateInstance)!.GetValue(view)!;
            input.Text = "Отправляю сразу";
            var send = (Task)viewType.GetMethod("SendMessage", privateInstance)!.Invoke(view, null)!;
            var pending = Outgoing().Single();
            if (pending.Opacity >= 1 || send.IsCompleted)
                throw new InvalidOperationException("До ответа должно быть видно одно полупрозрачное сообщение.");

            traffic.ConfirmSend();
            PumpUntilCompleted(send);
            var delivered = Outgoing().Single();
            if (delivered.Opacity != 1 || ((ChatMessage)delivered.Tag!).Id != traffic.SentId)
                throw new InvalidOperationException("После ответа должна остаться одна доставленная запись.");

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
                    sent = new ChatMessage { Id = SentId, ClientOperationId = submission.ClientOperationId, ChatId = chat,
                        SenderId = Author, SenderName = "author", Text = submission.Text, SentAtUtc = DateTime.UtcNow };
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
