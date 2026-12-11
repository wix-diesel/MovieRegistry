using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MovieRegistry.Import.API.Infrastructures.Migrations
{
    /// <inheritdoc />
    public partial class AddImportTaskSkipCount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SkipCount",
                table: "ImportTasks",
                type: "int",
                nullable: true);

            // 既存の完了済みタスクにはスキップ情報がないため、0 をデフォルト値として設定する
            migrationBuilder.Sql(
                "UPDATE ImportTasks SET SkipCount = 0 WHERE Status = 'Completed'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SkipCount",
                table: "ImportTasks");
        }
    }
}
