# Movie Registry お知らせ機能の設計案

Movie Registry の新機能、メンテナンス、不具合修正、その他の運営情報を公開する。運用担当者は GitHub で JSON と Markdown をレビューし、専用ワークフローで Azure Blob Storage に配信する。React は Blob の公開 URL から直接取得する。記事更新にアプリのビルドや再デプロイは不要。既読状態はログインユーザー単位でブラウザーに保存する。

## 既存構成との接点

| 確認した箇所 | 設計への反映 |
| --- | --- |
| [App.tsx](../src/Web/MovieRegistry.Web/src/App.tsx)、[RouteGuards.tsx](../src/Web/MovieRegistry.Web/src/components/routing/RouteGuards.tsx) | React Router に一覧・詳細を登録し、既存の `RequireAuth` と `RequireReader` を適用する。ログイン前に詳細 URL を開いた場合は、既存のログイン後の復帰処理を使う。 |
| [AuthProvider.tsx](../src/Web/MovieRegistry.Web/src/auth/AuthProvider.tsx)、[auth.ts](../src/Web/MovieRegistry.Web/src/models/auth.ts) | 安定したアプリ内ユーザー ID `appUserId` を既読キーに使用する。Firebase のトークン取得、セッション、プロフィール更新のフローは現行のまま使う。 |
| [MainMenuBar.tsx](../src/Web/MovieRegistry.Web/src/components/main/MainMenuBar.tsx)、[テーマ](../src/Web/MovieRegistry.Web/src/styles/theme.css)、[承認済みデザイン](../design/announcements.html) | 共通ヘッダー、フッター、パネル、既存のダークテーマを再利用する。ヘッダーの通知アイコンをお知らせの入口にし、小画面にも同じ導線を設ける。 |
| [package.json](../src/Web/MovieRegistry.Web/package.json)、[設定の読み込み](../src/Web/MovieRegistry.Web/src/deploymentConfig.ts)、[コンテナの配布手順](./ContainerPackaging.md) | データ取得・実行時検証用の専用ライブラリは直接依存にないため、標準 `fetch` と小さな TypeScript 検証関数を使う。配信先は Vite の設定と、配置先によっては既存の起動時設定方式に載せる。 |
| [CI](../.github/workflows/ci.yml)、[E2E](../.github/workflows/e2e.yml) | 既存の `main` への PR 検証、イメージ配布、E2E と独立したコンテンツ配信を用意する。専用ストレージと Web コンテナの配置設定はデプロイ先で管理する。 |

## 配信とコンテンツの契約

```text
GitHub の announcements/ → 検証 → Azure Blob Storage（環境別）
                                      ↑ HTTPS GET
                  Movie Registry のナビゲーション・一覧・詳細
                                      ↓ 本文取得成功
                               localStorage（ユーザー別）
```

リポジトリの `announcements/` を配信原稿の正本とする。Azure では `announcements` コンテナ直下に `index.json`、`articles/<ファイル名>.md` を置く。通常の Blob エンドポイントを利用する。たとえばインデックスは `https://<account>.blob.core.windows.net/announcements/index.json` で取得する。

```json
[
  {
    "id": "2026-12-06-001",
    "title": "映画検索機能を改善しました",
    "publishedAt": "2026-12-06T09:00:00+09:00",
    "category": "feature",
    "important": false,
    "summary": "検索条件を追加しました。",
    "file": "articles/2026-12-06-001.md"
  }
]
```

| 項目 | 検証・表示 |
| --- | --- |
| `id` | 必須。一意な URL 用の文字列。半角英数字で始め、以降は半角英数字・ハイフン・アンダースコアを使用できる。公開済みの ID は別の記事に再利用しない。 |
| `title` | 必須。空白だけの値を拒否する。UI ではテキストとして表示する。 |
| `publishedAt` | 必須。タイムゾーン付き ISO 8601 を受け付け、実在する日時を検証する。比較は時刻に変換して行い、画面には日本時間で日時を表示する。 |
| `category` | 必須。`feature`（新機能）、`maintenance`（メンテナンス）、`bugfix`（不具合修正）、`general`（その他）。有効な文字列で未定義の値は、UI で「その他」として表示・集計する。 |
| `important` | 必須。真偽値。カテゴリと独立し、たとえば重要なメンテナンス記事は `category: "maintenance"` と `important: true` を併用する。 |
| `summary` | 任意。文字列。省略時は概要欄を表示しない。 |
| `file` | 必須。`articles/<安全な単一ファイル名>.md`。絶対 URL、先頭スラッシュ、プロトコル相対 URL、別ディレクトリ、ドットセグメント、バックスラッシュ、URL エンコード、クエリ、フラグメントを拒否する。 |

インデックスは配列として検証し、型違反、必須項目の欠落、ID の重複、日時やパスの不正はインデックス全体のエラーにする。ブラウザーと配信前検証で同じ規則を使用する。配信前は、参照された Markdown が配信用ディレクトリ内の通常ファイルとして実在することも確認する。シンボリックリンクで配信ディレクトリの外を参照できないようにする。

