using Microsoft.EntityFrameworkCore;

namespace UserManager.API.Infrastructures.Repository;

/// <summary>
/// UserManager.API の EF Core DbContext。
/// </summary>
public class UserDbContext : DbContext
{
    /// <summary>
    /// ユーザーテーブル
    /// </summary>
    public DbSet<User> Users { get; set; } = null!;

    /// <summary>
    /// 監査ログテーブル
    /// </summary>
    public DbSet<UserAuditLog> UserAuditLogs { get; set; } = null!;

    /// <summary>外部認証 ID の対応テーブル。</summary>
    public DbSet<UserIdentity> UserIdentities { get; set; } = null!;

    /// <summary>招待と本人確認申請。</summary>
    public DbSet<UserInvitation> UserInvitations { get; set; } = null!;

    /// <summary>ユーザーごとの永続的な同期予定。</summary>
    public DbSet<ClaimsSyncState> ClaimsSyncStates { get; set; } = null!;

    /// <summary>フレンドコード。</summary>
    public DbSet<FriendCode> FriendCodes => Set<FriendCode>();

    /// <summary>本人ごとのフレンド登録。</summary>
    public DbSet<FriendRegistration> FriendRegistrations => Set<FriendRegistration>();

    /// <summary>利用規約とプライバシーポリシーの版。</summary>
    public DbSet<DocumentVersion> DocumentVersions => Set<DocumentVersion>();

    /// <summary>文書の操作履歴。</summary>
    public DbSet<DocumentAction> DocumentActions => Set<DocumentAction>();

    /// <summary>文書の初版免除。</summary>
    public DbSet<InitialDocumentExemption> InitialDocumentExemptions => Set<InitialDocumentExemption>();

    internal DbSet<InitialDocumentExemptionRun> InitialDocumentExemptionRuns => Set<InitialDocumentExemptionRun>();

    /// <summary>指定された接続構成でコンテキストを生成する。</summary>
    public UserDbContext(DbContextOptions<UserDbContext> options) : base(options)
    {
    }

    /// <summary>本人の行を更新用に読み取り、他の更新と直列化する。</summary>
    internal IQueryable<User> UserForUpdate(Guid userId) => Users.FromSql($"""
        SELECT * FROM [Users] WITH (UPDLOCK, ROWLOCK) WHERE [UserId] = {userId}
        """);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<DocumentVersion>(document =>
        {
            document.HasKey(d => new { d.Kind, d.Version });
            document.Property(d => d.Kind).HasMaxLength(16).UseCollation("Latin1_General_100_BIN2");
            document.Property(d => d.MarkdownSha256).HasMaxLength(64).IsUnicode(false);
            document.HasIndex(d => new { d.Kind, d.EffectiveAt }).IsUnique();
            document.ToTable("DocumentVersions", table =>
            {
                table.HasCheckConstraint("CK_DocumentVersions_Kind", "[Kind] IN ('Terms', 'Privacy')");
                table.HasCheckConstraint("CK_DocumentVersions_Version", "[Version] >= 1");
                table.HasCheckConstraint("CK_DocumentVersions_RequiresAction",
                    "[RequiresAction] = 1 OR ([Kind] = 'Privacy' AND [Version] > 1)");
                table.HasCheckConstraint("CK_DocumentVersions_PublishedAt", "[PublishedAt] <= [EffectiveAt]");
                table.HasCheckConstraint("CK_DocumentVersions_CancelledAt",
                    "[CancelledAt] IS NULL OR [CancelledAt] < [EffectiveAt]");
                table.HasCheckConstraint("CK_DocumentVersions_BodySource",
                    "([Body] IS NOT NULL AND [MarkdownSha256] IS NULL) OR ([Body] IS NULL AND [MarkdownSha256] IS NOT NULL)");
            });
        });

        var action = modelBuilder.Entity<DocumentAction>();
        action.HasKey(a => new { a.UserId, a.Kind, a.Version });
        action.Property(a => a.Kind).HasMaxLength(16).UseCollation("Latin1_General_100_BIN2");
        action.Property(a => a.Action).HasMaxLength(16).UseCollation("Latin1_General_100_BIN2");
        action.Property(a => a.Source).HasMaxLength(64);
        action.Property(a => a.ActedAt).HasDefaultValueSql("SYSUTCDATETIME()")
            .HasConversion(v => v.ToUniversalTime(), v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
        action.HasOne<User>().WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Restrict);
        action.HasOne<DocumentVersion>().WithMany().HasForeignKey(a => new { a.Kind, a.Version })
            .OnDelete(DeleteBehavior.Restrict);
        action.ToTable("DocumentActions", table =>
        {
            table.HasCheckConstraint("CK_DocumentActions_Action",
                "([Kind] = 'Terms' AND [Action] = 'Agree') OR ([Kind] = 'Privacy' AND [Action] = 'Acknowledge')");
            table.HasCheckConstraint("CK_DocumentActions_Source", "LEN([Source]) > 0");
        });

