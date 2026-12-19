using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UserManager.API.Infrastructures.Migrations;

/// <inheritdoc />
public partial class _20261219073931_AddFriendsAndMemberInvitations : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "CanInvite",
            table: "Users",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "FriendCodes",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Code = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FriendCodes", x => x.UserId);
                table.ForeignKey(
                    name: "FK_FriendCodes_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "UserId",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "FriendRegistrations",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                FriendId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FriendRegistrations", x => new { x.UserId, x.FriendId });
                table.ForeignKey(
                    name: "FK_FriendRegistrations_Users_FriendId",
                    column: x => x.FriendId,
                    principalTable: "Users",
                    principalColumn: "UserId",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FriendRegistrations_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "UserId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_FriendCodes_Code",
            table: "FriendCodes",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FriendRegistrations_FriendId",
            table: "FriendRegistrations",
            column: "FriendId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "FriendCodes");

        migrationBuilder.DropTable(
            name: "FriendRegistrations");

        migrationBuilder.DropColumn(
            name: "CanInvite",
            table: "Users");
    }
}
