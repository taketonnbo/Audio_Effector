#!/usr/bin/env python3
"""
ローカル・リモートブランチ、worktree、および GitHub PR 状態を横断調査し、
origin/develop 基準のマージ済み不要ブランチ・保護対象ブランチ・未マージ要確認ブランチを
分類して出力する読み取り専用監査スクリプト。
"""

from __future__ import annotations

import argparse
import json
import subprocess
import sys
from pathlib import Path
from typing import Any


BASE_PROTECTED_BRANCHES: set[str] = {"main", "develop", "master"}


def run_cmd(cmd: list[str], check: bool = True) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        cmd,
        text=True,
        encoding="utf-8",
        errors="replace",
        capture_output=True,
        check=check,
    )


def resolve_base_ref(preferred: str) -> str:
    for candidate in (preferred, "origin/develop", "develop", "HEAD"):
        res = run_cmd(["git", "rev-parse", "--verify", "--quiet", candidate], check=False)
        if res.returncode == 0:
            return candidate
    raise RuntimeError(f"ベース参照 {preferred} を解決できませんでした。")


def is_ancestor(ref: str, base_ref: str) -> bool:
    res = run_cmd(["git", "merge-base", "--is-ancestor", ref, base_ref], check=False)
    return res.returncode == 0


def get_worktrees() -> list[dict[str, str]]:
    res = run_cmd(["git", "worktree", "list", "--porcelain"])
    worktrees: list[dict[str, str]] = []
    current: dict[str, str] = {}
    for line in res.stdout.splitlines():
        if not line.strip():
            if current:
                worktrees.append(current)
                current = {}
            continue
        if line.startswith("worktree "):
            current["path"] = line[len("worktree ") :].strip()
        elif line.startswith("HEAD "):
            current["head"] = line[len("HEAD ") :].strip()
        elif line.startswith("branch "):
            ref = line[len("branch ") :].strip()
            prefix = "refs/heads/"
            current["branch"] = ref[len(prefix) :] if ref.startswith(prefix) else ref
        elif line == "detached":
            current["detached"] = "true"
    if current:
        worktrees.append(current)
    return worktrees


def get_current_branch() -> str | None:
    res = run_cmd(["git", "symbolic-ref", "--short", "HEAD"], check=False)
    if res.returncode != 0:
        return None
    return res.stdout.strip() or None


def get_local_branches() -> list[dict[str, Any]]:
    fmt = "%(refname:short)\x1f%(objectname:short)\x1f%(committerdate:iso-strict)\x1f%(upstream:short)\x1f%(upstream:track)\x1f%(subject)"
    res = run_cmd(["git", "for-each-ref", f"--format={fmt}", "refs/heads"])
    branches: list[dict[str, Any]] = []
    for line in res.stdout.splitlines():
        if not line.strip():
            continue
        parts = line.split("\x1f")
        if len(parts) < 6:
            continue
        name, sha, date, upstream, track, subject = parts[:6]
        branches.append(
            {
                "name": name,
                "sha": sha,
                "date": date,
                "upstream": upstream,
                "track": track,
                "subject": subject,
            }
        )
    return branches


def get_remote_branches(remote: str) -> list[dict[str, Any]]:
    fmt = "%(refname:short)\x1f%(objectname:short)\x1f%(committerdate:iso-strict)\x1f%(subject)"
    res = run_cmd(["git", "for-each-ref", f"--format={fmt}", f"refs/remotes/{remote}"])
    branches: list[dict[str, Any]] = []
    prefix = f"{remote}/"
    for line in res.stdout.splitlines():
        if not line.strip():
            continue
        parts = line.split("\x1f")
        if len(parts) < 4:
            continue
        full_name, sha, date, subject = parts[:4]
        if full_name == f"{remote}/HEAD" or not full_name.startswith(prefix):
            continue
        short_name = full_name[len(prefix) :]
        branches.append(
            {
                "name": short_name,
                "remoteRef": full_name,
                "sha": sha,
                "date": date,
                "subject": subject,
            }
        )
    return branches


