using Microsoft.EntityFrameworkCore;

namespace UserManager.API.Infrastructures.Repository;

internal static class UserManagementModelConfiguration
{
    internal static void Configure(ModelBuilder modelBuilder)
    {
        var invitation = modelBuilder.Entity<UserInvitation>();
        invitation.ToTable("UserInvitations", table =>
            table.HasCheckConstraint("CK_UserInvitations_InitialRole", "[InitialRole] IN (N'User', N'Writer', N'Admin')"));
        invitation.HasKey(i => i.Id);
        invitation.Property(i => i.Email).HasMaxLength(256).IsRequired();
        invitation.Property(i => i.TokenHash).HasColumnType("binary(32)").IsRequired();
        invitation.HasIndex(i => i.TokenHash).IsUnique();
        invitation.Property(i => i.InitialRole).HasMaxLength(16).IsRequired();
        invitation.Property(i => i.CandidateIssuer).HasMaxLength(256).UseCollation("Latin1_General_100_BIN2");
        invitation.Property(i => i.CandidateFirebaseUid).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2");
        invitation.Property(i => i.CandidateProvider).HasMaxLength(32);
        invitation.Property(i => i.CandidateProviderSubject).HasMaxLength(256).UseCollation("Latin1_General_100_BIN2");
        invitation.Property(i => i.CandidateUserName).HasMaxLength(100);
        invitation.Property(i => i.MailboxChallengeHash).HasColumnType("binary(32)");
        invitation.Property(i => i.VerificationMethod).HasMaxLength(64);
        invitation.Property(i => i.VerificationChallengeHash).HasColumnType("binary(32)");
        invitation.Property(i => i.RowVersion).IsRowVersion();
        invitation.HasOne<User>().WithMany().HasForeignKey(i => i.TargetUserId).OnDelete(DeleteBehavior.Restrict);
        invitation.HasOne<User>().WithMany().HasForeignKey(i => i.CreatedBy).OnDelete(DeleteBehavior.Restrict);
        invitation.HasOne<User>().WithMany().HasForeignKey(i => i.ApprovedBy).OnDelete(DeleteBehavior.Restrict);
        invitation.HasIndex(i => new { i.CandidateIssuer, i.CandidateFirebaseUid });
        invitation.HasIndex(i => i.ExpiresAt);

        var sync = modelBuilder.Entity<ClaimsSyncState>();
        sync.ToTable("ClaimsSyncStates", table =>
        {
            table.HasCheckConstraint("CK_ClaimsSyncStates_Versions",
                "[DesiredVersion] BETWEEN 1 AND 9007199254740991 AND ([SyncedVersion] IS NULL OR [SyncedVersion] BETWEEN 1 AND [DesiredVersion])");
            table.HasCheckConstraint("CK_ClaimsSyncStates_Status",
                "[Status] IN (N'Pending', N'Synced', N'Error', N'Unknown')");
            table.HasCheckConstraint("CK_ClaimsSyncStates_Actions",
                "[PendingActions] BETWEEN 0 AND 15 AND ([PendingActions] & 6) <> 6");
            table.HasCheckConstraint("CK_ClaimsSyncStates_AttemptCount", "[AttemptCount] >= 0");
        });
        sync.HasKey(s => s.UserId);
        sync.Property(s => s.UserId).ValueGeneratedNever();
        sync.HasOne<User>().WithOne().HasForeignKey<ClaimsSyncState>(s => s.UserId).OnDelete(DeleteBehavior.Restrict);
        sync.Property(s => s.Status).HasMaxLength(16).IsRequired();
        sync.Property(s => s.LastErrorCode).HasMaxLength(64);
        sync.Property(s => s.RowVersion).IsRowVersion();
        sync.HasIndex(s => new { s.Status, s.NextAttemptAt });

        var audit = modelBuilder.Entity<UserAuditLog>();
        audit.Property(l => l.IsOperationReceipt).HasDefaultValue(false);
        audit.Property(l => l.RequestHash).HasColumnType("binary(32)");
        audit.Property(l => l.OperationId).UseCollation("Latin1_General_100_BIN2");
        audit.Property(l => l.ActorFirebaseIssuer).HasMaxLength(256).UseCollation("Latin1_General_100_BIN2");
        audit.Property(l => l.ActorFirebaseUid).UseCollation("Latin1_General_100_BIN2");
        audit.HasIndex(l => new { l.ActorUserId, l.Action, l.OperationId })
            .IsUnique().HasFilter("[IsOperationReceipt] = 1 AND [ActorIdKind] = N'InternalUserId'");
        audit.HasIndex(l => new { l.ActorFirebaseIssuer, l.ActorFirebaseUid, l.Action, l.OperationId })
            .IsUnique().HasFilter("[IsOperationReceipt] = 1 AND [ActorIdKind] = N'FirebaseUid'");
        audit.HasIndex(l => new { l.OperationId, l.Action })
            .IsUnique().HasFilter("[IsOperationReceipt] = 1 AND [ActorIdKind] = 'MaintenanceOperator'");
        audit.ToTable("UserAuditLogs", table => table.HasCheckConstraint("CK_UserAuditLogs_OperationReceipt",
            """
            [IsOperationReceipt] = 0 OR (
                [OperationId] IS NOT NULL AND LEN([OperationId]) > 0 AND [RequestHash] IS NOT NULL AND (
                    ([Result] = N'Success' AND [ActorIdKind] IN (N'InternalUserId', N'MaintenanceOperator') AND [TargetIdKind] = N'InternalUserId')
                    OR ([ActorIdKind] = N'FirebaseUid' AND [ActorFirebaseIssuer] IS NOT NULL
                        AND [ActorFirebaseUid] IS NOT NULL AND [TargetIdKind] = N'InvitationId'
                        AND [Result] IN (N'Success', N'Failure'))
                )
            )
            """));
    }
}
