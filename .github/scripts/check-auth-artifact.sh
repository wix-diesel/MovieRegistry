#!/usr/bin/env bash
set -euo pipefail

service=${1:?}
image=${2:?}
case "$service" in
    catalog-api) protected=/api/v1/movies/1 ;;
    import-api) protected=/api/v1/tasks ;;
    usermanager-api) protected=/api/v1/users/me ;;
    web) protected= ;;
    *) exit 2 ;;
esac

# 検証用の値だけを渡し、外部サービスへ接続する処理を無効にする。
options=(
    -e ASPNETCORE_ENVIRONMENT=Production
    -e DOTNET_ENVIRONMENT=Production
    -e Migrations__RunOnStartup=false
    -e Firebase__ProjectId=movie-registry-ci
    -e M2MClients__UserAuthorization__BaseUrl=https://authorization.example.test/internal/v1/authorization/
    -e M2MClients__UserAuthorization__TenantId=11111111-1111-1111-1111-111111111111
    -e M2MClients__UserAuthorization__ClientId=22222222-2222-2222-2222-222222222222
    -e M2MClients__UserAuthorization__ClientSecret=fixture-only
    -e M2MClients__UserAuthorization__Scope=api://authorization/.default
    -e ConnectionStrings__DefaultConnection='Server=127.0.0.1;Database=unused;Connect Timeout=1'
    -e ConnectionStrings__ImportTasks='Server=127.0.0.1;Database=unused;Connect Timeout=1'
    -e BlobStorage__ConnectionString=UseDevelopmentStorage=true
    -e TmdbReviewScore__Enabled=false
    -e ImdbReviewScore__Enabled=false
    -e WikidataLink__Enabled=false
    -e MovieWatchProvider__Enabled=false
)
container=
sqlserver=
network=
cleanup() {
    if [[ -n "$container" ]]; then docker rm -fv "$container" >/dev/null; fi
    if [[ -n "$sqlserver" ]]; then docker rm -fv "$sqlserver" >/dev/null; fi
    if [[ -n "$network" ]]; then docker network rm "$network" >/dev/null; fi
}
trap cleanup EXIT

