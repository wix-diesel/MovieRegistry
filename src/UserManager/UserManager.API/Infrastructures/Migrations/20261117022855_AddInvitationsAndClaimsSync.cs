using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UserManager.API.Infrastructures.Migrations
{
    /// <inheritdoc />
    public partial class AddInvitationsAndClaimsSync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "OperationId",
                table: "UserAuditLogs",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true,
                collation: "Latin1_General_100_BIN2",
                oldClrType: typeof(string),
                oldType: "nvarchar(64)",
                oldMaxLength: 64,
                oldNullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsOperationReceipt",
                table: "UserAuditLogs",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<byte[]>(
                name: "RequestHash",
                table: "UserAuditLogs",
                type: "binary(32)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ClaimsSyncStates",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DesiredVersion = table.Column<long>(type: "bigint", nullable: false),
                    SyncedVersion = table.Column<long>(type: "bigint", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    PendingActions = table.Column<int>(type: "int", nullable: false),
                    LastAttemptAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    NextAttemptAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    AttemptCount = table.Column<int>(type: "int", nullable: false),
                    LastErrorCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClaimsSyncStates", x => x.UserId);
                    table.CheckConstraint("CK_ClaimsSyncStates_Actions", "[PendingActions] BETWEEN 0 AND 15 AND ([PendingActions] & 6) <> 6");
                    table.CheckConstraint("CK_ClaimsSyncStates_AttemptCount", "[AttemptCount] >= 0");
                    table.CheckConstraint("CK_ClaimsSyncStates_Status", "[Status] IN (N'Pending', N'Synced', N'Error', N'Unknown')");
                    table.CheckConstraint("CK_ClaimsSyncStates_Versions", "[DesiredVersion] BETWEEN 1 AND 9007199254740991 AND ([SyncedVersion] IS NULL OR [SyncedVersion] BETWEEN 1 AND [DesiredVersion])");
                    table.ForeignKey(
                        name: "FK_ClaimsSyncStates_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "UserInvitations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    TokenHash = table.Column<byte[]>(type: "binary(32)", nullable: false),
                    InitialRole = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    TargetUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ExpiresAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    AcceptedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RevokedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CandidateIssuer = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true, collation: "Latin1_General_100_BIN2"),
                    CandidateFirebaseUid = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    CandidateProvider = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    CandidateProviderSubject = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true, collation: "Latin1_General_100_BIN2"),
                    ClaimedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    VerificationMethod = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    VerificationChallengeHash = table.Column<byte[]>(type: "binary(32)", nullable: true),
                    VerificationExpiresAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    VerifiedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ApprovedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ApprovedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserInvitations", x => x.Id);
                    table.CheckConstraint("CK_UserInvitations_InitialRole", "[InitialRole] IN (N'User', N'Writer', N'Admin')");
                    table.ForeignKey(
                        name: "FK_UserInvitations_Users_ApprovedBy",
                        column: x => x.ApprovedBy,
                        principalTable: "Users",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_UserInvitations_Users_CreatedBy",
                        column: x => x.CreatedBy,
                        principalTable: "Users",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_UserInvitations_Users_TargetUserId",
                        column: x => x.TargetUserId,
                        principalTable: "Users",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_UserAuditLogs_ActorUserId_Action_OperationId",
                table: "UserAuditLogs",
                columns: new[] { "ActorUserId", "Action", "OperationId" },
                unique: true,
                filter: "[IsOperationReceipt] = 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_UserAuditLogs_OperationReceipt",
                table: "UserAuditLogs",
                sql: "[IsOperationReceipt] = 0 OR ([OperationId] IS NOT NULL AND LEN([OperationId]) > 0 AND [RequestHash] IS NOT NULL AND [Result] = N'Success' AND [ActorIdKind] = N'InternalUserId' AND [TargetIdKind] = N'InternalUserId')");

            migrationBuilder.CreateIndex(
                name: "IX_ClaimsSyncStates_Status_NextAttemptAt",
                table: "ClaimsSyncStates",
                columns: new[] { "Status", "NextAttemptAt" });

            migrationBuilder.CreateIndex(
                name: "IX_UserInvitations_ApprovedBy",
                table: "UserInvitations",
                column: "ApprovedBy");

            migrationBuilder.CreateIndex(
                name: "IX_UserInvitations_CandidateIssuer_CandidateFirebaseUid",
                table: "UserInvitations",
                columns: new[] { "CandidateIssuer", "CandidateFirebaseUid" });

            migrationBuilder.CreateIndex(
                name: "IX_UserInvitations_CreatedBy",
                table: "UserInvitations",
                column: "CreatedBy");

            migrationBuilder.CreateIndex(
                name: "IX_UserInvitations_ExpiresAt",
                table: "UserInvitations",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_UserInvitations_TargetUserId",
                table: "UserInvitations",
                column: "TargetUserId");

            migrationBuilder.CreateIndex(
                name: "IX_UserInvitations_TokenHash",
                table: "UserInvitations",
                column: "TokenHash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("招待・同期・監査履歴を保全するため、この移行の自動削除は許可しません。追加スキーマを保持して利用を停止してください。");
    }
}
