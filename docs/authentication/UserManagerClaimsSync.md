# UserManager の Custom Claims 同期

#577 は、[採用設計](AdoptedDesign-20261115.md) B3・B8 に基づく単一ユーザーの同期を実装する。依存する #568 と #576 は、それぞれ PR #605（`9fa78ac`）と PR #613（`4898793`）として main にマージ済み。

## 呼び出しと再試行

- 業務側は Role・Status・Firebase 紐付けの変更と、単調増加する `DesiredVersion`・保留操作・成功監査を一つの DB トランザクションで確定する。その後、内部ユーザー ID を指定して `IClaimsSyncService.SyncAsync` を呼ぶ。業務側のコミットが失敗した場合は同期を開始しない。
- 同期は専用 SQL Server セッションで issuer と UID に対応する排他を取得する。排他の取得後に確定済みの状態を読み直し、`app_user_id` と数値の `claims_version`、Active または有効な再開受付がある場合に `role` を組み立てる。ネットワーク呼び出しの間は DB トランザクションを開かない。書き込み前と結果記録時に、版・同期行の rowversion・ユーザー行・有効な UID の紐付けを照合する。
- 停止・削除は無効化とロール除去を確認する。失効は DB の固定 `SessionValidAfter` を Firebase の失効境界と比較し、到達済みなら再送しない。有効化は Active または PendingActivation の明示的な `Enable` 予定に従い、Claims と失効境界を確認した後に行う。Firebase 側だけで行われた停止は明示的な有効化予定がある場合に解除する。再開受付に対応する版の同期を確認できた場合は、同期済みの記録と `Active` への遷移を同時に確定する。
- 外部更新の前に `Unknown` と再試行時刻を保存する。各操作の成功を read-back で確認し、残りの操作を保存する。接続障害やタイムアウトは `Unknown`、明確な拒否は `Error` として記録する。最後の確認に成功した場合だけ `SyncedVersion` を更新する。DB 記録に失敗した場合は、その時点で保存済みの予定から次回の照合を始める。
- Firebase 呼び出し全体の時間予算は同期一回につき12秒。最初の読み取りだけ、一時障害時にジッター付きで最大一回再試行する。更新リクエストの SDK 自動再送は無効。次回試行は1分、5分、30分、6時間（上限）に最大15秒のジッターを加える。`force: true` で時刻に先行した再実行や同期済みユーザーの再照合ができる。排他の競合は `Busy`、途中で業務状態が更新された場合は `Superseded` を返す。
- Firebase には外部更新の CAS がない。タイムアウトした旧リクエストが後から反映される可能性がある。再照合はそのずれを修正するが、外部 Claims の厳密な単調性は保証できない。重要操作は採用設計どおり最新 DB と token の版を照合する必要がある。同期障害で確定済みの降格・停止を取り消す処理はない。

## 再現手順

使い捨て DB を作成・削除できる SQL Server 2022 のテスト接続文字列を `USERMANAGER_TEST_SQLSERVER` に設定する。Firebase はテスト用の fake を使う。接続文字列と資格情報はログに出力しない。

```sh
dotnet test tests/UserManager.Tests/UserManager.Tests.csproj --configuration Release
dotnet test tests/UserManager.Tests/UserManager.Tests.csproj --configuration Release --filter 'FullyQualifiedName~ClaimsSyncSqlServerTests|FullyQualifiedName~FirebaseUserAdminTests'
```

業務コミットの失敗、Firebase 更新前と更新後の DB 障害、明確な拒否、反映済みのタイムアウト、read-back 障害、キャンセル、別接続の同一 UID 排他、古い版と rowversion の拒否、失効の再送抑止、遅れて反映された Claims の修復を検証する。接続文字列が未設定の場合は SQL Server テストがスキップされる。

## 終了型ジョブ

UserManager イメージの `dotnet UserManager.API.dll claims-sync` は HTTP リスナーなしで一度だけ実行する。ジョブの SQL と Firebase プロジェクトは検証用 API と揃える。通常の API が停止中でも実行できる。ジョブには適用済みの DB スキーマが必要で、起動時マイグレーションは実行しない。接続文字列とサービスアカウントファイルを安全に注入する。既存の [Firebase 管理 SDK の設定](FirebaseAdmin.md) に従い、Development または Testing を指定する。

