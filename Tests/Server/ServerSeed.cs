using Q.Sock.Server.Data;
using Q.Sock.Server.Entities;

namespace Q.Sock.Tests.Server;

/// <summary>Типовой посев данных: владелец, гость, чат и вложение от владельца.</summary>
internal static class ServerSeed
{
    public sealed record ChatSeed(
        ServerFixture Fixture,
        UserEntity Owner,
        UserEntity Guest,
        Guid Chat,
        Guid File
    );

    public static async Task<ChatSeed> ChatWithAttachment(ServerFixture fixture)
    {
        var db = fixture.Get<ChatDbContext>();
        var owner = await fixture.AddUser("owner");
        var guest = await fixture.AddUser("guest");
        var chat = await fixture.AddChat(owner, guest);
        var file = Guid.NewGuid();
        db.Attachments.Add(
            new() { Id = file, ChatId = chat, UploadedBy = owner.Id, Name = "demo.txt", Size = 42 }
        );
        await db.SaveChangesAsync();
        return new ChatSeed(fixture, owner, guest, chat, file);
    }

    public static async Task<Guid> OtherChat(ServerFixture fixture, ChatSeed seed) =>
        await fixture.AddChat(seed.Owner, seed.Guest);
}
