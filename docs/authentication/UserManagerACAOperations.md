# UserManager Azure Container Apps 低コスト運用手順（Issue #599）

## 適用前確認

[API配置サンプル](samples/usermanager-api.aca.yaml)は既存のACA Consumption環境、SQL Server/論理DB、Blob、GHCR、Identity、既存ログを再利用する**未適用の設定案**。新しいACR、Redis、Gateway、Log Analytics、Key Vault等の固定費を無条件に追加しない。サンプルは既存Key Vaultとユーザー割当Managed Identityがある場合。ない場合は既存ACA secretに管理者が安全に登録し、そのsecretRefを利用する別案を先にレビューする。Git/イメージ/build args/CIログにSecret値を配置しない。

適用前に既存のContainer App、環境ID、region、registry認証方式、revision、network、ingress、SQL、Blob、Firebase の資格情報、ログを棚卸しし、プレースホルダーを実値と照合する。YAMLは実環境差分レビュー後に限り利用。サンプルは Firebase 管理・招待・内部認可が無効の最小構成。実配置では切替済みの設定と SA マウントを引き継ぐ。外部公開は無効。UIからの到達性は別途検証する。

既存 App の配置設定にサンプルを取り込み、CORS・カスタムドメイン・必要な環境変数と既存ログ転送先を引き継ぐ。Consumption 専用の旧環境では `workloadProfileName` を省く。GHCR の公開イメージを使う場合は registry 資格情報の定義を省く。[パッケージ化手順](../ContainerPackaging.md) の SHA タグと digest を照合し、レビューした設定を既存の配置手段で適用する。

非公開イメージを使用する Claims Job には既存の pull 用 Secret と `configuration.registries` の参照を設定する。同じ digest のイメージで API と Job の両方を検証する。

```bash
az containerapp update --resource-group "$resource_group" --name "$app_name" --yaml "$reviewed_yaml"
```

## リソース・起動契約

| 項目 | 初期値・注意事項 |
|---|---|
| Consumption | Min 0、Max 1、Single revision、HTTP 同時要求数の目標 10。Max 1はrevisionごとであり、切替中の総数は1を保証しない |
| CPU・メモリ | 0.25 vCPU / 0.5 GiB。peak RSS、GC、OOMとJob並走を測定。必要なら0.5 vCPU / 1 GiBを再検討 |
| 起動Probe | HTTP GET /alive、port 8080。Startup は2秒間隔・15回、約30秒の起動監視予算 |
| 生存・受信Probe | Liveness 10秒間隔・3回、Readiness 2秒間隔・3回。冷間起動の実測で調整 |
| SQL pool | 接続文字列に指定がなければ Min Pool Size 0、Max Pool Size 10。指定済みの最小値が10を超える場合、未指定の最大値は最小値に合わせる。Job・別revisionのpoolは別。Claims の UID 排他用接続は従来どおりpool外 |
| Migration | 起動時は既定false。ローカルの Development 設定は従来どおり true。Production/Stagingでtrueなら起動拒否。明示保守工程で適用 |
| Firebase | Firebase Admin app/credentialは有効化時にsingleton。実SDKとClaims同期は別のTesting構成で確認 |
| Logging | 既存収集先へ。OTLPなど追加Exporterを無条件有効化せず、ログ量/保持費用を実測 |

/aliveはDBやFirebaseには接続しない自己診断であり、SQL pause中でも200を返し得る。SQL/認可のreadinessは業務エンドポイントの応答（403/503と復帰時間）で別途確認する。起動ProbeをMigration/初回SQL接続/大量Firebase同期でブロックしない。

Collector/Register の最新権限クライアントの HTTP timeout は現行 8 秒。SQL が稼働中の cold start で初回応答がこの時間に収まるかを測る。採用設計の候補 10〜15 秒への変更は全体予算の実測後に判断する。継続的な外部 HTTP 監視はスケールゼロを妨げるため、測定中は停止する。SQL の初期接続予算として API と Job の接続文字列に `Connect Timeout=5;Connect Retry Count=0` を検証し、SQL の TLS と既存の認証方式を維持する。

