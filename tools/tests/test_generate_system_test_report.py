#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""tools/generate_system_test_report.py の単体テスト。"""

from __future__ import annotations

import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

TOOLS_DIR = Path(__file__).resolve().parent.parent
if str(TOOLS_DIR) not in sys.path:
    sys.path.insert(0, str(TOOLS_DIR))

import generate_system_test_report as report_gen


def _base_results(
    scenarios: list[dict] | None = None,
    run_observations: list[dict] | None = None,
    include_summary: bool = True,
    log_summary: dict | None = None,
) -> dict:
    """テスト用の標準 results.json 辞書を構築する。"""
    payload: dict = {
        "schema_version": "1.0",
        "run_id": "20261216_130000",
        "executed_at": "2026-12-16T13:00:00+09:00",
        "environment": {
            "branch": "develop",
            "commit_sha": "1e80c37a",
            "build_configuration": "Debug",
            "os_version": "Windows 11",
            "display": {
                "name": "\\\\.\\DISPLAY1",
                "resolution": "1920x1080",
                "dpi_scale": 1.25,
            },
            "audio_device": "Speakers (Realtek Audio)",
        },
        "scenarios": scenarios if scenarios is not None else [],
    }
    if include_summary:
        payload["summary"] = {
            "total": 0,
            "pass": 0,
            "fail": 0,
            "blocked": 0,
            "skip": 0,
            "pass_rate": 0.0,
            "observation_count": 0,
        }
    if run_observations is not None:
        payload["run_observations"] = run_observations
    if log_summary is not None:
        payload["log_summary"] = log_summary
    return payload


