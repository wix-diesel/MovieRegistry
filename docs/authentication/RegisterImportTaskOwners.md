# Register の旧インポートタスクの所有者補完

`AddImportTaskRequester` を適用すると、既存タスクの依頼者種別は `Unknown` になります。`RequestedByUserId` と履歴は保持されます。通常の `/api/v1/tasks` は本人のタスクを返します。所有者不明のタスクは管理者専用の `GET /api/v1/admin/tasks`、`GET /api/v1/admin/tasks/{taskId}`、`DELETE /api/v1/admin/tasks/{taskId}` で扱います。取消は Ready 状態に限ります。

## コピー DB での照合と適用

1. Register DB をバックアップし、まずコピー DB にマイグレーションを適用します。
2. 作業 #570 の照合済みの旧 Entra OID と内部ユーザー ID の対応を使います。旧 `RequestedByUserId` がその人間の OID と確認できたタスク ID を選びます。旧列に含まれ得るサービス OID やメールなどから生成された GUID は、対応が確認できない限り補完しません。
3. Register DB の同一接続内で、照合結果を次の一時テーブルに投入します。実データを含む対応表は保守用の接続で扱います。

   ```sql
   CREATE TABLE #VerifiedImportTaskOwners (
       TaskId uniqueidentifier NOT NULL PRIMARY KEY,
       LegacyOid uniqueidentifier NOT NULL,
       AppUserId uniqueidentifier NOT NULL
   );
   ```

4. 同じ接続で [補完スクリプト](scripts/backfill-register-import-task-owners.sql) を独立したバッチとして実行します。適用済みの同じ対応は再実行できます。タスク ID や旧 OID の不一致、異なる既存の対応、サービス主体が含まれると、バッチ全体がロールバックされます。
5. コピー DB でタスク件数、旧 GUID、状態、結果、ペイロード参照が保持されていることと、本人から参照できる範囲を確認します。旧タスクの受付時バージョンは不明のため、`RequestedClaimsVersion` は空欄のままです。

切替や補完を取り消す場合は、受付とワーカーを停止してタスクとペイロードを保持します。利用者への公開範囲は補完の根拠が確認できる状態に保ちます。