## Migrationの明示工程

1. DBバックアップ・復元、スキーマ差分、旧GUID/OID/個人データ保全、実行担当者・時間帯を確認。本番DBへテストは流さない。
2. 同じcommit SHAと.NET 10/CIと同じEF CLIで、隔離環境に冪等 SQL を生成する。既存 DB の `dbo.__EFMigrationsHistory` で適用済み版を特定し、始点を確認する。以下は GUID 移行済みの例。新規 DB の始点は `0`。

   ```bash
   dotnet tool install --global dotnet-ef --version 10.0.14
   dotnet ef migrations script 20260613133811_ChangeUserPrimaryKeyToInternalGuid 20261117022855_AddInvitationsAndClaimsSync \
     --idempotent --project src/UserManager/UserManager.API --context UserDbContext \
     --configuration Release --output usermanager-migrations.review.sql
   ```

3. 内容をレビューし、先に復元した検証 DB へ適用する。承認済みの DDL 用資格情報とエラーで停止する SQL クライアントを使う。以下は ODBC 版 `sqlcmd` の対話パスワード入力例。適用後の Migration 一覧・件数、起動・所有者 ID を確認する。

   ```bash
   sqlcmd -N -b -S "$sql_server" -d "$user_manager_db" -U "$migration_user" -i usermanager-migrations.review.sql
   ```

   途中で失敗した場合は SQL クライアントの結果、適用履歴と実スキーマを確認してから再試行する。
4. APIはMigrations__RunOnStartup=false。終了型Jobはclaims-syncモードで実行しHTTP listener／Migrationを開始しない。

## Secretローテーション（先にステージング演習）

1. Microsoft OAuth Web、各Entra CCF、Firebase専用SA JSON、SQL、Blob、GHCRを別の用途/所有者で管理する。対象project/ClientId、Secretのkey ID/期限/参照revisionのみ台帳に記録する。
2. 新key/Secretを作り、Key Vaultなら新しい**バージョン固定URI**、ACA secretなら新しい名前で登録する。SAはUserManager専用read-only volume、最小IAM。新Secretの値をGit、CLI引数、CIへ渡さない。Microsoft OAuthはFirebase provider側も更新する。
3. 新revisionを作成または対象revisionを再起動し、singletonを新credentialでロードさせる。同じ Secret 名を更新した場合の再起動は `az containerapp revision restart -g "$resource_group" -n "$app_name" --revision "$revision"`。Testing の API へ [Firebase Admin の設定](FirebaseAdmin.md) と [Claims Job の配置例](samples/usermanager-claims-sync-job.aca.yaml) と同じ読み取り専用 volume を追加する。Job の Secret 参照も切り替え、旧実行の終了を確認してから新しく起動する。OAuth Secret を provider 側だけが消費する構成では、provider 更新後の新規セッションで反映を確認する。
4. HTTP /aliveに加えて、Google/Microsoft新規ログイン、各CCFの**新規token取得と内部API呼出し**、専用test UIDのFirebase get/Claims update/read-back/disable/revokeを検証。既存token cacheの成功を新credentialの証拠としない。
5. 新資格情報で実操作に成功してから旧 revision/Job の参照を停止する。SA は旧キーを無効化し、API と Job を新規プロセスで再確認してから旧キーを削除する。Microsoft OAuth は新規ログインを確認して旧 Secret を削除し、再度ログインを確認する。失敗時は旧キーが有効なうちに旧設定へ戻して再起動する。漏洩時は無効化を優先し、DB 正本から同期を回復する。

管理者の**読取り専用**確認例（出力にSecret値を含めない）:

- az containerapp show -g "$RESOURCE_GROUP" -n "$USERMANAGER_APP" --query '{mode:properties.configuration.activeRevisionsMode,scale:properties.template.scale,revision:properties.latestRevisionName}' -o json
- az containerapp revision list -g "$RESOURCE_GROUP" -n "$USERMANAGER_APP" --query '[].{name:name,active:properties.active,traffic:properties.trafficWeight}' -o table
- az containerapp job show -g "$RESOURCE_GROUP" -n "$CLAIMS_JOB" --query '{trigger:properties.configuration.triggerType,timeout:properties.configuration.replicaTimeout}' -o json

