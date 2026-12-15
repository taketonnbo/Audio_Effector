#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
テスト Trait カテゴリ検証スクリプト (Test Trait Category Checker)

全 5 テストプロジェクト配下の xUnit テストクラス／テストメソッドに対し、
`[Trait("Category", "Unit")]` または `[Trait("Category", "Integration")]` の
必須付与・値妥当性・重複禁止を機械検証する CLI ツール。

使用法:
  python tools/check_test_traits.py --all
  python tools/check_test_traits.py --base develop --prefer-origin-base
  python tools/check_test_traits.py --files AudioEffector.Domain.Tests/Entities/TrackTests.cs
  python tools/check_test_traits.py --all --json

終了コード:
  0: 違反 0 件（合格）
  1: 違反 1 件以上（または引数・実行エラー）
"""

from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any, Dict, List, Optional, Sequence, Tuple

if sys.platform == "win32":
    try:
        sys.stdout.reconfigure(encoding="utf-8")
        sys.stderr.reconfigure(encoding="utf-8")
    except Exception:
        pass


DEFAULT_REPO_ROOT = Path(__file__).resolve().parent.parent

TEST_PROJECT_DIRS: Tuple[str, ...] = (
    "AudioEffector.Domain.Tests",
    "AudioEffector.Application.Tests",
    "AudioEffector.Infrastructure.Tests",
    "AudioEffector.McpServer.Tests",
    "AudioEffector.Tests",
)

ALLOWED_CATEGORIES: Tuple[str, ...] = ("Unit", "Integration")
EXCLUDED_DIR_NAMES = {"bin", "obj", ".vs", ".agent_build"}

_FACT_OR_THEORY_RE = re.compile(
    r"(?<![A-Za-z0-9_])(?:(?:Xunit\.)?(?:Fact|Theory)(?:Attribute)?)(?:\s*\(|\s*(?:,|\]|$))"
)

_TRAIT_CALL_RE = re.compile(
    r"(?<![A-Za-z0-9_])(?:Xunit\.)?Trait(?:Attribute)?\s*\("
    r"\s*(?:name\s*:\s*)?\"(?P<key>[^\"]*)\"\s*,"
    r"\s*(?:value\s*:\s*)?\"(?P<value>[^\"]*)\"\s*\)"
)

_CLASS_DECL_RE = re.compile(
    r"^\s*(?:(?:public|internal|private|protected|sealed|abstract|static|partial|file|new|unsafe)\s+)*"
    r"(?:record\s+)?class\s+(?P<name>@?[^\W\d]\w*)\b"
)

_METHOD_NAME_RE = re.compile(
    r"(?P<name>@?[^\W\d]\w*)\s*(?:<[^>{};]+>)?\s*\("
)


@dataclass
class TraitInfo:
    """抽出された Category Trait 情報。"""

    value: str
    line: int


@dataclass
class TestMethodInfo:
    """クラス内の xUnit テストメソッド情報。"""

    name: str
    line: int
    category_traits: List[TraitInfo] = field(default_factory=list)


@dataclass
class TestClassInfo:
    """解析されたクラス情報。"""

    name: str
    line: int
    category_traits: List[TraitInfo] = field(default_factory=list)
    test_methods: List[TestMethodInfo] = field(default_factory=list)


@dataclass
class TraitViolation:
    """検出された Trait 規約違反。"""

    file: str
    line: int
    class_name: str
    method_name: Optional[str]
    code: str
    message: str

    def to_dict(self) -> Dict[str, Any]:
        return {
            "file": self.file,
            "line": self.line,
            "class_name": self.class_name,
            "method_name": self.method_name,
            "code": self.code,
            "message": self.message,
        }


def normalize_path(path_str: str) -> str:
    """パス区切りを POSIX スラッシュへ正規化し、先頭の ./ を除去する。"""
    normalized = path_str.strip().replace("\\", "/")
    while normalized.startswith("./"):
        normalized = normalized[2:]
    return normalized


def is_test_source_path(rel_path: str) -> bool:
    """5 テストプロジェクト配下の検査対象 C# ファイルか判定する。"""
    norm = normalize_path(rel_path)
    if not norm.endswith(".cs"):
        return False
    lower = norm.lower()
    if lower.endswith(".g.cs") or lower.endswith(".designer.cs"):
        return False
    parts = norm.split("/")
    if not parts or parts[0] not in TEST_PROJECT_DIRS:
        return False
    if any(part in EXCLUDED_DIR_NAMES for part in parts[1:-1]):
        return False
    return True


