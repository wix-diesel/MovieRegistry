using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UserManager.API.Infrastructures.Migrations;

/// <inheritdoc />
public partial class _20261224134146_StoreDocumentMarkdownReference : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "Body",
            table: "DocumentVersions",
            type: "nvarchar(max)",
            nullable: true,
            oldClrType: typeof(string),
            oldType: "nvarchar(max)");

        migrationBuilder.AddColumn<string>(
            name: "MarkdownSha256",
            table: "DocumentVersions",
            type: "varchar(64)",
            unicode: false,
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "CK_DocumentVersions_BodySource",
            table: "DocumentVersions",
            sql: "([Body] IS NOT NULL AND [MarkdownSha256] IS NULL) OR ([Body] IS NULL AND [MarkdownSha256] IS NOT NULL)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            IF EXISTS (SELECT 1 FROM [DocumentVersions] WHERE [MarkdownSha256] IS NOT NULL)
                THROW 51000, N'Markdown 版が登録済みのため、文書本文を保持できない旧スキーマには戻せません。', 1;
            """);

        migrationBuilder.DropCheckConstraint(
            name: "CK_DocumentVersions_BodySource",
            table: "DocumentVersions");

        migrationBuilder.DropColumn(
            name: "MarkdownSha256",
            table: "DocumentVersions");

        migrationBuilder.AlterColumn<string>(
            name: "Body",
            table: "DocumentVersions",
            type: "nvarchar(max)",
            nullable: false,
            oldClrType: typeof(string),
            oldType: "nvarchar(max)",
            oldNullable: true);
    }
}