def get_develop_sync_status(base_ref: str) -> dict[str, Any]:
    has_local = (
        run_cmd(["git", "rev-parse", "--verify", "--quiet", "refs/heads/develop"], check=False).returncode
        == 0
    )
    if not has_local:
        return {"exists": False, "ahead": 0, "behind": 0}
    res = run_cmd(
        ["git", "rev-list", "--left-right", "--count", f"develop...{base_ref}"],
        check=False,
    )
    if res.returncode != 0:
        return {"exists": True, "ahead": 0, "behind": 0, "error": res.stderr.strip()}
    parts = res.stdout.strip().split()
    ahead = int(parts[0]) if len(parts) >= 1 else 0
    behind = int(parts[1]) if len(parts) >= 2 else 0
    return {"exists": True, "ahead": ahead, "behind": behind}


def get_open_prs() -> tuple[list[dict[str, Any]], str | None]:
    res = run_cmd(
        [
            "gh",
            "pr",
            "list",
            "--state",
            "open",
            "--limit",
            "200",
            "--json",
            "number,title,headRefName,baseRefName,isDraft,url",
        ],
        check=False,
    )
    if res.returncode != 0:
        return [], res.stderr.strip() or "gh pr list failed"
    try:
        return json.loads(res.stdout or "[]"), None
    except json.JSONDecodeError as exc:
        return [], f"JSON parse error: {exc}"


def get_prs_for_head(branch_name: str) -> list[dict[str, Any]]:
    res = run_cmd(
        [
            "gh",
            "pr",
            "list",
            "--state",
            "all",
            "--head",
            branch_name,
            "--limit",
            "20",
            "--json",
            "number,state,mergedAt,baseRefName,title,url",
        ],
        check=False,
    )
    if res.returncode != 0:
        return []
    try:
        return json.loads(res.stdout or "[]")
    except json.JSONDecodeError:
        return []


