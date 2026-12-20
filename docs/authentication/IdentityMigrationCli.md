# 既存GUID・旧OIDの照合と対応表投入（作業06 / #570）

採用設計 A4 / B6 / D2。実行入口は `src/UserManager/IdentityMigration.CLI`。
API host・Firebase・Graphを起動せず、UserManagerの `Users.UserId → EntraObjectId` を明示された既存IDとして読み取る。
メールはSELECTも照合も行わない。所有・映画メモ・共有同意・作品別共有除外・Wishlist・映画レビュー・人物レビューのキーと全列、UserManagerの内部GUID・OID・画像参照を指紋へ含める。
個人データを持たない既存ユーザーも投入対象。過去ImportTaskの補完は #595 の別作業。

## 実行前

1. 両DBとBlob、既存対応表、使用するコミットと設定をバックアップし、コピーDBへ復元できることを確認する。
2. 両DBに最新のマイグレーションを適用する。映画メモの分離と共有設定テーブルの追加後に、改めて指紋を取得する。本CLIはmigration・EnsureCreatedを実行しない。
3. **両サービスの全writerと保守Jobを停止した保守期間**に全件照合・適用・適用後確認を行う。APIやresolverの本番切替は行わない。
4. UserManagerは `Users` のSELECTのみ、Collectorは7個の個人データテーブル・対応表のSELECTと対応表のINSERTだけを許可した専用資格情報を用意する。UPDATE/DELETE権限は不要。
5. 接続文字列を `IDENTITY_MIGRATION_USERMANAGER` / `IDENTITY_MIGRATION_COLLECTOR` 環境変数へ安全に注入する。シェル引数・履歴・通常ログへ秘密値を書かない。
6. レポート保存先は暗号化された管理者専用領域にする。Unixは新規ファイルを0600で作成する。Windowsでは親ディレクトリのACLを管理者に限定する。既存ファイルとsymlinkへの上書きは拒否する。

## dry-run（既定）

```sh
dotnet run --project src/UserManager/IdentityMigration.CLI --configuration Release -- --report /secure/migration/dry-run-01.json
```

- DBへ書かない。標準出力には件数・指紋・gate・RunIdのみ。生例外、接続先、メール、UID、token、メモは出力しない。
- 詳細JSONは対応する内部GUID/旧OID、既知・孤立を含む所有者別の7種類の件数、テーブル別digestを含む管理者限定ファイル。Git・Issue・PR・CIログへ転記しない。
- 旧OIDがある全ユーザーから対応表を作る。Email、UserName、Firebase UIDを推測に使わない。
- OIDがnullのユーザーは自動的に新規扱いしない。新規であると別途確認した内部GUIDだけをJSON配列で用意し、`--new-users /secure/migration/confirmed-new-users.json` を指定する。古いプロフィールの欠落を新規扱いして回避しない。
- 空ID、重複、内部GUIDと旧OIDの交差、内部GUIDに既にある個人データの再割当、孤立所有者、不一致・余分な既存対応、未分類ユーザーを報告し適用不可とする。
- `MissingMappings` は未投入件数。`CanApply=true` は照合可能、`CutoverReady=true` は全件投入も完了した状態。dry-runで `CanApply=true` でも欠落があれば切替gateはfalse。
- 問題は値をログへ露出しないコードとIDのSHA-256先頭16桁で示す。所有者の問題は詳細JSONの `Owners.Reference` と対応させる。その他は管理者専用端末で `MigrationPlanner.Hash` と同じGUIDのJSON表現をSHA-256にし、元DBのIDと突き合わせる。

終了コード: 0=問題なし（未投入は許容）、2=照合問題あり、3=引数・DB・監査・中断等の失敗。**切替判定に終了コードだけを使わず `CutoverReady` を必ず確認する。**

## 明示apply

コピーDBでレポートをレビューし、問題を解消してdry-runを再実行する。
承認したレポートの `Fingerprint` をそのまま指定する。新規一覧を使った場合は同じファイルを渡す。

```sh
dotnet run --project src/UserManager/IdentityMigration.CLI --configuration Release -- --apply --expect <reviewed-fingerprint> --report /secure/migration/applied-01.json --journal /secure/migration/audit-01.jsonl
```

検証・不足行の追加・完全性確認はCollectorのSerializable transaction内で一括実行し、UserManagerにも読取り用Serializable transactionを保持する。
ロック待ち・deadlock・タイムアウトは失敗として扱い、自動再試行しない。運用上の書込み停止を省略しない。

