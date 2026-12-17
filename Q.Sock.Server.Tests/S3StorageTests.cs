using System.IO.Compression;
using System.Text.Json;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Moq;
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

        var remote = new Dictionary<string, byte[]>();
        var client = new Mock<IAmazonS3>();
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
                ResponseStream = new MemoryStream(remote[name]), ContentLength = remote[name].Length,
            });
        using var objects = new S3AttachmentStorage(client.Object, "test", storeMessageBodies: true);
        var environment = Mock.Of<IWebHostEnvironment>();
        Fails(403, () => As(new AdminS3MigrationController(Db, Access, objects, environment, Configuration), member.Id)
            .Migrate(default));
        await As(new AdminS3MigrationController(Db, Access, objects, environment, Configuration), admin.Id).Migrate(default);
        Assert.That(File.Exists(local), Is.False);
        Assert.That(remote["attachments/" + key], Is.EqualTo(bytes));
        Db.ChangeTracker.Clear();
        Assert.That((await Db.Users.SingleAsync(user => user.Id == admin.Id)).AvatarData, Is.Null);

        var stored = await Db.Messages.SingleAsync(row => row.Id == oldMessage);
        Assert.That(stored.BodyVersion, Is.Not.Null);
        var cloudMessenger = new MessengerService(Db, Access, Hub, Presence, objects);
        var sent = await cloudMessenger.Send(chat.Id, admin.Id,
            new SendMessageRequest { Text = "Новое сообщение", ClientOperationId = Guid.NewGuid() });
        var messages = await cloudMessenger.ReadMessages([oldMessage, sent], admin.Id);
        Assert.That(messages.Select(message => message.Text), Is.EqualTo(new[] { "Старое сообщение", "Новое сообщение" }));
        var previousVersion = stored.BodyVersion;
        await cloudMessenger.SetMessageBody(stored, "После правки");
        await Db.SaveChangesAsync();
        Assert.That(stored.BodyVersion, Is.Not.EqualTo(previousVersion));
        Assert.That((await cloudMessenger.ReadMessages([oldMessage], admin.Id)).Single().Text, Is.EqualTo("После правки"));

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
            command.CommandText = "SELECT COUNT(*) FROM Messages WHERE BodyVersion IS NOT NULL";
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
}
