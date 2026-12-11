#!/usr/bin/env bash
set -euo pipefail

directory=${1:?}
registry="ghcr.io/${GITHUB_REPOSITORY,,}"
services_json=$(jq -ce '
    map(select(.tst != true) | .name)
    | select(length == 4 and length == (unique | length) and all(test("^[a-z0-9-]+$")))
' <<< "$TARGETS")
mapfile -t services < <(jq -r '.[]' <<< "$services_json")
declare -A sources

verified_source() {
    local service="$1" artifact_name="${2:-$1}" digest source
    local manifest="$directory/verified-image-$GITHUB_RUN_ATTEMPT-$artifact_name/digest"
    if [[ ! -f "$manifest" ]] || ! read -r digest < "$manifest" || [[ ! "$digest" =~ ^sha256:[0-9a-f]{64}$ ]]; then
        echo "::error::今回の試行に $artifact_name の検証結果がありません。Re-run all jobs で再実行してください。" >&2
        return 1
    fi
    source="$registry/$service@$digest"
    docker buildx imagetools inspect "$source" > /dev/null || return 1
    printf '%s\n' "$source"
}

tag_images() {
    local tag="$1" service
    for service in "${services[@]}"; do
        docker buildx imagetools create --prefer-index=false --tag "$registry/$service:$tag" "${sources[$service]}"
    done
}

# 同じ試行で全イメージの検証結果と digest がそろってからタグを付ける。
for service in "${services[@]}"; do
    sources[$service]=$(verified_source "$service")
done

tst_web_source=${sources[web]}
if [[ "$PUBLISH_TST" == true ]] && jq -e 'any(.[]; .name == "web" and .static_web_config == true)' <<< "$TARGETS" > /dev/null; then
    tst_web_source=$(verified_source web web-tst)
fi

if [[ "$PUBLISH_STANDARD" == true ]]; then
    tag_images "sha-$GITHUB_SHA"
    tag_images latest
fi

if [[ "$PUBLISH_TST" == true ]]; then
    tag="$GITHUB_RUN_ID-$GITHUB_RUN_ATTEMPT"
    sources[web]=$tst_web_source
    tag_images "$tag"
    printf '### デプロイ用イメージ\n\n4イメージを公開しました。\n\n`image_tag`: `%s`\n' \
        "$tag" >> "$GITHUB_STEP_SUMMARY"
fi
