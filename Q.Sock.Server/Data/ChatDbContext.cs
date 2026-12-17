using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Entities;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Data;

public partial class ChatDbContext : IdentityDbContext<UserEntity, IdentityRole<Guid>, Guid>
{
    public ChatDbContext(DbContextOptions<ChatDbContext> options) : base(options) { }

    protected ChatDbContext(DbContextOptions options) : base(options) { }

    public DbSet<RegistrationInviteEntity> RegistrationInvites => Set<RegistrationInviteEntity>();

    public DbSet<MessageEntity> Messages => Set<MessageEntity>();
    public DbSet<DeviceSessionEntity> DeviceSessions => Set<DeviceSessionEntity>();

    public DbSet<UserProfileBannerEntity> UserProfileBanners => Set<UserProfileBannerEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        ConfigureMessenger(modelBuilder);
        modelBuilder.Entity<RegistrationInviteEntity>(entity =>
        {
            entity.Property(invite => invite.CodeHash).IsRequired().HasMaxLength(64);
            entity.Property(invite => invite.Label).IsRequired().HasMaxLength(100);
            entity.HasIndex(invite => invite.CodeHash).IsUnique();
        });

        modelBuilder
            .Entity<UserEntity>()
            .Property(user => user.UserName)
            .IsRequired()
            .HasMaxLength(32);

        modelBuilder.Entity<UserEntity>().Property(user => user.AboutMe)
            .HasMaxLength(ProfileUpdateRequest.AboutMeMaxLength).HasDefaultValue("");
        modelBuilder.Entity<UserEntity>().HasIndex(user => user.RegistrationInviteId);

        modelBuilder.Entity<UserProfileBannerEntity>(entity =>
        {
            entity.HasKey(banner => banner.UserId);
            entity.HasOne<UserEntity>()
                .WithOne()
                .HasForeignKey<UserProfileBannerEntity>(banner => banner.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MessageEntity>(entity =>
        {
            entity.HasKey(message => message.Id);
            entity.Property(message => message.Text).IsRequired().HasMaxLength(2000);
            entity.Property(message => message.SentAt).IsRequired();
            entity
                .HasOne<UserEntity>()
                .WithMany()
                .HasForeignKey(message => message.SenderId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DeviceSessionEntity>(entity =>
        {
            entity.HasKey(session => session.Id);
            entity.Property(session => session.DeviceId).IsRequired().HasMaxLength(128);
            entity.Property(session => session.DeviceName).IsRequired().HasMaxLength(128);
            entity.Property(session => session.RefreshTokenHash).IsRequired().HasMaxLength(64);
            entity.HasIndex(session => session.RefreshTokenHash).IsUnique();
            entity.HasIndex(session => new { session.UserId, session.RevokedAtUtc });
            entity
                .HasOne<UserEntity>()
                .WithMany()
                .HasForeignKey(session => session.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
