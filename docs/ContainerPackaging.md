# コンテナのパッケージ化

Web の公開設定が未登録の場合は、コンテナ起動時に設定するイメージを作成します。

## CI の実行タイミング

| タイミング | 実行する処理 |
| --- | --- |
| PR | 影響する変更に応じて .NET のビルド・テスト、Web の lint・Vitest・ビルド、通常の Playwright E2E、放送 CLI のテストを実行します。DB 関連の変更では専用の SQL Server を使う結合テストも実行し、UserManager のスキーマやマイグレーションに関わる変更ではレビュー用 SQL を生成します。 |
| PR のコンテナ検証 | Dockerfile、依存定義、起動設定、認証・認可に関わる変更では、影響のあるイメージをビルドして起動を検証します。差分を取得できない場合は 4 イメージを検証します。 |
| `main` への変更反映 | 自動で4イメージを GHCR に公開し、デプロイ用のタグを発行します。ソースや実行・ビルド入力に変更がある場合は、Firebase Auth Emulator E2E の成功後に公開します。 |
| 手動 | 通常の Playwright E2E、SQL Server の検証とレビュー用 SQL の生成、または `main` からのイメージ再配布・TST 配布を実行できます。 |

`main` への変更は PR 経由とし、マージ前の検証を通してください。マージ後の起点は `main` への push イベントです。直接 push でも同じ処理が起動します。GHCR への書き込みは `main` に限定します。

配布時は、変更されたイメージを一度ビルドして digest で GHCR に保存し、その digest を取得して実行時の認証境界を検証します。4 サービスの検証結果が同じ試行でそろった後に配布タグを付けます。入力ファイルに変更がなく、直前のコミットの SHA タグが存在し、ベースイメージ、Web のビルド引数、検証スクリプトが一致する場合は、検証済みの digest を再利用します。失敗後は **Re-run all jobs** でやり直せます。

ビルド用・実行用ベースの linux/amd64 digest が確定しない場合、配布を停止します。直前の SHA タグだけが取得できない場合は、確定済みのベースから再ビルドします。SBOM 導入前のイメージは初回に再ビルドします。

再利用する場合も配布対象の digest から BuildKit の SPDX SBOM を取得し、認証境界を再検査します。SBOM の欠落・検査失敗時はタグを発行しません。Actions の同一実行の `verified-image-<試行番号>-<サービス名>`（TST 専用 Web は末尾に `-tst`）を30日間保存します。長期保存が必要な場合は配布記録へ移してください。

- `digest` はタグ付け対象の digest です。
- `release.json` は両ベース、配布イメージ、配布時コミット、再利用の有無と認証検査の成功記録、検査スクリプトの SHA-256 です。
- `sbom.spdx.json` はイメージのパッケージ一覧です。既知の問題との照合は別途必要です。

ローカルでは `bash .github/scripts/test-release-image.sh` で配布停止、通常ビルド、再利用時の証跡を検証できます。画像変換 Worker は [Functions の配備手順](ImageUploads.md) を参照してください。

| サービス | イメージ |
| --- | --- |
| CatalogServce.API | `ghcr.io/<owner>/<repository>/catalog-api` |
| MovieRegistry.Import.API | `ghcr.io/<owner>/<repository>/import-api` |
| UserManager.API | `ghcr.io/<owner>/<repository>/usermanager-api` |
| MovieRegistry.Web | `ghcr.io/<owner>/<repository>/web` |

プラットフォームは `linux/amd64` です。各イメージに `latest` と `sha-<コミットSHA全文>` タグを付けます。特定の版を利用する場合は SHA タグを指定してください。既存イメージを再利用した場合、SHA タグは現在のコミットを指し、イメージの OCI revision ラベルはそのイメージをビルドしたコミットを示します。並行実行時に latest が更新される順序は保証されません。

認証には CI の `GITHUB_TOKEN` と package・publish ジョブの `packages: write` 権限を使用します。既存の同名パッケージを利用する場合は、パッケージの設定でこのリポジトリの Actions に書き込み権限を付与してください。

UserManager の配置、DB 移行、Secret 更新は [Container Apps 運用手順](authentication/UserManagerACAOperations.md) を参照してください。

## UI のビルド設定

通常の CI 公開で Web の接続先をビルド時に固定する場合は、GitHub の Settings → Secrets and variables → Actions → Variables に以下のリポジトリ変数を設定します。Vite は公開値を JavaScript に埋め込みます。

| 変数 | 未設定時 |
| --- | --- |
| `VITE_API_BASE_URL` | `http://localhost:5198/api/v1` |
| `VITE_REGISTER_API_BASE_URL` | `http://localhost:8084/api/v1` |
| `VITE_USER_MANAGER_URL` | `http://localhost:8086/api/v1` |
| `VITE_FIREBASE_PROJECT_ID` | 起動時に設定 |
| `VITE_FIREBASE_API_KEY` | 起動時に設定。Firebase Web の公開 API キー |
| `VITE_FIREBASE_APP_ID` | 起動時に設定 |
| `VITE_FIREBASE_AUTH_DOMAIN` | 起動時に設定。同一オリジンの HTTPS ホスト名 |

Firebase の4変数がすべて揃った場合に、ビルド時の固定設定を利用します。起動時に設定するイメージには、以下の環境変数をデプロイ先から渡します。

- API の HTTPS URL（`/api/v1` まで）として `MOVIE_REGISTRY_COLLECTOR_URL`、`MOVIE_REGISTRY_REGISTER_URL`、`MOVIE_REGISTRY_USER_MANAGER_URL`。
- Firebase Web の公開設定として `MOVIE_REGISTRY_FIREBASE_PROJECT_ID`、`MOVIE_REGISTRY_FIREBASE_API_KEY`、`MOVIE_REGISTRY_FIREBASE_APP_ID`。
- Web の HTTPS ホスト名として `MOVIE_REGISTRY_FIREBASE_AUTH_DOMAIN`。

API の接続文字列や認証用のシークレットは、各 API のデプロイ先で設定します。

## デプロイ用イメージを公開する

このタグの Web イメージは、配備先の Firebase 公開設定と API の URL を起動時に受け取ります。TST Firebase Web アプリの公開値は、デプロイ先で使用する `tst` Environment variables に登録します。

1. マージ後、MovieRegistry の **Actions → CI** で `main` の実行を開きます。4イメージの公開後、**Summary → デプロイ用イメージ** の `image_tag` 欄から `<実行ID>-<試行番号>` をコピーします。
2. デプロイ先の Actions で対象環境のワークフローを手動実行し、`image_tag` に貼り付けます。

TST 用だけを再公開する場合は、`main` から **CI** を手動実行し、`publish_tst` を有効にします。失敗した実行をやり直す場合は **Re-run all jobs** で同じ試行の検証結果をそろえます。

通常の Web イメージにビルド時の固定設定を埋め込む場合は、起動時設定を使う TST 用の Web イメージも作成します。Container Apps が取得できるよう、初回は各 GHCR パッケージのアクセス設定を確認し、公開パッケージとして設定します。