## 障害・復旧、未実施の実測

| 検証 | 状態 | 合格条件（測定して台帳へ） |
|---|---|---|
| scale-zero→再開、cold start | 未実施 | Azure Monitor または `az containerapp replica list` で 0 を確認し、初回業務リクエストと温間応答を比較。HTTP復帰秒p50/p95/p99・Probe失敗回数・8秒以内の応答を記録 |
| SQL serverless pause・SQL障害・復旧 | 未実施 | DB が自然に Pause した場合と、別途検証用接続を遮断した場合を測る。最新権限を確認できなければ 503。依存先障害でプローブが再起動を繰り返さず、復旧後正常応答になることを確認 |
| 0.5 GiB RSS、OOM、並行リクエスト | 未実施 | 初回、画像 upload の同時実行、Job 並走中のピーク RSS/GC・OOMKilled・再起動数を計測。OOMなら増量後に費用を再計算 |
| API停止中の6時間Job・二重Job/同時操作 | 未実施 | 有限時間で終了、DB排他と最新versionで収束 |
| SA/OAuth/CCF更新・旧keyの無効化 | 未実施 | 新規ログイン/token・Firebase read-backを確認 |
| 既存ACA/SQL/Blob/registry/ログ課金 | 未確認（実環境） | subscriptionの実meter・保持量・通信を照合 |

異常時は新revisionのtrafficを止め、旧revision/旧secretが有効な場合だけ復帰する。Scheduled Jobを止めてもDBのPending/Unknownと降格/停止状態は維持。Migrationのdownや剥奪の取り消しを自動実施しない。本PRではAzureへの接続・配置・測定をしておらず、未実施を合格扱いしない。測定は実施日時UTC、SHA、revision、非秘密の差分、結果のみ残して#600へ引き継ぐ。

Single revision で戻す場合は既知の互換イメージ・設定で revision を再作成する。Job は定期起動を解除し、必要に応じて対象実行を停止する。定期起動を解除できない場合は設定を保全して検証用 Job を削除する。既存の SQL・Blob・registry・ログは維持する。

## 共有無料枠の容量目安

Container Apps Consumptionのsubscription共有枠は月間180,000 vCPU秒、360,000 GiB秒、外部HTTP 2,000,000回。**アプリ別の無料枠ではなく、0円保証ではない**。参照: https://learn.microsoft.com/azure/container-apps/billing

API稼働秒SとJob稼働秒Jなら初期構成の単純容量は、vCPU秒 = 0.25 × (S+J)、GiB秒 = 0.5 × (S+J)。たとえばS=181,800秒、J=3,600秒では46,350 vCPU秒/92,700 GiB秒（請求金額の予測ではない）。他のACAアプリ・Jobの消費を合算し、SQL/Blob/GHCR/Log Analytics/Key Vault/通信/ドメイン等の料金は別に照合する。active/idleとscale down tailは実測して費用を確認する。

Azure Cost Management で同じ月の subscription 全体の使用明細をメーター別に取得する。API/Job の実測と revision 重複を加味し、無料枠の残りと比較する。SQL の SKU と稼働時間、ログ取り込み量と保持、Blob の取引と容量、外向き通信を記録する。実使用量は未取得のため、無料枠内の見込みは未判定。

## ローカル／CI再現

- python3 -m json.tool src/UserManager/UserManager.API/appsettings.json
- PythonのPyYAMLが使える環境で: python3 -c 'import yaml; yaml.safe_load(open("docs/authentication/samples/usermanager-api.aca.yaml").read())'
- dotnet restore tests/UserManager.Tests/UserManager.Tests.csproj
- dotnet build src/UserManager/UserManager.API/UserManager.API.csproj --configuration Release --no-restore
- dotnet test tests/UserManager.Tests/UserManager.Tests.csproj --configuration Release --no-restore
- git diff --check

Python/YAMLの静的確認は.NET build/testやAzure staging検証の代替ではない。.NET SDKやSQLがない環境ではそのテストは未実施と明示する。
