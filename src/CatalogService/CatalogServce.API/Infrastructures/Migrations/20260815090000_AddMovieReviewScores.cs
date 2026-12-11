using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MovieRegistry.Catalog.API.Infrastructures.Migrations
{
    /// <inheritdoc />
    public partial class AddMovieReviewScores : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MovieReviewScores",
                columns: table => new
                {
                    MovieId = table.Column<long>(type: "bigint", nullable: false),
                    Provider = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Score = table.Column<decimal>(type: "decimal(4,2)", precision: 4, scale: 2, nullable: false),
                    VoteCount = table.Column<int>(type: "int", nullable: false),
                    FetchedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MovieReviewScores", x => new { x.MovieId, x.Provider });
                    table.ForeignKey(
                        name: "FK_MovieReviewScores_Movies_MovieId",
                        column: x => x.MovieId,
                        principalTable: "Movies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MovieReviewScores_Provider_FetchedAt",
                table: "MovieReviewScores",
                columns: new[] { "Provider", "FetchedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MovieReviewScores");
        }
    }
}
