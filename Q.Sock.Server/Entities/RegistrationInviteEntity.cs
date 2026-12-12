namespace Q.Sock.Server.Entities;

public sealed class RegistrationInviteEntity
{
    public Guid Id { get; set; }
    public string CodeHash { get; set; } = "";
    public string Label { get; set; } = "";
    public Guid CreatedBy { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
    public int MaxUses { get; set; }
    public int UsedCount { get; set; }
}
