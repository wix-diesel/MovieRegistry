using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MovieRegistry.Import.API.Infrastructures.Migrations
{
    /// <inheritdoc />
    public partial class AddBroadcastImportHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "BroadcastMovieCount",
                table: "ImportTasks",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BroadcastReceipt",
                table: "ImportTasks",
                type: "nvarchar(max)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BroadcastMovieCount",
                table: "ImportTasks");

            migrationBuilder.DropColumn(
                name: "BroadcastReceipt",
                table: "ImportTasks");
        }
    }
}
