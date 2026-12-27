#!/usr/bin/env bash
set -euo pipefail

digest="${REUSE_DIGEST:-$BUILD_DIGEST}"
[[ "$digest" =~ ^sha256:[0-9a-f]{64}$ ]]
source="$IMAGE@$digest"
directory="${RUNNER_TEMP:?}/verified-release"
mkdir "$directory"

# 再利用時も今回配布する digest から SBOM を取得して、認証境界を再検査する。
docker buildx imagetools inspect --format '{{json .SBOM}}' "$source" |
  jq -e '(.["linux/amd64"] // .).SPDX | select(.spdxVersion and (.packages | length > 0))' \
    > "$directory/sbom.spdx.json"
docker pull --platform linux/amd64 "$source"
bash .github/scripts/check-auth-artifact.sh "$SERVICE" "$source" "$EXPECTED_FIREBASE_PROJECT_ID"

# 検証に成功した時点で、公開入力と成果物の対応だけを残す。
jq -n --arg image "$source" --arg commit "$GITHUB_SHA" \
  --arg build "$BUILD_BASE" --arg runtime "$RUNTIME_BASE" \
  --arg reuse "$REUSE_DIGEST" --arg check "$(sha256sum .github/scripts/check-auth-artifact.sh | cut -d ' ' -f 1)" \
  '{image: $image, releaseCommit: $commit, buildBase: $build, runtimeBase: $runtime,
    reused: ($reuse != ""), authCheck: "passed", authCheckSha256: $check}' > "$directory/release.json"
printf '%s\n' "$digest" > "$directory/digest"
