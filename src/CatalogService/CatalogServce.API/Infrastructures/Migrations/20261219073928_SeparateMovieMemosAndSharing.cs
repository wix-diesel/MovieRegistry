using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MovieRegistry.Catalog.API.Infrastructures.Migrations;

/// <inheritdoc />
public partial class _20261219073928_SeparateMovieMemosAndSharing : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "MovieSharingConsents",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                EnabledAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MovieSharingConsents", x => x.UserId);
            });

        migrationBuilder.CreateTable(
            name: "MovieSharingExclusions",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MovieId = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MovieSharingExclusions", x => new { x.UserId, x.MovieId });
                table.ForeignKey(
                    name: "FK_MovieSharingExclusions_Movies_MovieId",
                    column: x => x.MovieId,
                    principalTable: "Movies",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "UserMovieMemos",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MovieId = table.Column<long>(type: "bigint", nullable: false),
                Memo = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UserMovieMemos", x => new { x.UserId, x.MovieId });
                table.ForeignKey(
                    name: "FK_UserMovieMemos_Movies_MovieId",
                    column: x => x.MovieId,
                    principalTable: "Movies",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        // 冪等スクリプト再実行時は旧列が既にないため、SQL Server の列名解決を実行時まで遅らせる。
        migrationBuilder.Sql(
            """
            EXEC(N'
            INSERT INTO [UserMovieMemos] ([UserId], [MovieId], [Memo])
            SELECT [UserId], [MovieId], [Memo] FROM [UserMovieOwnerships]
            WHERE DATALENGTH([Memo]) > 0;');
            """);

        migrationBuilder.DropColumn(
            name: "Memo",
            table: "UserMovieOwnerships");

        migrationBuilder.CreateIndex(
            name: "IX_MovieSharingExclusions_MovieId",
            table: "MovieSharingExclusions",
            column: "MovieId");

        migrationBuilder.CreateIndex(
            name: "IX_UserMovieMemos_MovieId",
            table: "UserMovieMemos",
            column: "MovieId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Memo",
            table: "UserMovieOwnerships",
            type: "nvarchar(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.Sql(
            """
            IF EXISTS (
                SELECT 1 FROM [UserMovieMemos] m WHERE NOT EXISTS (
                    SELECT 1 FROM [UserMovieOwnerships] o WHERE o.UserId = m.UserId AND o.MovieId = m.MovieId))
                THROW 51000, N'未所有の映画メモがあるため、所有テーブルへの復元を中止します。', 1;

            EXEC(N'
            UPDATE o SET o.Memo = m.Memo
            FROM [UserMovieOwnerships] o
            JOIN [UserMovieMemos] m ON m.UserId = o.UserId AND m.MovieId = o.MovieId;');
            """);

        migrationBuilder.DropTable(
            name: "MovieSharingConsents");

        migrationBuilder.DropTable(
            name: "MovieSharingExclusions");

        migrationBuilder.DropTable(
            name: "UserMovieMemos");
    }
}
