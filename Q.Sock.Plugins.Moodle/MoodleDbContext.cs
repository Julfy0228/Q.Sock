using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Entities;

namespace Q.Sock.Server.Modules.Moodle;

internal sealed partial class MoodleDbContext(DbContextOptions<MoodleDbContext> options)
    : ChatDbContext(options)
{
    internal const string MigrationsHistory = "__QsockMoodleMigrations";

    internal DbSet<MoodleIdentity> MoodleIdentities => Set<MoodleIdentity>();
    internal DbSet<MoodleCourse> MoodleCourses => Set<MoodleCourse>();
    internal DbSet<MoodleEnrollment> MoodleEnrollments => Set<MoodleEnrollment>();
    internal DbSet<MoodleActivity> MoodleActivities => Set<MoodleActivity>();
    internal DbSet<MoodleRequestNonce> MoodleRequestNonces => Set<MoodleRequestNonce>();
    internal DbSet<MoodleLaunchCode> MoodleLaunchCodes => Set<MoodleLaunchCode>();

    internal async Task MigrateAsync(CancellationToken token)
    {
        await using (var transaction = await Database.BeginTransactionAsync(token))
        {
            // A server upgraded from the integrated module already has these tables and this migration.
            await Database.ExecuteSqlRawAsync(
                """
                CREATE TABLE IF NOT EXISTS "__QsockMoodleMigrations" (
                    "MigrationId" TEXT NOT NULL PRIMARY KEY,
                    "ProductVersion" TEXT NOT NULL
                );
                INSERT OR IGNORE INTO "__QsockMoodleMigrations" ("MigrationId", "ProductVersion")
                SELECT "MigrationId", "ProductVersion" FROM "__EFMigrationsHistory"
                WHERE "MigrationId" = '20261207184507_MoodleIntegration';
                """, token);
            await transaction.CommitAsync(token);
        }
        await Database.MigrateAsync(token);
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        foreach (var entity in builder.Model.GetEntityTypes())
            if (entity.ClrType.Assembly != typeof(MoodleDbContext).Assembly && entity.GetTableName() != null)
                entity.SetIsTableExcludedFromMigrations(true);

        ConfigureMoodle(builder);
        ConfigureCourseFeatures(builder);
    }

    static partial void ConfigureCourseFeatures(ModelBuilder builder);

    private static void ConfigureMoodle(ModelBuilder builder)
    {
        builder.Entity<MoodleIdentity>(entity =>
        {
            entity.ToTable("MoodleIdentities", table => table.ExcludeFromMigrations(false));
            entity.HasKey(identity => new { identity.SiteId, identity.ExternalId });
            entity.HasOne<UserEntity>().WithMany().HasForeignKey(identity => identity.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<MoodleCourse>(entity =>
        {
            entity.ToTable("MoodleCourses", table => table.ExcludeFromMigrations(false));
            entity.HasKey(course => new { course.SiteId, course.ExternalId });
            entity.HasOne<SpaceEntity>().WithMany().HasForeignKey(course => course.SpaceId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<MoodleEnrollment>(entity =>
        {
            entity.ToTable("MoodleEnrollments", table => table.ExcludeFromMigrations(false));
            entity.HasKey(enrollment => new { enrollment.SpaceId, enrollment.UserId });
            entity.HasOne<SpaceMemberEntity>().WithOne().HasForeignKey<MoodleEnrollment>(enrollment =>
                new { enrollment.SpaceId, enrollment.UserId }).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<MoodleActivity>(entity =>
        {
            entity.ToTable("MoodleActivities", table => table.ExcludeFromMigrations(false));
            entity.HasKey(activity => new { activity.SiteId, activity.CourseId, activity.ExternalId });
            entity.HasOne<MoodleCourse>().WithMany().HasForeignKey(activity =>
                new { activity.SiteId, ExternalId = activity.CourseId }).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<ChatEntity>().WithMany().HasForeignKey(activity => activity.RoomId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<MoodleRequestNonce>(entity =>
        {
            entity.ToTable("MoodleRequestNonces", table => table.ExcludeFromMigrations(false));
            entity.HasKey(request => request.Nonce);
            entity.HasIndex(request => request.ExpiresAtUtc);
        });
        builder.Entity<MoodleLaunchCode>(entity =>
        {
            entity.ToTable("MoodleLaunchCodes", table => table.ExcludeFromMigrations(false));
            entity.HasKey(code => code.Hash);
            entity.HasIndex(code => code.ExpiresAtUtc);
            entity.HasOne<ChatEntity>().WithMany().HasForeignKey(code => code.RoomId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<SpaceMemberEntity>().WithMany().HasForeignKey(code =>
                new { code.SpaceId, code.UserId }).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
