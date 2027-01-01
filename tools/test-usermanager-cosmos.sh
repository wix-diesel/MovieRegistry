#!/usr/bin/env bash
set -euo pipefail

cd "$(dirname "$0")/.."
port=${USERMANAGER_COSMOS_PORT:-18081}
if [[ ! $port =~ ^[1-9][0-9]{0,4}$ ]] || ((port > 65535)); then
    echo "USERMANAGER_COSMOS_PORT に有効なポート番号を指定してください。" >&2
    exit 1
fi

cert=$(mktemp "$PWD/.cosmos-test-cert.XXXXXXXX")
trap 'rm -f -- "$cert"' EXIT

# 起動済みのループバック Emulator の証明書をこのテストプロセスだけに渡す。
openssl s_client -connect "localhost:$port" -servername localhost </dev/null 2>/dev/null |
    openssl x509 -out "$cert"

USERMANAGER_COSMOS_TEST_CERT="$cert" dotnet test tests/UserManager.Cosmos.Tests/UserManager.Cosmos.Tests.csproj "$@"
