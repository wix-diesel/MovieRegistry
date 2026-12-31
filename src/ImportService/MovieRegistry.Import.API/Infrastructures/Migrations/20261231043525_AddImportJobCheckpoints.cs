using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MovieRegistry.Import.API.Infrastructures.Migrations;

/// <inheritdoc />
public partial class AddImportJobCheckpoints : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "Status",
            table: "ImportTasks",
            type: "nvarchar(450)",
            nullable: false,
            oldClrType: typeof(string),
            oldType: "nvarchar(max)");

        migrationBuilder.AddColumn<int>(
            name: "ConsecutiveFailures",
            table: "ImportTasks",
            type: "int",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<int>(
            name: "ExecutionCount",
            table: "ImportTasks",
            type: "int",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<Guid>(
            name: "LaunchReservationId",
            table: "ImportTasks",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "LaunchRetryAt",
            table: "ImportTasks",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "LaunchState",
            table: "ImportTasks",
            type: "nvarchar(16)",
            maxLength: 16,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "ProcessedCount",
            table: "ImportTasks",
            type: "int",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<DateTime>(
            name: "ResumeAfter",
            table: "ImportTasks",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "TotalCount",
            table: "ImportTasks",
            type: "int",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "ImportTaskItems",
            columns: table => new
            {
                TaskId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ItemIndex = table.Column<int>(type: "int", nullable: false),
                Result = table.Column<string>(type: "nvarchar(max)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ImportTaskItems", x => new { x.TaskId, x.ItemIndex });
                table.ForeignKey(
                    name: "FK_ImportTaskItems_ImportTasks_TaskId",
                    column: x => x.TaskId,
                    principalTable: "ImportTasks",
                    principalColumn: "TaskId",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ImportTasks_Status_ProcessingLeaseExpiresAt",
            table: "ImportTasks",
            columns: new[] { "Status", "ProcessingLeaseExpiresAt" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ImportTaskItems");

        migrationBuilder.DropIndex(
            name: "IX_ImportTasks_Status_ProcessingLeaseExpiresAt",
            table: "ImportTasks");

        migrationBuilder.DropColumn(
            name: "ConsecutiveFailures",
            table: "ImportTasks");

        migrationBuilder.DropColumn(
            name: "ExecutionCount",
            table: "ImportTasks");

        migrationBuilder.DropColumn(
            name: "LaunchReservationId",
            table: "ImportTasks");

        migrationBuilder.DropColumn(
            name: "LaunchRetryAt",
            table: "ImportTasks");

        migrationBuilder.DropColumn(
            name: "LaunchState",
            table: "ImportTasks");

        migrationBuilder.DropColumn(
            name: "ProcessedCount",
            table: "ImportTasks");

        migrationBuilder.DropColumn(
            name: "ResumeAfter",
            table: "ImportTasks");

        migrationBuilder.DropColumn(
            name: "TotalCount",
            table: "ImportTasks");

        migrationBuilder.AlterColumn<string>(
            name: "Status",
            table: "ImportTasks",
            type: "nvarchar(max)",
            nullable: false,
            oldClrType: typeof(string),
            oldType: "nvarchar(450)");
    }
}