- 投入済みの同じ組は作成日時を含めて維持する。既存対応の変更・削除はしない。
- 追加後に同じ全件指紋と既存resolverの完全性gateを確認してからcommitする。既存7テーブル・Users・Blobへ書かない。
- 監査journalへRunId・指紋・UTC時刻・状態を記録する。`CommitIntent` をディスクへflushできなければcommitしない。
- commit後に `CommittedAndVerified` を記録する。ファイルとDBは分散transactionではないため、通信切断・プロセス強制終了・ディスク障害ではcommit結果が不明になり得る。成功を推測しない。
- APIへのresolver適用、Firebase紐付け・Claims配布、本番切替は行わない。`CutoverReady` はこのCLIの棚卸し時点のID対応gateだけで、親Issueの全切替条件を満たす意味ではない。

Collector の Firebase モードは、JWT の内部 GUID とローカル対応表で保存先を解決する。対応行のない内部 GUID は新規ユーザーの保存先として使用するため、既存ユーザーの Firebase 紐付け・Claims 配布に先立って、適用後の照合で `CutoverReady=true` と `MissingMappings=0` を確認する。開発で移行データを用いる場合も同じ確認を行う。個人データの保存先はローカルで解決する。フレンドの所有情報を表示する際は相互登録を UserManager に照会する。

## 再実行・中断からの回復

1. 保守停止とバックアップを維持し、journal・レポート・RunIdを保全する。Ctrl+Cは取消要求として処理する。強制終了の場合は未commit transactionのrollback完了をDB側で確認する。
2. 新しいファイル名でdry-runを再実行する。commit前の障害では一括rollback、commit後の応答喪失では既存行を再確認する。一部が既に投入済みでも一致する行は維持する。
3. 対応表の投入進捗は指紋に含めないため、元データが変わっていなければ元の指紋で再実行できる。不一致・孤立・指紋変更があれば停止し、原因調査と再レビューを行う。
4. 新しいjournal/reportでapplyし、さらに別のdry-runで `MissingMappings=0` / `Problems=[]` / `CutoverReady=true`、7種の件数・digestとGUID、画像参照の指紋を比較する。
5. `CommitIntent` しか残らない実行は、照合結果を根拠として運用監査に結果を追記する。古いjournalを成功状態へ書き換えない。

## 対応表だけを復元する場合

誤った組があればCLIは上書きせず停止する。通常の戻し方は新経路の利用停止と追加表の保全。
復元が不可避なら、全writer・新規ログイン・対応解決を停止し、**現時点の対応表と個人データを再バックアップ**する。
管理者2名相当のレビューを経て、対応表の検証済みバックアップを作業用DBへ復元し、現行のUserManager/個人データとこのCLIで照合する。
その後DB管理者が対応表だけを復元し、全件再照合とresolver検証を行う。CLIは対応表の削除・置換を提供しない。
切替後に増えたユーザー/対応がある場合、古い対応表の全置換で欠落させず差分を保全して前進修正する。
Users PK、7種の個人キー、OID履歴、Blobパスを戻し作業で書き換えない。

## テスト

```sh
dotnet test tests/MovieCollector.Tests/MovieCollector.Tests.csproj --configuration Release --filter FullyQualifiedName~IdentityMigrationCliTests
```

SQLiteの独立した二つのfixture DBで、GUID≠OID、7種類の孤立、Email一致のみ、重複・交差・上書き拒否、新規一覧、内容変更、保存途中の中断/rollback、部分投入、commit応答喪失、再実行、監査失敗を再現する。
SQLiteのUserManager fixtureは読取列の検証用であり、SQL Server固有の制約/ロック検証や実コピーDBでのリハーサル成功を意味しない。

`IDENTITY_MIGRATION_TEST_SQLSERVER` にテスト用SQL Serverの接続を指定すると、`SqlServerIdentityMigrationTests` が二つの一時DBを作成し、実モデルの制約の下でdry-run・apply・全列保全・再実行・孤立拒否を実行する。DB名はランダムな `IdentityMigration_` 接頭辞で、テスト後に削除する。CREATE/DROP DATABASE権限のある隔離テスト用サーバーだけを使う。未指定なら明示スキップ。既存の `UserManager SQL Server` CIジョブにも組み込む。
実コピーDBとBlob、実運用の資格情報、SQL Serverの並行writer/lock、実OAuth・ACAは別途検証する。
