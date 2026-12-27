#!/usr/bin/env bash
set -euo pipefail

# amd64 のベースイメージを固定し、再利用するイメージの入力が一致することを確認する。
resolve_base() {
  local reference="$1"
  local digest
  digest=$(docker buildx imagetools inspect --format '{{json .Manifest}}' "$reference" |
    jq -er 'if .manifests then
      first(.manifests[] | select(.platform.os == "linux" and .platform.architecture == "amd64")).digest
    else .digest end | select(test("^sha256:[a-f0-9]{64}$"))') || return 1
  printf '%s@%s\n' "$reference" "$digest"
}

build_base=$(sed -n 's/^ARG BUILD_IMAGE=//p' "$DOCKERFILE")
runtime_base=$(sed -n 's/^ARG RUNTIME_IMAGE=//p' "$DOCKERFILE")
if [[ -z "$build_base" || -z "$runtime_base" ]] ||
  ! build_image=$(resolve_base "$build_base") ||
  ! runtime_image=$(resolve_base "$runtime_base"); then
  echo "::error::ベースイメージのダイジェストを確定できないため、配布を停止します。" >&2
  exit 1
fi

effective_vite_args=""
if [[ "$SERVICE" == web ]]; then
  effective_vite_args="$VITE_BUILD_ARGS"
fi
# 検証スクリプトが変わった場合や導入前のイメージは、新しい検証を通してから公開する。
validation=$(sha256sum .github/scripts/check-auth-artifact.sh | cut -d ' ' -f 1)
# SBOM 導入前のイメージを再利用しない。
fingerprint=$(printf '%s\0' "$build_image" "$runtime_image" "$effective_vite_args" "$validation" "sbom-spdx-v1" | sha256sum | cut -d ' ' -f 1)
{
  printf 'build-base=%s\nruntime-base=%s\n' "$build_image" "$runtime_image"
  printf 'base-args<<END_BASE_ARGS\nBUILD_IMAGE=%s\nRUNTIME_IMAGE=%s\nEND_BASE_ARGS\n' "$build_image" "$runtime_image"
  printf 'fingerprint=%s\n' "$fingerprint"
} >> "$GITHUB_OUTPUT"

if [[ "$CHANGED" == "true" || ! "$PREVIOUS_SHA" =~ ^[a-f0-9]{40}$ ]]; then
  exit 0
fi

previous="$IMAGE:sha-$PREVIOUS_SHA"
if ! digest=$(docker buildx imagetools inspect --format '{{json .Manifest}}' "$previous" |
  jq -er '.digest | select(test("^sha256:[a-f0-9]{64}$"))'); then
  echo "::notice::直前の SHA タグを取得できなかったため、通常のビルドを実行します。"
  exit 0
fi

source_image="$IMAGE@$digest"
if previous_fingerprint=$(docker buildx imagetools inspect --format '{{json .Image}}' "$source_image" |
  jq -r '(.["linux/amd64"] // .).config.Labels["ci.movieregistry.image-inputs"] // empty') &&
  [[ "$previous_fingerprint" == "$fingerprint" ]]; then
  printf 'reuse=%s\n' "$digest" >> "$GITHUB_OUTPUT"
fi