Markdown は UTF-8 の本文を記述し、メタデータは JSON で管理する。記事タイトルは画面が `h1` に出すため、原稿内の見出しは `##` から始める。

## 画面

| 画面 | 動作 |
| --- | --- |
| `/announcements` | 公開日時の降順。同じ公開時刻は ID で並び順を固定する。タイトル、公開日時、カテゴリ、概要、重要、未読を表示する。カテゴリ絞り込みは `?category=maintenance` のように URL に反映する。注目欄には最新の公開済み重要記事を最大1件表示する。 |
| `/announcements/:id` | 同じインデックスから公開済みの ID を解決し、その記事の Markdown だけを取得する。タイトル、公開日時、カテゴリ、本文と一覧への戻りリンクを表示する。直リンクにも対応し、一覧から来た場合はフィルターを戻り先に引き継ぐ。 |
| 共通ヘッダー | お知らせへのリンクと、公開済みのお知らせから算出した未読件数を表示する。0件、読み込み中、取得失敗時は件数を省く。件数の読み上げとキーボード操作に対応する。 |

承認済み HTML の配色、余白、ラベル、一覧構成を踏襲する。本番 UI では試作の本文開閉を詳細ルートへのリンクに置き換える。重要と未読はラベルで識別できるようにする。

公開日時が未来の記事は一覧・件数・詳細の表示対象から外す。ユーザー端末の時計で判定する。Blob 自体は匿名で取得できるため、公開前に内容を秘匿する必要がある原稿は、公開時までアップロードしない。

## 取得、キャッシュ、既読

- 一覧データは認証完了後に非同期で読み込む。ナビゲーション・一覧・詳細で同じインデックスと取得中のリクエストを共有する。認証初期化やログイン処理の完了条件には含めない。
- 成功したインデックスをメモリで約5分再利用し、期限後の画面遷移やフォーカス復帰で必要に応じて再取得する。公開判定もこれらの機会と画面表示時に見直す。Blob には `Cache-Control: public, max-age=300` を付けて HTTP キャッシュを活用する。常駐処理とポーリングは設けず、失敗時は一覧と詳細で手動再試行を提供する。
- 本文は詳細の表示時に取得し、同じ本文 URL はブラウザーの HTTP キャッシュを利用する。詳細から移動した場合や別 ID へ切り替えた場合は、古い本文取得を `AbortController` で中止する。インデックスを共有しなくなった場合も取得を中止する。
- 本文の取得が成功した ID を `localStorage` に記録する。キーの例は `movie-registry:announcements:read:v1:<環境>:<appUserId>`。ユーザー切り替え時は新しいキーから読み直す。取得失敗、未公開、存在しない記事は既読にしない。
- 保存データは文字列 ID の配列として読み込む。破損データは空の既読集合として扱い、読み書きが拒否された場合はメモリに保持する。端末間の同期は行わない。

| 状態 | 表示 |
| --- | --- |
| 読み込み中 | 一覧と詳細に進捗を表示する。既存ナビゲーションは操作できる。 |
| 公開済み0件、または絞り込み0件 | 「お知らせはありません」または「このカテゴリのお知らせはありません」と表示する。 |
| インデックスの通信・HTTP・JSON・検証エラー | 取得できなかった旨と再試行を表示する。ヘッダー側のエラーは未読表示に閉じ込める。 |
| ID が存在しない、または未来の公開日時 | 「お知らせが見つかりません」と一覧へのリンクを表示する。 |
| 本文が 404、またはその他の取得エラー | 「本文を表示できません」と一覧へのリンクを表示する。一時障害には再試行を提供し、本文欠落は運用の調査対象にする。 |

## 公開データと安全なレンダリング

- Blob 取得には、認証付き API クライアントから独立した `fetch` を使う。`credentials: "omit"` と `redirect: "error"` を指定し、Authorization、Firebase・Entra のトークン、SAS、Storage Account Key を送らない。
- 本文 URL は検証済み相対パスと設定されたベース URL から組み立てる。正規化後のオリジンと `articles/` 配下を確認してから取得する。ブラウザーから指定できる記事 ID や JSON の任意の URL をそのまま取得先に使用しない。
- `react-markdown` と `remark-gfm` を使い、見出し、段落、リスト、強調、リンク、表、コード、引用、画像、水平線を既存テーマで表示する。 `skipHtml` を有効にし、`rehype-raw` と `dangerouslySetInnerHTML` は使用しない。リンクの URL は許可されたスキームに絞り、外部リンクを新規タブに開く場合は `rel="noopener noreferrer"` を付ける。
- 画像は同じ配信元の `articles/media/` に置いた PNG、JPEG、WebP などのラスター画像に限定する。本文からは `media/<ファイル名>` で参照する。外部トラッキング URL、`data:` URL、SVG は許可しない。実装時にデプロイ先で実際の CSP ヘッダーを確認し、必要に応じて環境ごとに `connect-src` と `img-src` に専用 Blob オリジンだけを加える。
- JSON と Markdown に個人情報、機密情報、認証情報、トークン、未公開の脆弱性情報、利用者を限定する情報を掲載しない。CORS の許可範囲にかかわらず URL を知る人は取得できる。