def build_report(base_ref: str, remote: str, skip_gh: bool) -> dict[str, Any]:
    resolved_base = resolve_base_ref(base_ref)
    current_branch = get_current_branch()
    worktrees = get_worktrees()
    worktree_branches: dict[str, str] = {}
    for wt in worktrees:
        b = wt.get("branch")
        if b:
            worktree_branches[b] = wt.get("path", "")

    open_prs: list[dict[str, Any]] = []
    gh_warning: str | None = None
    if not skip_gh:
        open_prs, gh_warning = get_open_prs()

    open_pr_heads: dict[str, list[dict[str, Any]]] = {}
    open_pr_bases: dict[str, list[dict[str, Any]]] = {}
    for pr in open_prs:
        head = pr.get("headRefName", "")
        base = pr.get("baseRefName", "")
        if head:
            open_pr_heads.setdefault(head, []).append(pr)
        if base:
            open_pr_bases.setdefault(base, []).append(pr)

    local_branches = get_local_branches()
    remote_branches = get_remote_branches(remote)
    develop_sync = get_develop_sync_status(resolved_base)

    def protect_reasons(branch_name: str) -> list[str]:
        reasons: list[str] = []
        if branch_name in BASE_PROTECTED_BRANCHES:
            reasons.append("base-branch")
        if current_branch and branch_name == current_branch:
            reasons.append("current-HEAD")
        if branch_name in worktree_branches:
            reasons.append(f"worktree:{worktree_branches[branch_name]}")
        if branch_name in open_pr_heads:
            nums = ", ".join(f"#{p['number']}" for p in open_pr_heads[branch_name])
            reasons.append(f"open-PR-head:{nums}")
        if branch_name in open_pr_bases:
            nums = ", ".join(f"#{p['number']}" for p in open_pr_bases[branch_name])
            reasons.append(f"open-PR-base:{nums}")
        return reasons

    protected_local: list[dict[str, Any]] = []
    merged_local: list[dict[str, Any]] = []
    unmerged_local: list[dict[str, Any]] = []

    for item in local_branches:
        name = item["name"]
        reasons = protect_reasons(name)
        merged = is_ancestor(name, resolved_base)
        entry = {**item, "mergedIntoBase": merged, "protectReasons": reasons}
        if reasons:
            protected_local.append(entry)
        elif merged:
            merged_local.append(entry)
        else:
            unmerged_local.append(entry)

    protected_remote: list[dict[str, Any]] = []
    merged_remote: list[dict[str, Any]] = []
    unmerged_remote: list[dict[str, Any]] = []

    for item in remote_branches:
        name = item["name"]
        remote_ref = item["remoteRef"]
        reasons = protect_reasons(name)
        merged = is_ancestor(remote_ref, resolved_base)
        entry = {**item, "mergedIntoBase": merged, "protectReasons": reasons}
        if reasons:
            protected_remote.append(entry)
        elif merged:
            merged_remote.append(entry)
        else:
            unmerged_remote.append(entry)

    # 未マージかつ保護対象外のブランチについて GitHub PR 履歴（Squash マージ／CLOSED 等）を補足
    unmerged_names = sorted(
        {b["name"] for b in unmerged_local} | {b["name"] for b in unmerged_remote}
    )
    pr_history_by_branch: dict[str, list[dict[str, Any]]] = {}
    if not skip_gh and gh_warning is None:
        for name in unmerged_names:
            pr_history_by_branch[name] = get_prs_for_head(name)

    for entry in unmerged_local:
        entry["relatedPRs"] = pr_history_by_branch.get(entry["name"], [])
    for entry in unmerged_remote:
        entry["relatedPRs"] = pr_history_by_branch.get(entry["name"], [])

    return {
        "baseRef": resolved_base,
        "remote": remote,
        "currentBranch": current_branch,
        "developSync": develop_sync,
        "worktrees": worktrees,
        "openPRs": open_prs,
        "ghWarning": gh_warning,
        "summary": {
            "protectedLocalCount": len(protected_local),
            "mergedLocalCount": len(merged_local),
            "unmergedLocalCount": len(unmerged_local),
            "protectedRemoteCount": len(protected_remote),
            "mergedRemoteCount": len(merged_remote),
            "unmergedRemoteCount": len(unmerged_remote),
        },
        "protectedLocal": protected_local,
        "mergedLocal": merged_local,
        "unmergedLocal": unmerged_local,
        "protectedRemote": protected_remote,
        "mergedRemote": merged_remote,
        "unmergedRemote": unmerged_remote,
    }


def format_pr_tags(prs: list[dict[str, Any]]) -> str:
    if not prs:
        return "PRなし"
    tags: list[str] = []
    for pr in prs:
        state = pr.get("state", "UNKNOWN")
        num = pr.get("number")
        base = pr.get("baseRefName", "")
        if state == "MERGED":
            tags.append(f"PR #{num} MERGED->'{base}' (Squash/Rebase済みの可能性)")
        else:
            tags.append(f"PR #{num} {state}->'{base}'")
    return "; ".join(tags)


