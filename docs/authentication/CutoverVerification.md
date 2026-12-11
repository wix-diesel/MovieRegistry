# 認証移行リハーサル検証レポート

対象は #600。実施順は [切替・復元手順](CutoverRunbook.md) を参照する。

依存 Issue #565–#599 はすべてクローズ済み。対応する 35 PR が `main` の基準コミット `a53466f4bb3a9e53d34bf50626d1e2f79f4e7967` に含まれることを、マージコミットの履歴と照合した。対応は #565–#576 → PR #602–#613、#577–#593 → PR #615、#617–#621、#623–#633、#594–#595 → PR #634–#635、#596–#599 → PR #637–#640。

## 本番切替判定

**開始不可。** 実データのコピー、実プロバイダー・実 Entra 登録、ACA の管理面はこの検証環境に提供されていない。現行成果物は本番環境で Firebase 経路の有効化を拒否する。本番操作は未実施。

実施時はこの表を保護した作業票へ複製する。条件ごとに日時 UTC、実施者、環境、SHA／digest、設定版、実測値、状態（合格・不合格・未実施）、証跡参照、再試験担当を記録する。PR には状態、集計、秘匿済みエラーコードのみ転記する。個別 GUID・UID／OID・メール、対応表、詳細 report、画像・ペイロード、Secret、生 token、未編集の HAR を添付しない。

