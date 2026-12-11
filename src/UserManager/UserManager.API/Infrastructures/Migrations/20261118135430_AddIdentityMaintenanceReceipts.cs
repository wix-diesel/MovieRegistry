using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UserManager.API.Infrastructures.Migrations
{
    /// <inheritdoc />
    public partial class AddIdentityMaintenanceReceipts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_UserAuditLogs_OperationReceipt",
                table: "UserAuditLogs");

            migrationBuilder.CreateIndex(
                name: "IX_UserAuditLogs_OperationId_Action",
                table: "UserAuditLogs",
                columns: new[] { "OperationId", "Action" },
                unique: true,
                filter: "[IsOperationReceipt] = 1 AND [ActorIdKind] = 'MaintenanceOperator'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_UserAuditLogs_OperationReceipt",
                table: "UserAuditLogs",
                sql: "[IsOperationReceipt] = 0 OR (\n    [OperationId] IS NOT NULL AND LEN([OperationId]) > 0 AND [RequestHash] IS NOT NULL AND (\n        ([Result] = N'Success' AND [ActorIdKind] IN (N'InternalUserId', N'MaintenanceOperator') AND [TargetIdKind] = N'InternalUserId')\n        OR ([ActorIdKind] = N'FirebaseUid' AND [ActorFirebaseIssuer] IS NOT NULL\n            AND [ActorFirebaseUid] IS NOT NULL AND [TargetIdKind] = N'InvitationId'\n            AND [Result] IN (N'Success', N'Failure'))\n    )\n)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_UserAuditLogs_OperationId_Action",
                table: "UserAuditLogs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_UserAuditLogs_OperationReceipt",
                table: "UserAuditLogs");

            migrationBuilder.AddCheckConstraint(
                name: "CK_UserAuditLogs_OperationReceipt",
                table: "UserAuditLogs",
                sql: "[IsOperationReceipt] = 0 OR (\n    [OperationId] IS NOT NULL AND LEN([OperationId]) > 0 AND [RequestHash] IS NOT NULL AND (\n        ([Result] = N'Success' AND [ActorIdKind] = N'InternalUserId' AND [TargetIdKind] = N'InternalUserId')\n        OR ([ActorIdKind] = N'FirebaseUid' AND [ActorFirebaseIssuer] IS NOT NULL\n            AND [ActorFirebaseUid] IS NOT NULL AND [TargetIdKind] = N'InvitationId'\n            AND [Result] IN (N'Success', N'Failure'))\n    )\n)");
        }
    }
}
