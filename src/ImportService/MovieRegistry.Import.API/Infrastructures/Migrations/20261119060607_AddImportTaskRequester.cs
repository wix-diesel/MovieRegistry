using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MovieRegistry.Import.API.Infrastructures.Migrations
{
    /// <inheritdoc />
    public partial class AddImportTaskRequester : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ActorKind",
                table: "ImportTasks",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Unknown");

            migrationBuilder.AddColumn<Guid>(
                name: "RequestedByAppUserId",
                table: "ImportTasks",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RequestedByClientId",
                table: "ImportTasks",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "RequestedClaimsVersion",
                table: "ImportTasks",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ImportTasks_ActorKind_RequestedByAppUserId_CreatedAt",
                table: "ImportTasks",
                columns: new[] { "ActorKind", "RequestedByAppUserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ImportTasks_ActorKind_RequestedByUserId_CreatedAt",
                table: "ImportTasks",
                columns: new[] { "ActorKind", "RequestedByUserId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ImportTasks_ActorKind_RequestedByAppUserId_CreatedAt",
                table: "ImportTasks");

            migrationBuilder.DropIndex(
                name: "IX_ImportTasks_ActorKind_RequestedByUserId_CreatedAt",
                table: "ImportTasks");

            migrationBuilder.DropColumn(
                name: "ActorKind",
                table: "ImportTasks");

            migrationBuilder.DropColumn(
                name: "RequestedByAppUserId",
                table: "ImportTasks");

            migrationBuilder.DropColumn(
                name: "RequestedByClientId",
                table: "ImportTasks");

            migrationBuilder.DropColumn(
                name: "RequestedClaimsVersion",
                table: "ImportTasks");
        }
    }
}
