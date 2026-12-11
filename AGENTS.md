# Movie Collector - プロジェクト指示

## 言語ルール

- プロジェクト内のすべてのコメントは日本語で記述する。
- 英語でコメントを書かない。
- プロフェッショナルなソフトウェア開発に適した自然な技術的日本語を使用する。

## 技術スタック

### Frontend

- React
- TypeScript
- Vite

### Backend

- ASP.NET 10
- Entity Framework Core

## ルール

- TypeScriptのany禁止
- Functional Componentのみ使用
- Controller → Service → DbContext構成
- 新規APIにはテストを書く
- テストメソッド名は英語とし、テスト内容の日本語説明は XML ドキュメントコメントに記載する。
- 既存実装を優先して再利用する
- コメントは必要最小限

## C# 固有ルール

- public メンバーとメソッドには XML ドキュメントコメント (`///`) を使用する。
- メソッド・クラス・public メンバーのコメントは必ず日本語で記述する。
- Service層はResult型を使用する。

## コメント出力の制約

- コメントを生成する際は常に日本語で出力する。
- コードが英語で書かれていても、コメントは必ず日本語にする。
- 言い回しに迷った場合は英語より簡潔な日本語を優先する。

## プロジェクト固有ルール

- `DeleteTagAsync` は成功・失敗を示す `Result<bool>` を返す。
- Person DTOs には以下を含める:
  - `PersonSummaryDto`: 一覧表示用。`Person.Images` の先頭画像 URL のみ含む。
  - `PersonDetailDto`: 詳細ページ用。画像 URL のリスト全体を含む。
- `LocalFileStorageService` 内で重複するファイルパス解決ロジックはプライベートヘルパーメソッドに抽出する。
- `LocalFileStorageService.SaveAsync` では保存済みファイルを再度開かない。入力ストリームがシーク可能な場合はポジションをリセットして再利用し、そうでない場合のみ保存ファイルを読み取り用に開くフォールバックを使う。
- `ImageService.SaveAsync` では `Image.Id` をデータベースに生成させる。先に `Image` エンティティを永続化して生成された ID を取得し、その ID を使ってファイルを保存する。DB 保存後にストレージ保存が失敗した場合は DB レコードを削除してロールバックする。

## 認可（ロールベースアクセス制御）

- FirebaseHuman の `FirebaseSignedIn` は招待前の認証に使い、`HumanReader` は署名済み JWT のアプリクレームを要求する。`HumanCurrent` / `HumanWriterCurrent` / `HumanAdminCurrent` は UserManager の最新状態と Firebase の失効状態を照合し、確認不能時は 503 で拒否する。最新権限の許可結果をキャッシュせず、管理者の更新は業務トランザクション内で DB の権限を再確認する。本番切替条件は [採用設計](docs/authentication/AdoptedDesign-20261115.md) を参照。
- Collector の 公開 API では、通常閲覧・個人データの取得を `HumanReader`、単件の個人データ更新を `HumanPersonalWrite` で保護する。本人の保存先は `app_user_id` とローカル所有者対応表から解決し、対象 ID と組み合わせて照合する。レスポンスの `UserId` には内部 GUID を返す。
- Collector の共有更新・放送の管理用閲覧には `HumanWriterCurrent`、個人 bulk 書込みには `HumanCurrent` を適用する。個人 bulk の preview は `HumanReader` と所有者検証を使う。人間用の公開 API と内部 M2M API に単一のポリシーを明示する。
- 人間のインポートは Register が実行開始前とカタログ書込み前に `check-task` で照会する。Collector も各書込み前に、Register 専用 caller と保存済みタスクの実行権を確認する。CLI は独立した Service caller として扱う。
- 詳細仕様は [docs/Authorization.md](docs/Authorization.md) を参照。

## Speckit ワークフローコマンド

以下のスラッシュコマンドでフィーチャー開発ワークフローを進める:

| コマンド                 | 説明                          |
| ------------------------ | ----------------------------- |
| `/speckit:specify`       | フィーチャー仕様の作成・更新  |
| `/speckit:clarify`       | 仕様の曖昧な点を特定・解消    |
| `/speckit:plan`          | 実装計画の生成                |
| `/speckit:tasks`         | アクションタスクリストの生成  |
| `/speckit:analyze`       | 成果物間の整合性分析          |
| `/speckit:implement`     | 実装計画の実行                |
| `/speckit:checklist`     | 要件品質チェックリストの生成  |
| `/speckit:constitution`  | プロジェクト憲章の作成・更新  |
| `/speckit:git-feature`   | フィーチャーブランチの作成    |
| `/speckit:git-commit`    | 変更の自動コミット            |
| `/speckit:taskstoissues` | タスクを GitHub Issues に変換 |

### 標準ワークフロー

1. `/speckit:specify <フィーチャーの説明>` — 仕様を書く
2. `/speckit:clarify` — 曖昧な点を解消（任意）
3. `/speckit:plan` — 実装計画を生成
4. `/speckit:tasks` — 計画をタスクに分解
5. `/speckit:analyze` — 整合性を検証
6. `/speckit:implement` — タスクを実行
