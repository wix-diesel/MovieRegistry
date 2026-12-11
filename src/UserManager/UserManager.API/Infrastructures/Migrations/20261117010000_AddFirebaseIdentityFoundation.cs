using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UserManager.API.Infrastructures.Migrations;

/// <summary>既存 GUID と画像参照を保持する認証 ID 基盤の追加。</summary>
public partial class AddFirebaseIdentityFoundation : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // 連絡先の衝突を自動統合しない。値を出力せず、変更前に移行を停止する。
        migrationBuilder.Sql("""
            IF EXISTS (
                SELECT 1 FROM [Users]
                GROUP BY UPPER(LTRIM(RTRIM([Email])) COLLATE Latin1_General_100_CI_AS_SC) COLLATE Latin1_General_100_BIN2
                HAVING COUNT_BIG(*) > 1
            )
                THROW 51000, 'NormalizedEmail collision. Review contacts before migrating.', 1;
            """);

        migrationBuilder.DropIndex(name: "IX_Users_EntraObjectId", table: "Users");
        migrationBuilder.AlterColumn<Guid>(
            name: "EntraObjectId", table: "Users", type: "uniqueidentifier", nullable: true,
            oldClrType: typeof(Guid), oldType: "uniqueidentifier");
        migrationBuilder.CreateIndex(
            name: "IX_Users_EntraObjectId", table: "Users", column: "EntraObjectId",
            unique: true, filter: "[EntraObjectId] IS NOT NULL");
        migrationBuilder.AlterColumn<string>(
            name: "Status", table: "Users", type: "nvarchar(24)", maxLength: 24, nullable: false,
            oldClrType: typeof(string), oldType: "nvarchar(16)", oldMaxLength: 16);
        migrationBuilder.AddColumn<DateTime>(
            name: "SessionValidAfter", table: "Users", type: "datetime2", nullable: true);
        migrationBuilder.AddColumn<byte[]>(
            name: "RowVersion", table: "Users", type: "rowversion", rowVersion: true, nullable: false);
        migrationBuilder.AddColumn<string>(
            name: "NormalizedEmail", table: "Users", type: "nvarchar(256)", maxLength: 256,
            nullable: false, collation: "Latin1_General_100_BIN2",
            computedColumnSql: "UPPER(LTRIM(RTRIM([Email])) COLLATE Latin1_General_100_CI_AS_SC)", stored: true);
        migrationBuilder.CreateIndex(
            name: "IX_Users_NormalizedEmail", table: "Users", column: "NormalizedEmail", unique: true);

        migrationBuilder.CreateTable(
            name: "UserIdentities",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                IdentityProvider = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                Issuer = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false, collation: "Latin1_General_100_BIN2"),
                ExternalUserId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                RevokedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UserIdentities", x => x.Id);
                table.ForeignKey("FK_UserIdentities_Users_UserId", x => x.UserId, "Users", "UserId", onDelete: ReferentialAction.Restrict);
                table.CheckConstraint("CK_UserIdentities_IdentityProvider", "[IdentityProvider] = N'Firebase'");
            });
        migrationBuilder.CreateIndex(
            name: "IX_UserIdentities_Issuer_ExternalUserId", table: "UserIdentities",
            columns: new[] { "Issuer", "ExternalUserId" }, unique: true);
        migrationBuilder.CreateIndex(
            name: "IX_UserIdentities_UserId_IdentityProvider", table: "UserIdentities",
            columns: new[] { "UserId", "IdentityProvider" }, unique: true, filter: "[RevokedAt] IS NULL");

        migrationBuilder.AlterColumn<string>(
            name: "Action", table: "UserAuditLogs", type: "nvarchar(64)", maxLength: 64, nullable: false,
            oldClrType: typeof(string), oldType: "nvarchar(16)", oldMaxLength: 16);
        migrationBuilder.AlterColumn<string>(
            name: "Result", table: "UserAuditLogs", type: "nvarchar(64)", maxLength: 64, nullable: false,
            oldClrType: typeof(string), oldType: "nvarchar(16)", oldMaxLength: 16);
        migrationBuilder.AddColumn<string>(
            name: "ActorIdKind", table: "UserAuditLogs", type: "nvarchar(24)", maxLength: 24, nullable: false, defaultValue: "LegacyEntraOid");
        migrationBuilder.AddColumn<string>(
            name: "TargetIdKind", table: "UserAuditLogs", type: "nvarchar(24)", maxLength: 24, nullable: false, defaultValue: "LegacyEntraOid");
        migrationBuilder.AddColumn<string>(
            name: "ActorFirebaseUid", table: "UserAuditLogs", type: "nvarchar(128)", maxLength: 128, nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "OperationId", table: "UserAuditLogs", type: "nvarchar(64)", maxLength: 64, nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "CorrelationId", table: "UserAuditLogs", type: "nvarchar(64)", maxLength: 64, nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "VerificationMethod", table: "UserAuditLogs", type: "nvarchar(64)", maxLength: 64, nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "BeforeState", table: "UserAuditLogs", type: "nvarchar(1024)", maxLength: 1024, nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "AfterState", table: "UserAuditLogs", type: "nvarchar(1024)", maxLength: 1024, nullable: true);
        migrationBuilder.AddColumn<long>(
            name: "DesiredVersion", table: "UserAuditLogs", type: "bigint", nullable: true);
        migrationBuilder.CreateIndex(name: "IX_UserAuditLogs_OperationId", table: "UserAuditLogs", column: "OperationId");
        migrationBuilder.CreateIndex(name: "IX_UserAuditLogs_CorrelationId", table: "UserAuditLogs", column: "CorrelationId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
        => throw new NotSupportedException("identity と監査を保全するため、この移行の自動削除は許可しません。追加スキーマを保持して旧アプリへ戻してください。");
}