| 条件 | 合格に必要な実環境の証拠 | 現在の状態 |
| --- | --- | --- |
| DB・画像・タスクと復元 | T0 の三 DB と保存領域を実際に復元し、下記の件数／本人照合が一致。T1 の新規・更新・削除を再適用し、剥奪と監査が残る | 未実施 |
| 内部 GUID／旧 OID | dry-run、投入、再 dry-run で孤立・重複・衝突・未分類がゼロ。旧タスクの未解消分は管理者専用に隔離し処置を承認 | 未実施 |
| 実 Entra token・manifest・CCF | [確認表 B–D](StagingChecklist.md#b-entra-manifest割当の読取確認) で issuer・audience・version・idtyp・割当と Register/CLI 分離を照合。Collector↔Register、Collector/Register→UserManager、CLI→Collector の正規呼出しを確認。誤 caller／誤 audience／人間 token は拒否 | 未実施 |
| 実 Firebase OAuth・Safari | Google、Microsoft 個人、Microsoft 組織で個別に新規ログイン。iOS Safari と Chromium で [同一 origin redirect、ログアウト、複数タブ](FirebaseOAuthHelper.md#実機確認) を検証。未招待 UID、同じメールの別 UID は権限なし | 未実施 |
| Secret | [SA・OAuth・各 CCF の更新](UserManagerACAOperations.md#secretローテーション先にステージング演習)。最小権限、read-only 注入、旧 key の無効化、新規 process／認証セッションでの再取得を記録 | 未実施 |
| 権限・障害・再起動 | 下記の受入試験で期待した応答と書き込み／監査の有無を確認 | 未実施 |
| 本番成果物 | 配置予定の digest と実効構成で E2E 経路、unsigned Emulator JWT、旧人間 Entra JWT を拒否。必要な Firebase／M2M 経路は `Production` のまま有効化できる | 起動ガードにより切替不可 |
| ACA・コスト | [実測手順](UserManagerACAOperations.md#障害復旧未実施の実測) で scale-to-zero、cold start、SQL 復帰、Job 並走のピーク RSS・OOM・遅延と既存 subscription の利用明細を確認 | 未実施 |

## データ照合

保守担当者が `T0` の原簿、復元直後、対応表投入後、候補 API 配置後の同じ項目を比較する。復元の演習では、専用のテストアカウントで切替後の変更を作り、`T0` を別環境に復元して `T1` までの差分を再適用する。環境間で画像 URL のホストが変わる場合は、格納キーと取得内容を比較する。

| 保全対象 | 集計と本人照合 |
| --- | --- |
| 所有、Wishlist、映画レビュー、人物レビュー | 移行 CLI の前後レポートでテーブル別総件数、所有者別件数、全列 digest を比較。既存ユーザーを別々に認証し、同じ作品／人物の本人データと別ユーザーの非表示・更新拒否を確認 |
| プロフィール画像・作品画像・人物画像 | DB の参照件数と保存キー一覧、内容 digest を左右で比較。本人のプロフィールで正しいサムネイルを表示し、共有画像を実際に取得。削除・更新を含む T1 の変更を照合 |
| 旧 ImportTask とペイロード | 種別・状態別件数と旧依頼者 GUID、結果、ペイロード参照を比較。照合済みタスクは本人に表示し、他人の詳細と取消は 404。未解消タスクは現行 Admin の専用経路でのみ扱う |
| 権限と運用監査 | UID 履歴、Role/Active、版、失効、招待、同期状態と監査の差分を再適用後に照合。停止・剥奪前の token で重要操作を拒否し、復旧時刻と差分の欠落数を記録 |

## 障害の受入試験

隔離ステージングを手順 4 の構成で起動する。専用アカウントで正常系を一度通し、各演習後に依存先を復旧させ、正常系を再確認する。HTTP status と業務エラーコード、DB／Blob の副作用、監査・同期状態、復帰時間を記録する。

| 演習 | 操作と観測する結果 |
| --- | --- |
| 旧認証の拒否 | 切替前に取得した未期限切れの旧人間 Entra Admin token を三 API の人間専用経路へ送る。401、DB 変更なし。実 CCF の内部操作は成功 |
| Writer/Admin 剥奪・利用停止 | 別の管理者で対象アカウントを降格または停止し、commit 前に保存した Firebase JWT で、commit 後に共有書き込み、個人 bulk、管理操作、インポートをそれぞれ開始する。401／403、書き込みなし。commit 前に認可済みの処理は別に追跡 |
| 同期 timeout | 専用環境の UserManager→Firebase の通信だけに timeout を入れて降格／停止を実行する。DB の変更と監査が残り、同期は未確定。旧 JWT の重要操作は拒否。通信復帰後に手動または終了型 Job で同期し、最新の版を read-back。通常 JWT の残存は、外部の停止・Claims 削除・refresh 失効を確認するまで上限を確定しない |
| UserManager 停止 | 停止前の有効な Firebase Reader JWT で Collector の閲覧と本人の単件操作を行う。同じ保存先で継続し、他人の操作は拒否。Collector の保護された共有更新・個人 bulk と Register の新規受付は 503、書き込みなし。停止している UserManager 自体の API は可用性の対象外 |
| Register 再起動 | 有効な人間タスク、権限を剥奪する人間タスク、未解消旧タスクを用意。受付後に worker を停止し、有効／剥奪の判定を変えてから再起動する。Ready と期限切れ lease を監視し、有効タスクだけが再開できること、剥奪・未解消では書き込みが発生せずペイロードが保持されることを確認。処理途中で剥奪した場合も Collector 側で次の書き込みを拒否し、既に確定した結果を照合 |
| 復旧と再開 | [復旧手順](CutoverRunbook.md#5-障害時の-maintenance-と差分の保全) で直接経路を含めて入口を閉じ、T1 の差分を保全。別環境で差分を再適用してからデータ照合と認可を再試験し、想定外の復活・二重登録がゼロであることを確認 |

## ローカル検証と再現

2026-11-20 UTC に .NET SDK 10.0.400、Node 24.22.1、pnpm 10.22.0 で実行した。テストの DB、ユーザー、token、保存物は検証専用。通常ジョブと SQL Server ジョブの集計には重複がある。

| 検証 | 結果と再現 |
| --- | --- |
| Release ビルドと CLI | [CI](../../.github/workflows/ci.yml) の `dotnet restore`、Release `dotnet build --no-restore`、移行 CLI の `dotnet publish` と `--help` が成功 |
| .NET 全体 | 1,632 件成功、84 件スキップ。SQL Server 接続なしでスキップされた 84 件は別ジョブで再検証。現行の実行コマンドは `dotnet test MovieCollector.slnx -c Release --no-build` |
| 署名付き認証 | 当時の専用ワークフローのフィルターで Collector 305 件、Register 15 件成功。個人データ分離、最新権限の拒否、復元された人間タスクの権限確認と下流での剥奪を含む。現在は [通常 CI](../../.github/workflows/ci.yml) のソリューション全体のテストで実行 |
| フロントエンド | frozen lockfile で依存を復元し、lint・Vitest 304 件・Vite build・E2E 型検査が成功 |
| 放送 CLI | [CI](../../.github/workflows/ci.yml) の `unittest discover` で 33 件成功 |
| Playwright | [E2E](../../.github/workflows/e2e.yml) の Debug host と既存の Chromium 156 を使用し、通常 66 件、Firebase CLI 15.37.0 による Auth Emulator 1 件が成功 |
| SQL Server | [UserManager SQL Server](../../.github/workflows/usermanager-db.yml) と同じ接続設定・フィルターで UserManager 316 件、移行 CLI 1 件、Register 3 件成功。Claims timeout 後の再照合と、旧タスク補完での履歴保持を確認。ワークフロー指定の EF CLI 10.0.14 で SQL 2 本を生成 |

文書のみの差分は [CI の差分判定](../../.github/scripts/ci_changes.py) でコンテナビルドの対象外。実配置予定のイメージ digest に対する本番成果物の確認は[本番切替判定](#本番切替判定) に残す。


### 合成データでのバックアップ・復元

ループバックの SQL Server 2022 Developer（16.0.4205.1）で [保守停止・バックアップ・復元](CutoverRunbook.md#1-保守停止バックアップ復元) の SQL を実行した。バックアップ開始から復元後の整合性・全列比較までのローカル実測は UserManager 14.51 秒、Collector 4.67 秒、Register 3.77 秒。

1. UserManager を `20260613133811_ChangeUserPrimaryKeyToInternalGuid`、Collector を `20261031180105_AddMovieBroadcastSchedules`、Register を `20261108000000_AddImportProcessingLeases` まで適用した使い捨て DB を作る。新規 DB 作成は migration コマンド単位の適用（`dotnet ef database update <migration>` 相当）を使う。旧 UserManager の初期履歴をまとめた冪等 SQL は新設列の参照が同一バッチに入るため、空 DB への一括実行で失敗した。切替では復元 DB の履歴から必要な差分だけをレビューして適用する。
2. 内部 GUID と旧 OID が異なる Writer 1 件、同じ OID の所有・Wishlist・映画レビュー・人物レビューを各 1 件、プロフィール・映画・人物の画像参照を各 1 件、旧タスクを本人確認済みと未解消で各 1 件作る。ファイル領域に合成オブジェクト 4 件（画像参照 3 件、ペイロード 1 件）を置く。
3. 三 DB を別名に復元して `DBCC CHECKDB` と原簿の全列比較を実行。ファイルのキーと SHA-256 も一致した。復元 DB の migration を進め、CLI の dry-run → apply → 再 dry-run で `CutoverReady=true`、`MissingMappings=0`、`Problems=[]` と個人データの前後 fingerprint 一致を確認した。旧タスクは照合済み 1 件を本人に対応させ、未解消 1 件は `Unknown` のまま。旧 GUID、状態、結果、ペイロード参照が一致した。
4. 同じ変更セットを元 DB と復元先に適用し、メモ更新、Wishlist の削除と追加、画像参照・合成ファイルの追加／更新／削除、降格・停止の保持を比較した。実 Azure Blob の復元、実ユーザーによる確認、実監査／失効イベントを含む差分の再適用は本番切替条件に残る。
