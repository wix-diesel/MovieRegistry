namespace IdentityMigration.CLI;

/// <summary>メールを取得せず、既存の内部ID・旧OID・画像参照を照合する。</summary>
internal sealed record UserRow(Guid AppUserId, Guid? LegacyOid, string? ThumbnailUrl);

/// <summary>個人データのキーと全列のダイジェストを保全確認に使う。</summary>
internal sealed record PersonalRow(string Kind, Guid OwnerId, long EntityId, string Digest);

/// <summary>適用直前と適用後で比較する読取スナップショット。</summary>
internal sealed record MigrationSnapshot(UserRow[] Users, PersonalRow[] PersonalRows);

/// <summary>既存DBに明記されたID同士だけを対応させる。</summary>
internal sealed record OwnerPair(Guid AppUserId, Guid DataOwnerId);

/// <summary>個人データや例外本文を含めずに問題を特定する。</summary>
internal sealed record MigrationProblem(string Code, string Reference);

/// <summary>各テーブルの件数と内容のダイジェスト。</summary>
internal sealed record DataInventory(string Kind, int Count, int Owners, string Digest);

/// <summary>アクセス制限したファイルへ出力する照合結果。GUIDを含むためログへ転記しない。</summary>
internal sealed record MigrationReport(
    string Fingerprint, int UserCount, OwnerPair[] ExpectedMappings,
    DataInventory[] PersonalData, OwnerInventory[] Owners, MigrationProblem[] Problems, int MissingMappings,
    bool CanApply, bool CutoverReady);

/// <summary>既知・孤立を問わず所有者ごとに各テーブルの件数を示す。管理者限定ファイル専用。</summary>
internal sealed record OwnerInventory(Guid DataOwnerId, string Reference, IReadOnlyDictionary<string, int> Counts);
