-- 照合済みのタスクだけを同じ接続で一括補完する。
SET XACT_ABORT ON;

IF OBJECT_ID(N'tempdb..#VerifiedImportTaskOwners') IS NULL
    THROW 51000, N'照合済みの対応表が必要です。', 1;

IF NOT EXISTS (SELECT 1 FROM #VerifiedImportTaskOwners)
   OR EXISTS (
        SELECT 1 FROM #VerifiedImportTaskOwners
        WHERE TaskId = '00000000-0000-0000-0000-000000000000'
           OR LegacyOid = '00000000-0000-0000-0000-000000000000'
           OR AppUserId = '00000000-0000-0000-0000-000000000000')
    THROW 51001, N'対応表に有効なタスク ID、旧 OID、内部ユーザー ID が必要です。', 1;

BEGIN TRANSACTION;

UPDATE task
SET ActorKind = N'Human', RequestedByAppUserId = mapping.AppUserId
FROM dbo.ImportTasks AS task
INNER JOIN #VerifiedImportTaskOwners AS mapping
    ON task.TaskId = mapping.TaskId AND task.RequestedByUserId = mapping.LegacyOid
WHERE task.ActorKind IN (N'Unknown', N'Human')
  AND task.RequestedByAppUserId IS NULL
  AND task.RequestedByClientId IS NULL AND task.RequestedClaimsVersion IS NULL;

IF EXISTS (
    SELECT 1 FROM #VerifiedImportTaskOwners AS mapping
    WHERE NOT EXISTS (
        SELECT 1 FROM dbo.ImportTasks AS task WITH (UPDLOCK, HOLDLOCK)
        WHERE task.TaskId = mapping.TaskId AND task.RequestedByUserId = mapping.LegacyOid
          AND task.ActorKind = N'Human' AND task.RequestedByAppUserId = mapping.AppUserId
          AND task.RequestedByClientId IS NULL AND task.RequestedClaimsVersion IS NULL))
    THROW 51002, N'既存タスクと一致しない対応があるため、一括補完を中止しました。', 1;

COMMIT TRANSACTION;
