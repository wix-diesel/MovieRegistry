using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MovieRegistry.Import.API.Infrastructures.Migrations
{
    /// <inheritdoc />
    public partial class AddImportTaskResults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Results",
                table: "ImportTasks",
                type: "nvarchar(max)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Results",
                table: "ImportTasks");
        }
    }
}
