using System.IO.Compression;
using System.Text.Json;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Moq;
using Microsoft.Extensions.Logging.Abstractions;
using Q.Sock.Server.Controllers;
using Q.Sock.Server.Entities;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Tests;

public sealed class S3StorageTests : ServerFixture
{
    [Test]
    public async Task MigrationVerifiesFilesAndPortableArchiveRestoresRemoteBytesAndAvatars()
    {
        var admin = await AddUser("admin", admin: true);
        var member = await AddUser("member");
        admin.AvatarVersion = Guid.NewGuid();
        var avatar = new byte[] { 7, 8, 9 };
        admin.AvatarData = avatar;
        var chat = await AddChat(admin, "direct", member);
        var oldMessage = await Messenger.Send(chat.Id, admin.Id,
            new SendMessageRequest { Text = "Старое сообщение", ClientOperationId = Guid.NewGuid() });
        var key = Guid.NewGuid().ToString("N");
        var bytes = new byte[] { 1, 2, 3, 4 };
        Db.Attachments.Add(new AttachmentEntity { Id = Guid.NewGuid(), ChatId = chat.Id,
            UploadedBy = admin.Id, Name = "notes.txt", StorageKey = key, Size = bytes.Length });
        await Db.SaveChangesAsync();
        var local = Path.Combine(Configuration["Storage:Directory"]!, key);
        await File.WriteAllBytesAsync(local, bytes);

        var (store, remote) = CreateStorage();
        using var objects = store;
        var environment = Mock.Of<IWebHostEnvironment>();
        Fails(403, () => As(new AdminS3MigrationController(Db, Access, objects, environment, Configuration), member.Id)
            .Migrate(default));
        await As(new AdminS3MigrationController(Db, Access, objects, environment, Configuration), admin.Id).Migrate(default);
        Assert.That(File.Exists(local), Is.False);
        Assert.That(remote["attachments/" + key], Is.EqualTo(bytes));
        Db.ChangeTracker.Clear();
        Assert.That((await Db.Users.SingleAsync(user => user.Id == admin.Id)).AvatarData, Is.Null);

        var stored = await Db.Messages.SingleAsync(row => row.Id == oldMessage);
        var messenger = Messenger;
        var sent = await messenger.Send(chat.Id, admin.Id,
            new SendMessageRequest { Text = "Новое сообщение", ClientOperationId = Guid.NewGuid() });
        var messages = await messenger.ReadMessages([oldMessage, sent], admin.Id);
        Assert.That(messages.Select(message => message.Text), Is.EqualTo(new[] { "Старое сообщение", "Новое сообщение" }));
        stored.Text = "После правки";
        await Db.SaveChangesAsync();
        Assert.That(remote.Keys.Any(k => k.StartsWith("messages/")), Is.False);
        Assert.That((await messenger.ReadMessages([oldMessage], admin.Id)).Single().Text, Is.EqualTo("После правки"));

        var backup = As(new PortableBackupController(Db, Access, environment, Configuration, objects), admin.Id);
        var result = (FileStreamResult)await backup.Download(default);
        var archiveRoot = Path.GetDirectoryName(((FileStream)result.FileStream).Name)!;
        try
        {
            using var zip = new ZipArchive(result.FileStream, ZipArchiveMode.Read);
            using var manifest = await JsonDocument.ParseAsync(zip.GetEntry("manifest.json")!.Open());
            Assert.That(manifest.RootElement.GetProperty("version").GetInt32(), Is.EqualTo(1));
            using var file = new MemoryStream();
            await zip.GetEntry("storage/" + key)!.Open().CopyToAsync(file);
            Assert.That(file.ToArray(), Is.EqualTo(bytes));

            var database = Path.Combine(archiveRoot, "restored-test.db");
            zip.GetEntry("chat.db")!.ExtractToFile(database);
            await using var snapshot = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString());
            await snapshot.OpenAsync();
            await using var command = snapshot.CreateCommand();
            command.CommandText = "SELECT AvatarData FROM AspNetUsers WHERE AvatarData IS NOT NULL";
            Assert.That(await command.ExecuteScalarAsync(), Is.EqualTo(avatar));
            command.CommandText = "SELECT COUNT(*) FROM pragma_table_info('Messages') WHERE name = 'BodyVersion'";
            Assert.That(await command.ExecuteScalarAsync(), Is.EqualTo(0L));
            command.CommandText = "SELECT COUNT(*) FROM Messages WHERE Text = 'После правки'";
            Assert.That(await command.ExecuteScalarAsync(), Is.EqualTo(1L));
        }
        finally
        {
            await result.FileStream.DisposeAsync();
            Directory.Delete(archiveRoot, recursive: true);
        }
    }

    [Test]
    public async Task PluginFileRoundTrip()
    {
        var (storage, remote) = CreateStorage();
        using var store = storage;
        var root = Configuration["Storage:Directory"]!;
        var bytes = new byte[] { 3, 5, 7 };
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
        var key = "plugins/sample/" + hash;
        var file = Path.Combine(root, key);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllBytesAsync(file, bytes);
        Assert.That(await store.MovePlugins(root, false, 5, default), Is.EqualTo(1));
        Assert.That(remote[key], Is.EqualTo(bytes));
        Assert.That(File.Exists(file), Is.False);
        Assert.That(await store.MovePlugins(root, true, 5, default), Is.EqualTo(1));
        Assert.That(await File.ReadAllBytesAsync(file), Is.EqualTo(bytes));
    }

    private static (S3AttachmentStorage, Dictionary<string, byte[]>) CreateStorage(Func<byte[], byte[]>? onRead = null)
    {
        var remote = new Dictionary<string, byte[]>();
        var client = new Mock<IAmazonS3>();
        client.Setup(s3 => s3.ListObjectsV2Async(It.IsAny<ListObjectsV2Request>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ListObjectsV2Request request, CancellationToken _) => new ListObjectsV2Response {
                S3Objects = remote.Keys.Where(k => k.StartsWith(request.Prefix)).Select(k => new S3Object { Key = k }).ToList()
            });
        client.Setup(s3 => s3.PutObjectAsync(It.IsAny<PutObjectRequest>(), It.IsAny<CancellationToken>()))
            .Returns(async (PutObjectRequest request, CancellationToken token) =>
            {
                using var copy = new MemoryStream();
                await request.InputStream.CopyToAsync(copy, token);
                remote[request.Key] = copy.ToArray();
                return new PutObjectResponse();
            });
        client.Setup(s3 => s3.GetObjectAsync("test", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, string name, CancellationToken _) => new GetObjectResponse
            {
                ResponseStream = new MemoryStream(onRead?.Invoke(remote[name]) ?? remote[name]), ContentLength = remote[name].Length,
            });
        return (new S3AttachmentStorage(client.Object, "test"), remote);
    }

    [Test]
    public async Task ReverseMigrationRestoresFilesAndImagesAndResumesAfterInvalidData()
    {
        var admin = await AddUser("admin", admin: true);
        var member = await AddUser("member");
        var chat = await AddChat(admin, "direct", member);
        admin.AvatarVersion = Guid.NewGuid();
        admin.BannerImageVersion = Guid.NewGuid();
        var key = Guid.NewGuid().ToString("N");
        Db.Attachments.Add(new AttachmentEntity { Id = Guid.NewGuid(), ChatId = chat.Id,
            UploadedBy = admin.Id, Name = "a.bin", StorageKey = key, Size = 3 });
        await Db.SaveChangesAsync();
        var (store, remote) = CreateStorage();
        using var objects = store;
        var environment = Mock.Of<IWebHostEnvironment>();
        AdminS3MigrationController Controller(Guid id) =>
            As(new AdminS3MigrationController(Db, Access, objects, environment, Configuration), id);
        Fails(403, () => Controller(member.Id).Migrate(default, true));
        Assert.That(await objects.WritesRemote(Db), Is.True);
        remote["attachments/" + key] = [1];
        remote[$"images/user/{admin.Id:N}/{admin.AvatarVersion:N}"] = [7];
        remote[$"images/banner/{admin.Id:N}/{admin.BannerImageVersion:N}"] = [8];
        var path = Path.Combine(Configuration["Storage:Directory"]!, key);
        Fails(409, () => Controller(admin.Id).Migrate(default, true));
        Assert.That(File.Exists(path), Is.False);
        Assert.That(await objects.WritesRemote(Db), Is.False);
        remote["attachments/" + key] = [1, 2, 3];
        await Controller(admin.Id).Migrate(default, true);
        Db.ChangeTracker.Clear();
        Assert.That(await File.ReadAllBytesAsync(path), Is.EqualTo(new byte[] { 1, 2, 3 }));
        Assert.That((await Db.Users.SingleAsync(u => u.Id == admin.Id)).AvatarData, Is.EqualTo(new byte[] { 7 }));
        Assert.That((await Db.UserProfileBanners.SingleAsync()).Data, Is.EqualTo(new byte[] { 8 }));
        await Controller(admin.Id).Migrate(default, true, key);
        Assert.That(remote.Count, Is.EqualTo(3));
        await Controller(admin.Id).Migrate(default);
        Assert.That(await objects.WritesRemote(Db), Is.True);
        Assert.That(File.Exists(path), Is.False);
    }

    [Test]
    public async Task ReturnToDiskPaginatesPastAlreadyLocalFiles()
    {
        var admin = await AddUser("admin", admin: true);
        var chat = await AddChat(admin, "direct", await AddUser("member"));
        var (store, remote) = CreateStorage();
        using var objects = store;
        var controller = As(new AdminS3MigrationController(Db, Access, objects,
            Mock.Of<IWebHostEnvironment>(), Configuration), admin.Id);
        var root = Configuration["Storage:Directory"]!;
        for (var n = 1; n <= 11; n++)
        {
            var key = n.ToString("x32");
            Db.Attachments.Add(new AttachmentEntity { Id = Guid.NewGuid(), ChatId = chat.Id,
                UploadedBy = admin.Id, Name = "a.bin", StorageKey = key, Size = 1 });
            if (n <= 10) await File.WriteAllBytesAsync(Path.Combine(root, key), [(byte)n]);
            else remote["attachments/" + key] = [(byte)n];
        }
        await Db.SaveChangesAsync();
        var first = JsonSerializer.SerializeToElement(await controller.Migrate(default, true));
        Assert.That(first.GetProperty("more").GetBoolean(), Is.True);
        Assert.That(first.GetProperty("migrated").GetInt32(), Is.Zero);
        var last = JsonSerializer.SerializeToElement(await controller.Migrate(default, true, first.GetProperty("after").GetString()));
        Assert.That(last.GetProperty("more").GetBoolean(), Is.False);
        Assert.That(await File.ReadAllBytesAsync(Path.Combine(root, 11.ToString("x32"))), Is.EqualTo(new byte[] { 11 }));
    }

    [Test]
    public async Task InvalidBackupDoesNotAdvanceRotation()
    {
        var corrupt = true;
        var (store, remote) = CreateStorage(bytes => corrupt ? new byte[bytes.Length] : bytes);
        using var objects = store;
        var worker = new SqliteBackupWorker(Factory, objects, Configuration, NullLogger<SqliteBackupWorker>.Instance);
        var now = DateTimeOffset.UtcNow;
        Assert.ThrowsAsync<InvalidDataException>(() => worker.BackupIfDue(Db, now, TimeSpan.FromHours(1), default));
        var original = remote["backups/chat-1.db"];
        corrupt = false;
        await AddUser("retry");
        await worker.BackupIfDue(Db, now.AddMinutes(5), TimeSpan.FromHours(1), default);
        Assert.That(remote.Count, Is.EqualTo(1));
        Assert.That(remote["backups/chat-1.db"], Is.Not.EqualTo(original));
    }

    [Test]
    public async Task ScheduledBackupsRotateThreeValidDatabasesAndRespectInterval()
    {
        var (store, remote) = CreateStorage();
        using var objects = store;
        var worker = new SqliteBackupWorker(Factory, objects, Configuration, NullLogger<SqliteBackupWorker>.Instance);
        var start = DateTimeOffset.UtcNow;
        async Task Run(int minutes) =>
            await worker.BackupIfDue(Db, start.AddMinutes(minutes), TimeSpan.FromHours(1), default);
        await Run(0);
        await Run(59);
        Assert.That(remote.Count, Is.EqualTo(1));
        var first = remote["backups/chat-1.db"];
        await Run(60);
        await Run(120);
        await AddUser("latest");
        await Run(180);
        Assert.That(remote.Count, Is.EqualTo(3));
        Assert.That(remote["backups/chat-1.db"], Is.Not.EqualTo(first));
        var path = Path.Combine(Configuration["Storage:Directory"]!, "snapshot.db");
        await File.WriteAllBytesAsync(path, remote["backups/chat-1.db"]);
        await using var snapshot = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        await snapshot.OpenAsync();
        await using var command = snapshot.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM AspNetUsers WHERE UserName = 'latest'";
        Assert.That(await command.ExecuteScalarAsync(), Is.EqualTo(1L));
    }
}
