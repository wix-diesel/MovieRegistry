using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UserManager.API.Infrastructures.Migrations
{
    /// <inheritdoc />
    public partial class AddInvitationRegistration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_UserAuditLogs_ActorUserId_Action_OperationId",
                table: "UserAuditLogs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_UserAuditLogs_OperationReceipt",
                table: "UserAuditLogs");

            migrationBuilder.AddColumn<bool>(
                name: "CandidateEmailMatches",
                table: "UserInvitations",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CandidateUserName",
                table: "UserInvitations",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "MailboxChallengeHash",
                table: "UserInvitations",
                type: "binary(32)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "MailboxExpiresAt",
                table: "UserInvitations",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MailboxFailedAttempts",
                table: "UserInvitations",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AlterColumn<string>(
                name: "ActorFirebaseUid",
                table: "UserAuditLogs",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true,
                collation: "Latin1_General_100_BIN2",
                oldClrType: typeof(string),
                oldType: "nvarchar(128)",
                oldMaxLength: 128,
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ActorFirebaseIssuer",
                table: "UserAuditLogs",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.CreateIndex(
                name: "IX_UserAuditLogs_ActorFirebaseIssuer_ActorFirebaseUid_Action_OperationId",
                table: "UserAuditLogs",
                columns: new[] { "ActorFirebaseIssuer", "ActorFirebaseUid", "Action", "OperationId" },
                unique: true,
                filter: "[IsOperationReceipt] = 1 AND [ActorIdKind] = N'FirebaseUid'");

            migrationBuilder.CreateIndex(
                name: "IX_UserAuditLogs_ActorUserId_Action_OperationId",
                table: "UserAuditLogs",
                columns: new[] { "ActorUserId", "Action", "OperationId" },
                unique: true,
                filter: "[IsOperationReceipt] = 1 AND [ActorIdKind] = N'InternalUserId'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_UserAuditLogs_OperationReceipt",
                table: "UserAuditLogs",
                sql: "[IsOperationReceipt] = 0 OR (\n    [OperationId] IS NOT NULL AND LEN([OperationId]) > 0 AND [RequestHash] IS NOT NULL AND (\n        ([Result] = N'Success' AND [ActorIdKind] = N'InternalUserId' AND [TargetIdKind] = N'InternalUserId')\n        OR ([ActorIdKind] = N'FirebaseUid' AND [ActorFirebaseIssuer] IS NOT NULL\n            AND [ActorFirebaseUid] IS NOT NULL AND [TargetIdKind] = N'InvitationId'\n            AND [Result] IN (N'Success', N'Failure'))\n    )\n)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("申請と確認の履歴を保全するため、招待申請のスキーマは自動で戻せません。");
        }
    }
}
