using Microsoft.EntityFrameworkCore.Migrations;

namespace MovieRegistry.Import.API.Infrastructures.Migrations;

/// <summary>複数ワーカー間で実行権と期限を共有します。</summary>
public partial class AddImportProcessingLeases : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>("ProcessingLeaseId", "ImportTasks", type: "uniqueidentifier", nullable: true);
        migrationBuilder.AddColumn<DateTime>("ProcessingLeaseExpiresAt", "ImportTasks", type: "datetime2", nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("ProcessingLeaseId", "ImportTasks");
        migrationBuilder.DropColumn("ProcessingLeaseExpiresAt", "ImportTasks");
    }
}
