using Amazon.S3;
using Microsoft.AspNetCore.DataProtection;
using Q.Sock.Server.Data;
using System.Text.Json;

namespace Q.Sock.Server.Services;

internal sealed record StoredObject(Stream ResponseStream, long ContentLength, IDisposable Owner) : IDisposable
{
    public void Dispose() => Owner.Dispose();
}

// The local destination keeps the existing atomic rename / SQLite image paths.
// Remote providers never need to know about chat, avatar or plugin metadata.
internal interface IRemoteFileStore : IDisposable
{
    Task Put(string key, Stream source, string type, CancellationToken ct);
    Task<StoredObject?> Read(string key, CancellationToken ct);
    Task<long?> Size(string key, CancellationToken ct);
    Stream OpenSeekable(string key, long length);
    Task<Dictionary<string, long>> Inventory(CancellationToken ct);
}

internal sealed record StoreOptions(string Id, string Name, int Priority, long? LimitBytes,
    string Bucket, string Region, string Endpoint, string Prefix, string? Credentials);

internal sealed class StorageNode(StoreOptions options, IRemoteFileStore store)
{
    internal StoreOptions Options { get; } = options;
    internal IRemoteFileStore Store { get; } = store;
    private Dictionary<string, long>? inventory;
    private readonly SemaphoreSlim mutex = new(1, 1);
    private readonly object indexLock = new();
    private DateTime refreshed;
    internal long Used { get; private set; }
    internal bool Contains(string key)
    {
        lock (indexLock) return inventory?.ContainsKey(key) == true;
    }

    // Serialize a listing with writes to this store, without blocking reads or other listings.
    internal async Task<Dictionary<string, long>> Refresh(CancellationToken ct, bool force = false)
    {
        await mutex.WaitAsync(ct);
        try
        {
            if (!force && inventory != null && refreshed > DateTime.UtcNow.AddMinutes(-5)) return inventory;
            var files = await Store.Inventory(ct);
            var usage = files.Values.Sum();
            lock (indexLock)
            {
                Used = usage;
                inventory = files;
            }
            refreshed = DateTime.UtcNow;
            return files;
        }
        finally { mutex.Release(); }
    }

    internal async Task<bool> Fits(string key, long size, CancellationToken ct)
    {
        if (Options.LimitBytes is not long cap) return true;
        await Refresh(ct);
        lock (indexLock) return size <= cap - Used + inventory!.GetValueOrDefault(key);
    }

    internal async Task Write(string key, Stream data, string type, CancellationToken ct)
    {
        await mutex.WaitAsync(ct);
        try
        {
            var length = data.Length;
            if (Options.LimitBytes is long cap && inventory != null &&
                length > cap - Used + inventory.GetValueOrDefault(key))
                throw new ApiException(507, "Недостаточно места в хранилище.");
            await Store.Put(key, data, type, ct);
            if (inventory == null) return;
            Used += length - inventory.GetValueOrDefault(key);
            lock (indexLock) inventory[key] = length;
        }
        finally { mutex.Release(); }
    }
}

internal sealed class WeightedRotation
{
    private readonly Dictionary<string, int> scores = new();
    public string Pick(IReadOnlyList<(string Id, int Weight)> choices)
    {
        var best = int.MinValue;
        var sum = 0;
        string? selected = null;
        foreach (var (id, weight) in choices)
        {
            if (weight <= 0) continue;
            var score = scores[id] = scores.GetValueOrDefault(id) + weight;
            sum += weight;
            if (score > best) { best = score; selected = id; }
        }
        if (selected == null) throw new ApiException(507, "Нет хранилища с положительным приоритетом и достаточным местом.");
        scores[selected] -= sum;
        return selected;
    }
}

public sealed partial class FileStoragePool
{
    private sealed record Catalog(int LocalPriority, StoreOptions[] Stores);
    private sealed record Snapshot(int LocalPriority, StorageNode[] Stores, bool Managed)
    {
        internal readonly WeightedRotation Uploads = new();
        internal readonly WeightedRotation Migration = new();
    }
    private volatile Snapshot state = new(1, [], false);
    internal StorageNode[] Nodes => state.Stores;
    internal bool Managed => state.Managed;
    public bool Enabled => Nodes.Length != 0;
    private readonly string? path;
    private readonly IConfiguration? config;
    private readonly IDataProtector? protector;
    private readonly List<IRemoteFileStore> retired = new();

