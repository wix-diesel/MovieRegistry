using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UserManager.API.Infrastructures.Migrations;

/// <inheritdoc />
public partial class _20261223135502_AddInitialDocumentExemptionRuns : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "InitialDocumentExemptionRuns",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                CapturedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UserCount = table.Column<int>(type: "int", nullable: false),
                TermsCount = table.Column<int>(type: "int", nullable: false),
                PrivacyCount = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_InitialDocumentExemptionRuns", x => x.Id);
                table.CheckConstraint("CK_InitialDocumentExemptionRuns_Counts", "[Id] = 1 AND [UserCount] >= 0 AND [TermsCount] = [UserCount] AND [PrivacyCount] = [UserCount]");
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            IF EXISTS (SELECT 1 FROM [InitialDocumentExemptionRuns])
                THROW 51000, N'初版免除確定後は実行記録を削除できません。', 1;
            """);
        migrationBuilder.DropTable(
            name: "InitialDocumentExemptionRuns");
    }
}
