using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MovieRegistry.Catalog.API.Infrastructures.Migrations
{
    /// <inheritdoc />
    public partial class AddMovieBroadcastSchedules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MovieBroadcastSchedules",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MovieId = table.Column<long>(type: "bigint", nullable: false),
                    Band = table.Column<string>(type: "nvarchar(2)", maxLength: 2, nullable: false),
                    ChannelName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ChannelNumber = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: true),
                    StartsAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EndsAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Audio = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    IsFree = table.Column<bool>(type: "bit", nullable: true),
                    Quality = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    ProgramUrl = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MovieBroadcastSchedules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MovieBroadcastSchedules_Movies_MovieId",
                        column: x => x.MovieId,
                        principalTable: "Movies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MovieBroadcastSchedules_MovieId_StartsAtUtc",
                table: "MovieBroadcastSchedules",
                columns: new[] { "MovieId", "StartsAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MovieBroadcastSchedules");
        }
    }
}