def strip_comments_preserve_lines(source: str) -> str:
    """C# のコメント（//, /* */）を改行構造を保ったまま空白へ置換する。

    通常文字列・逐語的文字列・Raw 文字列・文字リテラル内の // や /* は保護する。
    """
    out: List[str] = []
    n = len(source)
    i = 0
    while i < n:
        ch = source[i]

        # 単一行コメント
        if ch == "/" and i + 1 < n and source[i + 1] == "/":
            while i < n and source[i] not in ("\r", "\n"):
                out.append(" ")
                i += 1
            continue

        # 複数行コメント
        if ch == "/" and i + 1 < n and source[i + 1] == "*":
            out.append(" ")
            out.append(" ")
            i += 2
            while i < n:
                if source[i] == "*" and i + 1 < n and source[i + 1] == "/":
                    out.append(" ")
                    out.append(" ")
                    i += 2
                    break
                out.append(source[i] if source[i] in ("\r", "\n") else " ")
                i += 1
            continue

        # Raw string literal (""" ... """)
        if ch == '"' and i + 2 < n and source[i + 1] == '"' and source[i + 2] == '"':
            quote_count = 0
            while i + quote_count < n and source[i + quote_count] == '"':
                quote_count += 1
            out.append(source[i : i + quote_count])
            i += quote_count
            closing = '"' * quote_count
            while i < n:
                if source.startswith(closing, i):
                    out.append(closing)
                    i += quote_count
                    break
                out.append(source[i])
                i += 1
            continue

        # Verbatim string (@"...", $@"...", @$"...")
        if (
            (ch == "@" and i + 1 < n and source[i + 1] == '"')
            or (ch in ("$", "@") and i + 2 < n and source[i : i + 3] in ('$@"', '@$"'))
        ):
            if source[i : i + 3] in ('$@"', '@$"'):
                out.append(source[i : i + 3])
                i += 3
            else:
                out.append('@"')
                i += 2
            while i < n:
                if source[i] == '"':
                    if i + 1 < n and source[i + 1] == '"':
                        out.append('""')
                        i += 2
                        continue
                    out.append('"')
                    i += 1
                    break
                out.append(source[i])
                i += 1
            continue

        # 通常文字列 ("...")
        if ch == '"':
            out.append('"')
            i += 1
            while i < n:
                c = source[i]
                out.append(c)
                i += 1
                if c == "\\" and i < n:
                    out.append(source[i])
                    i += 1
                elif c == '"':
                    break
            continue

        # 文字リテラル ('...')
        if ch == "'":
            out.append("'")
            i += 1
            while i < n:
                c = source[i]
                out.append(c)
                i += 1
                if c == "\\" and i < n:
                    out.append(source[i])
                    i += 1
                elif c == "'":
                    break
            continue

        out.append(ch)
        i += 1

    return "".join(out)


def _line_number_at(source: str, index: int) -> int:
    return source.count("\n", 0, index) + 1


def _skip_string_literal(source: str, i: int) -> int:
    """文字列／文字リテラル開始位置から終了直後のインデックスを返す。"""
    n = len(source)
    ch = source[i]

    if ch == '"' and i + 2 < n and source[i + 1] == '"' and source[i + 2] == '"':
        quote_count = 0
        while i + quote_count < n and source[i + quote_count] == '"':
            quote_count += 1
        i += quote_count
        closing = '"' * quote_count
        while i < n:
            if source.startswith(closing, i):
                return i + quote_count
            i += 1
        return n

    if (
        (ch == "@" and i + 1 < n and source[i + 1] == '"')
        or (ch in ("$", "@") and i + 2 < n and source[i : i + 3] in ('$@"', '@$"'))
    ):
        i += 3 if source[i : i + 3] in ('$@"', '@$"') else 2
        while i < n:
            if source[i] == '"':
                if i + 1 < n and source[i + 1] == '"':
                    i += 2
                    continue
                return i + 1
            i += 1
        return n

    if ch == '"':
        i += 1
        while i < n:
            if source[i] == "\\":
                i += 2
                continue
            if source[i] == '"':
                return i + 1
            i += 1
        return n

    if ch == "'":
        i += 1
        while i < n:
            if source[i] == "\\":
                i += 2
                continue
            if source[i] == "'":
                return i + 1
            i += 1
        return n

    return i + 1


