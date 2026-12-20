using Microsoft.AspNetCore.Hosting;
using Moq;
using Q.Sock.Server.Controllers;
using Q.Sock.Server.Services;

namespace Q.Sock.Server.Tests;

public sealed class FileStoragePoolTests : ServerFixture
{
    private sealed class FakeStore : IRemoteFileStore
    {
        public readonly Dictionary<string, byte[]> Files = new();
        public async Task Put(string key, Stream source, string type, CancellationToken ct)
        {
            using var data = new MemoryStream();
            await source.CopyToAsync(data, ct);
            Files[key] = data.ToArray();
        }
        public Task<StoredObject?> Read(string key, CancellationToken ct)
        {
            if (!Files.TryGetValue(key, out var data)) return Task.FromResult<StoredObject?>(null);
            var stream = new MemoryStream(data);
            return Task.FromResult<StoredObject?>(new StoredObject(stream, data.Length, stream));
        }
        public Task<long?> Size(string key, CancellationToken ct) =>
            Task.FromResult<long?>(Files.GetValueOrDefault(key)?.Length);
        public Stream OpenSeekable(string key, long length) => new MemoryStream(Files[key]);
        public Task<Dictionary<string, long>> Inventory(CancellationToken ct) =>
            Task.FromResult(Files.ToDictionary(f => f.Key, f => (long)f.Value.Length));
        public void Dispose() { }
    }

    private static StorageNode Node(string id, int weight, FakeStore store, long? limit = null) =>
        new(new StoreOptions(id, id, weight, limit, "bucket", "us-east-1", "", "", null), store);

    [TestCase(1, 1, 1, 10, 10)]
    [TestCase(0, 1, 1, 15, 15)]
    [TestCase(0, 2, 1, 20, 10)]
    [TestCase(1, 0, 5, 0, 25)]
    public async Task WeightedByFileCount(int local, int a, int b, int countA, int countB)
    {
        var first = new FakeStore();
        var second = new FakeStore();
        using var pool = new FileStoragePool(local, Node("a", a, first), Node("b", b, second));
        var onDisk = 0;
        for (var i = 1; i <= 30; i++)
        {
            using var data = new MemoryStream(new byte[i]);
            if (!await pool.TryUpload(Db, "attachments/" + i, data, "test", default)) onDisk++;
            if (i == 2 && local == 0 && a == b) Assert.That(first.Files.Count, Is.EqualTo(1));
        }
        Assert.That(first.Files.Count, Is.EqualTo(countA));
        Assert.That(second.Files.Count, Is.EqualTo(countB));
        Assert.That(onDisk, Is.EqualTo(30 - countA - countB));
    }

    [Test]
    public async Task QuotaIncludesExistingObjectsAndZeroPriorityRemainsReadable()
    {
        var first = new FakeStore();
        var second = new FakeStore();
        first.Files["attachments/old"] = [12];
        first.Files["plugins/music/old"] = [16];
        second.Files["other"] = [1, 2];
        using var pool = new FileStoragePool(0, Node("a", 0, first), Node("b", 1, second, 4));
        await pool.TryUpload(Db, "attachments/new", new MemoryStream([1, 2]), "test", default);
        Fails(507, () => pool.TryUpload(Db, "attachments/overflow", new MemoryStream([3]), "test", default));
        Assert.That(second.Files.Count, Is.EqualTo(2));
        using var read = await pool.OpenAttachment("old", default);
        Assert.That(read!.ResponseStream.ReadByte(), Is.EqualTo(12));
        using var audio = await pool.OpenRange("plugins/music/old", 1, default);
        Assert.That(audio.ReadByte(), Is.EqualTo(16));
        Assert.That(await pool.AttachmentSize("new", default), Is.EqualTo(2));
    }

    [Test]
    public async Task LocalFallbackAndDisabledStorage()
    {
        using var pool = new FileStoragePool(1, Node("a", 5, new FakeStore(), 1));
        Assert.That(await pool.TryUpload(Db, "x", new MemoryStream([1, 2]), "test", default), Is.False);
        using var disabled = new FileStoragePool(0);
        Fails(507, () => disabled.TryUpload(Db, "x", new MemoryStream([1]), "test", default));
    }

