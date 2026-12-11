# MovieRegister

TMDBから映画情報を取得して登録するコンソールアプリケーション。

## 使用方法

### 単一の映画を登録

```bash
dotnet run --project src/ImportService/MovieRegister.CLI -- --provider tmdb --id <TMDBの映画ID>
```

例:
```bash
dotnet run --project src/ImportService/MovieRegister.CLI -- --provider tmdb --id 550
```

### CSVファイルから一括登録

CSVファイルを使用して複数の映画を一括登録できます。

```bash
dotnet run --project src/ImportService/MovieRegister.CLI -- --csv <CSVファイルパス>
```

例:
```bash
dotnet run --project src/ImportService/MovieRegister.CLI -- --csv /path/to/movies.csv
```

#### CSV形式

CSVファイルは以下の要件を満たす必要があります：

- UTF-8エンコーディング
- ヘッダー行あり
- `TMDB ID` という名前の列が必須

CSVファイルの例:
```csv
TMDB ID
550
680
27205
```

一括登録時には、各映画の登録結果（成功/失敗）がログに出力されます。一部の映画の登録に失敗しても、残りの映画の登録は続行されます。

## 設定

`appsettings.json` ファイルで以下の設定を行ってください：

- **MovieRegisterApi.BaseUrl**: 映画登録APIのベースURL
- **Tmdb.ApiKey**: TMDBのAPIキー
- **Tmdb.Language**: 取得する映画情報の言語（例: `ja-JP`）

環境変数でも設定可能です（プレフィックス: `MOVIEREGISTER_`）。

内部カタログへの CCF 接続は [送信クライアント設定](../../../docs/authentication/RegisterM2MClient.md) を参照。
登録 CLI は専用 CCF を使い、内部カタログ URL を起動時に検証します。
設定サンプルの Secret は環境変数 `MOVIEREGISTER_M2MClients__Catalog__ClientSecret` で注入し、
CLI 専用 caller の `Catalog.Import` 割当を照合してください。
