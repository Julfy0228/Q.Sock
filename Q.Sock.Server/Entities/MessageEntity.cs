namespace Q.Sock.Server.Entities;

public sealed class MessageEntity
{
    public required Guid Id { get; init; }
    public required Guid SenderId { get; init; }
    // SQLite retains the searchable projection even when S3 serves the message body.
    public required string Text { get; set; }
    public Guid? BodyVersion { get; set; }
    public DateTimeOffset SentAt { get; init; }
    public Guid? ChatId { get; set; }
    public Guid? ReplyToMessageId { get; set; }
    public Guid? ClientOperationId { get; set; }
    public bool IsSystem { get; set; }
    public DateTime? PinnedAtUtc { get; set; }
    public string? ForwardedFrom { get; set; }
    public DateTime? EditedAtUtc { get; set; }
    public DateTime? DeletedAtUtc { get; set; }
}
