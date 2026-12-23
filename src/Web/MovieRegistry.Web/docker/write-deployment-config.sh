#!/bin/sh
set -eu

announcements=${MOVIE_REGISTRY_ANNOUNCEMENTS_BASE_URL:-}
case "$announcements" in
    ''|/announcement-content|/announcement-content/) ;;
    *[!a-z0-9:/.-]*)
        echo 'お知らせの配信先 URL が不正です。' >&2
        announcements=''
        ;;
    *)
        if ! printf '%s\n' "$announcements" | grep -Eq '^https://[a-z0-9]{3,24}\.blob\.core\.windows\.net/announcements/?$'; then
            echo 'お知らせの配信先は専用 Azure Blob コンテナの URL を指定してください。' >&2
            announcements=''
        fi
        ;;
esac

write_optional_config() {
    if [ -n "$announcements" ]; then
        printf 'window.movieRegistryAnnouncementsBaseUrl = "%s";\n' "$announcements"
    fi
    if [ "${MOVIE_REGISTRY_DOCUMENT_CHECKS_ENABLED:-}" = true ]; then
        printf 'window.movieRegistryDocumentChecksEnabled = true;\n'
    fi
}

if [ "${MOVIE_REGISTRY_AUTH_BUILD_DOMAIN:-}" != runtime ]; then
    if [ -n "$announcements" ] || [ "${MOVIE_REGISTRY_DOCUMENT_CHECKS_ENABLED:-}" = true ]; then
        write_optional_config > /usr/share/nginx/html/deployment-config.js
    fi
    exit 0
fi

collector=${MOVIE_REGISTRY_COLLECTOR_URL:-}
register=${MOVIE_REGISTRY_REGISTER_URL:-}
users=${MOVIE_REGISTRY_USER_MANAGER_URL:-}
auth_domain=${MOVIE_REGISTRY_FIREBASE_AUTH_DOMAIN:-}
firebase_project=${MOVIE_REGISTRY_FIREBASE_PROJECT_ID:-}
firebase_api_key=${MOVIE_REGISTRY_FIREBASE_API_KEY:-}
firebase_app_id=${MOVIE_REGISTRY_FIREBASE_APP_ID:-}
password_login=false
google_only=false

if [ "${MOVIE_REGISTRY_ENABLE_PASSWORD_LOGIN:-}" = true ] &&
    [ -n "$firebase_project" ] && [ "${MOVIE_REGISTRY_PASSWORD_LOGIN_PROJECT_ID:-}" = "$firebase_project" ]; then
    password_login=true
fi

if [ "${MOVIE_REGISTRY_GOOGLE_ONLY:-}" = true ]; then
    google_only=true
fi

is_host() {
    case "$1" in
        ''|*[!a-z0-9.-]*|.*|*.) return 1 ;;
        *.*) return 0 ;;
        *) return 1 ;;
    esac
}

for url in "$collector" "$register" "$users"; do
    case "$url" in
        https://*/api/v1)
            host=${url#https://}
            if is_host "${host%/api/v1}"; then continue; fi
            ;;
    esac
    echo 'API の配置先には HTTPS のホスト名と /api/v1 を指定してください。' >&2
    exit 1
done

if ! is_host "$auth_domain"; then
    echo 'Firebase の認証ドメインに UI のホスト名を指定してください。' >&2
    exit 1
fi

if [ -n "$firebase_project$firebase_api_key$firebase_app_id" ]; then
    if [ "${#firebase_project}" -lt 6 ] || [ "${#firebase_project}" -gt 30 ]; then
        echo 'Firebase のプロジェクト ID が不正です。' >&2
        exit 1
    fi
    case "$firebase_project" in
        *[!a-z0-9-]*|[!a-z]*|*-)
            echo 'Firebase のプロジェクト ID が不正です。' >&2
            exit 1
            ;;
    esac
    case "$firebase_api_key" in
        ''|*[!a-zA-Z0-9_-]*)
            echo 'Firebase の Web API キーが不正です。' >&2
            exit 1
            ;;
    esac
    case "$firebase_app_id" in
        ''|*[!a-zA-Z0-9:._-]*)
            echo 'Firebase の Web アプリ ID が不正です。' >&2
            exit 1
            ;;
    esac
    sed "s/__FIREBASE_PROJECT_ID__/$firebase_project/g" /etc/nginx/firebase-oauth.conf.template > /etc/nginx/firebase-oauth.conf
elif [ -z "${MOVIE_REGISTRY_FIREBASE_BUILD_PROJECT_ID:-}" ]; then
    echo 'Firebase のプロジェクト ID、Web API キー、Web アプリ ID を設定してください。' >&2
    exit 1
fi

{
    printf 'window.movieRegistryDeployment = Object.freeze({collectorUrl:"%s",registerUrl:"%s",userManagerUrl:"%s",firebaseAuthDomain:"%s"' \
        "$collector" "$register" "$users" "$auth_domain"
    if [ -n "$firebase_project" ]; then
        printf ',firebaseProjectId:"%s",firebaseApiKey:"%s",firebaseAppId:"%s"' "$firebase_project" "$firebase_api_key" "$firebase_app_id"
    fi
    printf ',passwordLoginEnabled:%s,googleOnly:%s' "$password_login" "$google_only"
    printf '});\n'
    write_optional_config
} > /usr/share/nginx/html/deployment-config.js