1. テストホストで用意した SQL Server のコピーまたは検証専用 DB に、テストユーザーの未同期予定を用意する。Firebase 更新失敗を模擬したロール変更で予定を残し、`NextAttemptAt` の UTC 時刻に達したことを確認する。実サービスを用いる場合は検証専用の Firebase プロジェクトを使う。
2. API を停止し、次のコマンドで同じイメージのジョブを一回実行する。環境ファイルのアクセスを運用者に制限し、`DOTNET_ENVIRONMENT=Testing`、`ConnectionStrings__DefaultConnection`、`Firebase__ProjectId`、`FirebaseAdmin__Enabled=true`、`FirebaseAdmin__CredentialSource=ServiceAccountFile`、`FirebaseAdmin__CredentialFile=/run/secrets/firebase-admin.json` を注入する。ファイルはコンテナの実行ユーザーから読み取り可能にする。

   ```sh
   docker build --platform linux/amd64 -t usermanager:claims-sync -f src/UserManager/UserManager.API/Dockerfile .
   docker run --rm --env-file "$job_env_file" \
     --mount "type=bind,src=$firebase_credential_file,dst=/run/secrets/firebase-admin.json,readonly" \
     usermanager:claims-sync claims-sync
   ```

3. 集計と終了コードを確認し、検証用 DB で予定が `Synced` になって `SyncedVersion` と `DesiredVersion` が一致することを確認する。必要ならテストアカウントの Claims を Firebase から再取得して照合する。

[ACA Scheduled Job の設定例](samples/usermanager-claims-sync-job.aca.yaml) は 6 時間ごと（UTC の 0・6・12・18 時）に 1 レプリカで同じイメージを起動する。プレースホルダーは検証環境の値に置き換える。マネージド ID に対応する Key Vault シークレットの読取権限を付与する。プライベートイメージの場合は検証環境のレジストリ認証を追加する。実行ごとのレプリカ再試行は 0 とし、処理の再予定は DB の `NextAttemptAt` で管理する。別実行や管理者再同期と重なった場合も同一 UID の SQL セッション排他を使う。

ジョブは開始時点で期限に達した行を最大 50 件選び、120 秒の時間予算内で処理する。時間予算は SQL と Firebase の処理に伝播し、期限後は次の行を開始しない。ACA の 130 秒のレプリカ上限がプロセス停止を補う。集計は選出件数と同期結果の件数のみを記録する。`Deferred` は再読み込み時点で期限前、`Busy` は競合、`Superseded` は対象の更新、`Error` は記録済みの明確な障害、`Unknown` は記録済みの反映未確認を表す。`Incomplete` は選出済みで結果を集計できなかった件数で、途中の行の更新結果は DB のチェックポイントから再確認する。残りの全件数は集計に含まれない。

| 終了コード | 結果 |
| --- | --- |
| `0` | 選出分の処理が終了。保留や記録済みの失敗は集計と DB の同期状態で確認する。 |
| `1` | 引数・設定・起動・DB 処理などの障害。DB の予定とジョブのログを確認する。 |
| `2` | 実行期限またはホストの停止要求。確定済みの進捗を保持し、次に期限を迎えた時点で再照合する。 |

ローカルの自動再現は使い捨て SQL Server と Firebase のテスト用応答で行う。API 停止相当、二重起動、管理 API との競合、最新ロールの再取得、最大件数、期限切れ後の再照合を確認する。

```sh
dotnet test tests/UserManager.Tests/UserManager.Tests.csproj --configuration Release --filter 'FullyQualifiedName~ClaimsSyncJob_'
```

## 対象と戻し方

このジョブの先行検証は Development / Testing に限定する。本番有効化は 親 Issue #564 の切替条件に従う。サンプルの適用による本番 Job の作成・実行は対象外。実 ACA の起動、シークレットの読取、通信、消費量の計測は別途確認する。

既存環境への配置、SQL pool、API と並走した測定、Secret 更新は [Container Apps 運用手順](UserManagerACAOperations.md) を参照する。

切り戻し時は定期実行を停止し、管理者再同期へ切り替える。DB の Pending / Unknown、確定済みの Role・Status・紐付けと監査を保全する。
