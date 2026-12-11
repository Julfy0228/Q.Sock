using Microsoft.EntityFrameworkCore;

namespace Q.Sock.Server.Modules.Moodle;

internal sealed partial class MoodleDbContext
{
    internal DbSet<PluginUserRow> Users => Set<PluginUserRow>();
    internal DbSet<PluginSpaceRow> Spaces => Set<PluginSpaceRow>();
    internal DbSet<PluginSpaceMemberRow> SpaceMembers => Set<PluginSpaceMemberRow>();
    internal DbSet<PluginChatRow> Chats => Set<PluginChatRow>();
    internal DbSet<PluginChatParticipantRow> ChatParticipants => Set<PluginChatParticipantRow>();
    internal DbSet<PluginMessageRow> Messages => Set<PluginMessageRow>();
    internal DbSet<PluginAuditRow> AuditLog => Set<PluginAuditRow>();

    // The host owns these tables; the plugin only maps the supported projection.
    private static void ConfigureHostTables(ModelBuilder b)
    {
        b.Entity<PluginUserRow>().ToTable("AspNetUsers", t => t.ExcludeFromMigrations());
        b.Entity<PluginUserRow>().Property(u => u.ConcurrencyStamp).IsConcurrencyToken();
        b.Entity<PluginSpaceRow>().ToTable("Spaces", t => t.ExcludeFromMigrations());
        b.Entity<PluginSpaceRow>().HasOne<PluginUserRow>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<PluginSpaceMemberRow>().ToTable("SpaceMembers", t => t.ExcludeFromMigrations());
        b.Entity<PluginSpaceMemberRow>().HasKey(x => new { x.SpaceId, x.UserId });
        b.Entity<PluginSpaceMemberRow>().HasOne<PluginSpaceRow>().WithMany().HasForeignKey(x => x.SpaceId);
        b.Entity<PluginSpaceMemberRow>().HasOne<PluginUserRow>().WithMany().HasForeignKey(x => x.UserId);
        b.Entity<PluginChatRow>().ToTable("Chats", t => t.ExcludeFromMigrations());
        b.Entity<PluginChatRow>().HasOne<PluginSpaceRow>().WithMany().HasForeignKey(x => x.SpaceId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<PluginChatRow>().HasOne<PluginUserRow>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<PluginChatRow>().HasOne<PluginChatRow>().WithMany().HasForeignKey(x => x.DiscussionChannelId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<PluginChatParticipantRow>().ToTable("ChatParticipants", t => t.ExcludeFromMigrations());
        b.Entity<PluginChatParticipantRow>().HasKey(x => new { x.ChatId, x.UserId });
        b.Entity<PluginChatParticipantRow>().HasOne<PluginChatRow>().WithMany().HasForeignKey(x => x.ChatId);
        b.Entity<PluginChatParticipantRow>().HasOne<PluginUserRow>().WithMany().HasForeignKey(x => x.UserId);
        b.Entity<PluginMessageRow>().ToTable("Messages", t => t.ExcludeFromMigrations());
        b.Entity<PluginMessageRow>().HasOne<PluginChatRow>().WithMany().HasForeignKey(x => x.ChatId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<PluginMessageRow>().HasOne<PluginUserRow>().WithMany().HasForeignKey(x => x.SenderId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<PluginAuditRow>().ToTable("AuditLog", t => t.ExcludeFromMigrations());
    }
}
