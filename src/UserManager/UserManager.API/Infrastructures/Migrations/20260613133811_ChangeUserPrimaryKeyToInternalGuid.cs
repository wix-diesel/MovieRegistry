using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UserManager.API.Infrastructures.Migrations
{
    /// <inheritdoc />
    public partial class ChangeUserPrimaryKeyToInternalGuid : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 主キー列に DB 採番（連番 GUID）の既定値を設定する。既存行の値はこの時点では変更されない。
            migrationBuilder.AlterColumn<Guid>(
                name: "UserId",
                table: "Users",
                type: "uniqueidentifier",
                nullable: false,
                defaultValueSql: "NEWSEQUENTIALID()",
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            // Entra OID 列を追加する（暫定で空 GUID 既定値、後続の UPDATE で実値を埋める）
            migrationBuilder.AddColumn<Guid>(
                name: "EntraObjectId",
                table: "Users",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            // 既存行の移行: 旧 UserId（Entra OID）を EntraObjectId へ退避し、
            // UserId には新規 GUID を再採番する（一意インデックス付与前に実施）。
            migrationBuilder.Sql("UPDATE [Users] SET [EntraObjectId] = [UserId];");
            migrationBuilder.Sql("UPDATE [Users] SET [UserId] = NEWID();");

            migrationBuilder.CreateIndex(
                name: "IX_Users_EntraObjectId",
                table: "Users",
                column: "EntraObjectId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Users_EntraObjectId",
                table: "Users");

            // 主キーを旧仕様（Entra OID）へ戻す
            migrationBuilder.Sql("UPDATE [Users] SET [UserId] = [EntraObjectId];");

            migrationBuilder.DropColumn(
                name: "EntraObjectId",
                table: "Users");

            migrationBuilder.AlterColumn<Guid>(
                name: "UserId",
                table: "Users",
                type: "uniqueidentifier",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldDefaultValueSql: "NEWSEQUENTIALID()");
        }
    }
}
