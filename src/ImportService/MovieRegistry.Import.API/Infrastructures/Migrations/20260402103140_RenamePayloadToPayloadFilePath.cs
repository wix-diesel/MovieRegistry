using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MovieRegistry.Import.API.Infrastructures.Migrations
{
    /// <inheritdoc />
    public partial class RenamePayloadToPayloadFilePath : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "Payload",
                table: "ImportTasks",
                newName: "PayloadFilePath");

            // マイグレーション前に存在する Ready/InProgress タスクは旧形式（JSON テキスト）を
            // PayloadFilePath として持つため、ファイルパスとして解釈できない。
            // これらのタスクは再処理不能なので Error に更新する。
            migrationBuilder.Sql(
                "UPDATE ImportTasks SET Status = 'Error', UpdatedAt = GETUTCDATE() " +
                "WHERE Status IN ('Ready', 'InProgress')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "PayloadFilePath",
                table: "ImportTasks",
                newName: "Payload");
        }
    }
}
