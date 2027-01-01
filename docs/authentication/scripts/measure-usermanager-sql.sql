-- UserManager の行数とページ割当だけを出力する。業務テーブルへの書き込みは行わない。
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET LOCK_TIMEOUT 5000;

IF NOT EXISTS (
    SELECT 1 FROM sys.databases
    WHERE database_id = DB_ID() AND snapshot_isolation_state = 1
)
    THROW 51000, N'SNAPSHOT が有効な UserManager DB または復元コピーを指定してください。', 1;

SET TRANSACTION ISOLATION LEVEL SNAPSHOT;
BEGIN TRANSACTION;

DECLARE @measuredAtUtc datetime2(7) = SYSUTCDATETIME();
DECLARE @databaseCollation sysname = CONVERT(sysname, DATABASEPROPERTYEX(DB_NAME(), 'Collation'));
DECLARE @emailCollation sysname = (
    SELECT collation_name FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.Users', N'U') AND name = N'Email'
);

WITH Counts AS (
    SELECT N'Users' AS Entity, COUNT_BIG(*) AS ExactRows FROM dbo.Users
    UNION ALL SELECT N'UserIdentities', COUNT_BIG(*) FROM dbo.UserIdentities
    UNION ALL SELECT N'UserInvitations', COUNT_BIG(*) FROM dbo.UserInvitations
    UNION ALL SELECT N'ClaimsSyncStates', COUNT_BIG(*) FROM dbo.ClaimsSyncStates
    UNION ALL SELECT N'UserAuditLogs', COUNT_BIG(*) FROM dbo.UserAuditLogs
    UNION ALL SELECT N'FriendCodes', COUNT_BIG(*) FROM dbo.FriendCodes
    UNION ALL SELECT N'FriendRegistrations', COUNT_BIG(*) FROM dbo.FriendRegistrations
    UNION ALL SELECT N'DocumentVersions', COUNT_BIG(*) FROM dbo.DocumentVersions
    UNION ALL SELECT N'DocumentActions', COUNT_BIG(*) FROM dbo.DocumentActions
    UNION ALL SELECT N'InitialDocumentExemptions', COUNT_BIG(*) FROM dbo.InitialDocumentExemptions
    UNION ALL SELECT N'InitialDocumentExemptionRuns', COUNT_BIG(*) FROM dbo.InitialDocumentExemptionRuns
),
Allocation AS (
    SELECT object_id,
        SUM(used_page_count) * 8192 AS UsedBytes,
        SUM(reserved_page_count) * 8192 AS ReservedBytes,
        SUM(CASE WHEN index_id > 1 THEN reserved_page_count ELSE 0 END) * 8192 AS NonclusteredReservedBytes
    FROM sys.dm_db_partition_stats
    GROUP BY object_id
)
SELECT @measuredAtUtc AS MeasuredAtUtc, @databaseCollation AS DatabaseCollation,
    @emailCollation AS UsersEmailCollation, c.Entity, c.ExactRows,
    a.UsedBytes, a.ReservedBytes, a.NonclusteredReservedBytes
FROM Counts AS c
LEFT JOIN Allocation AS a ON a.object_id = OBJECT_ID(N'dbo.' + c.Entity, N'U')
ORDER BY c.Entity;

COMMIT TRANSACTION;
