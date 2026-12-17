using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Entities;

namespace Q.Sock.Server.Data;

public partial class ChatDbContext
{
    public DbSet<SpaceEntity> Spaces => Set<SpaceEntity>();
    public DbSet<SpaceMemberEntity> SpaceMembers => Set<SpaceMemberEntity>();
    public DbSet<SpaceRoleEntity> SpaceRoles => Set<SpaceRoleEntity>();
    public DbSet<SpaceRoleAssignment> SpaceRoleAssignments => Set<SpaceRoleAssignment>();
    public DbSet<ChatEntity> Chats => Set<ChatEntity>();
    public DbSet<ChatParticipantEntity> ChatParticipants => Set<ChatParticipantEntity>();
    public DbSet<AttachmentEntity> Attachments => Set<AttachmentEntity>();
    public DbSet<MessageReceiptEntity> MessageReceipts => Set<MessageReceiptEntity>();
    public DbSet<CallEntity> Calls => Set<CallEntity>();
    public DbSet<CallParticipantEntity> CallParticipants => Set<CallParticipantEntity>();
    public DbSet<AuditEntity> AuditLog => Set<AuditEntity>();
    public DbSet<SettingEntity> Settings => Set<SettingEntity>();

    private static void ConfigureMessenger(ModelBuilder b)
    {
        b.Entity<SpaceEntity>()
            .HasOne<UserEntity>()
            .WithMany()
            .HasForeignKey(x => x.OwnerId)
            .OnDelete(DeleteBehavior.Restrict);
        b.Entity<SpaceMemberEntity>().HasKey(x => new { x.SpaceId, x.UserId });
        b.Entity<SpaceMemberEntity>()
            .HasOne<SpaceEntity>()
            .WithMany()
            .HasForeignKey(x => x.SpaceId)
            .OnDelete(DeleteBehavior.Cascade);
        b.Entity<SpaceMemberEntity>()
            .HasOne<UserEntity>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);
        b.Entity<SpaceRoleEntity>().HasKey(role => new { role.SpaceId, role.Id });
        b.Entity<SpaceRoleEntity>().HasIndex(role => new { role.SpaceId, role.MentionId }).IsUnique();
        b.Entity<SpaceRoleEntity>().HasOne<SpaceEntity>().WithMany()
            .HasForeignKey(role => role.SpaceId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<SpaceRoleAssignment>().HasKey(role => new { role.SpaceId, role.UserId, role.RoleId });
        b.Entity<SpaceRoleAssignment>().HasOne<SpaceRoleEntity>().WithMany()
            .HasForeignKey(role => new { role.SpaceId, Id = role.RoleId }).OnDelete(DeleteBehavior.Cascade);
        b.Entity<SpaceRoleAssignment>().HasOne<SpaceMemberEntity>().WithMany()
            .HasForeignKey(role => new { role.SpaceId, role.UserId }).OnDelete(DeleteBehavior.Cascade);
        b.Entity<ChatEntity>().HasIndex(x => x.DirectKey).IsUnique();
        b.Entity<ChatEntity>()
            .HasOne<ChatEntity>()
            .WithMany()
            .HasForeignKey(x => x.DiscussionChannelId)
            .OnDelete(DeleteBehavior.SetNull);
        b.Entity<ChatEntity>()
            .HasOne<SpaceEntity>()
            .WithMany()
            .HasForeignKey(x => x.SpaceId)
            .OnDelete(DeleteBehavior.Cascade);
        b.Entity<ChatEntity>()
            .HasOne<UserEntity>()
            .WithMany()
            .HasForeignKey(x => x.OwnerId)
            .OnDelete(DeleteBehavior.Restrict);
        b.Entity<ChatParticipantEntity>().HasKey(x => new { x.ChatId, x.UserId });
        b.Entity<ChatParticipantEntity>()
            .HasOne<ChatEntity>()
            .WithMany()
            .HasForeignKey(x => x.ChatId)
            .OnDelete(DeleteBehavior.Cascade);
        b.Entity<ChatParticipantEntity>()
            .HasOne<UserEntity>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);
        b.Entity<MessageEntity>()
            .HasOne<ChatEntity>()
            .WithMany()
            .HasForeignKey(x => x.ChatId)
            .OnDelete(DeleteBehavior.Cascade);
        b.Entity<MessageEntity>().HasIndex(x => new { x.SenderId, x.ClientOperationId }).IsUnique();
        b.Entity<MessageEntity>().HasIndex(x => new { x.ChatId, x.SentAt });
        b.Entity<AttachmentEntity>()
            .HasOne<MessageEntity>()
            .WithMany()
            .HasForeignKey(x => x.MessageId)
            .OnDelete(DeleteBehavior.Cascade);
        b.Entity<AttachmentEntity>()
            .HasOne<ChatEntity>()
            .WithMany()
            .HasForeignKey(x => x.ChatId)
            .OnDelete(DeleteBehavior.Cascade);
        b.Entity<AttachmentEntity>()
            .HasOne<UserEntity>()
            .WithMany()
            .HasForeignKey(x => x.UploadedBy)
            .OnDelete(DeleteBehavior.Restrict);
        b.Entity<MessageReceiptEntity>().HasKey(x => new { x.MessageId, x.UserId });
        b.Entity<MessageReceiptEntity>()
            .HasOne<MessageEntity>()
            .WithMany()
            .HasForeignKey(x => x.MessageId)
            .OnDelete(DeleteBehavior.Cascade);
        b.Entity<MessageReceiptEntity>()
            .HasOne<UserEntity>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);
        b.Entity<CallEntity>()
            .HasOne<ChatEntity>()
            .WithMany()
            .HasForeignKey(x => x.ChatId)
            .OnDelete(DeleteBehavior.Cascade);
        b.Entity<CallEntity>().HasIndex(x => x.ChatId).IsUnique().HasFilter("\"Status\" = 'live'");
        b.Entity<CallEntity>()
            .HasOne<UserEntity>()
            .WithMany()
            .HasForeignKey(x => x.OrganizerId)
            .OnDelete(DeleteBehavior.Restrict);
        b.Entity<CallParticipantEntity>().HasKey(x => new { x.CallId, x.UserId });
        b.Entity<CallParticipantEntity>()
            .HasOne<CallEntity>()
            .WithMany()
            .HasForeignKey(x => x.CallId)
            .OnDelete(DeleteBehavior.Cascade);
        b.Entity<CallParticipantEntity>()
            .HasOne<UserEntity>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);
        b.Entity<AuditEntity>().HasIndex(x => x.AtUtc);
    }
}
