-- Register の調査用 SQL 入力だけを対象とする。詳細は docs/ImportPayloadCleanup.md を参照。
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Apply bit = 0;
DECLARE @Approved TABLE (TaskId uniqueidentifier PRIMARY KEY, CompletedAt datetime2(7) NOT NULL);
DECLARE @Held TABLE (TaskId uniqueidentifier PRIMARY KEY);
-- 保全中の ID と、承認済みの ID・完了時刻をこの位置で登録する。

DECLARE @Cutoff datetime2(7) = DATEADD(day, -30, SYSUTCDATETIME());
DECLARE @Expected int = (SELECT COUNT(*) FROM @Approved);

IF @Apply = 0
BEGIN
    SELECT t.TaskId, t.CompletedAt, DATALENGTH(p.Json) AS PayloadBytes,
           COUNT_BIG(*) OVER () AS CandidateCount,
           SUM(DATALENGTH(p.Json)) OVER () AS TotalBytes
    FROM dbo.ImportTasks AS t
    INNER JOIN dbo.ImportPayloads AS p ON p.TaskId = t.TaskId
    WHERE t.Status = N'Error' AND t.CompletedAt <= @Cutoff
      AND t.ProcessingLeaseId IS NULL AND t.ProcessingLeaseExpiresAt IS NULL
      AND DATALENGTH(t.PayloadFilePath) = 0
      AND NOT EXISTS (SELECT 1 FROM @Held AS h WHERE h.TaskId = t.TaskId)
    ORDER BY t.CompletedAt, t.TaskId;
    RETURN;
END;

IF @Apply IS NULL OR @Expected NOT BETWEEN 1 AND 100 OR @@TRANCOUNT <> 0
    THROW 51010, N'専用接続で承認済みの入力を 1～100 件指定してください。', 1;

BEGIN TRANSACTION;

DELETE p
FROM dbo.ImportPayloads AS p
INNER JOIN @Approved AS a ON a.TaskId = p.TaskId
INNER JOIN dbo.ImportTasks AS t WITH (UPDLOCK, HOLDLOCK)
    ON t.TaskId = a.TaskId AND t.CompletedAt = a.CompletedAt
WHERE t.Status = N'Error' AND t.CompletedAt <= @Cutoff
  AND t.ProcessingLeaseId IS NULL AND t.ProcessingLeaseExpiresAt IS NULL
  AND DATALENGTH(t.PayloadFilePath) = 0
  AND NOT EXISTS (SELECT 1 FROM @Held AS h WHERE h.TaskId = t.TaskId);

DECLARE @Deleted int = @@ROWCOUNT;
IF @Deleted <> @Expected
BEGIN
    ROLLBACK TRANSACTION;
    THROW 51011, N'保全対象、状態変更または削除済みの入力があるため全件取り消しました。', 1;
END;

COMMIT TRANSACTION;
SELECT DB_NAME() AS DatabaseName, SYSUTCDATETIME() AS DeletedAtUtc,
       @Cutoff AS CutoffUtc, @Deleted AS DeletedCount;
