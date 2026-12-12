using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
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

    [Test]
    public async Task OrphanScanOnlyCountsOldUnreferencedRegularFiles()
    {
        var admin = await AddUser("admin",admin:true);
        var member = await AddUser("member");
        var chat = await AddChat(member,"group");
        var root = Configuration["Storage:Directory"]!;
        async Task<string> MakeFile(string name, int size, bool old)
        {
            var path = Path.Combine(root,name);
            await File.WriteAllBytesAsync(path,new byte[size]);
            if(old) File.SetLastWriteTimeUtc(path,DateTime.UtcNow.AddDays(-2));
            return path;
        }
        var orphan = await MakeFile(Guid.NewGuid().ToString("N"),64,true);
        var fresh = await MakeFile(Guid.NewGuid().ToString("N"),128,false);
        var referenced = Guid.NewGuid().ToString("N");
        await MakeFile(referenced,256,true);
        await MakeFile("unrelated.txt",512,true);
        Db.Attachments.Add(new AttachmentEntity
        {
            Id=Guid.NewGuid(),ChatId=chat.Id,UploadedBy=member.Id,
            StorageKey=referenced,Size=256,Kind="file"
        });
        await Db.SaveChangesAsync();
        Fails(403,()=>Admin(member.Id).Orphans());
        var result=JsonSerializer.SerializeToElement(await Admin(admin.Id).Orphans());
        Assert.That(result.GetProperty("count").GetInt32(),Is.EqualTo(1));
        Assert.That(result.GetProperty("bytes").GetInt64(),Is.EqualTo(64));
        Assert.That(result.GetProperty("skipped").GetInt32(),Is.EqualTo(1));
        Assert.That(result.GetProperty("minimumAgeHours").GetInt32(),Is.EqualTo(24));
        Assert.That(File.Exists(orphan),Is.True);
        Assert.That(File.Exists(fresh),Is.True);
        Assert.That(File.Exists(Path.Combine(root,referenced)),Is.True);
        Assert.That(result.ToString(),Does.Not.Contain(referenced).And.Not.Contain(root));
    }

    [Test]
    public async Task CleanupRequiresConfirmationAndPreservesAllReferencedFiles()
    {
        var admin = await AddUser("admin",admin:true);
        var member = await AddUser("member");
        var chat = await AddChat(member,"group");
        var root = Configuration["Storage:Directory"]!;
        async Task<string> Make(string key, int size, bool old = true)
        {
            var path = Path.Combine(root,key);
            await File.WriteAllBytesAsync(path,new byte[size]);
            if(old) File.SetLastWriteTimeUtc(path,DateTime.UtcNow.AddDays(-2));
            return path;
        }
        var first = await Make(Guid.NewGuid().ToString("N"),64);
        var second = await Make(Guid.NewGuid().ToString("N"),64);
        var fresh = await Make(Guid.NewGuid().ToString("N"),128,false);
        var staged = await Make(Guid.NewGuid().ToString("N")+".upload",128);
        var foreign = await Make("unrelated.txt",128);
        var key = Guid.NewGuid().ToString("N");
        var referenced = await Make(key,256);
        Db.Attachments.AddRange(new AttachmentEntity
        {
            Id=Guid.NewGuid(),ChatId=chat.Id,UploadedBy=member.Id,StorageKey=key,Size=256
        },new AttachmentEntity
        {
            Id=Guid.NewGuid(),ChatId=chat.Id,UploadedBy=member.Id,StorageKey=key,Size=256
        });
        await Db.SaveChangesAsync();

        Fails(403,()=>Admin(member.Id).Cleanup(confirm:true));
        Fails(400,()=>Admin(admin.Id).Cleanup());
        Fails(400,()=>Admin(admin.Id).Cleanup(confirm:true,limit:101));
        Assert.That(File.Exists(first)&&File.Exists(second),Is.True);

        var result=JsonSerializer.SerializeToElement(await Admin(admin.Id).Cleanup(confirm:true,limit:1));
        Assert.That(result.GetProperty("deleted").GetInt32(),Is.EqualTo(1));
        Assert.That(result.GetProperty("bytes").GetInt64(),Is.EqualTo(64));
        Assert.That(result.GetProperty("failed").GetInt32(),Is.Zero);
        Assert.That(File.Exists(first)^File.Exists(second),Is.True);
        var next=JsonSerializer.SerializeToElement(await Admin(admin.Id).Cleanup(confirm:true));
        Assert.That(next.GetProperty("deleted").GetInt32(),Is.EqualTo(1));
        Assert.That(File.Exists(first)||File.Exists(second),Is.False);
        Assert.That(File.Exists(fresh)&&File.Exists(staged)&&File.Exists(foreign)&&File.Exists(referenced),Is.True);
        Assert.That(await Db.Attachments.CountAsync(),Is.EqualTo(2));
        Assert.That(await Db.AuditLog.CountAsync(a=>a.Action=="storage.cleanup.start"),Is.EqualTo(2));
        Assert.That(await Db.AuditLog.CountAsync(a=>a.Action=="storage.cleanup.finish"),Is.EqualTo(2));
        var empty=JsonSerializer.SerializeToElement(await Admin(admin.Id).Cleanup(confirm:true));
        Assert.That(empty.GetProperty("deleted").GetInt32(),Is.Zero);
    }
}
