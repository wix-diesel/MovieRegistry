# 招待・Claims 同期予定の DB 基盤

対象: #568（親 #564）、採用設計 B5・B6・B8・B10。前提 #567 は PR #604 として main `bc0498c50e19e5981db174e566c7cb9cdbc679e6` にマージ済み。

## スキーマ

| 対象 | 保持する内容・制約 |
|---|---|
| `UserInvitations` | 招待先、初期ロール、任意の固定 TargetUserId、発行者、期限・取消・受諾日時、申請発行者/UID/provider/subject、本人確認の hash/方法/期限/確認日時、承認者/日時、rowversion。TokenHash は一意な binary(32)、確認 challenge も binary(32)。raw token/code の列はない |
| `ClaimsSyncStates` | UserId PK/FK、DesiredVersion、未確認なら null の SyncedVersion、Pending/Synced/Error/Unknown、Claims/Disable/Enable/Revoke のフラグ、最終/次回試行日時、回数、安全なエラーコード、更新日時、rowversion |
| `UserAuditLogs` | 既存列に IsOperationReceipt（既定 false）と RequestHash binary(32) nullable を追加。受付行のみ ActorUserId + Action + OperationId を一意にする。受付には内部 ID、Success、非空 OperationId、入力 hash を必須とする |

過去監査と同期試行は受付フラグ false のため同じ OperationId を持てる。OperationId は BIN2 照合、最大64文字。受付入力を正規化して SHA-256 を計算する責務、同じキーで異なる入力なら409を返す判断、認可は後続 Service に置く。rowversion と一意制約が最終的な DB の競合防止境界となる。

同期 version は JavaScript の安全な正整数範囲に制限し、確認済み version が目標を超える値や Enable/Disable の同時指定を DB で拒否する。現在の Users/Identity から外部更新を再構成し、過去の権限 payload を保存しない。新規 FK はすべて削除を制限し、ユーザー削除による招待・同期履歴の連鎖削除を防ぐ。

## 保存境界

同じ DI スコープの `UserDbContext` でユーザー・招待・Identity・同期状態を追跡/追加し、`IUserManagementUnitOfWork.CommitAsync(successAudit, requestHash)` を呼ぶ。新しい Invitation/Claims Repository の Add は追加予約だけを行う。境界が所有する一つの transaction で一回 SaveChanges し、commit 後に追跡状態を確定する。失敗時は rollback し ChangeTracker を破棄するため、同じスコープの後続保存でも同期予定や成功監査だけが再確定しない。

この保存の途中で、旧 Repository の即時保存メソッドや個別 SaveChanges を呼ばない。外部 Firebase 呼出しは commit 後に行う。既存 API は新しい保存境界をまだ呼ばず、現行の認証・M2M・プロフィール処理は切り替えない。

`TryClaimAsync` は初回申請の単独条件付き UPDATE。ID + rowversion + 未期限切れ + 未取消 + 未受諾 + 未申請を同じ SQL に含める。UID と確認 challenge hash を同時保存し、対象の追跡行を外して再取得可能にする。同 UID 再送時の状態返却や新 challenge の再発行、承認直前の再検査は #586・#587 の Service で実装する。ここでは利用者を Active 化しない。

`GetDueAsync` は Pending/Error/Unknown の即時・期限到達行を最大50件取得する。行の取得は外部更新のロック取得を意味しない。#577 で UID ごとの排他・最新値再読込・version と rowversion の条件付き完了を実装する。常駐 worker や Firebase SDK はこの PR に含まない。

## 再現手順

専用の使い捨て DB を作成・削除できる SQL Server 2022 の接続文字列を `USERMANAGER_TEST_SQLSERVER` に設定する。本番や共有業務 DB の資格情報を使わず、値をログへ表示しない。各テストはランダム名の DB を作り、自分の DB だけを削除する。

```sh
dotnet test tests/UserManager.Tests/UserManager.Tests.csproj --configuration Release
dotnet tool install --global dotnet-ef --version 10.0.14
dotnet ef migrations script 20261117010000_AddFirebaseIdentityFoundation 20261117022855_AddInvitationsAndClaimsSync --idempotent --project src/UserManager/UserManager.API --context UserDbContext --output usermanager-invitations-claims.sql
```

接続なしでは実 DB テストをスキップし、成功扱いしない。SQL Server CI は全 UserManager テストを実行し、前回分と今回分の移行 SQL を artifact として保存する。

- コピー相当の旧スキーマに GUID/OID/Blob 参照/重複した過去監査を投入し、新 migration 後も保持する。
- 別接続・別 UID の同時申請は一方成功。期限切れ・取消・受諾済み・古い rowversion を拒否する。
- 同じ Actor/Action/OperationId の同時確定は一方成功し、敗者のユーザー変更・同期予定・成功監査を残さない。
- ユーザー・同期・監査それぞれの DB 制約エラーでも、招待・ID 紐付けを含む全変更を rollback し、旧ユーザー行を維持する。
- 正常な受諾の一括保存、token hash 一意性、履歴の削除制限、古い同期完了の rowversion 競合を確認する。

## 戻し方

追加テーブル・列を残し、新経路の利用を停止する。Down migration は例外で拒否し、招待・同期・監査履歴を無条件削除しない。実 Firebase・OAuth・ACA・本番 DB の確認はこの範囲に含まれない。
