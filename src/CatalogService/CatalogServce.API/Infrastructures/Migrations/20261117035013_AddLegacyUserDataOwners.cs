using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MovieRegistry.Catalog.API.Infrastructures.Migrations
{
    /// <inheritdoc />
    public partial class AddLegacyUserDataOwners : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LegacyUserDataOwners",
                columns: table => new
                {
                    AppUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataOwnerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LegacyUserDataOwners", x => x.AppUserId);
                    table.CheckConstraint("CK_LegacyUserDataOwners_AppUserId", "AppUserId <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_LegacyUserDataOwners_DataOwnerId", "DataOwnerId <> '00000000-0000-0000-0000-000000000000'");
                });

            migrationBuilder.CreateIndex(
                name: "IX_LegacyUserDataOwners_DataOwnerId",
                table: "LegacyUserDataOwners",
                column: "DataOwnerId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("旧所有者対応を保全するため、自動削除は許可しません。対応表を保持して旧アプリへ戻してください。");
    }
}
