#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
ユースケース仕様書 ⇔ アプリケーション層 対応自動検証スクリプト (UseCase-Application Mapping Checker)

Audio Effector における「アプリケーション層の開かれた入出力 ＝ ユースケース 1 対 1 対応」を
静的解析で機械検証する CLI ツール。

検証ルール:
  1. STALE_SPEC_REFERENCE (仕様書 → 実コード実在チェック)
     - 設計/ユースケース/*.md に記載された `ServiceName.MethodName` が
       AudioEffector.Application/ApplicationServices/ 配下の実ソース上に
       public メソッドとして実在することを検証する（存在しない参照は常に即ブロック）。
  2. UNDOCUMENTED_PUBLIC_METHOD (実コード → 仕様書網羅チェック)
     - AudioEffector.Application/ApplicationServices/*ApplicationService.cs および
       明示対象のユースケース担当サービス（DataDirectoryMigrationService.cs, EqualizerAutoSwitchService.cs）の
       トップレベル public クラス直下に定義された public ユースケースメソッドが、
       いずれかの 設計/ユースケース/*.md（index.md 除く）に記載されていることを検証する。
     - 既存の未記載分はラチェット方式のベースライン（tools/usecase_app_mapping_baseline.json）で管理し、
       新規の未記載公開メソッド追加を即座にブロックする。
     - --strict-all 指定時はベースラインを無視し、全公開メソッドの記載を強制する。
  3. MULTIPLE_METHODS_PER_USECASE (1 対多検知)
     - 実装済みユースケース一覧テーブルの 1 行（UC-*）に 2 つ以上の `ServiceName.MethodName` が
       記載されている場合に違反として検知する（UI 完結行・参照行・拡張構想セクション・index.md は対象外）。
  4. DUPLICATE_METHOD_ACROSS_USECASES (多対 1 検知)
     - 同一の `ServiceName.MethodName` が複数の実装済み UC-* 行へ重複記載されている場合に違反として検知する。
  5. MISSING_IMPLEMENTATION_FILE / MULTIPLE_IMPLEMENTATION_FILES / BROKEN_IMPLEMENTATION_FILE_LINK / IMPLEMENTATION_FILE_MISMATCH (実装ファイルパス記載・実在・整合チェック)
     - 各実装済み UC-* 行（`ServiceName.MethodName` を持つ行）に Application 層の実装ファイルへの
       Markdown 相対リンク（AudioEffector.Application/ApplicationServices/...）が 1 件のみ記載され、
       リンク先が実在し、かつ該当 `ServiceName.MethodName` の実ファイルパスと一致することを検証する。
  6. OVERLOADED_PUBLIC_METHOD (C# オーバーロード禁止チェック)
     - ユースケース担当サービス（*ApplicationService.cs 等）のメインクラス直下に、同名 public メソッドの
       オーバーロードが複数定義されている場合に違反として検知する。

使用法:
  python tools/check_usecase_app_mapping.py [options]
  python tools/check_usecase_app_mapping.py --base origin/develop [options]
  python tools/check_usecase_app_mapping.py --strict-all [options]
  python tools/check_usecase_app_mapping.py --update-baseline [options]
"""

from __future__ import annotations

import argparse
import json
import re
import sys
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Dict, Iterable, List, Optional, Sequence, Set, Tuple

if sys.platform == "win32":
    try:
        sys.stdout.reconfigure(encoding="utf-8")
        sys.stderr.reconfigure(encoding="utf-8")
    except Exception:
        pass

TOOLS_DIR = Path(__file__).resolve().parent
if str(TOOLS_DIR) not in sys.path:
    sys.path.insert(0, str(TOOLS_DIR))

from check_ddd_architecture import (  # noqa: E402
    is_excluded_path,
    normalize_rel_path,
    resolve_base_commit,
    strip_csharp_comments_and_strings,
)

DEFAULT_REPO_ROOT = TOOLS_DIR.parent
DEFAULT_BASELINE_REL_PATH = "tools/usecase_app_mapping_baseline.json"
DEFAULT_APP_SERVICES_REL_DIR = "AudioEffector.Application/ApplicationServices"
DEFAULT_USECASE_DOCS_REL_DIR = "設計/ユースケース"
BASELINE_SCHEMA_VERSION = "1.0"

# *ApplicationService.cs 以外で 1 対 1 ユースケース網羅・オーバーロード検証の対象に含めるユースケース担当サービスファイル
ADDITIONAL_USECASE_SERVICE_FILES = frozenset(
    {
        "DataDirectoryMigrationService.cs",
        "EqualizerAutoSwitchService.cs",
    }
)

# ライフサイクル・Object 標準メソッドはユースケース網羅対象から除外する
EXCLUDED_LIFECYCLE_METHODS = frozenset(
    {
        "Dispose",
        "DisposeAsync",
        "Equals",
        "GetHashCode",
        "ToString",
    }
)

# 仕様書内の `ServiceName.MethodName` / `ServiceName.MethodName(...)` 参照パターン
SPEC_METHOD_REF_RE = re.compile(
    r"`([A-Za-z_][A-Za-z0-9_]*Service)\.([A-Z][A-Za-z0-9_]*)(?:<[^`>]+>)?(?:\([^`]*\))?`"
)

# 実装済みユースケース一覧テーブルの UC-* ID セルパターン
UC_ID_CELL_RE = re.compile(r"^\*{0,2}`?(UC-[A-Za-z0-9]+(?:-[A-Za-z0-9]+)*)`?\*{0,2}$")

# Markdown リンク抽出パターン
MD_LINK_RE = re.compile(r"\[([^\]]+)\]\(([^)]+)\)")

# Markdown テーブル区切り行判定パターン
MD_TABLE_SEP_CELL_RE = re.compile(r"^:?-{2,}:?$")

# Markdown 見出し判定パターン
MD_HEADING_RE = re.compile(r"^(#{1,6})\s+(.*)$")

# C# ブロック / ファイルスコープ namespace 宣言パターン
NS_DECL_RE = re.compile(r"\bnamespace\s+[A-Za-z_][A-Za-z0-9_\.]*\s*([;{])")

# C# トップレベル型宣言パターン（class / interface / record）
TYPE_DECL_RE = re.compile(
    r"\b(?:public|internal)\s+(?:(?:sealed|abstract|static|partial|readonly|ref)\s+)*"
    r"(?:class|interface|record(?:\s+class)?)\s+([A-Za-z_][A-Za-z0-9_]*)\b"
)

# クラス本体直下のネスト型宣言パターン（宣言先頭側の修飾子＋型キーワードのみに限定し、
# where T : class / where T : struct 制約や @record 引数を持つ正規メソッドの誤除外を防ぐ）
NESTED_TYPE_DECL_RE = re.compile(
    r"^(?:\s*\[[^\]]*\]\s*)*"
    r"(?:(?:public|private|protected|internal|sealed|abstract|static|partial|readonly|ref|new|unsafe|file)\s+)*"
    r"(?:class|struct|record|enum|interface|delegate)\b"
)

# 戻り値型パターン（C# 値タプル戻り値 `(bool Ok, string Msg)` / `(int, int)?` および 1 文字のジェネリック型パラメータ `T` を含む通常・ジェネリック型を許容）
_RETURN_TYPE_PATTERN = r"(?:\([^()]+\)\??(?:\[\])*|[A-Za-z_][A-Za-z0-9_<>,\.\?\s\[\]\(\)]*?)"

# クラス本体直下のメソッド宣言パターン
# - public 必須
# - 戻り値型 + メソッド名 + ( の形（コンストラクタは name == class_name で除外）
METHOD_DECL_RE = re.compile(
    r"^(?:\s*\[[^\]]*\]\s*)*"
    r"\bpublic\s+"
    r"(?:(?:async|virtual|override|static|sealed|new|extern|unsafe|partial)\s+)*"
    r"(?!class\b|interface\b|struct\b|enum\b|record\b|delegate\b|event\b|const\b|readonly\b)"
    + f"({_RETURN_TYPE_PATTERN})"
    + r"\s+"
    r"([A-Z][A-Za-z0-9_]*)\s*"
    r"(?:<[^<>]+>)?\s*\("
)

# インターフェース本体直下のメソッド宣言パターン（public キーワード不要）
INTERFACE_METHOD_DECL_RE = re.compile(
    r"^(?:\s*\[[^\]]*\]\s*)*"
    r"(?:(?:new|static|virtual|abstract|public)\s+)*"
    r"(?!class\b|interface\b|struct\b|enum\b|record\b|delegate\b|event\b|const\b|readonly\b)"
    + f"({_RETURN_TYPE_PATTERN})"
    + r"\s+"
    r"([A-Z][A-Za-z0-9_]*)\s*"
    r"(?:<[^<>]+>)?\s*\("
)

# メソッド名として誤マッチさせないキーワード群
CSHARP_CONTROL_KEYWORDS = frozenset(
    {
        "if",
        "for",
        "foreach",
        "while",
        "switch",
        "catch",
        "using",
        "lock",
        "return",
        "throw",
        "new",
        "nameof",
        "typeof",
        "sizeof",
        "default",
        "await",
        "when",
        "where",
        "get",
        "set",
        "init",
        "add",
        "remove",
    }
)


@dataclass(frozen=True)
class PublicMethodInfo:
    """実コードから抽出された公開メソッド情報。"""

    service: str
    method: str
    file: str
    line: int


@dataclass(frozen=True)
class SpecMethodRef:
    """ユースケース仕様書から抽出された Service.Method 参照情報。"""

    service: str
    method: str
    file: str
    line: int
    raw: str


@dataclass(frozen=True)
class UseCaseTableRow:
    """実装済みユースケース一覧テーブルの 1 行（UC-*）情報。"""

    uc_id: str
    file: str
    line: int
    method_refs: Tuple[Tuple[str, str], ...]
    link_targets: Tuple[str, ...]
    api_text: str
    file_text: str


def _compute_line_starts(text: str) -> List[int]:
    """各行の先頭オフセット一覧（1-indexed 行番号解決用）を返す。"""
    starts = [0]
    for idx, ch in enumerate(text):
        if ch == "\n":
            starts.append(idx + 1)
    return starts


def _offset_to_line(line_starts: Sequence[int], offset: int) -> int:
    """文字オフセットを 1-indexed の行番号に変換する。"""
    lo, hi = 0, len(line_starts) - 1
    while lo <= hi:
        mid = (lo + hi) // 2
        if line_starts[mid] <= offset:
            lo = mid + 1
        else:
            hi = mid - 1
    return max(1, hi + 1)


def _find_matching_brace(text: str, open_pos: int) -> int:
    """open_pos の '{' に対応する '}' のインデックスを返す。見つからない場合は len(text)。"""
    depth = 0
    n = len(text)
    i = open_pos
    while i < n:
        ch = text[i]
        if ch == "{":
            depth += 1
        elif ch == "}":
            depth -= 1
            if depth == 0:
                return i
        i += 1
    return n


def _extract_top_level_types(stripped_source: str) -> List[Tuple[str, bool, int, int]]:
    """
    トップレベル（namespace 直下またはファイル直下）の class / interface / record 宣言を抽出する。
    返り値: [(type_name, is_interface, body_start_idx, body_end_idx), ...]
    """
    results: List[Tuple[str, bool, int, int]] = []
    n = len(stripped_source)
    i = 0
    brace_depth = 0
    # ブロック namespace をネスト許容するため、namespace の '{' が開いた深度を記録する
    namespace_depths: Set[int] = set()

    while i < n:
        ch = stripped_source[i]
        if ch == "{":
            brace_depth += 1
            i += 1
            continue
        if ch == "}":
            if brace_depth in namespace_depths:
                namespace_depths.discard(brace_depth)
            brace_depth = max(0, brace_depth - 1)
            i += 1
            continue

        # トップレベル判定: brace_depth == 0、または直近がすべて namespace ブロックのみ
        in_top_level = brace_depth == len(namespace_depths)
        if in_top_level:
            # ブロック / ファイルスコープ namespace 宣言の検出（pos=i 指定でスライスコピー回避＋直前文字の \b 境界維持）
            ns_match = NS_DECL_RE.match(stripped_source, i)
            if ns_match:
                if ns_match.group(1) == "{":
                    brace_depth += 1
                    namespace_depths.add(brace_depth)
                i = ns_match.end()
                continue

            # 型宣言の検出（pos=i 指定）
            type_match = TYPE_DECL_RE.match(stripped_source, i)
            if type_match:
                type_name = type_match.group(1)
                is_interface = "interface" in type_match.group(0).split()
                # 宣言末尾の '{' を探す（プライマリコンストラクタやジェネリック制約・継承リストを飛ばす）
                j = type_match.end()
                paren_depth = 0
                found_brace = -1
                while j < n:
                    c = stripped_source[j]
                    if c == "(":
                        paren_depth += 1
                    elif c == ")":
                        paren_depth = max(0, paren_depth - 1)
                    elif paren_depth == 0 and c == ";":
                        # ボディなしの record 宣言等
                        break
                    elif paren_depth == 0 and c == "{":
                        found_brace = j
                        break
                    j += 1
                if found_brace != -1:
                    body_end = _find_matching_brace(stripped_source, found_brace)
                    results.append((type_name, is_interface, found_brace + 1, body_end))
                    i = body_end + 1
                    continue
                i = j + 1
                continue
        i += 1

    return results


def _iter_direct_member_statements(body_text: str, body_offset: int) -> Iterable[Tuple[str, int]]:
    """
    型本体文字列から「直下（深度 0）」のメンバー宣言ヘッダを順次 yield する。
    メソッド本体 `{ ... }` やネスト型の `{ ... }` はスキップし、直下メンバーのみを返す。
    """
    n = len(body_text)
    i = 0
    stmt_start = 0
    paren_depth = 0
    bracket_depth = 0

    while i < n:
        ch = body_text[i]
        if ch == "(":
            paren_depth += 1
            i += 1
            continue
        if ch == ")":
            paren_depth = max(0, paren_depth - 1)
            i += 1
            continue
        if ch == "[":
            bracket_depth += 1
            i += 1
            continue
        if ch == "]":
            bracket_depth = max(0, bracket_depth - 1)
            i += 1
            continue

        if paren_depth == 0 and bracket_depth == 0:
            if ch == "{":
                header = body_text[stmt_start:i]
                if header.strip():
                    yield header, body_offset + stmt_start
                end_pos = _find_matching_brace(body_text, i)
                i = end_pos + 1
                stmt_start = i
                continue
            if ch == ";":
                stmt = body_text[stmt_start:i]
                if stmt.strip():
                    yield stmt, body_offset + stmt_start
                i += 1
                stmt_start = i
                continue
        i += 1


def _extract_public_methods_with_overloads(
    rel_path: str, source_text: str
) -> Tuple[Dict[str, List[PublicMethodInfo]], Dict[str, List[PublicMethodInfo]]]:
    """
    単一 C# ソース文字列からトップレベル型ごとの public メソッド一覧（重複除去済み）と
    オーバーロード（2 つ目以降の同名メソッド）一覧を抽出する。
    """
    norm = normalize_rel_path(rel_path)
    cleaned = source_text.lstrip("\ufeff")
    stripped = strip_csharp_comments_and_strings(cleaned)
    line_starts = _compute_line_starts(stripped)

    result: Dict[str, List[PublicMethodInfo]] = {}
    overloads: Dict[str, List[PublicMethodInfo]] = {}
    for type_name, is_interface, body_start, body_end in _extract_top_level_types(stripped):
        body_text = stripped[body_start:body_end]
        seen_methods: Set[str] = set()
        methods: List[PublicMethodInfo] = []
        type_overloads: List[PublicMethodInfo] = []
        pattern = INTERFACE_METHOD_DECL_RE if is_interface else METHOD_DECL_RE

        for raw_stmt, stmt_offset in _iter_direct_member_statements(body_text, body_start):
            # 式本体メンバー（=> ...）がある場合は => より前のヘッダのみを評価する
            header = raw_stmt.split("=>", 1)[0]
            # 改行や連続空白を 1 スペースに畳み込む前に、開始オフセットを先頭非空白文字に合わせる
            leading_ws = len(header) - len(header.lstrip())
            trimmed = header.strip()
            if not trimmed:
                continue

            compact = re.sub(r"\s+", " ", trimmed)

            # ネスト型宣言（宣言先頭側の class / struct / record / enum / interface / delegate のみ）を除外
            if NESTED_TYPE_DECL_RE.match(compact):
                continue

            # 演算子オーバーロード（operator）やインデクサ（this[）を除外
            if re.search(r"\boperator\b|\bthis\s*\[", compact):
                continue

            m = pattern.match(compact)
            if not m:
                continue

            method_name = m.group(2)
            if method_name == type_name:
                # コンストラクタを除外
                continue
            if method_name.lower() in CSHARP_CONTROL_KEYWORDS:
                continue

            line_no = _offset_to_line(line_starts, stmt_offset + leading_ws)
            info = PublicMethodInfo(
                service=type_name,
                method=method_name,
                file=norm,
                line=line_no,
            )
            if method_name in seen_methods:
                type_overloads.append(info)
                continue

            seen_methods.add(method_name)
            methods.append(info)

        result[type_name] = methods
        if type_overloads:
            overloads[type_name] = type_overloads

    return result, overloads


def extract_public_methods_from_source(rel_path: str, source_text: str) -> Dict[str, List[PublicMethodInfo]]:
    """
    単一 C# ソース文字列からトップレベル型ごとの public メソッド一覧を抽出する。
    返り値: { TypeName: [PublicMethodInfo, ...], ... }
    """
    methods_by_type, _ = _extract_public_methods_with_overloads(rel_path, source_text)
    return methods_by_type


def _is_usecase_service_file(file_name: str) -> bool:
    """網羅チェック・オーバーロード禁止チェック対象のユースケースサービスファイルか判定する。"""
    return file_name.endswith("ApplicationService.cs") or file_name in ADDITIONAL_USECASE_SERVICE_FILES


def scan_application_services_detailed(
    repo_root: Path,
    app_services_rel_dir: str = DEFAULT_APP_SERVICES_REL_DIR,
) -> Tuple[List[str], Dict[str, Dict[str, PublicMethodInfo]], List[PublicMethodInfo], List[PublicMethodInfo]]:
    """
    ApplicationServices 配下の全 C# ファイルを走査し、以下を返す:
      1. 走査したファイル一覧
      2. 全トップレベル型の公開メソッド辞書 { ServiceName: { MethodName: PublicMethodInfo } }
      3. 網羅チェック対象（*ApplicationService.cs および ADDITIONAL_USECASE_SERVICE_FILES のメインクラス、
         ライフサイクルメソッド除外済み）の公開メソッド一覧
      4. 網羅チェック対象クラス内で検出されたオーバーロード（2 つ目以降の同名 public メソッド）一覧
    """
    base_dir = repo_root / normalize_rel_path(app_services_rel_dir)
    if not base_dir.is_dir():
        return [], {}, [], []

    scanned_files: List[str] = []
    all_service_methods: Dict[str, Dict[str, PublicMethodInfo]] = {}
    coverage_targets: List[PublicMethodInfo] = []
    overloaded_methods: List[PublicMethodInfo] = []

    for cs_path in sorted(base_dir.rglob("*.cs")):
        try:
            rel = normalize_rel_path(str(cs_path.relative_to(repo_root)))
        except ValueError:
            continue
        if is_excluded_path(rel):
            continue
        try:
            text = cs_path.read_text(encoding="utf-8-sig", errors="replace")
        except OSError:
            continue

        scanned_files.append(rel)
        extracted, extracted_overloads = _extract_public_methods_with_overloads(rel, text)
        for type_name, method_list in extracted.items():
            method_map = all_service_methods.setdefault(type_name, {})
            for info in method_list:
                method_map.setdefault(info.method, info)

        # 網羅チェック・オーバーロード禁止対象: *ApplicationService.cs および明示対象サービス内の同名メインクラス
        if _is_usecase_service_file(cs_path.name):
            expected_class_name = cs_path.stem
            for info in extracted.get(expected_class_name, []):
                if info.method in EXCLUDED_LIFECYCLE_METHODS:
                    continue
                coverage_targets.append(info)
            for info in extracted_overloads.get(expected_class_name, []):
                if info.method in EXCLUDED_LIFECYCLE_METHODS:
                    continue
                overloaded_methods.append(info)

    coverage_targets.sort(key=lambda m: (m.service, m.method))
    overloaded_methods.sort(key=lambda m: (m.service, m.method, m.line))
    return scanned_files, all_service_methods, coverage_targets, overloaded_methods


def scan_application_services(
    repo_root: Path,
    app_services_rel_dir: str = DEFAULT_APP_SERVICES_REL_DIR,
) -> Tuple[List[str], Dict[str, Dict[str, PublicMethodInfo]], List[PublicMethodInfo]]:
    """
    ApplicationServices 配下の全 C# ファイルを走査し、以下を返す:
      1. 走査したファイル一覧
      2. 全トップレベル型の公開メソッド辞書 { ServiceName: { MethodName: PublicMethodInfo } }
      3. 網羅チェック対象（*ApplicationService.cs 等のメインクラス、ライフサイクルメソッド除外済み）の公開メソッド一覧
    """
    scanned_files, all_service_methods, coverage_targets, _ = scan_application_services_detailed(
        repo_root, app_services_rel_dir=app_services_rel_dir
    )
    return scanned_files, all_service_methods, coverage_targets


def extract_spec_references_from_markdown(rel_path: str, md_text: str) -> List[SpecMethodRef]:
    """
    単一 Markdown テキストから `ServiceName.MethodName` 形式の参照を抽出する。
    フェンスコードブロック（``` または ~~~）および「拡張構想 / 未実装」セクション内は無視する。
    """
    norm = normalize_rel_path(rel_path)
    cleaned = md_text.lstrip("\ufeff")
    refs: List[SpecMethodRef] = []

    in_fence = False
    fence_char = ""
    fence_len = 0
    in_excluded_section = False
    excluded_heading_level = 99

    for line_no, line in enumerate(cleaned.splitlines(), start=1):
        stripped = line.lstrip()
        fence_match = re.match(r"^(`{3,}|~{3,})", stripped)
        if fence_match:
            marker = fence_match.group(1)
            if not in_fence:
                in_fence = True
                fence_char = marker[0]
                fence_len = len(marker)
            elif marker[0] == fence_char and len(marker) >= fence_len:
                in_fence = False
                fence_char = ""
                fence_len = 0
            continue

        if in_fence:
            continue

        heading_match = MD_HEADING_RE.match(stripped)
        if heading_match:
            level = len(heading_match.group(1))
            title = heading_match.group(2)
            if _is_excluded_heading(title):
                in_excluded_section = True
                excluded_heading_level = level
            elif in_excluded_section and level <= excluded_heading_level:
                in_excluded_section = False
                excluded_heading_level = 99
            continue

        if in_excluded_section:
            continue

        for m in SPEC_METHOD_REF_RE.finditer(line):
            refs.append(
                SpecMethodRef(
                    service=m.group(1),
                    method=m.group(2),
                    file=norm,
                    line=line_no,
                    raw=m.group(0),
                )
            )

    return refs


def _split_markdown_table_cells(line: str) -> List[str]:
    """Markdown テーブル行をセル単位の文字列一覧に分割する。"""
    inner = line.strip()
    if inner.startswith("|"):
        inner = inner[1:]
    if inner.endswith("|") and not inner.endswith("\\|"):
        inner = inner[:-1]
    return [cell.strip() for cell in re.split(r"(?<!\\)\|", inner)]


def _is_excluded_heading(title: str) -> bool:
    """未実装・拡張構想セクションの見出しかどうかを判定する。"""
    return ("拡張構想" in title) or ("未実装" in title)


def _detect_table_columns(cells: Sequence[str]) -> Tuple[int, Optional[int], Optional[int], Optional[int]]:
    """
    Markdown テーブルヘッダ行から (id_col, api_col, file_col, status_col) の列インデックスを推定する。
    """
    id_col = 0
    api_col: Optional[int] = None
    file_col: Optional[int] = None
    status_col: Optional[int] = None

    for idx, cell in enumerate(cells):
        norm = cell.strip()
        lower = norm.lower()
        lower_compact = re.sub(r"\s+", "", lower)
        if lower_compact in {"id", "ユースケースid", "ucid", "uc_id"}:
            id_col = idx
        elif ("公開api" in lower_compact) or ("対応api" in lower_compact) or ("applicationservice" in lower_compact):
            api_col = idx
        elif "実装ファイル" in lower_compact:
            file_col = idx
        elif "状態" in lower_compact:
            status_col = idx

    return id_col, api_col, file_col, status_col


def extract_implemented_usecase_rows_from_markdown(rel_path: str, md_text: str) -> List[UseCaseTableRow]:
    """
    単一ユースケース仕様書（index.md 除く）から、実装済みユースケース一覧テーブルの
    UC-* 行を抽出する。フェンスコードブロックおよび「拡張構想 / 未実装」セクションは除外する。
    """
    norm = normalize_rel_path(rel_path)
    if Path(norm).name.lower() == "index.md":
        return []

    cleaned = md_text.lstrip("\ufeff")
    rows: List[UseCaseTableRow] = []

    in_fence = False
    fence_char = ""
    fence_len = 0
    in_excluded_section = False
    excluded_heading_level = 99

    in_table = False
    id_col = 0
    api_col: Optional[int] = None
    file_col: Optional[int] = None
    status_col: Optional[int] = None

    for line_no, line in enumerate(cleaned.splitlines(), start=1):
        stripped = line.lstrip()
        fence_match = re.match(r"^(`{3,}|~{3,})", stripped)
        if fence_match:
            marker = fence_match.group(1)
            if not in_fence:
                in_fence = True
                fence_char = marker[0]
                fence_len = len(marker)
            elif marker[0] == fence_char and len(marker) >= fence_len:
                in_fence = False
                fence_char = ""
                fence_len = 0
            continue

        if in_fence:
            continue

        heading_match = MD_HEADING_RE.match(stripped)
        if heading_match:
            level = len(heading_match.group(1))
            title = heading_match.group(2)
            if _is_excluded_heading(title):
                in_excluded_section = True
                excluded_heading_level = level
            elif in_excluded_section and level <= excluded_heading_level:
                in_excluded_section = False
                excluded_heading_level = 99
            in_table = False
            id_col, api_col, file_col, status_col = 0, None, None, None
            continue

        if in_excluded_section:
            continue

        row_stripped = line.strip()
        if not row_stripped.startswith("|"):
            in_table = False
            id_col, api_col, file_col, status_col = 0, None, None, None
            continue

        cells = _split_markdown_table_cells(row_stripped)
        if not cells:
            continue

        if all(MD_TABLE_SEP_CELL_RE.match(c.replace(" ", "")) for c in cells if c != ""):
            continue

        first_cell_match = UC_ID_CELL_RE.match(cells[0])
        if not in_table and first_cell_match is None:
            id_col, api_col, file_col, status_col = _detect_table_columns(cells)
            in_table = True
            continue

        in_table = True
        target_id_cell = cells[id_col] if id_col < len(cells) else cells[0]
        uc_match = UC_ID_CELL_RE.match(target_id_cell)
        if not uc_match:
            # ヘッダが後から認識されるケースに備えて列情報を更新
            detected = _detect_table_columns(cells)
            if detected[1] is not None or detected[2] is not None:
                id_col, api_col, file_col, status_col = detected
            continue

        if status_col is not None and status_col < len(cells):
            status_cell = cells[status_col]
            if _is_excluded_heading(status_cell) and ("実装済み" not in status_cell):
                continue

        api_text = cells[api_col] if (api_col is not None and api_col < len(cells)) else row_stripped
        file_text = cells[file_col] if (file_col is not None and file_col < len(cells)) else row_stripped

        # 他列（概要列等）への ServiceName.MethodName 混入も 1 対多・重複チェック対象にするため、
        # 実装ファイル列を除く全セルからメソッド参照を抽出する
        if file_col is not None and file_col < len(cells):
            method_search_text = " | ".join(c for i, c in enumerate(cells) if i != file_col)
        else:
            method_search_text = row_stripped

        method_refs = tuple((m.group(1), m.group(2)) for m in SPEC_METHOD_REF_RE.finditer(method_search_text))
        if not method_refs and _is_excluded_heading(api_text):
            continue

        link_targets = tuple(m.group(2).strip() for m in MD_LINK_RE.finditer(file_text))

        rows.append(
            UseCaseTableRow(
                uc_id=uc_match.group(1),
                file=norm,
                line=line_no,
                method_refs=method_refs,
                link_targets=link_targets,
                api_text=api_text,
                file_text=file_text,
            )
        )

    return rows


def scan_usecase_specs_detailed(
    repo_root: Path,
    usecase_docs_rel_dir: str = DEFAULT_USECASE_DOCS_REL_DIR,
) -> Tuple[List[str], List[SpecMethodRef], List[UseCaseTableRow]]:
    """
    設計/ユースケース/*.md を走査して以下を返す:
      1. 走査した仕様書一覧
      2. 全 `ServiceName.MethodName` 参照一覧
      3. 実装済みユースケース一覧テーブルの UC-* 行一覧（index.md および拡張構想除外済み）
    """
    base_dir = repo_root / normalize_rel_path(usecase_docs_rel_dir)
    if not base_dir.is_dir():
        return [], [], []

    scanned_docs: List[str] = []
    all_refs: List[SpecMethodRef] = []
    all_rows: List[UseCaseTableRow] = []

    for md_path in sorted(base_dir.glob("*.md")):
        try:
            rel = normalize_rel_path(str(md_path.relative_to(repo_root)))
        except ValueError:
            continue
        try:
            text = md_path.read_text(encoding="utf-8-sig", errors="replace")
        except OSError:
            continue
        scanned_docs.append(rel)
        all_refs.extend(extract_spec_references_from_markdown(rel, text))
        all_rows.extend(extract_implemented_usecase_rows_from_markdown(rel, text))

    return scanned_docs, all_refs, all_rows


def scan_usecase_specs(
    repo_root: Path,
    usecase_docs_rel_dir: str = DEFAULT_USECASE_DOCS_REL_DIR,
) -> Tuple[List[str], List[SpecMethodRef]]:
    """設計/ユースケース/*.md を走査して `ServiceName.MethodName` 参照一覧を返す。"""
    scanned_docs, all_refs, _ = scan_usecase_specs_detailed(
        repo_root, usecase_docs_rel_dir=usecase_docs_rel_dir
    )
    return scanned_docs, all_refs


def load_baseline(baseline_path: Path) -> Tuple[Optional[Set[Tuple[str, str]]], Optional[str]]:
    """
    未記載公開メソッドのベースライン JSON を読み込む。
    返り値: (allowed_set_of_(service, method), error_message)
    """
    if not baseline_path.is_file():
        return None, None

    try:
        data = json.loads(baseline_path.read_text(encoding="utf-8-sig"))
    except Exception as ex:
        return None, f"ベースラインファイル '{baseline_path}' の読み込みに失敗しました: {ex}"

    raw_entries = data.get("entries")
    if not isinstance(raw_entries, list):
        return None, f"ベースラインファイル '{baseline_path}' に 'entries' 配列がありません。"

    allowed: Set[Tuple[str, str]] = set()
    for item in raw_entries:
        if not isinstance(item, dict):
            return None, f"ベースラインファイル '{baseline_path}' のエントリ形式が不正です。"
        svc = str(item.get("service", "")).strip()
        mth = str(item.get("method", "")).strip()
        if not svc or not mth:
            return None, f"ベースラインファイル '{baseline_path}' に不正なエントリが含まれています: {item}"
        key = (svc, mth)
        if key in allowed:
            return None, f"ベースラインファイル '{baseline_path}' に重複エントリ ({svc}.{mth}) が含まれています。"
        allowed.add(key)

    return allowed, None


def save_baseline(baseline_path: Path, undocumented_methods: Iterable[PublicMethodInfo]) -> Dict[str, Any]:
    """現在の未記載公開メソッド一覧からベースライン JSON を生成・保存する。"""
    unique_items: Dict[Tuple[str, str], PublicMethodInfo] = {}
    for m in undocumented_methods:
        unique_items[(m.service, m.method)] = m

    entries = [
        {"service": info.service, "method": info.method, "file": info.file}
        for (_, _), info in sorted(unique_items.items(), key=lambda kv: (kv[0][0], kv[0][1]))
    ]
    payload: Dict[str, Any] = {
        "$schema_version": BASELINE_SCHEMA_VERSION,
        "description": (
            "ユースケース仕様書（設計/ユースケース/*.md）⇔ アプリケーション層公開メソッド対応チェックの"
            "既存未記載ベースライン（ラチェット管理用）。新規未記載公開メソッドの追加をブロックし、"
            "#852（#839）等の仕様書同期完了に合わせて 0 件へ引き締める。"
        ),
        "total_undocumented": len(entries),
        "entries": entries,
    }
    baseline_path.parent.mkdir(parents=True, exist_ok=True)
    baseline_path.write_text(json.dumps(payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return payload


def _build_report(
    *,
    passed: bool,
    mode: str,
    summary: str,
    scanned_service_files: int,
    scanned_spec_files: int,
    total_public_methods: int,
    documented_public_methods: int,
    total_spec_references: int,
    error_message: str = "",
    resolved_base_ref: str = "",
    resolved_base_commit: str = "",
    baseline_used: bool = False,
    baseline_total: int = 0,
    stale_spec_references: Optional[List[Dict[str, Any]]] = None,
    undocumented_methods: Optional[List[Dict[str, Any]]] = None,
    multiple_methods_per_usecase: Optional[List[Dict[str, Any]]] = None,
    duplicate_method_across_usecases: Optional[List[Dict[str, Any]]] = None,
    implementation_file_issues: Optional[List[Dict[str, Any]]] = None,
    overloaded_public_methods: Optional[List[Dict[str, Any]]] = None,
    blocking_issues: Optional[List[Dict[str, Any]]] = None,
    blocking_count: Optional[int] = None,
    ratchet_candidates: Optional[List[Dict[str, Any]]] = None,
    warnings: Optional[List[str]] = None,
) -> Dict[str, Any]:
    """正常系・異常系で共通の構造化レポート辞書を生成する。"""
    b_issues = blocking_issues if blocking_issues is not None else []
    b_count = blocking_count if blocking_count is not None else len(b_issues)
    stale_list = stale_spec_references if stale_spec_references is not None else []
    undoc_list = undocumented_methods if undocumented_methods is not None else []
    multi_list = multiple_methods_per_usecase if multiple_methods_per_usecase is not None else []
    dup_list = duplicate_method_across_usecases if duplicate_method_across_usecases is not None else []
    impl_list = implementation_file_issues if implementation_file_issues is not None else []
    overload_list = overloaded_public_methods if overloaded_public_methods is not None else []
    strict_1to1_count = len(multi_list) + len(dup_list) + len(impl_list) + len(overload_list)
    return {
        "passed": passed,
        "mode": mode,
        "error_message": error_message,
        "resolved_base_ref": resolved_base_ref,
        "resolved_base_commit": resolved_base_commit,
        "baseline_used": baseline_used,
        "baseline_total": baseline_total,
        "scanned_service_files": scanned_service_files,
        "scanned_spec_files": scanned_spec_files,
        "total_public_methods": total_public_methods,
        "documented_public_methods": documented_public_methods,
        "total_spec_references": total_spec_references,
        "stale_spec_reference_count": len(stale_list),
        "undocumented_method_count": len(undoc_list),
        "multiple_methods_per_usecase_count": len(multi_list),
        "duplicate_method_across_usecases_count": len(dup_list),
        "implementation_file_issue_count": len(impl_list),
        "overloaded_public_method_count": len(overload_list),
        "strict_1to1_violation_count": strict_1to1_count,
        "blocking_count": b_count,
        "stale_spec_references": stale_list,
        "undocumented_methods": undoc_list,
        "multiple_methods_per_usecase": multi_list,
        "duplicate_method_across_usecases": dup_list,
        "implementation_file_issues": impl_list,
        "overloaded_public_methods": overload_list,
        "blocking_issues": b_issues,
        "ratchet_candidates": ratchet_candidates if ratchet_candidates is not None else [],
        "warnings": warnings if warnings is not None else [],
        "summary": summary,
    }


def _collect_documented_keys(
    spec_refs: Sequence[SpecMethodRef],
    usecase_rows: Sequence[UseCaseTableRow],
) -> Set[Tuple[str, str]]:
    """
    UNDOCUMENTED_PUBLIC_METHOD 判定用の記載済み (service, method) 集合を構築する。
    - index.md は記載済みカウントから除外する。
    - 実装済み UC-* テーブルを持つ仕様書では、表外や他セクションへの抜け道記載を防ぐため
      usecase_rows 内の参照のみを記載済みとして採用する。
    - UC-* テーブルを持たない簡易仕様書（テスト用箇条書き等）では spec_refs を採用する。
    """
    uc_table_files = {row.file for row in usecase_rows}
    documented: Set[Tuple[str, str]] = set()
    for row in usecase_rows:
        documented.update(row.method_refs)
    for ref in spec_refs:
        if Path(ref.file).name.lower() == "index.md":
            continue
        if ref.file in uc_table_files:
            continue
        documented.add((ref.service, ref.method))
    return documented


def _collect_strict_1to1_violations(
    *,
    repo_root: Path,
    usecase_rows: Sequence[UseCaseTableRow],
    all_service_methods: Dict[str, Dict[str, PublicMethodInfo]],
    overloaded_methods: Sequence[PublicMethodInfo],
    app_services_rel_dir: str,
) -> Tuple[List[Dict[str, Any]], List[Dict[str, Any]], List[Dict[str, Any]], List[Dict[str, Any]]]:
    """
    実装済み UC-* 行およびユースケースサービス定義に対して厳密 1 対 1 検証ルールを適用し、
    (multiple_methods, duplicate_methods, impl_file_issues, overloaded_issues) を返す。
    """
    multiple_methods: List[Dict[str, Any]] = []
    duplicate_methods: List[Dict[str, Any]] = []
    impl_file_issues: List[Dict[str, Any]] = []
    overloaded_issues: List[Dict[str, Any]] = []

    for info in overloaded_methods:
        overloaded_issues.append(
            {
                "rule_id": "OVERLOADED_PUBLIC_METHOD",
                "file": info.file,
                "line": info.line,
                "service": info.service,
                "method": info.method,
                "blocking_reason": "overloaded_public_method",
                "reason": (
                    f"ユースケースサービス '{info.service}' に同名 public メソッド '{info.method}' の"
                    "オーバーロードが複数定義されています（1 ユースケース = 1 public メソッド規約違反）。"
                ),
            }
        )

    method_to_rows: Dict[Tuple[str, str], List[UseCaseTableRow]] = {}
    norm_app_dir = normalize_rel_path(app_services_rel_dir).rstrip("/")
    resolved_repo_root = repo_root.resolve()

    for row in usecase_rows:
        if not row.method_refs:
            continue

        if len(row.method_refs) >= 2:
            methods_str = ", ".join(f"{s}.{m}" for s, m in row.method_refs)
            multiple_methods.append(
                {
                    "rule_id": "MULTIPLE_METHODS_PER_USECASE",
                    "file": row.file,
                    "line": row.line,
                    "uc_id": row.uc_id,
                    "service": row.method_refs[0][0],
                    "method": row.method_refs[0][1],
                    "methods": [f"{s}.{m}" for s, m in row.method_refs],
                    "blocking_reason": "multiple_methods_per_usecase",
                    "reason": f"{row.uc_id} 行に複数の公開メソッド ({methods_str}) が記載されています（1 対多禁止違反）。",
                }
            )

        for key in dict.fromkeys(row.method_refs):
            method_to_rows.setdefault(key, []).append(row)

        first_svc, first_mth = row.method_refs[0]
        expected_info = all_service_methods.get(first_svc, {}).get(first_mth)
        doc_dir = (resolved_repo_root / row.file).parent
        app_links: List[Tuple[str, Path, str]] = []

        for raw_target in row.link_targets:
            target_no_frag = raw_target.split("#", 1)[0].strip()
            if not target_no_frag:
                continue
            resolved_target = (doc_dir / target_no_frag).resolve()
            rel_from_repo = ""
            try:
                rel_from_repo = normalize_rel_path(str(resolved_target.relative_to(resolved_repo_root)))
            except ValueError:
                rel_from_repo = ""

            # .. によるディレクトリ逸脱を防ぐため、正規化後のリポジトリ相対パスのみで判定する
            if rel_from_repo.startswith(f"{norm_app_dir}/"):
                app_links.append((raw_target, resolved_target, rel_from_repo))

        if not app_links:
            impl_file_issues.append(
                {
                    "rule_id": "MISSING_IMPLEMENTATION_FILE",
                    "file": row.file,
                    "line": row.line,
                    "uc_id": row.uc_id,
                    "service": first_svc,
                    "method": first_mth,
                    "blocking_reason": "missing_implementation_file",
                    "reason": (
                        f"{row.uc_id} 行に Application 層実装ファイル "
                        f"({norm_app_dir}/...) への Markdown 相対リンクが記載されていません。"
                    ),
                }
            )
        else:
            if len(app_links) > 1:
                impl_file_issues.append(
                    {
                        "rule_id": "MULTIPLE_IMPLEMENTATION_FILES",
                        "file": row.file,
                        "line": row.line,
                        "uc_id": row.uc_id,
                        "service": first_svc,
                        "method": first_mth,
                        "link_count": len(app_links),
                        "blocking_reason": "multiple_implementation_files",
                        "reason": (
                            f"{row.uc_id} 行に実装ファイルリンクが {len(app_links)} 件記載されています"
                            "（1 ユースケース = 1 実装ファイルリンク規約違反）。"
                        ),
                    }
                )
            for raw_target, resolved_target, rel_from_repo in app_links:
                if not resolved_target.is_file():
                    impl_file_issues.append(
                        {
                            "rule_id": "BROKEN_IMPLEMENTATION_FILE_LINK",
                            "file": row.file,
                            "line": row.line,
                            "uc_id": row.uc_id,
                            "service": first_svc,
                            "method": first_mth,
                            "link_target": raw_target,
                            "blocking_reason": "broken_implementation_file_link",
                            "reason": f"{row.uc_id} 行の実装ファイルリンク '{raw_target}' のリンク先が実在しません。",
                        }
                    )
                elif expected_info is not None and rel_from_repo != expected_info.file:
                    impl_file_issues.append(
                        {
                            "rule_id": "IMPLEMENTATION_FILE_MISMATCH",
                            "file": row.file,
                            "line": row.line,
                            "uc_id": row.uc_id,
                            "service": first_svc,
                            "method": first_mth,
                            "link_target": raw_target,
                            "expected_file": expected_info.file,
                            "actual_file": rel_from_repo,
                            "blocking_reason": "implementation_file_mismatch",
                            "reason": (
                                f"{row.uc_id} 行の実装ファイルリンク '{rel_from_repo}' が "
                                f"'{first_svc}.{first_mth}' の実ファイル '{expected_info.file}' と一致しません。"
                            ),
                        }
                    )

    for (svc, mth), rows_for_method in sorted(method_to_rows.items()):
        if len(rows_for_method) < 2:
            continue
        first_row = rows_for_method[0]
        for dup_row in rows_for_method[1:]:
            duplicate_methods.append(
                {
                    "rule_id": "DUPLICATE_METHOD_ACROSS_USECASES",
                    "file": dup_row.file,
                    "line": dup_row.line,
                    "uc_id": dup_row.uc_id,
                    "service": svc,
                    "method": mth,
                    "first_uc_id": first_row.uc_id,
                    "first_file": first_row.file,
                    "first_line": first_row.line,
                    "blocking_reason": "duplicate_method_across_usecases",
                    "reason": (
                        f"'{svc}.{mth}' が複数のユースケース行へ重複記載されています "
                        f"(初出: {first_row.uc_id} [{first_row.file}:{first_row.line}], "
                        f"重複: {dup_row.uc_id} [{dup_row.file}:{dup_row.line}])。"
                    ),
                }
            )

    return multiple_methods, duplicate_methods, impl_file_issues, overloaded_issues


def run_check(
    *,
    repo_root: Path,
    base_ref: Optional[str] = None,
    prefer_origin_base: bool = False,
    strict_all: bool = False,
    baseline_path: Optional[Path] = None,
    use_baseline: bool = True,
    app_services_rel_dir: str = DEFAULT_APP_SERVICES_REL_DIR,
    usecase_docs_rel_dir: str = DEFAULT_USECASE_DOCS_REL_DIR,
) -> Dict[str, Any]:
    """ユースケース仕様書 ⇔ アプリケーション層対応検証を実行して構造化レポートを返す。"""
    mode = "strict_all" if strict_all else "baseline"

    scanned_service_files, all_service_methods, coverage_targets, overloaded_methods = (
        scan_application_services_detailed(repo_root, app_services_rel_dir=app_services_rel_dir)
    )
    scanned_spec_files, spec_refs, usecase_rows = scan_usecase_specs_detailed(
        repo_root, usecase_docs_rel_dir=usecase_docs_rel_dir
    )

    resolved_base_ref = ""
    resolved_base_commit = ""
    if base_ref:
        mb_commit, res_ref, res_err = resolve_base_commit(
            repo_root, base_ref, prefer_origin_base=prefer_origin_base
        )
        if res_err or not mb_commit:
            err_msg = res_err or f"比較元 '{base_ref}' の解決に失敗しました。"
            return _build_report(
                passed=False,
                mode=mode,
                summary=err_msg,
                scanned_service_files=len(scanned_service_files),
                scanned_spec_files=len(scanned_spec_files),
                total_public_methods=len(coverage_targets),
                documented_public_methods=0,
                total_spec_references=len(spec_refs),
                error_message=err_msg,
                blocking_count=1,
            )
        resolved_base_commit = mb_commit
        resolved_base_ref = res_ref or base_ref

    # 1. 仕様書 → 実コード実在チェック (STALE_SPEC_REFERENCE)
    documented_keys = _collect_documented_keys(spec_refs, usecase_rows)
    stale_spec_references: List[Dict[str, Any]] = []
    for ref in spec_refs:
        service_map = all_service_methods.get(ref.service)
        if service_map is None:
            stale_spec_references.append(
                {
                    "rule_id": "STALE_SPEC_REFERENCE",
                    "file": ref.file,
                    "line": ref.line,
                    "service": ref.service,
                    "method": ref.method,
                    "raw": ref.raw,
                    "reason": f"サービスクラス '{ref.service}' が {app_services_rel_dir} 配下に実在しません。",
                }
            )
        elif ref.method not in service_map:
            stale_spec_references.append(
                {
                    "rule_id": "STALE_SPEC_REFERENCE",
                    "file": ref.file,
                    "line": ref.line,
                    "service": ref.service,
                    "method": ref.method,
                    "raw": ref.raw,
                    "reason": f"'{ref.service}.{ref.method}' が public メソッドとして実在しません。",
                }
            )

    # 2. 実コード → 仕様書網羅チェック (UNDOCUMENTED_PUBLIC_METHOD)
    undocumented_infos: List[PublicMethodInfo] = []
    documented_count = 0
    for info in coverage_targets:
        if (info.service, info.method) in documented_keys:
            documented_count += 1
        else:
            undocumented_infos.append(info)

    undocumented_dicts: List[Dict[str, Any]] = [
        {
            "rule_id": "UNDOCUMENTED_PUBLIC_METHOD",
            "file": info.file,
            "line": info.line,
            "service": info.service,
            "method": info.method,
            "reason": f"公開ユースケースメソッド '{info.service}.{info.method}' が 設計/ユースケース/*.md に未記載です。",
        }
        for info in undocumented_infos
    ]

    # 3. 厳密 1 対 1 検証ルール (1 対多・多対 1・実装ファイルパス・オーバーロード禁止)
    multiple_methods, duplicate_methods, impl_file_issues, overloaded_issues = (
        _collect_strict_1to1_violations(
            repo_root=repo_root,
            usecase_rows=usecase_rows,
            all_service_methods=all_service_methods,
            overloaded_methods=overloaded_methods,
            app_services_rel_dir=app_services_rel_dir,
        )
    )

    # 4. ベースライン照合 & ブロッキング判定
    baseline_set: Optional[Set[Tuple[str, str]]] = None
    baseline_used = False
    baseline_total = 0

    if not strict_all and use_baseline and baseline_path is not None and baseline_path.is_file():
        baseline_set, bl_err = load_baseline(baseline_path)
        if bl_err:
            return _build_report(
                passed=False,
                mode=mode,
                summary=bl_err,
                scanned_service_files=len(scanned_service_files),
                scanned_spec_files=len(scanned_spec_files),
                total_public_methods=len(coverage_targets),
                documented_public_methods=documented_count,
                total_spec_references=len(spec_refs),
                error_message=bl_err,
                resolved_base_ref=resolved_base_ref,
                resolved_base_commit=resolved_base_commit,
                stale_spec_references=stale_spec_references,
                undocumented_methods=undocumented_dicts,
                multiple_methods_per_usecase=multiple_methods,
                duplicate_method_across_usecases=duplicate_methods,
                implementation_file_issues=impl_file_issues,
                overloaded_public_methods=overloaded_issues,
                blocking_count=1,
            )
        if baseline_set is not None:
            baseline_used = True
            baseline_total = len(baseline_set)

    blocking_issues: List[Dict[str, Any]] = []
    ratchet_candidates: List[Dict[str, Any]] = []
    warnings: List[str] = []

    # 仕様書の実在しない参照および厳密 1 対 1 違反は常にブロッキング（ベースライン免除なし）
    for stale in stale_spec_references:
        blocking_issues.append({**stale, "blocking_reason": "stale_spec_reference"})
    blocking_issues.extend(multiple_methods)
    blocking_issues.extend(duplicate_methods)
    blocking_issues.extend(impl_file_issues)
    blocking_issues.extend(overloaded_issues)

    current_undoc_keys = {(info.service, info.method) for info in undocumented_infos}
    blocking_undoc_cnt = 0

    if strict_all or baseline_set is None:
        reason_tag = "strict_all" if strict_all else "no_baseline"
        for item in undocumented_dicts:
            blocking_issues.append({**item, "blocking_reason": reason_tag})
            blocking_undoc_cnt += 1
    else:
        for item in undocumented_dicts:
            key = (item["service"], item["method"])
            if key not in baseline_set:
                blocking_issues.append({**item, "blocking_reason": "not_in_baseline"})
                blocking_undoc_cnt += 1

        # ベースラインに登録されていたが今回解消された（仕様書記載 or 廃止）メソッドを縮小候補として検出
        for svc, mth in sorted(baseline_set - current_undoc_keys):
            ratchet_candidates.append({"service": svc, "method": mth})

        if ratchet_candidates:
            warnings.append(
                f"既存未記載ベースラインを {len(ratchet_candidates)} 件縮小できます。"
                " `python tools/check_usecase_app_mapping.py --update-baseline` でベースラインを引き締めてください。"
            )

    strict_1to1_cnt = (
        len(multiple_methods) + len(duplicate_methods) + len(impl_file_issues) + len(overloaded_issues)
    )
    passed = len(blocking_issues) == 0
    if passed:
        if strict_all:
            summary = (
                f"ユースケース⇔アプリケーション層対応検証合格 (strict-all: "
                f"公開メソッド {documented_count}/{len(coverage_targets)} 件網羅, "
                f"陳腐化参照 0 件, 厳密1対1違反 0 件)。"
            )
        else:
            bl_note = f", 既存未記載ベースライン内: {len(undocumented_dicts)}/{baseline_total}件" if baseline_used else ""
            ratchet_note = f", 縮小候補: {len(ratchet_candidates)}件" if ratchet_candidates else ""
            summary = (
                f"ユースケース⇔アプリケーション層対応検証合格 "
                f"(陳腐化参照: 0件, 新規未記載メソッド: 0件, 厳密1対1違反: 0件, "
                f"記載済み: {documented_count}/{len(coverage_targets)}件{bl_note}{ratchet_note})。"
            )
    else:
        stale_cnt = len(stale_spec_references)
        summary = (
            f"ユースケース⇔アプリケーション層対応検証で問題を検出しました "
            f"(陳腐化参照: {stale_cnt}件, ブロッキング未記載公開メソッド: {blocking_undoc_cnt}件, "
            f"厳密1対1違反: {strict_1to1_cnt}件, 合計: {len(blocking_issues)}件)。"
        )

    return _build_report(
        passed=passed,
        mode=mode,
        summary=summary,
        scanned_service_files=len(scanned_service_files),
        scanned_spec_files=len(scanned_spec_files),
        total_public_methods=len(coverage_targets),
        documented_public_methods=documented_count,
        total_spec_references=len(spec_refs),
        resolved_base_ref=resolved_base_ref,
        resolved_base_commit=resolved_base_commit,
        baseline_used=baseline_used,
        baseline_total=baseline_total,
        stale_spec_references=stale_spec_references,
        undocumented_methods=undocumented_dicts,
        multiple_methods_per_usecase=multiple_methods,
        duplicate_method_across_usecases=duplicate_methods,
        implementation_file_issues=impl_file_issues,
        overloaded_public_methods=overloaded_issues,
        blocking_issues=blocking_issues,
        ratchet_candidates=ratchet_candidates,
        warnings=warnings,
    )


def _print_human_report(report: Dict[str, Any]) -> None:
    status = "PASS" if report["passed"] else "FAIL"
    print(f"[{status}] {report['summary']}")
    if report["error_message"]:
        print(f"  [ERROR] {report['error_message']}")
    for issue in report["blocking_issues"][:30]:
        print(
            f"  - [{issue['rule_id']}] {issue['file']}:{issue['line']} "
            f"{issue['service']}.{issue['method']} ({issue['blocking_reason']}) -> {issue['reason']}"
        )
    if len(report["blocking_issues"]) > 30:
        omitted = len(report["blocking_issues"]) - 30
        print(f"  ... 他 {omitted} 件省略（--json で全件確認可能）")
    for warn in report["warnings"]:
        print(f"  [WARN] {warn}")


def build_arg_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        description="ユースケース仕様書（設計/ユースケース/*.md）⇔ アプリケーション層公開メソッド対応チェッカー"
    )
    parser.add_argument("--base", default=None, help="比較ベースブランチ/コミット（検証メタデータ記録用）")
    parser.add_argument(
        "--prefer-origin-base",
        action="store_true",
        help="--base 解決時にローカルより origin/<base> を優先する",
    )
    parser.add_argument(
        "--strict-all",
        action="store_true",
        help="全量網羅モード（既存ベースラインを無視し、未記載公開メソッドが 1 件でもあれば失敗）",
    )
    parser.add_argument(
        "--baseline",
        default=None,
        help=f"ベースライン JSON パス（既定: {DEFAULT_BASELINE_REL_PATH}）",
    )
    parser.add_argument(
        "--no-baseline",
        action="store_true",
        help="ベースラインファイルを使用しない",
    )
    parser.add_argument(
        "--update-baseline",
        action="store_true",
        help="現在の未記載公開メソッド一覧でベースライン JSON を更新する",
    )
    parser.add_argument(
        "--repo-root",
        default=None,
        help="対象リポジトリルート（テスト用、省略時は自動解決）",
    )
    parser.add_argument(
        "--json",
        action="store_true",
        help="構造化 JSON 形式で出力する",
    )
    return parser


def main(argv: Optional[Sequence[str]] = None) -> int:
    parser = build_arg_parser()
    args = parser.parse_args(argv)

    repo_root = Path(args.repo_root).resolve() if args.repo_root else DEFAULT_REPO_ROOT
    baseline_path = Path(args.baseline) if args.baseline else (repo_root / DEFAULT_BASELINE_REL_PATH)
    if not baseline_path.is_absolute():
        baseline_path = (repo_root / baseline_path).resolve()

    if args.update_baseline:
        _, _, coverage_targets = scan_application_services(repo_root)
        _, spec_refs, usecase_rows = scan_usecase_specs_detailed(repo_root)
        documented_keys = _collect_documented_keys(spec_refs, usecase_rows)
        undoc = [m for m in coverage_targets if (m.service, m.method) not in documented_keys]
        payload = save_baseline(baseline_path, undoc)
        if args.json:
            print(json.dumps(payload, ensure_ascii=False, indent=2))
        else:
            print(
                f"ベースラインを更新しました: {baseline_path} "
                f"(未記載公開メソッド: {payload['total_undocumented']}件)"
            )
        return 0

    report = run_check(
        repo_root=repo_root,
        base_ref=args.base,
        prefer_origin_base=args.prefer_origin_base,
        strict_all=args.strict_all,
        baseline_path=baseline_path,
        use_baseline=not args.no_baseline,
    )

    if args.json:
        print(json.dumps(report, ensure_ascii=False, indent=2))
    else:
        _print_human_report(report)

    return 0 if report["passed"] else 1


if __name__ == "__main__":
    sys.exit(main())
