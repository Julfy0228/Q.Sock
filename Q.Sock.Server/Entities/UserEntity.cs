using Microsoft.AspNetCore.Identity;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Entities;

public sealed class UserEntity : IdentityUser<Guid>
{
    public DateTime? RegisteredAtUtc { get; set; } = DateTime.UtcNow;
    public Guid? RegistrationInviteId { get; set; }
    public string? BannerColor { get; set; }
    public Guid? BannerImageVersion { get; set; }
    public Guid? AvatarVersion { get; set; }
    public byte[]? AvatarData { get; set; }
    public string DisplayName { get; set; } = "";
    public string CustomStatus { get; set; } = "";
    public string AboutMe { get; set; } = "";
    public UserRole Role { get; set; }
    public bool IsSuspended { get; set; }
    public string UniversityLogin { get; set; } = "";
}
