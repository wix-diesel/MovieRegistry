#!/usr/bin/env bash
set -euo pipefail

# レジストリや認証情報を使わずに配布条件を検証する。
scripts="$PWD/.github/scripts"
work=$(mktemp -d)
trap 'rm -r -- "$work"' EXIT
cd "$work"
mkdir -p .github/scripts
printf '%s\n' 'exit "${AUTH_STATUS:-0}"' > .github/scripts/check-auth-artifact.sh
printf '%s\n' 'ARG BUILD_IMAGE=build:1' 'ARG RUNTIME_IMAGE=runtime:1' > Dockerfile
export RUNNER_TEMP="$work" GITHUB_OUTPUT="$work/output" DOCKERFILE=Dockerfile
export SERVICE=catalog-api CHANGED=true IMAGE=fixture GITHUB_SHA=abc
export BUILD_DIGEST="sha256:$(printf '%064d' 1)" REUSE_DIGEST='' EXPECTED_FIREBASE_PROJECT_ID=''
docker() {
  case "$*" in
    *Manifest*) printf '{"digest":"%s"}\n' "${BASE_DIGEST:-$BUILD_DIGEST}" ;;
    *SBOM*) echo "${SBOM_RESULT:-null}" ;;
    pull*) return 0 ;;
    *) return 1 ;;
  esac
}
export -f docker

if BASE_DIGEST=invalid bash "$scripts/prepare-image.sh" 2>/dev/null; then exit 1; fi
bash "$scripts/prepare-image.sh"
export BUILD_BASE="build:1@$BUILD_DIGEST" RUNTIME_BASE="runtime:1@$BUILD_DIGEST"
grep -Fxq "build-base=$BUILD_BASE" output
grep -Fxq "runtime-base=$RUNTIME_BASE" output
if bash "$scripts/verify-release-image.sh"; then exit 1; fi
[[ ! -e verified-release/digest ]]
export SBOM_RESULT='{"linux/amd64":{"SPDX":{"spdxVersion":"SPDX-2.3","packages":[{}]}}}'
export RUNNER_TEMP="$work/auth"
mkdir "$RUNNER_TEMP"
if AUTH_STATUS=1 bash "$scripts/verify-release-image.sh"; then exit 1; fi
[[ ! -e auth/verified-release/digest ]]
for mode in build reuse; do
  export RUNNER_TEMP="$work/$mode"
  mkdir "$RUNNER_TEMP"
  if [[ "$mode" == reuse ]]; then REUSE_DIGEST="sha256:$(printf '%064d' 2)"; fi
  bash "$scripts/verify-release-image.sh"
  dir="$RUNNER_TEMP/verified-release"
  grep -Fxq "${REUSE_DIGEST:-$BUILD_DIGEST}" "$dir/digest"
  jq -e --arg mode "$mode" '.reused == ($mode == "reuse") and .authCheck == "passed"' "$dir/release.json" >/dev/null
  jq -e '.spdxVersion == "SPDX-2.3"' "$dir/sbom.spdx.json" >/dev/null
done
