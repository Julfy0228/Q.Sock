namespace Q.Sock.Server.Entities;

public sealed class UserProfileBannerEntity
{
    public Guid UserId { get; set; }
    public byte[] Data { get; set; } = [];
}
