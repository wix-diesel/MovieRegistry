# 認証・認可仕様

公開 API は `FirebaseHuman` で Google または Microsoft の Firebase ID トークンを検証します。人間の権限の正本は UserManager DB です。クレームは `role`、内部 GUID の `app_user_id`、正整数の `claims_version` を使用します。

| ポリシー | 用途 |
| --- | --- |
| `FirebaseSignedIn` | 招待前のセッションとプロフィールの照合、公開済み文書の版別取得、本人の文書対応状況の取得 |
| `HumanReader` | カタログと本人の個人データの閲覧 |
| `HumanPersonalWrite` | 本人の単件更新 |
| `HumanCurrent` | 個人データの一括書込みとプロフィール更新 |
| `HumanWriterCurrent` | 共有カタログの更新、インポート受付と本人タスクの操作。Writer または Admin が必要 |
| `HumanAdminCurrent` | ユーザー・招待管理、所有者不明の旧タスクの管理。Admin が必要 |

最新権限を要求する操作では、UserManager で DB のロール、UID の紐付け、利用状態、Claims の版と失効を確認します。確認不能時は HTTP 503 を返します。個人データは内部 ID と Collector の所有者対応表から保存キーを解決して照合します。

内部 API は `EntraM2M` で Entra Client Credentials トークンの tenant、audience、Application permission、caller を検証します。Register の人間タスクは実行直前と各カタログ書込み前にも確認します。CLI のサービス caller は独立して扱います。

操作単位の [認可対応表](authentication/EndpointAuthorization.md)、[配置設定](authentication/Configuration.md)、[採用設計](authentication/AdoptedDesign-20261115.md)、[切替後の撤去手順](authentication/PostCutoverCleanup.md) を参照してください。