    [Test]
    public async Task CatalogSurvivesRestartAndNeverReturnsKeys()
    {
        var admin = await AddUser("admin", admin: true);
        var member = await AddUser("other");
        var env = Mock.Of<IWebHostEnvironment>();
        Configuration["State:Directory"] = Configuration["Storage:Directory"];
        using (var pool = new FileStoragePool(Configuration, env))
        {
            var controller = new FileStoresController(Db, Access, pool, Configuration, env);
            Fails(403, () => As(controller, member.Id).List(default));
            var input = new FileStoresController.Input("local", "", 6, null, "", "", "", "", "", "");
            Fails(400, () => As(controller, admin.Id).Save(input, default));
            Fails(400, () => As(controller, admin.Id).Remove("local", true, default));
            await As(controller, admin.Id).Save(input with { Priority = 3 }, default);
            var options = Node("fake", 1, new FakeStore()).Options with { Credentials = pool.Protect("private-id", "private-secret") };
            await pool.Commit(3, [new StorageNode(options, new FakeStore())], default);
            var output = System.Text.Json.JsonSerializer.Serialize(await controller.List(default));
            Assert.That(output, Does.Not.Contain("Credentials").And.Not.Contain("private-secret"));
        }
        var newHost = Mock.Of<IWebHostEnvironment>(h => h.ContentRootPath == "new-release");
        using var resumed = new FileStoragePool(Configuration, newHost);
        var catalog = await resumed.Current(Db, default);
        Assert.That(catalog.Local, Is.EqualTo(3));
        Assert.That(catalog.Stores.Single().Options.Id, Is.EqualTo("fake"));
        Assert.That(File.ReadAllText(Path.Combine(Configuration["Storage:Directory"]!, "file-stores.json")),
            Does.Not.Contain("private-secret").And.Not.Contain("private-id"));
    }

    [Test]
    public async Task CannotDisconnectOnlyCopyOfPluginFile()
    {
        var admin = await AddUser("admin", admin: true);
        var store = new FakeStore();
        store.Files["plugins/music/" + new string('a', 64)] = [2, 3];
        using var pool = new FileStoragePool(1, Node("remote", 1, store));
        var api = As(new FileStoresController(Db, Access, pool, Configuration, Mock.Of<IWebHostEnvironment>()), admin.Id);
        Fails(400, () => api.Remove("remote", false, default));
        Fails(409, () => api.Remove("remote", true, default));
        Assert.That(pool.Enabled, Is.True);
    }

    [Test]
    public async Task LegacyTargetIsPreservedUntilPrioritiesAreSet()
    {
        Configuration["State:Directory"] = Configuration["Storage:Directory"];
        Configuration["Storage:S3:Bucket"] = "example";
        Configuration["Storage:S3:AccessKey"] = "test";
        Configuration["Storage:S3:SecretKey"] = "test";
        var host = Mock.Of<IWebHostEnvironment>();
        using var pool = new FileStoragePool(Configuration, host);
        var original = await pool.Current(Db, default);
        Assert.That(original.Local, Is.Zero);
        Assert.That(original.Stores.Single().Options.Priority, Is.EqualTo(1));
        Db.Settings.Add(new Q.Sock.Server.Entities.SettingEntity { Id = FileStoragePool.LocalFilesKey, Json = "true" });
        await Db.SaveChangesAsync();
        var local = await pool.Current(Db, default);
        Assert.That(local.Local, Is.EqualTo(1));
        Assert.That(local.Stores.Single().Options.Priority, Is.Zero);
        var admin = await AddUser("admin", admin: true);
        var api = As(new FileStoresController(Db, Access, pool, Configuration, host), admin.Id);
        var input = new FileStoresController.Input("legacy", "Основное", 2, 5500000000L, "example", "", "us-east-1", "qsock", "", "");
        await api.Save(input, default);
        Fails(409, () => api.Save(input with { Bucket = "another" }, default));
        Fails(409, () => api.Save(input with { Id = null, Prefix = "qsock/nested" }, default));
        using var updated = new FileStoragePool(Configuration, host);
        var result = await updated.Current(Db, default);
        Assert.That(result.Local, Is.EqualTo(1));
        Assert.That(result.Stores.Single().Options.Priority, Is.EqualTo(2));
        Assert.That(result.Stores.Single().Options.LimitBytes, Is.EqualTo(5500000000L));
    }

    [Test]
    public async Task DisconnectAfterRestoringPluginLeavesBothCopiesIntact()
    {
        var admin = await AddUser("admin", admin: true);
        var host = Mock.Of<IWebHostEnvironment>();
        var root = Configuration["Storage:Directory"]!;
        Configuration["State:Directory"] = root;
        var store = new FakeStore();
        byte[] bytes = [5, 4, 3];
        var key = "plugins/music/" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
        store.Files[key] = bytes;
        using var pool = new FileStoragePool(Configuration, host);
        await pool.Commit(1, [Node("remote", 0, store)], default);
        var api = As(new FileStoresController(Db, Access, pool, Configuration, host), admin.Id);
        Assert.That(await pool.MovePlugins(root, true, 10, default), Is.EqualTo(1));
        await api.Remove("remote", true, default);
        using var restarted = new FileStoragePool(Configuration, host);
        Assert.That(restarted.Enabled, Is.False);
        Assert.That(store.Files[key], Is.EqualTo(bytes));
        Assert.That(await File.ReadAllBytesAsync(Path.Combine(root, key)), Is.EqualTo(bytes));
    }
}