def _find_matching_bracket(source: str, open_idx: int, open_ch: str, close_ch: str) -> int:
    """対応する閉じ括弧のインデックスを返す（見つからない場合は -1）。"""
    n = len(source)
    depth = 0
    i = open_idx
    while i < n:
        ch = source[i]
        if ch in ('"', "'") or (ch in ("@", "$") and i + 1 < n and source[i + 1] in ('"', "@", "$")):
            next_i = _skip_string_literal(source, i)
            if next_i > i:
                i = next_i
                continue
        if ch == open_ch:
            depth += 1
        elif ch == close_ch:
            depth -= 1
            if depth == 0:
                return i
        i += 1
    return -1


def _mask_string_literals(text: str) -> str:
    """属性ブロック内の文字列／文字リテラル内容を空白へ置換し、誤マッチを防ぐ。"""
    out: List[str] = []
    n = len(text)
    i = 0
    while i < n:
        ch = text[i]
        if ch in ('"', "'") or (
            ch in ("@", "$") and i + 1 < n and text[i + 1] in ('"', "@", "$")
        ):
            end_i = _skip_string_literal(text, i)
            segment = text[i:end_i]
            out.append("".join(c if c in ("\r", "\n") else " " for c in segment))
            i = end_i
            continue
        out.append(ch)
        i += 1
    return "".join(out)


def _extract_category_traits(attr_blocks: Sequence[Tuple[str, int]]) -> List[TraitInfo]:
    """属性ブロック一覧からトップレベル属性の Category Trait を抽出する。"""
    traits: List[TraitInfo] = []
    for block_text, start_line in attr_blocks:
        masked = _mask_string_literals(block_text)
        # 属性ブロック内で文字列リテラル外（実コード位置）に現れる Trait 呼び出しのみを対象とする
        for m in _TRAIT_CALL_RE.finditer(block_text):
            # 呼び出し先頭位置が文字列リテラル内（マスク結果が空白）ならスキップ
            if masked[m.start() : m.start() + 1].isspace():
                continue
            if m.group("key") == "Category":
                line_offset = block_text.count("\n", 0, m.start())
                traits.append(TraitInfo(value=m.group("value"), line=start_line + line_offset))
    return traits


def _has_fact_or_theory(attr_blocks: Sequence[Tuple[str, int]]) -> bool:
    return any(
        _FACT_OR_THEORY_RE.search(_mask_string_literals(block_text)) is not None
        for block_text, _ in attr_blocks
    )


def _scan_scope(
    clean: str,
    start: int,
    end: int,
    current_class: Optional[TestClassInfo],
    classes: List[TestClassInfo],
) -> None:
    """指定範囲のトップレベル（またはクラス本体直下）宣言を走査する。"""
    i = start
    pending_attrs: List[Tuple[str, int]] = []
    header_start: Optional[int] = None

    while i < end:
        ch = clean[i]

        # 空白
        if ch.isspace():
            i += 1
            continue

        # プリプロセッサディレクティブ行 (#region, #pragma 等)
        if ch == "#":
            nl = clean.find("\n", i, end)
            i = end if nl == -1 else nl + 1
            continue

        # 文字列リテラル
        if ch in ('"', "'") or (
            ch in ("@", "$") and i + 1 < end and clean[i + 1] in ('"', "@", "$")
        ):
            if header_start is None:
                header_start = i
            i = min(end, _skip_string_literal(clean, i))
            continue

        # 属性ブロック [...]（宣言開始前のみ属性として扱う）
        if ch == "[" and header_start is None:
            close_idx = _find_matching_bracket(clean, i, "[", "]")
            if close_idx == -1 or close_idx >= end:
                break
            attr_content = clean[i + 1 : close_idx]
            # assembly: / module: 属性はクラス・メソッドには紐づけない
            stripped_attr = attr_content.lstrip()
            if not (stripped_attr.startswith("assembly:") or stripped_attr.startswith("module:")):
                pending_attrs.append((attr_content, _line_number_at(clean, i)))
            i = close_idx + 1
            continue

        # セミコロン（フィールド宣言・using・式本体メソッド等の終端）
        if ch == ";":
            if current_class is not None and pending_attrs and _has_fact_or_theory(pending_attrs):
                header_text = clean[header_start:i] if header_start is not None else ""
                m_method = _METHOD_NAME_RE.search(header_text)
                method_name = m_method.group("name") if m_method else "<unknown>"
                method_line = _line_number_at(clean, header_start if header_start is not None else i)
                current_class.test_methods.append(
                    TestMethodInfo(
                        name=method_name,
                        line=method_line,
                        category_traits=_extract_category_traits(pending_attrs),
                    )
                )
            pending_attrs = []
            header_start = None
            i += 1
            continue

        # ブロック開始 '{'
        if ch == "{":
            close_brace = _find_matching_bracket(clean, i, "{", "}")
            if close_brace == -1 or close_brace >= end:
                break
            header_text = clean[header_start:i] if header_start is not None else ""
            header_pos = header_start if header_start is not None else i

            # クラス宣言か判定
            class_match = _CLASS_DECL_RE.search(header_text)
            if class_match is not None:
                class_name = class_match.group("name")
                full_name = (
                    f"{current_class.name}.{class_name}" if current_class is not None else class_name
                )
                class_line = _line_number_at(clean, header_pos + class_match.start())
                cls_info = TestClassInfo(
                    name=full_name,
                    line=class_line,
                    category_traits=_extract_category_traits(pending_attrs),
                )
                classes.append(cls_info)
                _scan_scope(clean, i + 1, close_brace, cls_info, classes)
            elif re.search(r"\bnamespace\b", header_text) is not None:
                # ブロック付き namespace の中を再帰走査
                _scan_scope(clean, i + 1, close_brace, current_class, classes)
            else:
                # メソッド本体（またはプロパティ・コンストラクタ等）
                if current_class is not None and pending_attrs and _has_fact_or_theory(pending_attrs):
                    m_method = _METHOD_NAME_RE.search(header_text)
                    method_name = m_method.group("name") if m_method else "<unknown>"
                    method_line = _line_number_at(clean, header_pos)
                    current_class.test_methods.append(
                        TestMethodInfo(
                            name=method_name,
                            line=method_line,
                            category_traits=_extract_category_traits(pending_attrs),
                        )
                    )

            pending_attrs = []
            header_start = None
            i = close_brace + 1
            continue

        if header_start is None:
            header_start = i
        i += 1


