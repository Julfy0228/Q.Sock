using Microsoft.EntityFrameworkCore.Migrations;

namespace Q.Sock.Server.Data.Migrations;

/// <summary>Repair legacy GIF metadata without altering stored bytes or storage keys.</summary>
public partial class RestoreGifAttachments : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            UPDATE "Attachments"
            SET "Kind" = 'image', "ContentType" = 'image/gif'
            WHERE "Kind" = 'file' AND lower("Name") LIKE '%.gif'
                AND lower(trim("ContentType")) IN ('', 'application/octet-stream');
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Restore a pre-upgrade backup to reverse GIF metadata repair.");
}