    public FileStoragePool(IConfiguration configuration, IWebHostEnvironment host)
    {
        config = configuration;
        var statePath = configuration["State:Directory"] ?? Path.Combine(host.ContentRootPath, "state");
        // Deployment switches the content root on every update. Keep the key purpose stable.
        protector = DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(statePath, "keys")),
            options => options.SetApplicationName("Q.Sock.FileStorage")).CreateProtector("Credentials.v1");
        path = Path.Combine(statePath, "file-stores.json");
        if (File.Exists(path))
        {
            var catalog = JsonSerializer.Deserialize<Catalog>(File.ReadAllText(path)) ?? throw new InvalidDataException();
            state = new(catalog.LocalPriority, catalog.Stores.Select(o => new StorageNode(o, Create(o))).ToArray(), true);
        }
        else if (!string.IsNullOrWhiteSpace(configuration["Storage:S3:Bucket"]))
        {
            var section = configuration.GetSection("Storage:S3");
            var options = new StoreOptions("legacy", section["Bucket"]!, 1, null, section["Bucket"]!,
                section["Region"] ?? "us-east-1", section["Endpoint"] ?? "", section["Prefix"] ?? "qsock", null);
            state = new(0, [new(options, new S3FileStore(configuration))], false);
        }
    }

    internal FileStoragePool(IAmazonS3 client, string bucket, bool useFullRange = false)
    {
        state = new(0, [new(new("legacy",bucket,1,null,bucket,"us-east-1","","",null),
            new S3FileStore(client,bucket,useFullRange))], false);
    }

    internal FileStoragePool(int local, params StorageNode[] stores) => state = new(local, stores, true);

    internal async Task<(int Local, StorageNode[] Stores)> Current(ChatDbContext db, CancellationToken ct)
    {
        var snapshot = state;
        if (!snapshot.Managed && snapshot.Stores.Length != 0 && await LegacyLocal(db, ct))
            return (1, snapshot.Stores.Select(n => new StorageNode(n.Options with { Priority = 0 }, n.Store)).ToArray());
        return (snapshot.LocalPriority, snapshot.Stores);
    }

    internal string Protect(string key, string secret) => protector!.Protect(JsonSerializer.Serialize(new[] { key, secret }));

    internal IRemoteFileStore Create(StoreOptions o)
    {
        if (o.Id == "legacy" && o.Credentials == null) return new S3FileStore(config!);
        var pair = JsonSerializer.Deserialize<string[]>(protector!.Unprotect(o.Credentials!))!;
        return new S3FileStore(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Storage:S3:Endpoint"] = o.Endpoint,
            ["Storage:S3:Bucket"] = o.Bucket,
            ["Storage:S3:Prefix"] = o.Prefix,
            ["Storage:S3:Region"] = o.Region,
            ["Storage:S3:AccessKey"] = pair[0],
            ["Storage:S3:SecretKey"] = pair[1]
        }).Build());
    }

    internal async Task Commit(int local, StorageNode[] stores, CancellationToken ct)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            var catalog = new Catalog(local, stores.Select(s => s.Options).ToArray());
            await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(catalog), ct);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(temp, path!, true);
            // Existing range streams may still use the previous client.
            foreach (var old in Nodes)
                if (!stores.Any(n => ReferenceEquals(n.Store, old.Store))) retired.Add(old.Store);
            state = new(local, stores, true);
        }
        finally { File.Delete(temp); }
    }

    internal async Task<bool> TryUpload(ChatDbContext db, string key, Stream source, string type, CancellationToken ct)
    {
        if (!Managed && !await WritesRemote(db, ct)) return false;
        return await Route(key, source, type, false, ct);
    }

    private async Task Put(string key, Stream source, string type, CancellationToken ct) =>
        _ = await Route(key, source, type, true, ct);

    private async Task<bool> Route(string key, Stream source, string type, bool migration, CancellationToken ct)
    {
        var snapshot = state;
        var choices = new List<(string, int)>();
        if (!migration) choices.Add(("local", snapshot.LocalPriority));
        var unavailable = false;
        foreach (var n in snapshot.Stores)
        {
            if (n.Options.Priority == 0) continue;
            try
            {
                if (await n.Fits(key, source.Length, ct)) choices.Add((n.Options.Id, n.Options.Priority));
            }
            catch (Exception) when (!ct.IsCancellationRequested) { unavailable = true; }
        }
        if (unavailable && !choices.Any(x => x.Item2 > 0)) throw Unavailable();
        var id = (migration ? snapshot.Migration : snapshot.Uploads).Pick(choices);
        if (id == "local") return false;
        await snapshot.Stores.Single(n => n.Options.Id == id).Write(key, source, type, ct);
        return true;
    }

    private async Task<T?> Find<T>(string key, Func<IRemoteFileStore, Task<T?>> read, CancellationToken ct) where T : class
    {
        var failed = false;
        foreach (var n in Nodes.OrderByDescending(n => n.Contains(key)))
        {
            try { if (await read(n.Store) is { } result) return result; }
            catch (Exception) when (!ct.IsCancellationRequested) { failed = true; }
        }
        if (failed) throw Unavailable();
        return null;
    }

    private Task<StoredObject?> Open(string key, CancellationToken ct) => Find(key, s => s.Read(key, ct), ct);
    private sealed record Location(IRemoteFileStore Store, long Size);
    private Task<Location?> Locate(string key, CancellationToken ct) =>
        Find<Location>(key, async s => await s.Size(key, ct) is long size ? new Location(s, size) : null, ct);

    public async Task<long?> AttachmentSize(string key, CancellationToken ct) => (await Locate("attachments/" + key, ct))?.Size;
    internal Stream OpenSeekable(string key, long size) => Nodes.Single().Store.OpenSeekable(key, size);
    internal async Task<Stream> OpenRange(string key, long size, CancellationToken ct)
    {
        var stores = Nodes;
        if (stores.Length == 1) return stores[0].Store.OpenSeekable(key, size);
        foreach (var n in stores)
            if (n.Contains(key)) return n.Store.OpenSeekable(key, size);
        var location = await Locate(key, ct) ?? throw new ApiException(404, "Файл модуля недоступен.");
        return location.Store.OpenSeekable(key, size);
    }

    public void Dispose()
    {
        foreach (var store in Nodes.Select(n => n.Store).Concat(retired)) store.Dispose();
    }
}