def parse_test_classes(source: str) -> List[TestClassInfo]:
    """C# ソースコードから全クラスと xUnit テストメソッド・Category Trait を抽出する。"""
    clean = strip_comments_preserve_lines(source)
    classes: List[TestClassInfo] = []
    _scan_scope(clean, 0, len(clean), None, classes)
    return classes


def validate_test_file(rel_path: str, source: str) -> Tuple[Dict[str, int], List[TraitViolation]]:
    """単一 C# テストファイルを検証し、集計カウンタと違反一覧を返す。"""
    norm_path = normalize_path(rel_path)
    classes = parse_test_classes(source)
    violations: List[TraitViolation] = []
    stats = {
        "test_classes": 0,
        "unit_classes": 0,
        "integration_classes": 0,
        "method_level_classes": 0,
        "test_methods": 0,
    }

    for cls in classes:
        # クラスレベルの無効カテゴリはテストメソッド有無にかかわらず検知
        for tr in cls.category_traits:
            if tr.value not in ALLOWED_CATEGORIES:
                violations.append(
                    TraitViolation(
                        file=norm_path,
                        line=tr.line,
                        class_name=cls.name,
                        method_name=None,
                        code="invalid_category",
                        message=(
                            f"クラス `{cls.name}` に無効な Category Trait 値 \"{tr.value}\" が指定されています"
                            f"（許可値: {', '.join(ALLOWED_CATEGORIES)}）。"
                        ),
                    )
                )

        if len(cls.category_traits) > 1:
            violations.append(
                TraitViolation(
                    file=norm_path,
                    line=cls.category_traits[1].line,
                    class_name=cls.name,
                    method_name=None,
                    code="duplicate_category",
                    message=f"クラス `{cls.name}` に Category Trait が複数付与されています。",
                )
            )

        if not cls.test_methods:
            continue

        stats["test_classes"] += 1
        stats["test_methods"] += len(cls.test_methods)

        valid_class_traits = [t for t in cls.category_traits if t.value in ALLOWED_CATEGORIES]

        # メソッド側の無効値・重複を検査
        for method in cls.test_methods:
            for tr in method.category_traits:
                if tr.value not in ALLOWED_CATEGORIES:
                    violations.append(
                        TraitViolation(
                            file=norm_path,
                            line=tr.line,
                            class_name=cls.name,
                            method_name=method.name,
                            code="invalid_category",
                            message=(
                                f"テストメソッド `{cls.name}.{method.name}` に無効な Category Trait 値 "
                                f"\"{tr.value}\" が指定されています（許可値: {', '.join(ALLOWED_CATEGORIES)}）。"
                            ),
                        )
                    )
            if len(method.category_traits) > 1:
                violations.append(
                    TraitViolation(
                        file=norm_path,
                        line=method.category_traits[1].line,
                        class_name=cls.name,
                        method_name=method.name,
                        code="duplicate_category",
                        message=(
                            f"テストメソッド `{cls.name}.{method.name}` に Category Trait が複数付与されています。"
                        ),
                    )
                )

        if len(cls.category_traits) == 1 and len(valid_class_traits) == 1:
            cat = valid_class_traits[0].value
            if cat == "Unit":
                stats["unit_classes"] += 1
            else:
                stats["integration_classes"] += 1

            for method in cls.test_methods:
                if method.category_traits:
                    violations.append(
                        TraitViolation(
                            file=norm_path,
                            line=method.category_traits[0].line,
                            class_name=cls.name,
                            method_name=method.name,
                            code="duplicate_category",
                            message=(
                                f"クラス `{cls.name}` に既に Category=\"{cat}\" が付与されているため、"
                                f"テストメソッド `{method.name}` への重複付与は禁止です。"
                            ),
                        )
                    )
        elif len(cls.category_traits) == 0:
            missing_methods = [m for m in cls.test_methods if len(m.category_traits) == 0]
            if not missing_methods:
                stats["method_level_classes"] += 1
            elif len(missing_methods) == len(cls.test_methods):
                violations.append(
                    TraitViolation(
                        file=norm_path,
                        line=cls.line,
                        class_name=cls.name,
                        method_name=None,
                        code="missing_category",
                        message=(
                            f"テストクラス `{cls.name}`（テストメソッド {len(cls.test_methods)} 件）に "
                            "[Trait(\"Category\", \"Unit\")] または [Trait(\"Category\", \"Integration\")] が未付与です。"
                        ),
                    )
                )
            else:
                for m in missing_methods:
                    violations.append(
                        TraitViolation(
                            file=norm_path,
                            line=m.line,
                            class_name=cls.name,
                            method_name=m.name,
                            code="missing_category",
                            message=(
                                f"混在テストクラス `{cls.name}` 内のテストメソッド `{m.name}` に "
                                "Category Trait が未付与です。"
                            ),
                        )
                    )

    return stats, violations


