using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UserManager.API.Infrastructures.Migrations;

/// <inheritdoc />
public partial class _20261220063104_AddDocumentActions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "DocumentActions",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Kind = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                Version = table.Column<int>(type: "int", nullable: false),
                Action = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                ActedAt = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                Source = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DocumentActions", x => new { x.UserId, x.Kind, x.Version });
                table.CheckConstraint("CK_DocumentActions_Action", "([Kind] = 'Terms' AND [Action] = 'Agree') OR ([Kind] = 'Privacy' AND [Action] = 'Acknowledge')");
                table.CheckConstraint("CK_DocumentActions_Source", "LEN([Source]) > 0");
                table.ForeignKey(
                    name: "FK_DocumentActions_DocumentVersions_Kind_Version",
                    columns: x => new { x.Kind, x.Version },
                    principalTable: "DocumentVersions",
                    principalColumns: new[] { "Kind", "Version" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DocumentActions_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "UserId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "InitialDocumentExemptions",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Kind = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                Version = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_InitialDocumentExemptions", x => new { x.UserId, x.Kind });
                table.CheckConstraint("CK_InitialDocumentExemptions_Version", "[Version] = 1");
                table.ForeignKey(
                    name: "FK_InitialDocumentExemptions_DocumentVersions_Kind_Version",
                    columns: x => new { x.Kind, x.Version },
                    principalTable: "DocumentVersions",
                    principalColumns: new[] { "Kind", "Version" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_InitialDocumentExemptions_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "UserId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_DocumentActions_Kind_Version",
            table: "DocumentActions",
            columns: new[] { "Kind", "Version" });

        migrationBuilder.CreateIndex(
            name: "IX_InitialDocumentExemptions_Kind_Version",
            table: "InitialDocumentExemptions",
            columns: new[] { "Kind", "Version" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "DocumentActions");

        migrationBuilder.DropTable(
            name: "InitialDocumentExemptions");
    }
}