if [[ "$service" == web ]]; then
    options+=(-e MOVIE_REGISTRY_ANNOUNCEMENTS_BASE_URL=https://announcementsfixture.blob.core.windows.net/announcements)
    project="${3-movie-registry-ci}"
    runtime=false
    if [[ -z "$project" ]]; then
        # 起動時に設定を受け取るイメージは、検証用の公開値で nginx の起動処理を通す。
        runtime=true
        project=movie-registry-ci
        options+=(
            -e MOVIE_REGISTRY_COLLECTOR_URL=https://catalog.example.test/api/v1
            -e MOVIE_REGISTRY_REGISTER_URL=https://import.example.test/api/v1
            -e MOVIE_REGISTRY_USER_MANAGER_URL=https://users.example.test/api/v1
            -e MOVIE_REGISTRY_FIREBASE_AUTH_DOMAIN=ui.example.test
            -e "MOVIE_REGISTRY_FIREBASE_PROJECT_ID=$project"
            -e MOVIE_REGISTRY_FIREBASE_API_KEY=fixture-only
            -e MOVIE_REGISTRY_FIREBASE_APP_ID=fixture-only
        )
    fi
    port=80
else
    docker run --rm --entrypoint sh "$image" -ec '
      test -z "$(find /app \( -iname "*e2ehost*" -o -iname "*testhost*" \) -print -quit)"'
    port=8080

    container=$(docker create "${options[@]}" -e FIREBASE_AUTH_EMULATOR_HOST=127.0.0.1:9099 "$image")
    docker start "$container" >/dev/null
    exit_code=$(timeout 30s docker wait "$container")
    [[ "$exit_code" != 0 ]]
    docker logs "$container" 2>&1 | grep -F 'Emulator設定は許可されていません' >/dev/null
    docker rm "$container" >/dev/null
    container=
fi

if [[ "$service" == usermanager-api ]]; then
    options+=(-e Cosmos__Endpoint=https://cosmos.example.test/)
fi

if [[ "$service" == import-api ]]; then
    # 単発モードの入口と、本番環境で明示したローカル実行方式の両方を確認する。
    docker run --rm "$image" import --help | grep -F 'import --task-id' >/dev/null
    options+=(-e ImportJob__ExecutionMode=Local)
    # Register の検証用に使い捨て SQL Server を起動する。
    sql_password='FixtureOnly_567_Strong!'
    network=$(docker network create "movie-registry-auth-$$")
    sqlserver=$(docker run -d --network "$network" --network-alias sqlserver \
        -e ACCEPT_EULA=Y -e MSSQL_PID=Developer -e "MSSQL_SA_PASSWORD=$sql_password" \
        mcr.microsoft.com/mssql/server:2022-latest)
    sql_ready=false
    for _ in {1..40}; do
        if timeout 5s docker exec "$sqlserver" /opt/mssql-tools18/bin/sqlcmd \
            -C -S localhost -U sa -P "$sql_password" -Q 'SELECT 1' >/dev/null 2>&1; then
            sql_ready=true
            break
        fi
        sleep 2
    done
    if [[ "$sql_ready" != true ]]; then
        echo 'Register のテスト用 SQL Server が起動しませんでした。' >&2
        exit 1
    fi
    options+=(--network "$network" -e Migrations__RunOnStartup=true
        -e "ConnectionStrings__ImportTasks=Server=sqlserver;Database=RegisterAuthFixture;User Id=sa;Password=$sql_password;Encrypt=true;TrustServerCertificate=true")
fi

container=$(docker run -d "${options[@]}" -p "127.0.0.1::${port}" "$image")
url="http://$(docker port "$container" "$port/tcp")"
for _ in {1..30}; do
    if curl -s --max-time 2 "$url/" -o /dev/null; then break; fi
    if [[ "$(docker inspect -f '{{.State.Running}}' "$container")" != true ]]; then
        docker logs "$container" >&2
        exit 1
    fi
    sleep 1
done

check_status() {
    local expected=$1 path=$2 actual
    shift 2
    actual=$(curl -sS --max-time 30 -o /dev/null -w '%{http_code}' "$@" "$url$path")
    if [[ "$actual" != "$expected" ]]; then
        echo "$service $path: expected $expected, got $actual" >&2
        return 1
    fi
}

check_status 404 /__test
check_status 404 /__test/health
check_status 404 /__test/scenarios -X POST
if [[ "$service" == web ]]; then
    docker exec "$container" sh -ec '
      grep -Fq "proxy_pass https://$1.firebaseapp.com;" /etc/nginx/firebase-oauth.conf
      grep -Fq "movieRegistryAnnouncementsBaseUrl = \"https://announcementsfixture.blob.core.windows.net/announcements\"" /usr/share/nginx/html/deployment-config.js
      grep -Fq "@firebase/auth" /usr/share/nginx/html/oss-licenses.json
      test -z "$(find /usr/share/nginx/html -name e2e -print -quit)"
      if grep -Fq "@azure/msal" /usr/share/nginx/html/oss-licenses.json ||
          grep -rEq "demo-movie-registry|movie-registry-e2e-user" /usr/share/nginx/html; then
          exit 1
      fi
      if [ "$2" = true ]; then
          test "$MOVIE_REGISTRY_AUTH_BUILD_DOMAIN" = runtime
          grep -Fq "firebaseProjectId:\"$1\"" /usr/share/nginx/html/deployment-config.js
      else
          test "$MOVIE_REGISTRY_AUTH_BUILD_DOMAIN" != runtime
          test "$MOVIE_REGISTRY_FIREBASE_BUILD_PROJECT_ID" = "$1"
      fi
    ' sh "$project" "$runtime"
fi
if [[ -n "$protected" ]]; then
    # 無署名 JWT は実アカウントや秘密鍵を使用せず、その場で作る。
    unsigned=$(python3 - <<'PY'
import base64
import json
import time

def part(value):
    return base64.urlsafe_b64encode(json.dumps(value).encode()).decode().rstrip("=")

now = int(time.time())
project = "movie-registry-ci"
print(part({"alg": "none", "typ": "JWT"}) + "." + part({
    "iss": f"https://securetoken.google.com/{project}", "aud": project,
    "sub": "fixture", "iat": now, "auth_time": now, "exp": now + 3600,
    "firebase": {"sign_in_provider": "google.com"},
    "role": "Admin", "app_user_id": "00000000-0000-0000-0000-000000000001", "claims_version": 1,
}) + ".")
PY
    )
    check_status 401 "$protected" -H 'Authorization: Bearer fixture:00000000-0000-0000-0000-000000000001:Admin'
    check_status 401 "$protected" -H "Authorization: Bearer $unsigned"
fi
echo "$service: production artifact checks passed"