## 環境と Azure 構成

| 環境 | 配信先と設定 |
| --- | --- |
| ローカル・自動テスト | `VITE_ANNOUNCEMENTS_BASE_URL=/announcement-content`。Vite の `public/announcement-content/` にテスト用の JSON と Markdown を置く。`/announcements` 以下は SPA に割り当てる。コンテナで静的ファイルを試す場合は、専用パスに `try_files ... =404` を適用する。 |
| DEV | 開発用の専用アカウントへ接続する。配置する Web コンテナへ、`deployment-config.js` 経由で公開 URL を渡す。ローカル Vite 開発時は環境変数でも取得先を指定できる。 |
| PROD | 本番用の専用アカウントへ接続する。設定漏れはお知らせ機能の未設定として扱う。ローカルサンプルや DEV へのフォールバックは行わない。 |

DEV は開発用の配信環境名とする。既存の TST は別途デプロイされているため、DEV ストレージを参照させるかは配置時に決める。

画像・非公開データ用ストレージと独立した Standard GPv2 / LRS / Hot のアカウントを、DEV・PROD にそれぞれ Bicep で定義する。HTTPS を必須にし、Shared Key を無効にする。匿名公開は `announcements` の `Blob` レベルに限定し、一覧と書き込みは認めない。CORS の Allowed Origins は該当環境の UI オリジンに限定し、Allowed Methods は GET と HEAD とする。JSON は `application/json`、Markdown は `text/markdown; charset=utf-8` としてアップロードする。

アカウントと RBAC の定義は配置先のインフラ設定に置き、環境別のアカウント名、UI オリジン、公開用 ID をパラメーターとして受け取る。Container Apps への配信 URL も同じ環境設定で管理する。Azure リソースの適用は、環境と実行権限が確定してから別作業として行う。

## コンテンツの公開

1. GitHub の `announcements/` で原稿とインデックスを編集し、PR でレビューする。PR では構文・項目・ID・日時・パス・ファイル実在を検証し、クラウドの資格情報を使わない。
2. `main` へのコンテンツ変更で DEV に公開する。手動実行でも DEV を選べるようにする。PROD は `main` からの環境指定付き手動実行に限定し、GitHub Environment のブランチ制限と利用可能な承認ルールを設定する。
3. 公開ジョブは環境ごとに直列化し、実行中のアップロードを途中で打ち切らない。検証成功後、環境専用の OIDC ID で Azure にログインし、Markdown と任意の画像を先にアップロードする。結果を確認して最後に `index.json` を更新する。
4. 削除はインデックスから対象項目を外す。古いインデックスが HTTP キャッシュに残るため、参照されていた Markdown は即時削除しない。ロールバックは原稿変更の revert を `main` にマージして再配信する。同一 ID の本文差し替えではキャッシュ期間内の新旧表示を許容する。公開 Blob を撤去しても、すでに取得されたコピーの回収はできない。

GitHub Environments の候補は `announcements-dev` と `announcements-prod`。それぞれ独立したフェデレーション資格情報を作り、対象リポジトリと Environment に信頼を限定する。Azure の権限は該当コンテナのみとし、書き込み・必要な読み取りに絞る。標準の `Storage Blob Data Contributor` を使う場合もコンテナに限定し、削除権限を許容できない場合は最小権限のカスタムロールを検討する。環境ごとのクライアント ID、テナント ID、サブスクリプション ID、ストレージ名は GitHub Environment の変数に登録する。環境用 OIDC 権限は公開ジョブのみに付ける。アプリ CI ではルートの `announcements/` をアプリのビルド入力に含めない。

## 実装時の検証と運用資料

| 層 | 確認するケース |
| --- | --- |
| ユニット | JSON 読み込みと不正値、ID 重複、日時・降順・未来日、カテゴリと不明値、ファイルパスと URL、未読数、既読データの保存・復元・ユーザー分離、破損・読み書き不可。 |
| Vitest / Testing Library | 一覧・詳細・重要・未読・絞り込み、読み込み・空・各エラー、Markdown 要素とテーマ、危険なリンク・画像や生 HTML の扱い。 |
| Playwright | ナビゲーションから一覧・詳細へ遷移、詳細直リンク、既読化と再読み込み、配信先が失敗しても映画一覧などを利用できること。外部オリジンへのリクエストをモックして認証ヘッダーがないことを確認する。 |
| 配信・CI | 不正な原稿でジョブが停止すること、本文失敗時にインデックスを更新しないこと、環境分離、既存テスト・Lint・型チェック・ビルド。アプリの自動テストは実 Azure に接続しない。 |

実装と併せ、運用資料に原稿例、追加・編集・掲載終了・ロールバック、ローカル確認、DEV/PROD 設定、Bicep 適用、CORS、RBAC、OIDC、手動公開、キャッシュ、404・CORS エラー・未読が保存されない場合の確認手順を記載する。
