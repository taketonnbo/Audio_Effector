#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""coverlet (XPlat Code Coverage) が出力した Cobertura XML 群を集計し、
本番 5 プロジェクト別の Line / Branch カバレッジおよび合計カバレッジを
GitHub Actions Step Summary 向け Markdown テーブルとして出力するスクリプト。

主な機能:
1. 複数の coverage.cobertura.xml を走査し、<source> + filename + 行番号 単位で重複なくマージ
2. 対象本番プロジェクト（デフォルト: 5 プロジェクト）のみを抽出し、テストプロジェクト (*.Tests) を除外
3. obj/・bin/ 配下や *.g.cs / *.g.i.cs / *.Designer.cs 等の自動生成コードを除外
4. GitHub Actions Step Summary 向け Markdown テーブルの生成・追記（カバレッジ閾値による失敗なし）
"""

from __future__ import annotations

import argparse
import posixpath
import re
import sys
import xml.etree.ElementTree as ET
from dataclasses import dataclass
from pathlib import Path
from typing import Iterable


DEFAULT_TARGET_PROJECTS: tuple[str, ...] = (
    "AudioEffector",
    "AudioEffector.Application",
    "AudioEffector.Domain",
    "AudioEffector.Infrastructure",
    "AudioEffector.McpServer",
)

CONDITION_COVERAGE_RE = re.compile(r"\((\d+)\s*/\s*(\d+)\)")
WINDOWS_DRIVE_RE = re.compile(r"^[a-zA-Z]:/")

GENERATED_FILE_SUFFIXES: tuple[str, ...] = (
    ".g.cs",
    ".g.i.cs",
    ".designer.cs",
    ".generated.cs",
    ".assemblyinfo.cs",
    "assemblyattributes.cs",
)

GENERATED_FILE_PREFIXES: tuple[str, ...] = (
    "temporarygeneratedfile_",
)

EXCLUDED_PATH_SEGMENTS: frozenset[str] = frozenset({"obj", "bin"})


@dataclass
class _LineRecord:
    """単一ソース行のマージ済みカバレッジ状態。"""

    hits: int
    branch_covered: int
    branch_valid: int


@dataclass(frozen=True)
class ProjectCoverage:
    """プロジェクト単位の集計済みカバレッジ。"""

    project: str
    lines_covered: int
    lines_valid: int
    branches_covered: int
    branches_valid: int

    @property
    def line_rate(self) -> float | None:
        """Line カバレッジ率（0.0〜100.0）。有効行 0 の場合は None。"""
        if self.lines_valid <= 0:
            return None
        return (self.lines_covered / self.lines_valid) * 100.0

    @property
    def branch_rate(self) -> float | None:
        """Branch カバレッジ率（0.0〜100.0）。有効分岐 0 の場合は None。"""
        if self.branches_valid <= 0:
            return None
        return (self.branches_covered / self.branches_valid) * 100.0


@dataclass(frozen=True)
class CoverageSummary:
    """全対象プロジェクトおよび合計のカバレッジ集計結果。"""

    source_file_count: int
    projects: tuple[ProjectCoverage, ...]
    total: ProjectCoverage


def resolve_canonical_filename(filename: str, sources: Iterable[str]) -> str:
    """Cobertura の <source> と <class filename> を結合し、比較用の正規化パスを返す。"""
    normalized_file = filename.replace("\\", "/").strip()
    if not normalized_file:
        return ""

    is_absolute = normalized_file.startswith("/") or bool(WINDOWS_DRIVE_RE.match(normalized_file))
    combined = normalized_file

    if not is_absolute:
        base_source = ""
        for src in sources:
            candidate = src.replace("\\", "/").strip()
            if candidate:
                base_source = candidate
                break
        if base_source:
            combined = f"{base_source.rstrip('/')}/{normalized_file.lstrip('/')}"

    if WINDOWS_DRIVE_RE.match(combined):
        drive = combined[:2]
        rest = posixpath.normpath(combined[2:])
        if not rest.startswith("/"):
            rest = "/" + rest
        normalized = f"{drive}{rest}"
    else:
        normalized = posixpath.normpath(combined)

    return normalized.lower()


def is_generated_source_file(canonical_path: str) -> bool:
    """obj/・bin/ 配下や自動生成ソースファイルかどうかを判定する。"""
    if not canonical_path:
        return False

    lower_path = canonical_path.replace("\\", "/").lower()
    segments = [seg for seg in lower_path.split("/") if seg]
    if any(seg in EXCLUDED_PATH_SEGMENTS for seg in segments[:-1]):
        return True

    basename = segments[-1] if segments else lower_path
    if any(basename.startswith(prefix) for prefix in GENERATED_FILE_PREFIXES):
        return True
    if any(basename.endswith(suffix) for suffix in GENERATED_FILE_SUFFIXES):
        return True

    return False


def parse_condition_coverage(raw_value: str | None) -> tuple[int, int]:
    """Cobertura の condition-coverage 属性（例: '50% (1/2)'）から (covered, valid) を抽出する。"""
    if not raw_value:
        return (0, 0)
    match = CONDITION_COVERAGE_RE.search(raw_value)
    if not match:
        return (0, 0)
    covered = int(match.group(1))
    valid = int(match.group(2))
    if valid < 0:
        valid = 0
    if covered < 0:
        covered = 0
    if covered > valid:
        covered = valid
    return (covered, valid)


def _extract_sources(root: ET.Element) -> list[str]:
    """<coverage>/<sources>/<source> 要素のテキスト一覧を取得する。"""
    sources: list[str] = []
    sources_el = root.find("sources")
    if sources_el is None:
        return sources
    for src_el in sources_el.findall("source"):
        if src_el.text and src_el.text.strip():
            sources.append(src_el.text.strip())
    return sources


def aggregate_cobertura_files(
    xml_paths: Iterable[Path],
    target_projects: Iterable[str] = DEFAULT_TARGET_PROJECTS,
) -> CoverageSummary:
    """複数の Cobertura XML ファイルを解析・マージし、プロジェクト別および合計カバレッジを算出する。"""
    ordered_targets = tuple(dict.fromkeys(p.strip() for p in target_projects if p.strip()))
    if not ordered_targets:
        raise ValueError("対象プロジェクトが 1 件も指定されていません。")

    target_set = set(ordered_targets)
    path_list = list(xml_paths)
    if not path_list:
        raise ValueError("Cobertura XML ファイルが 1 件も見つかりません。")

    # project -> {(canonical_path, line_number): _LineRecord}
    merged: dict[str, dict[tuple[str, int], _LineRecord]] = {proj: {} for proj in ordered_targets}

    for xml_path in path_list:
        try:
            tree = ET.parse(xml_path)
        except (ET.ParseError, OSError) as exc:
            raise ValueError(f"Cobertura XML の読み込みに失敗しました ({xml_path}): {exc}") from exc

        root = tree.getroot()
        if root.tag != "coverage":
            raise ValueError(f"不正な Cobertura XML ルート要素です ({xml_path}): <{root.tag}>")

        sources = _extract_sources(root)
        packages_el = root.find("packages")
        if packages_el is None:
            continue

        for pkg_el in packages_el.findall("package"):
            pkg_name = (pkg_el.attrib.get("name") or "").strip()
            if pkg_name not in target_set:
                continue

            project_lines = merged[pkg_name]
            classes_el = pkg_el.find("classes")
            if classes_el is None:
                continue

            for cls_el in classes_el.findall("class"):
                raw_filename = cls_el.attrib.get("filename") or ""
                canonical_path = resolve_canonical_filename(raw_filename, sources)
                if not canonical_path or is_generated_source_file(canonical_path):
                    continue

                lines_el = cls_el.find("lines")
                if lines_el is None:
                    continue

                for line_el in lines_el.findall("line"):
                    raw_number = line_el.attrib.get("number")
                    raw_hits = line_el.attrib.get("hits")
                    if raw_number is None or raw_hits is None:
                        continue
                    try:
                        line_number = int(raw_number)
                        hits = int(raw_hits)
                    except ValueError:
                        continue

                    is_branch = (line_el.attrib.get("branch") or "").strip().lower() == "true"
                    branch_covered, branch_valid = (
                        parse_condition_coverage(line_el.attrib.get("condition-coverage"))
                        if is_branch
                        else (0, 0)
                    )

                    key = (canonical_path, line_number)
                    existing = project_lines.get(key)
                    if existing is None:
                        project_lines[key] = _LineRecord(
                            hits=max(hits, 0),
                            branch_covered=branch_covered,
                            branch_valid=branch_valid,
                        )
                    else:
                        existing.hits += max(hits, 0)
                        existing.branch_valid = max(existing.branch_valid, branch_valid)
                        existing.branch_covered = min(
                            max(existing.branch_covered, branch_covered),
                            existing.branch_valid,
                        )

    project_results: list[ProjectCoverage] = []
    total_lines_covered = 0
    total_lines_valid = 0
    total_branches_covered = 0
    total_branches_valid = 0

    for proj_name in ordered_targets:
        records = merged[proj_name].values()
        lines_valid = len(merged[proj_name])
        lines_covered = sum(1 for rec in records if rec.hits > 0)
        branches_valid = sum(rec.branch_valid for rec in records)
        branches_covered = sum(rec.branch_covered for rec in records)

        project_results.append(
            ProjectCoverage(
                project=proj_name,
                lines_covered=lines_covered,
                lines_valid=lines_valid,
                branches_covered=branches_covered,
                branches_valid=branches_valid,
            )
        )
        total_lines_covered += lines_covered
        total_lines_valid += lines_valid
        total_branches_covered += branches_covered
        total_branches_valid += branches_valid

    total_coverage = ProjectCoverage(
        project="Total",
        lines_covered=total_lines_covered,
        lines_valid=total_lines_valid,
        branches_covered=total_branches_covered,
        branches_valid=total_branches_valid,
    )

    return CoverageSummary(
        source_file_count=len(path_list),
        projects=tuple(project_results),
        total=total_coverage,
    )


def format_rate(rate: float | None) -> str:
    """カバレッジ率を表示用文字列（例: '86.1%' / 'N/A'）へ整形する。"""
    if rate is None:
        return "N/A"
    return f"{rate:.1f}%"


def format_count_pair(covered: int, valid: int) -> str:
    """Covered / Valid の数値ペアをカンマ区切りで整形する。"""
    return f"{covered:,} / {valid:,}"


def format_markdown_summary(summary: CoverageSummary) -> str:
    """GitHub Actions Step Summary 向け Markdown テーブルを生成する。"""
    lines: list[str] = [
        "## テストカバレッジレポート",
        "",
        f"- 対象プロジェクト: 本番 {len(summary.projects)} プロジェクト（テストプロジェクト・自動生成コード除外）",
        f"- 集計対象 Cobertura XML: {summary.source_file_count} 件",
        "- 運用方針: レポート出力専用（カバレッジ閾値によるハードブロックなし）",
        "",
        "| プロジェクト | Line カバレッジ | Covered / Valid (Line) | Branch カバレッジ | Covered / Valid (Branch) |",
        "| :--- | ---: | ---: | ---: | ---: |",
    ]

    for proj in summary.projects:
        lines.append(
            f"| `{proj.project}` | {format_rate(proj.line_rate)} "
            f"| {format_count_pair(proj.lines_covered, proj.lines_valid)} "
            f"| {format_rate(proj.branch_rate)} "
            f"| {format_count_pair(proj.branches_covered, proj.branches_valid)} |"
        )

    total = summary.total
    lines.append(
        f"| **合計 (Total)** | **{format_rate(total.line_rate)}** "
        f"| **{format_count_pair(total.lines_covered, total.lines_valid)}** "
        f"| **{format_rate(total.branch_rate)}** "
        f"| **{format_count_pair(total.branches_covered, total.branches_valid)}** |"
    )
    lines.append("")
    lines.append("> 詳細な HTML カバレッジレポートは Actions の Artifact（`coverage-report`）からダウンロードできます。")
    lines.append("")
    return "\n".join(lines)


def discover_cobertura_files(coverage_dir: Path) -> list[Path]:
    """指定ディレクトリ配下から coverage.cobertura.xml を再帰的に探索してソート済みリストを返す。"""
    if not coverage_dir.is_dir():
        return []
    return sorted(p for p in coverage_dir.rglob("coverage.cobertura.xml") if p.is_file())


def build_arg_parser() -> argparse.ArgumentParser:
    """CLI 引数パーサーを構築する。"""
    parser = argparse.ArgumentParser(
        description="Cobertura XML 群からプロジェクト別カバレッジを集計し、GitHub Actions Summary 用 Markdown を生成します。"
    )
    parser.add_argument(
        "--coverage-dir",
        default="",
        help="coverage.cobertura.xml を再帰探索するディレクトリパス",
    )
    parser.add_argument(
        "--files",
        nargs="*",
        default=[],
        help="個別に指定する Cobertura XML ファイルパス（複数可）",
    )
    parser.add_argument(
        "--projects",
        default=",".join(DEFAULT_TARGET_PROJECTS),
        help="集計対象の本番プロジェクト名（カンマ区切り）",
    )
    parser.add_argument(
        "--summary-file",
        default="",
        help="Markdown Summary を追記するファイルパス（例: GITHUB_STEP_SUMMARY）。未指定時は標準出力へ出力。",
    )
    return parser


def main(argv: list[str] | None = None) -> int:
    """エントリポイント。"""
    parser = build_arg_parser()
    args = parser.parse_args(argv)

    xml_paths: list[Path] = []
    if args.coverage_dir:
        xml_paths.extend(discover_cobertura_files(Path(args.coverage_dir)))
    for raw_file in args.files:
        file_path = Path(raw_file)
        if not file_path.is_file():
            print(f"ERROR: 指定された Cobertura XML が見つかりません: {file_path}", file=sys.stderr)
            return 1
        xml_paths.append(file_path)

    # 重複パスを順序保持で排除
    unique_paths = list(dict.fromkeys(p.resolve() for p in xml_paths))
    if not unique_paths:
        print("ERROR: 集計対象の coverage.cobertura.xml が 1 件も見つかりません。", file=sys.stderr)
        return 1

    target_projects = [p.strip() for p in args.projects.split(",") if p.strip()]

    try:
        summary = aggregate_cobertura_files(unique_paths, target_projects=target_projects)
    except ValueError as exc:
        print(f"ERROR: カバレッジ集計に失敗しました: {exc}", file=sys.stderr)
        return 1

    markdown = format_markdown_summary(summary)

    if args.summary_file:
        summary_path = Path(args.summary_file)
        summary_path.parent.mkdir(parents=True, exist_ok=True)
        with summary_path.open("a", encoding="utf-8", newline="\n") as fp:
            fp.write(markdown)
    else:
        print(markdown)

    return 0


if __name__ == "__main__":
    sys.exit(main())
