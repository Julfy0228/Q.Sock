using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Q.Sock.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class AvatarsAndRoomDiscussion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "DiscussionChannelId",
                table: "Chats",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "AvatarData",
                table: "AspNetUsers",
                type: "BLOB",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AvatarVersion",
                table: "AspNetUsers",
                type: "TEXT",
                nullable: true);

            migrationBuilder.Sql(
                """
                UPDATE "Chats" AS room
                SET "DiscussionChannelId" = (
                    SELECT channel."Id" FROM "Chats" AS channel
                    WHERE channel."GuildId" = room."GuildId" AND channel."Type" = 'channel'
                        AND channel."Managed" = 1
                    ORDER BY channel."Id" LIMIT 1
                )
                WHERE room."Type" = 'room' AND room."Managed" = 1
                """
            );

            migrationBuilder.CreateIndex(
                name: "IX_Chats_DiscussionChannelId",
                table: "Chats",
                column: "DiscussionChannelId");

            migrationBuilder.AddForeignKey(
                name: "FK_Chats_Chats_DiscussionChannelId",
                table: "Chats",
                column: "DiscussionChannelId",
                principalTable: "Chats",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Chats_Chats_DiscussionChannelId",
                table: "Chats");

            migrationBuilder.DropIndex(
                name: "IX_Chats_DiscussionChannelId",
                table: "Chats");

            migrationBuilder.DropColumn(
                name: "DiscussionChannelId",
                table: "Chats");

            migrationBuilder.DropColumn(
                name: "AvatarData",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "AvatarVersion",
                table: "AspNetUsers");
        }
    }
}
