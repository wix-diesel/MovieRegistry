# Firebase OAuth helper のステージング検証

## 公開設定と認証プロバイダー

1. ステージング UI の HTTPS ホスト名を `VITE_FIREBASE_AUTH_DOMAIN` に指定する。例は `ui.staging.example.invalid`。Firebase Authentication の **Authorized domains** に同じホスト名を追加する。
2. Firebase の Web 構成から `VITE_FIREBASE_PROJECT_ID`、`VITE_FIREBASE_API_KEY`、`VITE_FIREBASE_APP_ID` を設定する。nginx が HTTPS 接続する上流はその project の `<PROJECT_ID>.firebaseapp.com` 固定。三 API の検証用 project ID も照合する。
3. Google の Web OAuth client と、Microsoft の個人＋組織アカウントに対応する Firebase 専用 Web 登録に、`https://<UI_HOST>/__/auth/handler` を redirect URI として登録する。実際に送信された `redirect_uri` と完全一致することを確認する。既定の `https://<PROJECT_ID>.firebaseapp.com/__/auth/handler` を併用するときは用途を台帳に記録する。
4. Google・Microsoft の OAuth Secret は Firebase 側で管理する。サービスアカウント JSON と M2M Secret は各サーバーの Secret 保管先から運用時に注入する。これらを `VITE_*`、Docker build args、UI build context、GitHub Actions の公開変数へ渡さない。

GitHub Actions の `vars.VITE_FIREBASE_*` に登録できるのは手順 1 と 2 の四つのブラウザー向け設定だけ。配布イメージはこの公開設定でビルドし、helper の転送先を固定する。PR 検証ではテスト用の公開値を渡す。

## 検証イメージ

[公開設定サンプル](samples/ui.firebase.env.example) の値を検証環境用としてシェルに export し、リポジトリのルートで実行する。

```sh
docker buildx build --platform linux/amd64 --load -t movieregistry-ui:firebase-staging \
  --build-arg VITE_API_BASE_URL --build-arg VITE_REGISTER_API_BASE_URL --build-arg VITE_USER_MANAGER_URL \
  --build-arg VITE_FIREBASE_PROJECT_ID --build-arg VITE_FIREBASE_API_KEY \
  --build-arg VITE_FIREBASE_APP_ID --build-arg VITE_FIREBASE_AUTH_DOMAIN src/Web/MovieRegistry.Web
```

ステージングで HTTPS を終端し、`VITE_FIREBASE_AUTH_DOMAIN` のオリジンからこのイメージのポート 80 へ転送する。ingress や CDN でも helper を SPA の書き換えとキャッシュの対象から外し、認可コードを含むクエリや POST 本文のログ記録を停止する。

- `/__/auth/iframe` と `/__/auth/handler` が上流の helper 応答を返し、`/__/firebase/init.json` の `projectId` が Web 構成と一致することを確認する。アプリの HTML への置き換えや、firebaseapp.com へのプロキシ転送用 302 が発生すれば不合格。上流から返る OAuth プロバイダーへのリダイレクトは確認する。
- `Cache-Control: no-store` と、アプリの Authorization ヘッダーが上流へ送信されないことを確認する。URL 全体・リクエスト本文・認証データは検証結果へ記録しない。

### TLS stub での再現

次の公開値はローカルテスト専用で、実 Firebase には接続しない。Docker、Python 3、OpenSSL を使用する。

```sh
docker buildx build --platform linux/amd64 --load -t movieregistry-ui:firebase-fixture \
  --build-arg VITE_FIREBASE_PROJECT_ID=proxy-fixture \
  --build-arg VITE_FIREBASE_API_KEY=fixture-public-api-key \
  --build-arg VITE_FIREBASE_APP_ID=fixture-public-app-id \
  --build-arg VITE_FIREBASE_AUTH_DOMAIN=ui.staging.example.invalid src/Web/MovieRegistry.Web
python3 src/Web/MovieRegistry.Web/tests/deployment/test_firebase_proxy.py -v
```

## 実機確認

下記の各組み合わせについて専用のテストアカウントで `/login` を開き、認証画面から同じ HTTPS UI に復帰することを確認する。別タブでの認証状態とログアウト反映も確認する。招待前のアカウントは承認待ちとなることを確認する。ブラウザーと OS のバージョン、使用したプロバイダー、結果、失敗時のエラー区分だけを記録する。

| 確認 | iPhone Safari | デスクトップ Chrome |
|---|---|---|
| Google の redirect 復帰 | 未実施 | 未実施 |
| Microsoft 個人アカウントの redirect 復帰 | 未実施 | 未実施 |
| Microsoft 組織アカウントの redirect 復帰 | 未実施 | 未実施 |
| popup を途中で閉じた際の中止 | 未実施 | 未実施 |
| 別タブに認証・ログアウトが反映 | 未実施 | 未実施 |

ログイン画面のボタンは redirect を使う。popup 中止は、検証用オリジンに一時的に置いたテストページで、同一 SDK・公開 Web 構成を使ってクリックから `signInWithPopup` を開始し、ウィンドウを閉じて `auth/popup-closed-by-user` とセッション未作成を確認する。続けて通常のログイン画面から明示的に redirect を開始する。組織の同意や Conditional Access で中断した場合は、確認したエラー区分と未確認項目を残す。

## 戻し方

対象ステージングの ingress で `/__/auth/` と `/__/firebase/init.json` を閉じ、ログイン停止を案内する。検証イメージを取り下げる。認証障害時には設定済みのオリジンでログインを停止する。
