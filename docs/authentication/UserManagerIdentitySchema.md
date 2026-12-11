# UserManager identity DB 基盤（#567）

## 範囲と前提

#565 は PR #602（merge commit `2fb4aee7f4380b8ae9672727f5b4fe2f43ad1d5c`）で main へマージ済み。
実装基点は `9fb332f675285acc73fc39328e6eb754bc485041`。
採用設計 A3/A4/B6 に従う。招待 API、Firebase SDK 呼出し、実ユーザーの紐付け・移行、
Claims 同期、認証モードの切替、本番 DB への適用は本 PR の対象外。

## 保持するデータ

- Users.UserId、EntraObjectId の既存値、ThumbnailUrl、作成・更新日時を再採番・書換えしない。
  Blob の `thumbnails/{内部UserId}` と公開画像 URL のキーも維持する。
- EntraObjectId は nullable とし、非 null の一意制約を維持する。
  旧管理処理は OID のない行を 409 で拒否し、内部 GUID を Graph に代用しない。
- Users.RowVersion は SQL Server の `rowversion`。古い値での更新・削除は
  `DbUpdateConcurrencyException` となる。競合時の認可判断・再実行は後続ユースケースで扱う。
- SessionValidAfter は nullable の UTC 時刻。既存行は null、失効基準を勝手に進めない。
- Status は 24 文字へ拡張し、Invited/PendingApproval/PendingActivation/Active/Suspended/Deleted を定義する。
  既存 Pending は旧経路の互換用に残す。同期状態を Users.Status に格納しない。

## メール正規化

NormalizedEmail は SQL Server の永続計算列と一意インデックスで保証する。
式は `UPPER(LTRIM(RTRIM([Email])) COLLATE Latin1_General_100_CI_AS_SC) COLLATE Latin1_General_100_BIN2`。
前後の半角スペースを除き、固定した SQL 照合順序で大文字化してからバイナリ比較する。
DB やアプリ実行環境の既定カルチャーに依存させず、検索にも同じ DB 式を使用する。
タブ等の任意の Unicode 空白除去、NFKC、ドット除去やメールプロバイダー固有の同一視は行わない。
既存 Email の一意インデックスも互換性のため残す。

移行の先頭で同じ式の衝突を検出し、値をログへ出さず SQL エラー 51000 で停止する。
自動統合や Email からの UID 紐付けはしない。コピー DB で連絡先の衝突を調べ、
管理者が確認した訂正を別途行ってから再実施する。計算列なので旧アプリの Email 更新時にも追随する。

## Identity と監査

UserIdentities は Issuer＋ExternalUserId を大文字小文字を区別して一意にする。
IdentityProvider は Firebase のみ（Google/Microsoft は OAuth provider であり、この列には入れない）。
検索結果は末尾スペースを含めて序数比較し、SQL が同値扱いする UID/issuer の取り違えも拒否する。
有効行は RevokedAt が null。UserId＋IdentityProvider のフィルター付き一意インデックスにより、
異なる issuer/UID の同時紐付けも一件だけ成功する。失効行は履歴として保持し、UID の他ユーザーへの再割当も拒否する。
UserId の FK は削除制限とし、ユーザー物理削除で履歴を連鎖削除しない。
許可された project/issuer の検証と本人確認は後続の認証・招待処理の責務であり、
DB に行が存在することだけではログインを許可しない。

監査は ActorIdKind/TargetIdKind を追加し、既存行と旧経路の既定値を LegacyEntraOid とする。
既存 ActorUserId/TargetUserId は書き換えない（Guid.Empty は対象未確定の従来の値）。
新経路では InternalUserId を明示する。ActorFirebaseUid、OperationId、CorrelationId、
DesiredVersion、VerificationMethod、BeforeState/AfterState を追加し、Action/Result は 64 文字へ拡張する。
OperationId の索引は非一意。同期試行まで一律に重複禁止にはせず、後続の受付処理で
Actor＋Action＋OperationId の受付一意性を定義する。成功監査と業務更新は同一 DbContext/transaction に保存する。
今回既存 Legacy 管理サービスの Graph 補償・監査方式は変更していない。

## 検証と再現

通常の `dotnet test src/UserManager/UserManager.Tests` は、検索の単体テスト、
OID なしの Legacy 管理拒否、SQL 接続不要のモデル差分・移行 SQL 検査を実行する。
SQL Server テストは専用の `USERMANAGER_TEST_SQLSERVER` 接続がなければスキップと表示し、実 DB 検証成功とは扱わない。

`UserManager SQL Server` workflow は SQL Server 2022 Developer の使い捨てインスタンスを起動し、
専用接続を指定して全 UserManager テストを実行する。本番 Secret や外部 DB は使用しない。
各 DB 結合テストは専用の `UserManager567_<ランダムGUID>` DB を作成し、終了時にその DB だけを削除する。
接続ユーザーには専用インスタンス上の DB 作成・削除権限が必要。既存 DB 名を接続先に書いても
テスト対象として使用せず、新規 DB のみを操作する。DB の既定照合順序を BIN2 にして、
既存の大小文字違いメール衝突も再現する。

確認項目：

- 旧 migration 適用後に内部 GUID と OID が異なるユーザー・画像参照・過去監査を投入し、
  最新 migration を適用して全キー・参照・監査種別を検証。
- 既存メール衝突で移行を停止し、行・キー・適用履歴が保持されることを確認。
- メールの追加・変更時の正規化衝突、nullable OID の複数行、UID の大小文字と issuer の区別。
- UID 重複・失効済み UID 再利用の拒否、ユーザーごとの有効 identity 最大一件、
  別接続からの同時紐付けと同じ UID の同時取得、FK と履歴保護。
- tracked/detached 更新の rowversion 競合、長い新状態名、セッション基準時刻。
- 拡張監査の保存、監査の DB エラー時にユーザー変更もロールバック。

既存 UI の E2E ホストだけは SQLite を使用するため、ホスト専用 ModelCustomizer で
計算列を SQLite の ASCII メール fixture 用の式・BINARY 照合へ置換し、RowVersion を通常の BLOB とする。
本番 UserDbContext の SQL Server モデルへ分岐を追加しない。
SQLite E2E の成功を SQL Server の正規化・rowversion の検証成功と代用しない。

CI は EF の idempotent migration SQL を生成し、`usermanager-identity-migration` artifact に保存する。
SQL 生成は DB に接続しない。実行済みの結果と未実施の実環境検証は PR 本文に記載する。

## 配備・戻し方

本番適用はこの PR では実施しない。本番起動時 migration を無効化したまま、
バックアップとコピー DB の移行・衝突検査を確認し、レビューした SQL を別工程で適用する。
この PR のマージを実ユーザー移行や Firebase モード有効化の承認として扱わない。

追加データが入った後も identity・監査・セッション基準を保持するため、Down は明示的に拒否する。
アプリを戻す場合は追加スキーマを残し、自動 migration を無効にして旧 reader との互換性を確認する。
新しい状態や OID のない行が既に存在する場合は、旧 writer を再開せずメンテナンス状態で
前進修正またはバックアップと切替後差分を保全した復元手順を選択する。
