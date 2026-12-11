#!/usr/bin/env bash
set -euo pipefail

: "${AZURE_STORAGE_ACCOUNT:?ANNOUNCEMENTS_STORAGE_ACCOUNT is required}"
manifest=$1

upload() {
  az storage blob upload --auth-mode login --only-show-errors --output none \
    --account-name "$AZURE_STORAGE_ACCOUNT" --container-name announcements \
    --overwrite true --content-cache-control 'public, max-age=300' \
    --name "$1" --file "announcements/$1" --content-type "$2"
}

while IFS= read -r path; do
  case "${path,,}" in
    *.md) type='text/markdown; charset=utf-8' ;;
    *.png) type=image/png ;;
    *.jpg|*.jpeg) type=image/jpeg ;;
    *.webp) type=image/webp ;;
    *.gif) type=image/gif ;;
    *.avif) type=image/avif ;;
    *) exit 1 ;;
  esac
  upload "$path" "$type"
done < "$manifest"

upload index.json application/json
