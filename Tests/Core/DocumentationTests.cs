using System.Net;
using System.Text;
using NUnit.Framework;
using Q.Sock.Core;

namespace Q.Sock.Tests.Core;

[TestFixture]
[Category("Unit")]
internal sealed class DocumentationTests
{
    private const string Current = "guide/chats.md";

    [Test]
    public void ResolveProducesExpectedRelativePath()
    {
        var client = CreateClient(out _);
        Assert.That(
            client.Resolve("../help/troubleshooting.md", client.Resolve(Current)).AbsolutePath,
            Does.EndWith("/help/troubleshooting.md"),
            "Относительная ссылка потеряла папку."
        );
    }

    [Test]
    public void ResolvePreservesAnchors()
    {
        var client = CreateClient(out _);
        Assert.That(
            client.Resolve("#проверка", client.Resolve(Current)).Fragment,
            Has.Length.GreaterThan(0),
            "Якорь потерян."
        );
    }

    [Test]
    public void ResolveRejectsLinksOutsideTheGuide()
    {
        var client = CreateClient(out _);
        var current = client.Resolve(Current);
        foreach (var target in new[] { "../../outside.md", "https://example.org/a.md", "file:///C:/test.md" })
            Assert.That(
                () => client.Resolve(target, current),
                Throws.TypeOf<ArgumentException>(),
                $"Ссылка вне руководства принята: {target}"
            );
    }

    [Test]
    public async Task ReadReturnsUncachedContentAndThenServesItFromOfflineCache()
    {
        var transport = new Transport { Content = "# Проверка\n\n*Курсив*" };
        var preferences = new Preferences();
        using var http = new HttpClient(transport);
        var current = new DocumentationClient(http, preferences).Resolve(Current);
        var first = await new DocumentationClient(http, preferences).Read(current);

        Assert.That(first.FromCache, Is.False, "Первое чтение должно идти в сеть.");
        Assert.That(Encoding.UTF8.GetString(first.Bytes), Is.EqualTo(transport.Content),
            "Markdown повреждён при загрузке.");

        transport.Offline = true;
        var reopened = new DocumentationClient(http, preferences);
        var offline = await reopened.Read(current);

        Assert.That(offline.FromCache, Is.True, "Кэш не работает без сети.");
        Assert.That(first.Bytes, Is.EqualTo(offline.Bytes), "Кэш не работает без сети.");
    }

    [Test]
    public async Task ReadHonoursCancellation()
    {
        var client = CreateClient(out var transport);
        transport.Content = "# Проверка";
        await client.Read(client.Resolve(Current));

        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.That(
            async () => await client.Read(client.Resolve(Current), canceled.Token),
            Throws.InstanceOf<OperationCanceledException>(),
            "Отмена загрузки проигнорирована."
        );
    }

    [Test]
    public async Task ReadConvertsAndroidCancellationToOperationCanceledEvenWithCache()
    {
        var client = CreateClient(out var transport);
        transport.Content = "# Проверка";
        await client.Read(client.Resolve(Current));

        using var androidCancel = new CancellationTokenSource();
        transport.CancelOnSend = androidCancel;
        var token = androidCancel.Token;
        Assert.That(
            async () => await client.Read(client.Resolve(Current), token),
            Throws.TypeOf<OperationCanceledException>().With.Property("CancellationToken").EqualTo(token),
            "Android WebException должна стать отменой, даже при наличии кэша."
        );
    }

    [Test]
    public async Task ReadFallsBackToCacheOnAndroidNetworkError()
    {
        var client = CreateClient(out var transport);
        transport.Content = "# Проверка";
        var first = await client.Read(client.Resolve(Current));

        transport.NativeNetworkError = true;
        var cached = await client.Read(client.Resolve(Current));

        Assert.That(cached.FromCache, Is.True, "При сетевой ошибке Android справка должна взять кэш.");
        Assert.That(cached.Bytes, Is.EqualTo(first.Bytes), "При сетевой ошибке Android справка должна взять кэш.");
    }

    [Test]
    public async Task LoadIndexParsesNavigationJson()
    {
        var client = CreateClient(out var transport);
        transport.Content =
            "{\"version\":1,\"home\":\"overview.md\",\"pages\":[{\"path\":\"guide/chats.md\",\"title\":\"Чаты\"}]}";
        var index = await client.LoadIndex();

        Assert.That(index.Pages.Single().Title, Is.EqualTo("Чаты"), "Оглавление не разобрано.");
    }

    [Test]
    public async Task ReadRejectsOversizedResources()
    {
        var client = CreateClient(out var transport);
        transport.Content = new string('x', 2 * 1024 * 1024 + 1);
        Assert.That(
            async () => await client.Read(client.Resolve("oversize.md")),
            Throws.TypeOf<System.IO.InvalidDataException>(),
            "Превышен лимит ресурса."
        );
    }

    private static DocumentationClient CreateClient(out Transport transport)
    {
        transport = new Transport();
        var preferences = new Preferences();
        var client = new DocumentationClient(new HttpClient(transport), preferences);
        return client;
    }

    private sealed class Preferences : IClientPreferences
    {
        private readonly Dictionary<string, string> values = [];

        public Task<string?> Read(string key) => Task.FromResult(values.GetValueOrDefault(key));

        public Task Write(string key, string value)
        {
            values[key] = value;
            return Task.CompletedTask;
        }
    }

    private sealed class Transport : HttpMessageHandler
    {
        public bool Offline { get; set; }
        public CancellationTokenSource? CancelOnSend { get; set; }
        public bool NativeNetworkError { get; set; }
        public string Content { get; set; } = "";

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (CancelOnSend is { } source)
            {
                source.Cancel();
                throw new WebException("Canceled", WebExceptionStatus.RequestCanceled);
            }
            if (NativeNetworkError)
                throw new WebException("Offline", WebExceptionStatus.ConnectFailure);
            if (Offline)
                throw new HttpRequestException("Нет сети");
            return Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Content) }
            );
        }
    }
}
