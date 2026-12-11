using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MovieRegistry.Catalog.API.Infrastructures.Migrations
{
    /// <inheritdoc />
    public partial class AddMovieWatchProviders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MovieWatchProviders",
                columns: table => new
                {
                    MovieId = table.Column<long>(type: "bigint", nullable: false),
                    OfferType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    TmdbProviderId = table.Column<int>(type: "int", nullable: false),
                    ProviderName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    LogoPath = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    DisplayPriority = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MovieWatchProviders", x => new { x.MovieId, x.OfferType, x.TmdbProviderId });
                    table.ForeignKey(
                        name: "FK_MovieWatchProviders_Movies_MovieId",
                        column: x => x.MovieId,
                        principalTable: "Movies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MovieWatchProviderStates",
                columns: table => new
                {
                    MovieId = table.Column<long>(type: "bigint", nullable: false),
                    FetchedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    AttemptedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    WatchPageUrl = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MovieWatchProviderStates", x => x.MovieId);
                    table.ForeignKey(
                        name: "FK_MovieWatchProviderStates_Movies_MovieId",
                        column: x => x.MovieId,
                        principalTable: "Movies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MovieWatchProviderStates_AttemptedAt",
                table: "MovieWatchProviderStates",
                column: "AttemptedAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MovieWatchProviders");

            migrationBuilder.DropTable(
                name: "MovieWatchProviderStates");
        }
    }
}