def _run_git(args: Sequence[str], cwd: Path) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        ["git", "-c", "core.quotepath=false", *args],
        cwd=str(cwd),
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
        check=False,
    )


def resolve_base_ref(repo_root: Path, base: str, prefer_origin_base: bool) -> str:
    """比較ベース ref を解決する。"""
    candidates: List[str] = []
    if prefer_origin_base and not base.startswith("origin/"):
        candidates.append(f"origin/{base}")
    candidates.append(base)
    if not prefer_origin_base and not base.startswith("origin/"):
        candidates.append(f"origin/{base}")

    for ref in candidates:
        res = _run_git(["rev-parse", "--verify", "--quiet", ref], repo_root)
        if res.returncode == 0:
            return ref
    raise RuntimeError(f"比較ベース ref を解決できませんでした: {base}")


def collect_changed_test_files(
    repo_root: Path,
    base: str,
    prefer_origin_base: bool,
    committed_only: bool,
) -> List[str]:
    """ベースブランチとの差分から追加・変更されたテストファイル一覧を取得する。"""
    resolved_base = resolve_base_ref(repo_root, base, prefer_origin_base)
    mb_res = _run_git(["merge-base", resolved_base, "HEAD"], repo_root)
    diff_base = mb_res.stdout.strip() if mb_res.returncode == 0 and mb_res.stdout.strip() else resolved_base

    paths: set[str] = set()

    if committed_only:
        res = _run_git(["diff", "--name-only", "--diff-filter=ACMR", f"{diff_base}..HEAD"], repo_root)
        if res.returncode != 0:
            raise RuntimeError(f"git diff に失敗しました: {res.stderr.strip()}")
        for line in res.stdout.splitlines():
            if line.strip():
                paths.add(normalize_path(line))
    else:
        res = _run_git(["diff", "--name-only", "--diff-filter=ACMR", diff_base], repo_root)
        if res.returncode != 0:
            raise RuntimeError(f"git diff に失敗しました: {res.stderr.strip()}")
        for line in res.stdout.splitlines():
            if line.strip():
                paths.add(normalize_path(line))

        untracked = _run_git(["ls-files", "--others", "--exclude-standard"], repo_root)
        if untracked.returncode == 0:
            for line in untracked.stdout.splitlines():
                if line.strip():
                    paths.add(normalize_path(line))

    return sorted(p for p in paths if is_test_source_path(p) and (repo_root / p).is_file())