def print_text_report(report: dict[str, Any]) -> None:
    s = report["summary"]
    dev = report["developSync"]
    print(f"=== Branch Audit Report (base: {report['baseRef']}) ===")
    print(f"Current HEAD : {report['currentBranch'] or '(detached)'}")
    if dev.get("exists"):
        print(
            f"Local develop: ahead={dev.get('ahead', 0)}, behind={dev.get('behind', 0)} vs {report['baseRef']}"
        )
    else:
        print("Local develop: (not found)")
    if report["ghWarning"]:
        print(f"[WARNING] GitHub PR 照会失敗: {report['ghWarning']}")
        print("          Open PR 保護が不完全な可能性があるため、削除前に手動確認してください。")

    print()
    print(
        f"Summary: protected(L={s['protectedLocalCount']}, R={s['protectedRemoteCount']}) | "
        f"merged-deletable(L={s['mergedLocalCount']}, R={s['mergedRemoteCount']}) | "
        f"unmerged-review(L={s['unmergedLocalCount']}, R={s['unmergedRemoteCount']})"
    )

    print("\n--- [A] 保護対象ブランチ (削除禁止) ---")
    seen_protected: dict[str, dict[str, Any]] = {}
    for b in report["protectedLocal"]:
        seen_protected[b["name"]] = {"local": True, "remote": False, "reasons": b["protectReasons"]}
    for b in report["protectedRemote"]:
        cur = seen_protected.setdefault(
            b["name"], {"local": False, "remote": False, "reasons": b["protectReasons"]}
        )
        cur["remote"] = True
    for name in sorted(seen_protected):
        info = seen_protected[name]
        loc = "L+R" if (info["local"] and info["remote"]) else ("L" if info["local"] else "R")
        reasons = ", ".join(info["reasons"])
        print(f"  [{loc}] {name}  ({reasons})")

    print(f"\n--- [B] マージ済みローカルブランチ ({s['mergedLocalCount']} 件 / 削除候補) ---")
    if not report["mergedLocal"]:
        print("  (なし)")
    else:
        for b in report["mergedLocal"]:
            track = f" {b['track']}" if b.get("track") else ""
            print(f"  - {b['name']}  ({b['sha']} {b['date'][:10]}){track}  {b['subject']}")

    print(f"\n--- [C] マージ済みリモートブランチ ({s['mergedRemoteCount']} 件 / 削除候補) ---")
    if not report["mergedRemote"]:
        print("  (なし)")
    else:
        for b in report["mergedRemote"]:
            print(f"  - {b['remoteRef']}  ({b['sha']} {b['date'][:10]})  {b['subject']}")

    print(
        f"\n--- [D] 未マージかつ保護対象外の要確認ブランチ (L={s['unmergedLocalCount']}, R={s['unmergedRemoteCount']}) ---"
    )
    unmerged_map: dict[str, dict[str, Any]] = {}
    for b in report["unmergedLocal"]:
        unmerged_map[b["name"]] = {
            "local": True,
            "remote": False,
            "sha": b["sha"],
            "date": b["date"],
            "subject": b["subject"],
            "prs": b.get("relatedPRs", []),
        }
    for b in report["unmergedRemote"]:
        cur = unmerged_map.get(b["name"])
        if cur:
            cur["remote"] = True
        else:
            unmerged_map[b["name"]] = {
                "local": False,
                "remote": True,
                "sha": b["sha"],
                "date": b["date"],
                "subject": b["subject"],
                "prs": b.get("relatedPRs", []),
            }
    if not unmerged_map:
        print("  (なし)")
    else:
        for name in sorted(unmerged_map):
            info = unmerged_map[name]
            loc = "L+R" if (info["local"] and info["remote"]) else ("L" if info["local"] else "R")
            pr_info = format_pr_tags(info["prs"])
            print(
                f"  [{loc}] {name}  ({info['sha']} {info['date'][:10]})  [{pr_info}]  {info['subject']}"
            )


def main() -> int:
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    if hasattr(sys.stderr, "reconfigure"):
        sys.stderr.reconfigure(encoding="utf-8", errors="replace")

    parser = argparse.ArgumentParser(
        description="origin/develop 基準でローカル・リモートブランチを監査する読み取り専用スクリプト"
    )
    parser.add_argument("--base", default="origin/develop", help="マージ判定の基準参照 (既定: origin/develop)")
    parser.add_argument("--remote", default="origin", help="対象リモート名 (既定: origin)")
    parser.add_argument("--json", action="store_true", help="JSON 形式で標準出力へ出力する")
    parser.add_argument("--json-out", help="JSON 形式を指定ファイルへ UTF-8 (BOM なし) で書き出す")
    parser.add_argument("--skip-gh", action="store_true", help="gh CLI による PR 照会をスキップする")
    args = parser.parse_args()

    report = build_report(base_ref=args.base, remote=args.remote, skip_gh=args.skip_gh)

    if args.json_out:
        Path(args.json_out).write_text(
            json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
        )

    if args.json:
        print(json.dumps(report, ensure_ascii=False, indent=2))
    else:
        print_text_report(report)

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
