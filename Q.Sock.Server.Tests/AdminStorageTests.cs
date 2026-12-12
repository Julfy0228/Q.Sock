using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Moq;
using Q.Sock.Server.Controllers;
using Q.Sock.Server.Entities;

namespace Q.Sock.Server.Tests;

public sealed class AdminStorageTests : ServerFixture
{
    private AdminStorageController Admin(Guid id) =>
        As(new AdminStorageController(Db, Access, Mock.Of<IWebHostEnvironment>(), Configuration), id);

    [Test]
    public async Task StorageMetadataIsRestrictedAndDetectsMissingAndInvalidFiles()
    {
        var admin = await AddUser("admin",admin:true);
        var member = await AddUser("member");
        var chat = await AddChat(member,"group");
        var key = Guid.NewGuid().ToString("N");
        await File.WriteAllBytesAsync(Path.Combine(Configuration["Storage:Directory"]!, key), new byte[8]);
        AttachmentEntity Row(string storageKey,long size,string kind="file") => new()
        {
            Id=Guid.NewGuid(),ChatId=chat.Id,UploadedBy=member.Id,Name="private-name.txt",
            StorageKey=storageKey,Size=size,Kind=kind
        };
        Db.Attachments.AddRange(Row(key,8),Row(Guid.NewGuid().ToString("N"),16),
            Row("../private-file",32),Row(key,4,"image"));
        await Db.SaveChangesAsync();

        Fails(403,()=>Admin(member.Id).Summary());
        Fails(403,()=>Admin(member.Id).Attachments());
        Fails(400,()=>Admin(admin.Id).Attachments(limit:101));
        var summary=JsonSerializer.SerializeToElement(await Admin(admin.Id).Summary());
        Assert.That(summary.GetProperty("total").GetInt32(),Is.EqualTo(4));
        Assert.That(summary.GetProperty("bytes").GetInt64(),Is.EqualTo(60));
        var result=JsonSerializer.SerializeToElement(await Admin(admin.Id).Attachments());
        var statuses=result.GetProperty("items").EnumerateArray().Select(i=>i.GetProperty("integrity").GetString()).ToArray();
        Assert.That(statuses,Is.EquivalentTo(new[]{"ok","missing","invalid-key","size-mismatch"}));
        Assert.That(result.ToString(),Does.Not.Contain("private-name").And.Not.Contain(key).And.Not.Contain("StorageKey"));
        var filtered=JsonSerializer.SerializeToElement(await Admin(admin.Id).Attachments(kind:"file",minBytes:16,limit:1));
        Assert.That(filtered.GetProperty("total").GetInt32(),Is.EqualTo(2));
        Assert.That(filtered.GetProperty("items").GetArrayLength(),Is.EqualTo(1));
    }
}
