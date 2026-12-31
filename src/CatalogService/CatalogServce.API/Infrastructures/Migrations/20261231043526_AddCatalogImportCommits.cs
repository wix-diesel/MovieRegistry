using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MovieRegistry.Catalog.API.Infrastructures.Migrations;

/// <inheritdoc />
public partial class AddCatalogImportCommits : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "CatalogImportCommits",
            columns: table => new
            {
                TaskId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ItemIndex = table.Column<int>(type: "int", nullable: false),
                OriginalTitle = table.Column<string>(type: "nvarchar(max)", nullable: true),
                Result = table.Column<string>(type: "nvarchar(max)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CatalogImportCommits", x => new { x.TaskId, x.ItemIndex });
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "CatalogImportCommits");
    }
}
