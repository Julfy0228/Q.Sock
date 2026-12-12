using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Q.Sock.Server.Data.Migrations;

[DbContext(typeof(ChatDbContext))]
[Migration("20261212143000_RestoreJpegAttachments")]
public sealed class RestoreJpegAttachments : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            UPDATE "Attachments"
            SET "Kind" = 'image', "ContentType" = 'image/jpeg'
            WHERE "Kind" = 'file' AND (lower("Name") LIKE '%.jpg' OR lower("Name") LIKE '%.jpeg')
                AND lower(trim("ContentType")) IN ('', 'application/octet-stream', 'image/jpg', 'image/pjpeg');
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Restore a pre-upgrade backup to reverse JPEG metadata repair.");
}
