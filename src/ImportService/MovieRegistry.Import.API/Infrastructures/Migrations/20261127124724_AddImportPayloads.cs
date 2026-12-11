using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MovieRegistry.Import.API.Infrastructures.Migrations
{
    /// <inheritdoc />
    public partial class AddImportPayloads : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ImportPayloads",
                columns: table => new
                {
                    TaskId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Json = table.Column<byte[]>(type: "varbinary(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImportPayloads", x => x.TaskId);
                    table.ForeignKey(
                        name: "FK_ImportPayloads_ImportTasks_TaskId",
                        column: x => x.TaskId,
                        principalTable: "ImportTasks",
                        principalColumn: "TaskId",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ImportPayloads");
        }
    }
}
