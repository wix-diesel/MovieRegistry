# UserManager の Cosmos DB 検証と環境構築

設計は [UserManager の Cosmos DB 移行設計](UserManager-CosmosMigrationDesign.md) を参照。UserManager API、Claims Job、文書・ID 保守 CLI は Cosmos DB を使用する。Catalog・Import はそれぞれの環境設定で起動する。SQL からの実データ取込、照合、復旧と本番切替は #194〜#198 で行う。

## ローカルと CI

Docker Compose v2.20 以降、OpenSSL、リポジトリ指定の .NET SDK を用意する。[vNext Emulator](https://learn.microsoft.com/en-us/azure/cosmos-db/emulator-linux) は AMD64 と ARM64 を含むイメージの digest で固定している。Docker Desktop の Apple Silicon 環境ではネイティブの ARM64 イメージが選ばれる。

リポジトリのルートで実行する。[Firebase ローカル構成](LocalDockerFirebase.md)には同じサービスが含まれる。以下の単独起動には Firebase・SQL・Azure の設定が不要。

```sh
docker compose -p movieregistry-cosmos -f src/compose.usermanager-cosmos.yml up -d --wait --wait-timeout 150 usermanager-cosmos
tools/test-usermanager-cosmos.sh --configuration Release
```

- Gateway はホストの `https://localhost:18081` を使う。ポートが衝突する場合は Compose とテストに同じ `USERMANAGER_COSMOS_PORT` を渡す。Compose はコンテナ内の `/ready` の成功を待つ。
- テストは起動したループバック Gateway の自己署名証明書を取得し、テストプロセスでその証明書、ホスト名、有効期間を検証する。OS の証明書ストアへの登録は不要。再起動のたびにスクリプトを実行すれば現行の証明書が使われる。Emulator は認証を強制しないため、ループバック外へポートを公開しない。
- テストごとに合成データを投入し、終了時に試験用 DB を削除する。別途ローカルで作成したデータは `/data` の名前付きボリュームに残る。停止は `docker compose -p movieregistry-cosmos -f src/compose.usermanager-cosmos.yml stop usermanager-cosmos`。**ローカルの Emulator データを消去して初期化する場合**は`docker compose -p movieregistry-cosmos -f src/compose.usermanager-cosmos.yml down --volumes` を実行する。
- [GitHub Actions](../../.github/workflows/usermanager-cosmos.yml) はジョブ専用 Compose プロジェクトで同じコマンドを実行し、終了時にボリュームを削除する。旧版・Catalog・Import 用の SQL 検証は [別ワークフロー](../../.github/workflows/usermanager-db.yml) にある。

## API と CLI の接続設定

Azure では `Cosmos__Endpoint=https://<account>.documents.azure.com/` を設定する。既定はシステム割り当てマネージド ID。ユーザー割り当て ID を利用する場合は `Cosmos__ManagedIdentityClientId` を指定する。API、Job、保守 CLI の ID に `user-manager/state` のアクセスを割り当てる。期限付き書き込みは Bicep の `commit-before` ストアドプロシージャを使用する。

単独起動した Emulator に API または CLI を接続する場合の例を示す。

```sh
mkdir -p .env
openssl s_client -connect localhost:18081 -servername localhost </dev/null 2>/dev/null |
  openssl x509 -out .env/cosmos-emulator.pem
export DOTNET_ENVIRONMENT=Development
export Cosmos__Endpoint=https://localhost:18081/
export Cosmos__EmulatorCertificatePath="$PWD/.env/cosmos-emulator.pem"
dotnet run --project src/UserManager/UserManager.API --no-launch-profile -- initialize-cosmos-emulator
```

初期化は再実行できる。Playwright の E2E ホストは、同じループバック Emulator の証明書を `USERMANAGER_COSMOS_TEST_CERT` に指定して起動する。E2E の UserManager はシナリオごとに分離したコンテナを使う。

### 書き込みと障害復旧

- 既存 GUID を保持し、`id`、`pk`、`type`、`schemaVersion` と `value` を持つ項目として保存する。一意キーと操作受付の予約を同じトランザクションに含める。DB の ETag を HTTP の不透明な ETag に対応付ける。
- 認可、文書状態、共有条件の多項目読み取りでは、Strong 読み取りと業務ガードの版を照合する。書き込みは同じ版を条件付きで更新する。全 writer が同じガードを使う初期実装のため、#195 で競合率と RU を測定する。
- 初版免除は保守停止中に対象を確定し、小バッチで配置する。確定レコードを置いた時点でのみ照会対象になる。中断時は同じユーザー集合と件数で再実行する。
- Firebase の書き込み結果が不明な場合は、Claims の未確定状態と UID ごとの排他を保全する。旧ワーカーを停止し、対象の外部要求が終端したことを確認できた場合だけ、対象の `claims-lock` 項目の所有者と ETag を照合して条件付きで削除する。最新の世代を Job で再同期し、結果を照合する。応答喪失中は読み戻し値や時刻経過だけで解除しない。
- 現行 Emulator はストアドプロシージャの実行をサポートしない。ローカルは制御可能な時計とバッチで境界を検証する。Azure のサーバー時計、マネージド ID、スクリプト中の競合、実データの照合順序の互換性を本番切替前に確認する。

## 競合テストと Azure での合格条件

| 現行の保証 | Emulator での検証 | 隔離 Azure で追加確認する項目 |
| --- | --- | --- |
| `UserManagementUnitOfWork` が Serializable の中で実行者を再確認し、最後の管理者を保護 | 別 SDK クライアントが停止・紐付け失効を読み取り、旧 ETag の管理更新・成功監査を一括拒否。管理者集合のガードで二重降格を防止 | 実 API の異なるレプリカを使い、停止・失効確定後に最新権限照会を再開して旧トークンを拒否する。確認不能は 503。最後の管理者と操作受付を実装済み API で確認 |
| 招待行・UID ロックと一意制約 | 同じ招待を異なる UID で消費する場合と、異なる招待で同じ UID を予約する場合に、敗者のユーザー・受付・予約をロールバック | 実 API の別レプリカを並行実行し、再送と応答喪失時の操作受付照合まで確認 |
| `ClaimsSyncExecutionRepository` の UID 単位の排他と条件付き確定 | 期限を過ぎた排他を別クライアントが取得できないこと、Firebase 応答の遅延・成功後停止を模擬し、旧世代の確定と新所有者の排他解除を拒否することを確認 | API と Job の別インスタンスを実 Firebase 検証プロジェクトに接続。通信遅延、送信後停止、再送、最新版の修復とアクセス判定を確認。外部要求の終端を証明できない場合、排他を残して切替を保留 |

Emulator のテストは SDK のバッチ・ETag・項目の可視性を検証する。分散環境での Strong 整合性、マネージド ID/RBAC、Firebase の実通信、課金 RU、DB 内の時刻とストアドプロシージャは隔離 Azure で判定する。バッチの 409／412 と従属失敗 424 を区別し、応答喪失時は成功受付を点読みしてから再試行を決める。SDK は Gateway、Strong、要求タイムアウト3秒、429 の SDK 再試行2回・待機合計2秒。点読みとバッチの全体期限は5秒。RU のタグは読み取り／バッチと HTTP 状態に限る。業務処理への接続時に `MovieRegistry.UserManager.Cosmos` の Meter を収集対象に登録する。

## Free Tier の事前確認と新規構築

状態は **未構築・未計測**。対象 Azure サブスクリプションと読み取り権限を得てから確認する。[Free Tier の公式条件](https://learn.microsoft.com/en-us/azure/cosmos-db/free-tier) では、1 サブスクリプションにつき作成時に適用できるアカウントが1つ、アカウント全体で 1,000 RU/s と 25 GB まで割引される。

1. `az account show --subscription "$subscription"` で対象を特定し、`az cosmosdb list --subscription "$subscription" --query "[].{name:name,free:enableFreeTier}"` を一覧参照できることを確認する。見えているリソースだけで判断せず、サブスクリプション全体を参照できる権限を使う。
2. 既存 Free Tier があれば、全 DB と専用スループット付きコンテナを列挙して手動割当、autoscale 上限、データと索引の容量、利用リージョン、Strong 整合性、他用途からの権限分離を確認する。余裕と分離を確保できなければ構築を保留する。
3. 新設時は、承認済みのリソースグループ、`Microsoft.AzureCosmosDB` サービスエンドポイントを設定したサブネット、通知先の Azure Monitor アクショングループ、API・Job のマネージド ID のプリンシパル ID を用意する。Access Review には ID ごとのコンテナスコープを記録する。
4. 下記パラメーターを ARM デプロイの JSON パラメーターファイルに設定する。まず `plan` の差分と対象サブスクリプションの空き枠を確認する。承認した新設を `deploy` で実行し、出力の Free Tier、アカウント上限、Strong、リージョン数、共有 RU を記録する。同じサブスクリプションで並行作成しない。途中失敗で既存アカウントになった場合は実リソースを照合してから、承認済み構成の不足分を補う。

| パラメーター | 値 |
| --- | --- |
| `accountName` | グローバルに一意な新規アカウント名 |
| `location` | 承認済みの単一リージョン |
| `subnetResourceId` | サービスエンドポイント設定済みサブネットの ARM ID |
| `actionGroupResourceId` | Azure Monitor アクショングループの ARM ID |
| `runtimePrincipalIds` | 実行用マネージド ID のプリンシパル ID の配列 |

```sh
infra/usermanager-cosmos/provision.sh plan "$subscription" "$resource_group" parameters.json
infra/usermanager-cosmos/provision.sh deploy "$subscription" "$resource_group" parameters.json
```

テンプレートは専用アカウントに単一リージョンの NoSQL、Strong、DB 共有の手動 1,000 RU/s とアカウント上限 1,000 RU/s を設定する。アクセスは指定サブネットから許可し、実行用マネージド ID には `user-manager/state` のデータ操作を許可する。コンテナ・ストアドプロシージャの配備と移行には別の管理用 ID を用いる。索引の複合順序、保守 CLI 用 ID、監査保全は機能移植と測定で詰める。

### 警告、確認、対応

| 指標 | 初期値と集計 | 通知後の対応 |
| --- | --- | --- |
| アカウント RU | 通常 300 RU/s 以下、ピーク 600 RU/s 以下を目標。1分で 48,000 RU（平均 800 RU/s）または割当の正規化使用率が5分内で最大80%以上 | 負荷元を操作分類・期間で確認し、先に Job の並列度とクエリの RU を見直す |
| 容量 | 専用構成の物理パーティションサイズが15分内で 20 GB 以上。週次で Azure Monitor の Data Usage と Index Usage の同一時点・単一リージョンの合計と推移も確認 | 10 GB 到達または1年内に15 GB 到達見込みで分割設計に着手。監査退避、索引、投入量を確認し、Free Tier 25 GB に達する前に追加投入を止める。既存アカウントを共有する場合は各コンテナの合計で 20 GB を警告 |
| 429 | 5分内に1件以上 | 正規化 RU、要求単位の計測、再試行後の 503 と相関を照合 |
| 費用 | Cost Management の月次予算を対象リソースグループに設定し、組織が設定可能な最小額で実績・予測の通知を運用宛先へ送る。日次に明細も確認 | 予算は支出を停止しない。バックアップの追加コピー、リージョン間・外向き通信、アラートや診断ログの別料金を作成前と作成後に確認し、想定外費用が見えたら検証負荷・追加リソースを止める |

アクショングループのテスト通知を行い、頻度・宛先・当番・復帰通知を記録する。隔離環境でアラート閾値を一時的に下げて発火と復旧を確かめ、初期値に戻す。予算の通知先と集計周期も Cost Management で確認する。[#195](https://github.com/wix-diesel/MovieRegistry/issues/195) の負荷試験後に閾値を見直す。
