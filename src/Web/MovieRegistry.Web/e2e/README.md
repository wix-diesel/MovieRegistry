# MovieRegistry E2E

通常の React UI と実 API を通して UC を検証する Playwright テストです。
詳細な構成と前提は [docs/Testing.md](../../../../docs/Testing.md) を参照してください。

## 実行

```bash
pnpm exec playwright install --with-deps chromium
pnpm run test:e2e
pnpm exec playwright test --grep E21
pnpm exec playwright test --grep E27
pnpm run test:e2e:ui
pnpm exec playwright show-report
```

Node.js 26 系・pnpm 10.22.0・`global.json` の .NET SDK を使用します。
初回は NuGet パッケージ取得と API のビルドが実行されます。
Entra の資格情報、SQL Server、Redis、Azure Blob、TMDB API Key は不要です。
既存の Chromium を明示的に使う環境では `PLAYWRIGHT_CHROMIUM_EXECUTABLE_PATH` に実行ファイルを指定できます。

## Firebase Auth Emulator

Firebase CLI 15.37.0 の `firebase` を PATH に追加して実行します。

```bash
pnpm run test:e2e --config e2e/emulator/playwright.config.ts
```

Playwright がループバックでデモプロジェクト `demo-movie-registry` の Auth Emulator と E2E ホストを起動します。
Firebase SDK で擬似 Google アカウントにサインインし、タブ間のセッション共有と Collector の個人データ分離を確認します。
Firebase と Entra の署名検証は `Authentication isolation` の HTTP スイートで行います。招待・承認・利用開始、
権限剥奪・停止、rowversion・一意制約・アプリケーションロック・最後の管理者の競合は UserManager の SQL Server ジョブで確認します。
実 OAuth は [Firebase OAuth helper の運用手順](../../../../docs/authentication/FirebaseOAuthHelper.md) の実機確認項目です。

## UC の対応

| UC | 検証内容 | ファイル |
| --- | --- | --- |
| E01 | 未認証の直接アクセス | auth-navigation.spec.ts |
| E02 | 初回プロフィール登録と元画面への復帰 | auth-navigation.spec.ts |
| E03 | 各ロールの画面表示・URL ガード・実 API の書き込み認可 | auth-navigation.spec.ts |
| E04 | 検索・ソート・ページ条件の保持 | auth-navigation.spec.ts |
| E05 | 人物一覧・映画・人物の相互遷移 | auth-navigation.spec.ts |
| E06 | 映画の手動登録と基本情報更新 | catalog.spec.ts |
| E07 | 映画の削除とキャンセル | catalog.spec.ts |
| E08 | 映画評価の登録・変更・解除 | personal-data.spec.ts |
| E09 | メモと所有状態の独立・共有機能無効時の画面と通信 | personal-data.spec.ts |
| E10 | トップ・詳細・Wishlist の整合 | personal-data.spec.ts |
| E11 | 別ブラウザコンテキスト間の個人データ分離 | personal-data.spec.ts |
| E12 | TMDB ID からの非同期登録と結果詳細 | imports.spec.ts |
| E13 | 人物の登録・編集・削除 | catalog.spec.ts |
| E14 | 人物の評価とメモを相互に保持し、ユーザー間で分離 | personal-data.spec.ts |
| E15 | シリーズの作成・編集・作品の追加と解除 | catalog.spec.ts |
| E16 | 映画・人物タグとタグ別一覧 | catalog.spec.ts |
| E17 | 画像のファイル／URL登録・種別変更・削除・表示 | catalog.spec.ts |
| E18 | 新規登録の画像部分失敗後に本体を重複作成しない | catalog.spec.ts |
| E19 | 入力修正と未保存の基本情報の破棄 | catalog.spec.ts |
| E20 | CSV／JSON・スキップ／更新・部分失敗 | imports.spec.ts |
| E21 | 所有映画のプレビュー・選択・重複と再送・メモ保持 | imports.spec.ts |
| E22 | プロフィール・サムネイルとダッシュボード | profile-admin-errors.spec.ts |
| E23 | 管理者操作と自己／最後の管理者の保護 | profile-admin-errors.spec.ts |
| E24 | 外部評価・配信情報の表示と取得失敗 | profile-admin-errors.spec.ts |
| E25 | 一覧・保存の失敗後の再操作 | profile-admin-errors.spec.ts |
| E26 | ダッシュボード件数の追加／解除 | personal-data.spec.ts |
| E27 | 相互フレンドと第三者の所有情報の表示、共有停止と関係解除 | friend-owners.spec.ts |

## データと障害の扱い

各テストは新しいシナリオを作成し、55作品・人物・シリーズ・タグと各ロールのユーザーを用意します。
成功の判定は画面の通知だけに依存せず、再読み込みや関連画面を通じて永続化を確認します。
インポートでは実際のキュー・ワーカー・API 間通信を使い、完了を条件付きで待ちます。
外部映画プロバイダーの ID `999999` は取得失敗、その他は決定的なメタデータを返します。
ユーザー招待の Graph 同期は成功するテスト用実装を使うため、実際の招待メールは送信しません。

E27 のみシナリオ単位で Web・Catalog・UserManager のフレンド機能を有効にし、3 人分のブラウザーコンテキストを使います。
相互登録と公開設定は画面で操作し、映画詳細の表示と API 応答の両方を確認します。
テスト用トークンでの内部照会は UserManager の本人用フレンド一覧 API に接続します。実際のサービス間認証はこのテストの対象外です。
映画のメモは未所有でも保存でき、所有を解除しても残ることを検証します。
既存映画の画像・クレジット・外部 ID は即時保存されるため、基本情報の Discard の対象には含めません。