def collect_all_test_files(repo_root: Path) -> List[str]:
    """全 5 テストプロジェクト配下の全 C# ファイル一覧を取得する。"""
    files: List[str] = []
    for proj in TEST_PROJECT_DIRS:
        proj_dir = repo_root / proj
        if not proj_dir.is_dir():
            continue
        for path in proj_dir.rglob("*.cs"):
            rel = normalize_path(str(path.relative_to(repo_root)))
            if is_test_source_path(rel):
                files.append(rel)
    return sorted(files)


def run_check(
    repo_root: Path,
    target_files: Sequence[str],
    mode: str,
) -> Dict[str, Any]:
    """対象テストファイル群を検証し構造化結果を返す。"""
    total_stats = {
        "scanned_files": len(target_files),
        "test_classes": 0,
        "unit_classes": 0,
        "integration_classes": 0,
        "method_level_classes": 0,
        "test_methods": 0,
    }
    all_violations: List[TraitViolation] = []

    for rel in target_files:
        abs_path = repo_root / rel
        if not abs_path.is_file():
            continue
        source = abs_path.read_text(encoding="utf-8-sig", errors="replace")
        stats, violations = validate_test_file(rel, source)
        for key in ("test_classes", "unit_classes", "integration_classes", "method_level_classes", "test_methods"):
            total_stats[key] += stats[key]
        all_violations.extend(violations)

    return {
        "mode": mode,
        "passed": len(all_violations) == 0,
        "summary": {
            **total_stats,
            "violation_count": len(all_violations),
        },
        "violations": [v.to_dict() for v in all_violations],
    }


def build_arg_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        description="全 5 テストプロジェクトの [Trait(\"Category\", \"Unit\"|\"Integration\")] 付与を検証します。"
    )
    parser.add_argument("--all", action="store_true", help="全 5 テストプロジェクト配下の全 .cs ファイルを検査する")
    parser.add_argument("--base", type=str, default=None, help="比較対象のベースブランチ/コミット")
    parser.add_argument("--prefer-origin-base", action="store_true", help="--base 解決時に origin/<base> を優先する")
    parser.add_argument("--committed-only", action="store_true", help="未コミット差分を含めず base..HEAD のみ検査する")
    parser.add_argument("--files", nargs="+", default=None, help="検査対象の相対ファイルパスを直接指定する")
    parser.add_argument("--repo-root", type=str, default=None, help="リポジトリルートパス")
    parser.add_argument("--json", action="store_true", help="構造化 JSON で結果を出力する")
    return parser


def main(argv: Optional[Sequence[str]] = None) -> int:
    parser = build_arg_parser()
    args = parser.parse_args(argv)
    repo_root = Path(args.repo_root).resolve() if args.repo_root else DEFAULT_REPO_ROOT

    try:
        if args.files is not None:
            mode = "files"
            target_files = sorted(
                normalize_path(f) for f in args.files if is_test_source_path(f)
            )
        elif args.base is not None and not args.all:
            mode = "diff"
            target_files = collect_changed_test_files(
                repo_root=repo_root,
                base=args.base,
                prefer_origin_base=args.prefer_origin_base,
                committed_only=args.committed_only,
            )
        else:
            mode = "all"
            target_files = collect_all_test_files(repo_root)
    except Exception as exc:
        if args.json:
            print(json.dumps({"passed": False, "error": str(exc)}, ensure_ascii=False, indent=2))
        else:
            print(f"[ERROR] {exc}", file=sys.stderr)
        return 1

    result = run_check(repo_root=repo_root, target_files=target_files, mode=mode)

    if args.json:
        print(json.dumps(result, ensure_ascii=False, indent=2))
    else:
        s = result["summary"]
        status = "PASS" if result["passed"] else "FAIL"
        print(
            f"[{status}] Test Trait Check ({result['mode']}): "
            f"files={s['scanned_files']}, classes={s['test_classes']} "
            f"(Unit={s['unit_classes']}, Integration={s['integration_classes']}, MethodLevel={s['method_level_classes']}), "
            f"methods={s['test_methods']}, violations={s['violation_count']}"
        )
        for v in result["violations"]:
            target = f"{v['class_name']}.{v['method_name']}" if v["method_name"] else v["class_name"]
            print(f"  - [{v['code']}] {v['file']}:{v['line']} ({target}): {v['message']}")

    return 0 if result["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
