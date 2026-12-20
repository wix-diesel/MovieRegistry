using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UserManager.API.Infrastructures.Migrations;

/// <inheritdoc />
public partial class _20261220033305_AddDocumentVersions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "DocumentVersions",
            columns: table => new
            {
                Kind = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                Version = table.Column<int>(type: "int", nullable: false),
                Body = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Changes = table.Column<string>(type: "nvarchar(max)", nullable: false),
                PublishedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                EffectiveAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                CancelledAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                RequiresAction = table.Column<bool>(type: "bit", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DocumentVersions", x => new { x.Kind, x.Version });
                table.CheckConstraint("CK_DocumentVersions_CancelledAt", "[CancelledAt] IS NULL OR [CancelledAt] < [EffectiveAt]");
                table.CheckConstraint("CK_DocumentVersions_Kind", "[Kind] IN ('Terms', 'Privacy')");
                table.CheckConstraint("CK_DocumentVersions_PublishedAt", "[PublishedAt] <= [EffectiveAt]");
                table.CheckConstraint("CK_DocumentVersions_RequiresAction", "[RequiresAction] = 1 OR ([Kind] = 'Privacy' AND [Version] > 1)");
                table.CheckConstraint("CK_DocumentVersions_Version", "[Version] >= 1");
            });

        migrationBuilder.CreateIndex(
            name: "IX_DocumentVersions_Kind_EffectiveAt",
            table: "DocumentVersions",
            columns: new[] { "Kind", "EffectiveAt" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "DocumentVersions");
    }
}