        var exemption = modelBuilder.Entity<InitialDocumentExemption>();
        exemption.HasKey(e => new { e.UserId, e.Kind });
        exemption.Property(e => e.Kind).HasMaxLength(16).UseCollation("Latin1_General_100_BIN2");
        exemption.HasOne<User>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Restrict);
        exemption.HasOne<DocumentVersion>().WithMany().HasForeignKey(e => new { e.Kind, e.Version })
            .OnDelete(DeleteBehavior.Restrict);
        exemption.ToTable("InitialDocumentExemptions", table =>
            table.HasCheckConstraint("CK_InitialDocumentExemptions_Version", "[Version] = 1"));

        modelBuilder.Entity<InitialDocumentExemptionRun>(run =>
        {
            run.Property(r => r.Id).ValueGeneratedNever();
            run.ToTable("InitialDocumentExemptionRuns", table =>
                table.HasCheckConstraint("CK_InitialDocumentExemptionRuns_Counts",
                    "[Id] = 1 AND [UserCount] >= 0 AND [TermsCount] = [UserCount] AND [PrivacyCount] = [UserCount]"));
        });

        modelBuilder.Entity<User>().HasKey(u => u.UserId);

        // 主キーは DB 側で採番する（SQL Server の連番 GUID）
        modelBuilder.Entity<User>()
            .Property(u => u.UserId)
            .HasDefaultValueSql("NEWSEQUENTIALID()")
            .ValueGeneratedOnAdd();

        // Entra OID はログイン突合に使うため一意制約を付与する
        modelBuilder.Entity<User>()
            .HasIndex(u => u.EntraObjectId)
            .IsUnique()
            .HasFilter("[EntraObjectId] IS NOT NULL");

        modelBuilder.Entity<User>()
            .Property(u => u.Email)
            .HasMaxLength(256);
        modelBuilder.Entity<User>()
            .HasIndex(u => u.Email)
            .IsUnique();

        modelBuilder.Entity<User>()
            .Property(u => u.NormalizedEmail)
            .HasMaxLength(256)
            .UseCollation("Latin1_General_100_BIN2")
            .HasComputedColumnSql("UPPER(LTRIM(RTRIM([Email])) COLLATE Latin1_General_100_CI_AS_SC)", stored: true);
        modelBuilder.Entity<User>().HasIndex(u => u.NormalizedEmail).IsUnique();
        modelBuilder.Entity<User>().Property(u => u.RowVersion).IsRowVersion();

        modelBuilder.Entity<User>()
            .Property(u => u.UserName)
            .HasMaxLength(100)
            .IsRequired();

        modelBuilder.Entity<User>()
            .Property(u => u.Role)
            .HasMaxLength(16)
            .IsRequired();

        modelBuilder.Entity<User>()
            .Property(u => u.Status)
            .HasMaxLength(24)
            .IsRequired();

        var identity = modelBuilder.Entity<UserIdentity>();
        identity.ToTable("UserIdentities", table =>
            table.HasCheckConstraint("CK_UserIdentities_IdentityProvider", "[IdentityProvider] = N'Firebase'"));
        identity.HasKey(i => i.Id);
        identity.Property(i => i.IdentityProvider).HasMaxLength(16).UseCollation("Latin1_General_100_BIN2").IsRequired();
        identity.Property(i => i.Issuer).HasMaxLength(256).UseCollation("Latin1_General_100_BIN2").IsRequired();
        identity.Property(i => i.ExternalUserId).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2").IsRequired();
        identity.HasOne<User>().WithMany().HasForeignKey(i => i.UserId).OnDelete(DeleteBehavior.Restrict);
        identity.HasIndex(i => new { i.Issuer, i.ExternalUserId }).IsUnique();
        identity.HasIndex(i => new { i.UserId, i.IdentityProvider }).IsUnique().HasFilter("[RevokedAt] IS NULL");

        modelBuilder.Entity<UserAuditLog>().HasKey(l => l.Id);

        modelBuilder.Entity<UserAuditLog>()
            .Property(l => l.Action)
            .HasMaxLength(64)
            .IsRequired();

        modelBuilder.Entity<UserAuditLog>()
            .Property(l => l.Result)
            .HasMaxLength(64)
            .IsRequired();

        modelBuilder.Entity<UserAuditLog>()
            .Property(l => l.ActorEmail)
            .HasMaxLength(256);

        modelBuilder.Entity<UserAuditLog>()
            .Property(l => l.TargetEmail)
            .HasMaxLength(256);

        modelBuilder.Entity<UserAuditLog>()
            .Property(l => l.Detail)
            .HasMaxLength(1024);

        var audit = modelBuilder.Entity<UserAuditLog>();
        audit.Property(l => l.ActorIdKind).HasMaxLength(24).HasDefaultValue(UserAuditIdKinds.LegacyEntraOid).IsRequired();
        audit.Property(l => l.TargetIdKind).HasMaxLength(24).HasDefaultValue(UserAuditIdKinds.LegacyEntraOid).IsRequired();
        audit.Property(l => l.ActorFirebaseUid).HasMaxLength(128);
        audit.Property(l => l.OperationId).HasMaxLength(64);
        audit.Property(l => l.CorrelationId).HasMaxLength(64);
        audit.Property(l => l.VerificationMethod).HasMaxLength(64);
        audit.Property(l => l.BeforeState).HasMaxLength(1024);
        audit.Property(l => l.AfterState).HasMaxLength(1024);
        audit.HasIndex(l => l.OperationId);
        audit.HasIndex(l => l.CorrelationId);
        audit.HasIndex(l => l.CreatedAt);

        var code = modelBuilder.Entity<FriendCode>();
        code.HasKey(c => c.UserId);
        code.Property(c => c.Code).HasMaxLength(16).IsUnicode(false);
        code.HasIndex(c => c.Code).IsUnique();
        code.HasOne<User>().WithOne().HasForeignKey<FriendCode>(c => c.UserId).OnDelete(DeleteBehavior.Cascade);

        var registration = modelBuilder.Entity<FriendRegistration>();
        registration.HasKey(r => new { r.UserId, r.FriendId });
        registration.HasOne<User>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Restrict);
        registration.HasOne<User>().WithMany().HasForeignKey(r => r.FriendId).OnDelete(DeleteBehavior.Restrict);

        UserManagementModelConfiguration.Configure(modelBuilder);
    }
}
