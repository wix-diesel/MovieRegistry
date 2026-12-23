# MovieRegistry.Web

Movie Registry のフロントエンド（React + TypeScript + Vite）です。

## 開発環境

Node.js 26 系と pnpm 10.22.0 を使用してください。CI と Docker のビルドにも Node.js 26 系を使用します。
pnpm が未インストールの場合は `npm install --global pnpm@10.22.0` でインストールできます。

## 必要な環境変数

`.env.example` をコピーして `.env` を作成し、以下を設定します。

- `VITE_API_BASE_URL`
- `VITE_APP_TITLE`
- `VITE_REGISTER_API_BASE_URL` と `VITE_USER_MANAGER_URL`
- `VITE_FIREBASE_PROJECT_ID`、`VITE_FIREBASE_API_KEY`、`VITE_FIREBASE_APP_ID`、`VITE_FIREBASE_AUTH_DOMAIN`

配布ビルドの認証ドメインは UI の HTTPS ホスト名を指定します。[OAuth helper の設定](../../../docs/authentication/FirebaseOAuthHelper.md) を参照してください。

ログイン中の文書判定は既定で無効です。開発環境では `VITE_DOCUMENT_CHECKS_ENABLED=true`、配布コンテナーでは `MOVIE_REGISTRY_DOCUMENT_CHECKS_ENABLED=true` で有効にできます。本番切替は、初版投入と免除の検証を含む [#128](https://github.com/wix-diesel/MovieRegistry/issues/128) の完了後に行います。
## 開発起動

```bash
pnpm install
pnpm run dev
```

## 品質確認

```bash
pnpm run lint
pnpm run build
```

## 実装メモ

### ログイン状態の共有

Firebase SDK の `browserLocalPersistence` が同一オリジンのタブ間でログインとログアウトを反映します。

### OSSライセンス

`pnpm run build` は、Viteの `build.license` により `dist/oss-licenses.json` を自動生成します。
設定画面の「OSSライセンス」から `/settings/oss-licenses` を開くと、このJSONを読み込んで表示します。
JSONを手動で管理・コミットする必要はありません。DockerのUIビルドでも同じ処理が実行されます。

対象はブラウザーに頒布するバンドルへ実際に含まれるnpmパッケージ（推移的な依存関係を含む）です。
インストール済みでもバンドルされないパッケージ、開発専用ツール、サーバー側の.NETパッケージは対象外です。
名前・解決済みバージョン・ライセンス識別子・パッケージ同梱のライセンス本文を取得します。
本文が同梱されていない場合は、その旨と配布元のパッケージ情報へのリンクを表示します。

開発サーバーも要求時に本番用バンドルをメモリ上で生成し、同じ対象のJSONを返します。
閲覧時にnpmやGitHubへライセンス本文を問い合わせることはありません。

### その他

- 未認証ログインページでは保護 API を呼ばず、`public/home-feed-snapshot.json` を表示する
- 認証済みページでは Bearer トークンを付与して API を呼び出す
- ログイン到達計測は `src/services/analyticsService.ts` に記録される

## TileScroller 利用例

```tsx
import { TileScroller } from './src/components/common/TileScroller'
import { MovieCreditCard } from './src/components/main/MovieCreditCard'

<TileScroller
	items={credits}
	renderItem={(credit) => (
		<MovieCreditCard
			title={credit.movieTitle}
			subtitle={credit.job}
			releaseYear={credit.releaseYear}
			imageUrl={credit.movieImageUrl}
			linkTo={`/movies/${credit.movieId}`}
		/>
	)}
	getItemKey={(credit) => `crew-${credit.movieId}-${credit.job}`}
	title="Directing & Production"
	subtitle="Portfolio"
	ariaLabelPrefix="スタッフ作品"
	emptyMessage="作品がありません"
/>
```

