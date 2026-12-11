using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MovieRegistry.Catalog.API.Infrastructures.Migrations
{
    /// <inheritdoc />
    public partial class AddInternalNoteToUserPersonReview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "InternalNote",
                table: "UserPersonReviews",
                type: "nvarchar(max)",
                maxLength: 5000,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "InternalNote",
                table: "UserPersonReviews");
        }
    }
}