class TestGenerateSystemTestReport(unittest.TestCase):
    """generate_system_test_report.py の挙動を検証するテスト群。"""

    def test_all_pass_without_observations(self) -> None:
        """全件 PASS（備考なし）で通過率 100.0%・FAIL 詳細なし・備考なし文言が出力されること。"""
        data = _base_results(
            scenarios=[
                {
                    "scenario_id": "ST-APP-001",
                    "area": "APP",
                    "title": "クリーン起動と通常終了",
                    "status": "PASS",
                    "canon_ids": ["CN-APP-002", "CN-APP-005"],
                    "duration_sec": 5.25,
                    "error_count": 0,
                    "evidence_files": ["evidence/ST-APP-001_01_launched.png"],
                    "failure_reason": None,
                    "notes": None,
                    "observations": [],
                }
            ],
            log_summary={
                "errors_summary_file": "logs/errors_summary.txt",
                "nlog_error_count": 0,
                "nlog_warn_count": 0,
                "binding_error_count": 0,
            },
        )

        md = report_gen.render_report(data)

        self.assertIn("# システムテスト実行レポート (`20261216_130000`)", md)
        self.assertIn("| `1` | `1` | `0` | `0` | `0` | `100.0%` | `0` |", md)
        self.assertIn("DPI 1.25x", md)
        self.assertIn("[PNG](evidence/ST-APP-001_01_launched.png)", md)
        self.assertNotIn("### FAIL / BLOCKED 詳細", md)
        self.assertIn("気づいた点・備考はありません。", md)

    def test_all_pass_with_observations(self) -> None:
        """全件 PASS でも observations がセクション 4 に集約されること。"""
        data = _base_results(
            scenarios=[
                {
                    "scenario_id": "ST-PL-001",
                    "area": "PL",
                    "title": "プレイリスト新規作成",
                    "status": "PASS",
                    "canon_ids": ["CN-PL-001"],
                    "duration_sec": 12.4,
                    "error_count": 0,
                    "evidence_files": ["evidence/ST-PL-001_01_created.png"],
                    "failure_reason": None,
                    "notes": None,
                    "observations": [
                        {
                            "category": "ui_ux",
                            "severity": "low",
                            "summary": "作成直後にリストが一瞬点滅する",
                            "detail": "VirtualizingStackPanel 再計測に伴う軽微なちらつき。",
                            "suggested_action": "ux_improvement",
                            "evidence_file": "evidence/ST-PL-001_01_created.png",
                        }
                    ],
                }
            ]
        )

        md = report_gen.render_report(data)

        self.assertIn("| `1` | `1` | `0` | `0` | `0` | `100.0%` | `1` |", md)
        self.assertIn(
            "| 1 | `ST-PL-001` (`PASS`) | `ui_ux` | `low` | 作成直後にリストが一瞬点滅する | "
            "VirtualizingStackPanel 再計測に伴う軽微なちらつき。 | `ux_improvement` | "
            "[PNG](evidence/ST-PL-001_01_created.png) |",
            md,
        )

    def test_mixed_statuses_and_fail_blocked_details(self) -> None:
        """PASS / FAIL / BLOCKED / SKIP 混在時に件数・通過率・FAIL/BLOCKED 詳細・複数エビデンスが正しく出力されること。"""
        data = _base_results(
            scenarios=[
                {
                    "scenario_id": "ST-PLY-001",
                    "area": "PLY",
                    "title": "楽曲再生",
                    "status": "PASS",
                    "canon_ids": ["CN-PLY-001"],
                    "duration_sec": 6.0,
                    "error_count": 0,
                    "evidence_files": [
                        "evidence/ST-PLY-001_01.png",
                        "evidence/ST-PLY-001_02.png",
                    ],
                },
                {
                    "scenario_id": "ST-PLY-002",
                    "area": "PLY",
                    "title": "シークバー操作",
                    "status": "FAIL",
                    "canon_ids": ["CN-PLY-002"],
                    "duration_sec": 8.1,
                    "error_count": 2,
                    "evidence_files": ["evidence/ST-PLY-002_01.png"],
                    "failure_reason": "シーク直後に NLog ERROR が発生",
                },
                {
                    "scenario_id": "ST-EQ-001",
                    "area": "EQ",
                    "title": "イコライザー有効化",
                    "status": "BLOCKED",
                    "canon_ids": ["CN-EQ-001"],
                    "duration_sec": 1.0,
                    "error_count": 0,
                    "evidence_files": [],
                    "failure_reason": "前提再生が失敗したため未実行",
                },
                {
                    "scenario_id": "ST-LYR-001",
                    "area": "LYR",
                    "title": "歌詞同期表示",
                    "status": "SKIP",
                    "canon_ids": ["CN-LYR-001"],
                    "duration_sec": 0.0,
                    "error_count": 0,
                    "evidence_files": [],
                },
            ]
        )

        md = report_gen.render_report(data)

        self.assertIn("| `4` | `1` | `1` | `1` | `1` | `25.0%` | `0` |", md)
        self.assertIn(
            "[PNG1](evidence/ST-PLY-001_01.png), [PNG2](evidence/ST-PLY-001_02.png)",
            md,
        )
        self.assertIn("### FAIL / BLOCKED 詳細", md)
        self.assertIn("- **`ST-PLY-002` (`FAIL`)**: シーク直後に NLog ERROR が発生", md)
        self.assertIn("- **`ST-EQ-001` (`BLOCKED`)**: 前提再生が失敗したため未実行", md)

    def test_notes_only_string_list_and_whitespace_filtering(self) -> None:
        """notes（文字列・文字列配列・空白/null 混在）が規約通りの既定属性で展開されること。"""
        data = _base_results(
            scenarios=[
                {
                    "scenario_id": "ST-PLY-001",
                    "area": "PLY",
                    "title": "文字列ノート",
                    "status": "FAIL",
                    "canon_ids": ["CN-PLY-001"],
                    "duration_sec": 3.0,
                    "error_count": 1,
                    "evidence_files": [],
                    "failure_reason": "初回のみ失敗",
                    "notes": "再試行時は正常再生できた",
                    "observations": [],
                },
                {
                    "scenario_id": "ST-SET-001",
                    "area": "SET",
                    "title": "配列ノートと空白除外",
                    "status": "PASS",
                    "canon_ids": ["CN-SET-001"],
                    "duration_sec": 4.0,
                    "error_count": 0,
                    "evidence_files": [],
                    "notes": ["  メモ1  ", "", "   ", None, "メモ2"],
                    "observations": [],
                },
                {
                    "scenario_id": "ST-SET-002",
                    "area": "SET",
                    "title": "空白のみノート",
                    "status": "PASS",
                    "canon_ids": ["CN-SET-002"],
                    "duration_sec": 2.0,
                    "error_count": 0,
                    "evidence_files": [],
                    "notes": "   \t\n  ",
                },
            ]
        )

        md = report_gen.render_report(data)

        # 有効ノート 3 件（文字列 1 + 配列非空 2、空白のみは除外）
        self.assertIn("| `3` | `2` | `1` | `0` | `0` | `66.7%` | `3` |", md)
        self.assertIn(
            "| 1 | `ST-PLY-001` (`FAIL`) | `other` | `info` | 再試行時は正常再生できた | - | `note_only` | - |",
            md,
        )
        self.assertIn(
            "| 2 | `ST-SET-001` (`PASS`) | `other` | `info` | メモ1 | - | `note_only` | - |",
            md,
        )
        self.assertIn(
            "| 3 | `ST-SET-001` (`PASS`) | `other` | `info` | メモ2 | - | `note_only` | - |",
            md,
        )

    def test_observations_notes_and_run_observations_combined(self) -> None:
        """observations + notes + run_observations が合算され横断一覧に並ぶこと。"""
        data = _base_results(
            include_summary=False,
            scenarios=[
                {
                    "scenario_id": "ST-PL-001",
                    "title": "プレイリスト作成",
                    "status": "PASS",
                    "canon_ids": ["CN-PL-001"],
                    "duration_sec": 5.0,
                    "error_count": 0,
                    "evidence_files": [],
                    "notes": "補足メモ",
                    "observations": [
                        {
                            "category": "performance",
                            "severity": "medium",
                            "summary": "初回ロードに約1秒かかる",
                            "detail": "100曲時に再測定推奨",
                            "suggested_action": "ux_improvement",
                            "evidence_file": None,
                        }
                    ],
                }
            ],
            run_observations=[
                {
                    "category": "spec_question",
                    "severity": "medium",
                    "summary": "ミニプレイヤー切替時の位置記憶仕様を確認したい",
                    "detail": "複数ディスプレイ環境での復元位置について原典確認予定。",
                    "suggested_action": "spec_check",
                    "evidence_file": None,
                }
            ],
        )

        md = report_gen.render_report(data)

        # summary 省略時でも自動再計算（total=1, pass=1, pass_rate=100.0%, observation_count=3）
        self.assertIn("| `1` | `1` | `0` | `0` | `0` | `100.0%` | `3` |", md)
        # area 省略時でも scenario_id から PL を抽出
        self.assertIn("| `PL` | `1` | `1` | `0` | `0` | `0` | `CN-PL-001` |", md)
        self.assertIn("| 1 | `ST-PL-001` (`PASS`) | `performance` | `medium` |", md)
        self.assertIn("| 2 | `ST-PL-001` (`PASS`) | `other` | `info` | 補足メモ |", md)
        self.assertIn(
            "| 3 | (実行全体) | `spec_question` | `medium` | ミニプレイヤー切替時の位置記憶仕様を確認したい |",
            md,
        )

    def test_empty_scenarios(self) -> None:
        """scenarios が空配列でもクラッシュせず安全にレポート出力されること。"""
        data = _base_results(scenarios=[], include_summary=False)

        md = report_gen.render_report(data)

        self.assertIn("| `0` | `0` | `0` | `0` | `0` | `0.0%` | `0` |", md)
        self.assertIn("| *(対象なし)* | `0` | `0` | `0` | `0` | `0` | - |", md)
        self.assertIn("| *(実行シナリオなし)* | - | - | - | - | - | - | - | - |", md)
        self.assertIn("気づいた点・備考はありません。", md)

    def test_dynamic_custom_area_coverage(self) -> None:
        """任意の <AREA> コードがハードコードなしで動的集計され、原典 ID が重複排除されること。"""
        data = _base_results(
            scenarios=[
                {
                    "scenario_id": "ST-CUSTOM-001",
                    "area": "CUSTOM",
                    "title": "カスタム領域テスト1",
                    "status": "PASS",
                    "canon_ids": ["CN-CUSTOM-001", "CN-APP-INV-001"],
                    "duration_sec": 2.0,
                    "error_count": 0,
                    "evidence_files": [],
                },
                {
                    "scenario_id": "ST-CUSTOM-002",
                    "title": "カスタム領域テスト2（area省略）",
                    "status": "FAIL",
                    "canon_ids": ["CN-CUSTOM-001", "CN-CUSTOM-002"],
                    "duration_sec": 3.0,
                    "error_count": 1,
                    "evidence_files": [],
                    "failure_reason": "失敗理由",
                },
                {
                    "scenario_id": "ST-NEWAREA-001",
                    "area": "NEWAREA",
                    "title": "新領域テスト",
                    "status": "PASS",
                    "canon_ids": ["CN-NEWAREA-001"],
                    "duration_sec": 1.5,
                    "error_count": 0,
                    "evidence_files": [],
                },
            ]
        )

        md = report_gen.render_report(data)

        self.assertIn(
            "| `CUSTOM` | `2` | `1` | `1` | `0` | `0` | `CN-CUSTOM-001`, `CN-APP-INV-001`, `CN-CUSTOM-002` |",
            md,
        )
        self.assertIn(
            "| `NEWAREA` | `1` | `1` | `0` | `0` | `0` | `CN-NEWAREA-001` |",
            md,
        )

    def test_markdown_pipe_and_newline_escaping(self) -> None:
        """Markdown テーブル内のパイプ文字 | や改行が安全にエスケープされること。"""
        data = _base_results(
            scenarios=[
                {
                    "scenario_id": "ST-TAG-001",
                    "area": "TAG",
                    "title": "曲名 A | B\n改行タイトル",
                    "status": "PASS",
                    "canon_ids": ["CN-TAG-001"],
                    "duration_sec": 4.2,
                    "error_count": 0,
                    "evidence_files": [],
                    "observations": [
                        {
                            "category": "ui_ux",
                            "severity": "low",
                            "summary": "列1 | 列2\r\n2行目",
                            "detail": "詳細 A | B\n詳細2行目",
                            "suggested_action": "note_only",
                            "evidence_file": None,
                        }
                    ],
                }
            ]
        )

        md = report_gen.render_report(data)

        self.assertIn(r"曲名 A \| B<br>改行タイトル", md)
        self.assertIn(r"列1 \| 列2<br>2行目", md)
        self.assertIn(r"詳細 A \| B<br>詳細2行目", md)

    def test_errors_summary_excerpt_and_truncation(self) -> None:
        """errors_summary.txt が存在する場合に抜粋が出力され、行数上限で省略表示されること。"""
        with tempfile.TemporaryDirectory() as tmp:
            run_dir = Path(tmp)
            logs_dir = run_dir / "logs"
            logs_dir.mkdir(parents=True, exist_ok=True)
            log_lines = [f"line {i}" for i in range(1, 11)]
            (logs_dir / "errors_summary.txt").write_text(
                "\n".join(log_lines) + "\n", encoding="utf-8"
            )

            data = _base_results(
                log_summary={
                    "errors_summary_file": "logs/errors_summary.txt",
                    "nlog_error_count": 1,
                    "nlog_warn_count": 2,
                    "binding_error_count": 3,
                }
            )

            md = report_gen.render_report(data, base_dir=run_dir, max_log_excerpt_lines=4)
            self.assertIn("| NLog `ERROR` | `1` | [errors_summary.txt](logs/errors_summary.txt) |", md)
            self.assertIn("| NLog `WARN` | `2` | [errors_summary.txt](logs/errors_summary.txt) |", md)
            self.assertIn("| XAML `BindingError` | `3` | [errors_summary.txt](logs/errors_summary.txt) |", md)
            self.assertIn("### `errors_summary.txt` 抜粋", md)
            self.assertIn("line 1\nline 2\nline 3\nline 4", md)
            self.assertNotIn("line 5", md)
            self.assertIn("*(以降 6 行省略 — 全文は [errors_summary.txt](logs/errors_summary.txt) を参照)*", md)

            md_no_excerpt = report_gen.render_report(
                data, base_dir=run_dir, max_log_excerpt_lines=0
            )
            self.assertNotIn("### `errors_summary.txt` 抜粋", md_no_excerpt)

    def test_cli_run_dir_and_input_output(self) -> None:
        """CLI で --run-dir および --input / --output が正常動作し、エラー時に非 0 終了すること。"""
        script_path = TOOLS_DIR / "generate_system_test_report.py"
        with tempfile.TemporaryDirectory() as tmp:
            run_dir = Path(tmp) / "20261216_130000"
            run_dir.mkdir(parents=True, exist_ok=True)
            results_path = run_dir / "results.json"
            results_path.write_text(
                json.dumps(_base_results(), ensure_ascii=False, indent=2),
                encoding="utf-8",
            )

            # 1. --run-dir 指定
            proc = subprocess.run(
                [sys.executable, str(script_path), "--run-dir", str(run_dir)],
                capture_output=True,
                text=True,
                encoding="utf-8",
                check=False,
            )
            self.assertEqual(proc.returncode, 0, proc.stderr)
            default_report = run_dir / "report.md"
            self.assertTrue(default_report.is_file())
            self.assertIn("# システムテスト実行レポート", default_report.read_text(encoding="utf-8"))

            # 2. --input / --output 明示指定
            custom_out = Path(tmp) / "custom_out" / "my_report.md"
            proc2 = subprocess.run(
                [
                    sys.executable,
                    str(script_path),
                    "--input",
                    str(results_path),
                    "--output",
                    str(custom_out),
                ],
                capture_output=True,
                text=True,
                encoding="utf-8",
                check=False,
            )
            self.assertEqual(proc2.returncode, 0, proc2.stderr)
            self.assertTrue(custom_out.is_file())

            # 3. 存在しないファイル -> 非 0 終了
            proc3 = subprocess.run(
                [
                    sys.executable,
                    str(script_path),
                    "--input",
                    str(Path(tmp) / "missing.json"),
                ],
                capture_output=True,
                text=True,
                encoding="utf-8",
                check=False,
            )
            self.assertNotEqual(proc3.returncode, 0)

            # 4. 不正 JSON -> 非 0 終了
            broken_path = Path(tmp) / "broken.json"
            broken_path.write_text("{invalid json", encoding="utf-8")
            proc4 = subprocess.run(
                [sys.executable, str(script_path), "--input", str(broken_path)],
                capture_output=True,
                text=True,
                encoding="utf-8",
                check=False,
            )
            self.assertNotEqual(proc4.returncode, 0)


if __name__ == "__main__":
    unittest.main()
