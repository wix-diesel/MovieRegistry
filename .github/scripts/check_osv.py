"""OSV の検出と検査エラーを区別する。"""

import json
import sys


def evaluate(status, report):
    if status not in (0, 1) or not isinstance(report, dict):
        raise ValueError("検査に失敗しました")
    results = report["results"]
    if not isinstance(results, list):
        raise ValueError("検査結果の形式が不正です")
    groups = [group for result in results for package in result["packages"]
              for group in package["groups"]]
    if bool(groups) != bool(status):
        raise ValueError("検出数と終了コードが一致しません")
    failed = False
    for group in groups:
        score = float(group["max_severity"])
        if not 0 <= score <= 10:
            raise ValueError("重大度を判定できません")
        print(f"検出 {group['ids']}  CVSS {score}", flush=True)
        failed |= score >= 7
    return int(failed)


if __name__ == "__main__":
    try:
        with open(sys.argv[2], encoding="utf-8") as source:
            decision = evaluate(int(sys.argv[1]), json.load(source))
    except (OSError, KeyError, TypeError, ValueError) as error:
        print(f"OSV の検査が完了しませんでした。{error}", file=sys.stderr)
        sys.exit(2)
    if decision:
        sys.exit("重大度が高以上の依存関係を検出しました。")
