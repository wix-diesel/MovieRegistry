#!/usr/bin/env bash
set -euo pipefail

if [[ $# -ne 4 || ( $1 != plan && $1 != deploy ) ]]; then
    echo "使用法: $0 plan|deploy SUBSCRIPTION_ID RESOURCE_GROUP PARAMETERS.json" >&2
    exit 2
fi

mode=$1
subscription=$2
resource_group=$3
parameters=$4
template=$(dirname "$0")/main.bicep
account=$(jq -er '.parameters.accountName.value | select(type == "string" and test("^[a-z0-9-]{3,44}$"))' "$parameters")

# 一覧の参照に失敗した場合も、新規作成には進まない。
accounts=$(az cosmosdb list --subscription "$subscription" --output json)
if ! jq -e 'type == "array" and all(.[]; .enableFreeTier != true)' <<< "$accounts" >/dev/null; then
    echo "対象サブスクリプションの Free Tier 枠を確認できません。既存枠があれば構成と空き容量を調査してください。" >&2
    exit 1
fi

name_exists=$(az cosmosdb check-name-exists --subscription "$subscription" --name "$account" --output json)
if [[ $name_exists != false ]]; then
    echo "使用できる新規アカウント名を指定してください。" >&2
    exit 1
fi

deployment_args=(--subscription "$subscription" --resource-group "$resource_group"
    --template-file "$template" --parameters "@$parameters" --mode Incremental)
if [[ $mode == plan ]]; then
    az deployment group what-if "${deployment_args[@]}"
    exit
fi

az deployment group create "${deployment_args[@]}" --query properties.outputs --output json
az cosmosdb show --subscription "$subscription" --resource-group "$resource_group" --name "$account" --output json |
    jq -e '
      select(.enableFreeTier == true and .capacity.totalThroughputLimit == 1000 and
             .disableLocalAuth == true and .consistencyPolicy.defaultConsistencyLevel == "Strong" and
             (.locations | length) == 1) |
      {enableFreeTier, capacity, disableLocalAuth, consistencyPolicy}
    '
az cosmosdb sql database throughput show --subscription "$subscription" --resource-group "$resource_group" \
    --account-name "$account" --name user-manager --output json |
    jq -e '.resource | select(.throughput == 1000 and .autoscaleSettings == null) | {throughput}'
