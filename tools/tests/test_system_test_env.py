#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""tools/system_test_env.ps1 および tools/generate_system_test_fixtures.py の自動検証テスト。"""

from __future__ import annotations

import hashlib
import json
import os
import stat
import sys
import tempfile
import unittest
import wave
from pathlib import Path
from typing import Any
from unittest import mock

_TESTS_DIR = str(Path(__file__).resolve().parent)
if _TESTS_DIR not in sys.path:
    sys.path.insert(0, _TESTS_DIR)
from _ps_session import PowerShellSession


REPO_ROOT = Path(__file__).resolve().parent.parent.parent
TOOLS_DIR = REPO_ROOT / "tools"
if str(TOOLS_DIR) not in sys.path:
    sys.path.insert(0, str(TOOLS_DIR))
import generate_system_test_fixtures as fixture_gen

ENV_SCRIPT = REPO_ROOT / "tools" / "system_test_env.ps1"


_SHARED_PS_SESSION: PowerShellSession | None = None


def _cleanup_shared_ps_session(session: PowerShellSession) -> None:
    global _SHARED_PS_SESSION
    session.close()
    if _SHARED_PS_SESSION is session:
        _SHARED_PS_SESSION = None


def _run_env_script(*args: str) -> tuple[int, dict[str, Any], str]:
    """system_test_env.ps1 を -Json 付きで実行し (returncode, parsed_json, stderr) を返す。"""
    assert _SHARED_PS_SESSION is not None
    proc = _SHARED_PS_SESSION.run_ps1_file(
        ENV_SCRIPT,
        [*args, "-Json"],
        cwd=REPO_ROOT,
    )
    stdout = proc.stdout.strip()
    parsed = json.loads(stdout) if stdout else {}
    return proc.returncode, parsed, proc.stderr


def _snapshot_tree(root: Path) -> dict[str, Any]:
    """ディレクトリ配下の全サブディレクトリ一覧と全ファイル（相対パス -> (サイズ, SHA256)）を採取する。"""
    if not root.exists():
        return {"exists": False, "dirs": [], "files": {}}

    dirs = sorted(
        p.relative_to(root).as_posix()
        for p in root.rglob("*")
        if p.is_dir()
    )
    files: dict[str, tuple[int, str]] = {}
    for p in sorted(root.rglob("*")):
        if p.is_file():
            data = p.read_bytes()
            files[p.relative_to(root).as_posix()] = (
                len(data),
                hashlib.sha256(data).hexdigest(),
            )
    return {"exists": True, "dirs": dirs, "files": files}


class SystemTestEnvTests(unittest.TestCase):
    """system_test_env.ps1 の退避・復元・ガード・ログ抽出・フィクスチャ生成の単体テスト。"""

    @classmethod
    def setUpClass(cls) -> None:
        global _SHARED_PS_SESSION
        session = PowerShellSession()
        _SHARED_PS_SESSION = session
        cls.addClassCleanup(_cleanup_shared_ps_session, session)

    def test_Setup_テスト中変更_Teardownの前後で元AppDataが1バイトも欠損汚染せず完全一致すること(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            tmp_path = Path(tmp)
            app_data = tmp_path / "AppData"
            state_root = tmp_path / "State"

            prod_dir = app_data / "AudioEffector"
            debug_dir = app_data / "AudioEffector_Debug"
            (prod_dir / "nested" / "sub").mkdir(parents=True)
            (prod_dir / "empty_dir").mkdir(parents=True)
            (debug_dir / "cache").mkdir(parents=True)

            (prod_dir / "settings.json").write_text(
                '{"Settings":{"Volume":0.75,"LastLibraryPath":"C:\\\\Music\\\\日本語"},"Values":{"k":"v"}}\n',
                encoding="utf-8",
            )
            (prod_dir / "nested" / "sub" / "binary_blob.bin").write_bytes(
                bytes(range(256)) * 17
            )
            (prod_dir / "playlists.json").write_text('[{"Name":"お気に入り"}]', encoding="utf-8")
            (debug_dir / "ui_settings.json").write_text('{"Theme":0}', encoding="utf-8")
            (debug_dir / "cache" / "art.dat").write_bytes(b"\x89PNG\r\n\x1a\n\x00\x01\x02\xff")

            before_prod = _snapshot_tree(prod_dir)
            before_debug = _snapshot_tree(debug_dir)

            # Act 1: Setup
            rc_setup, res_setup, err_setup = _run_env_script(
                "-Action", "Setup",
                "-RunId", "20261216_120000",
                "-AppDataRoot", str(app_data),
                "-StateRoot", str(state_root),
                "-SkipProcessCheck",
                "-SkipLaunch",
            )
            self.assertEqual(rc_setup, 0, msg=f"Setup failed: {res_setup} {err_setup}")
            self.assertTrue(res_setup["ok"])
            self.assertTrue(Path(res_setup["lock_file"]).is_file())
            self.assertTrue(Path(res_setup["manifest_path"]).is_file())

            # Setup 直後はクリーンなテスト用初期設定のみが配置されていること
            self.assertFalse((prod_dir / "playlists.json").exists())
            self.assertFalse((prod_dir / "nested").exists())
            test_settings = json.loads((prod_dir / "settings.json").read_text(encoding="utf-8"))
            self.assertEqual(test_settings["Settings"]["DataDirectoryPath"], res_setup["test_data_dir"])
            self.assertEqual(test_settings["Settings"]["LogDirectoryPath"], res_setup["test_log_dir"])

            # テスト実行中のファイル汚染・削除・ゴミ追加をシミュレート
            (prod_dir / "garbage_during_test.tmp").write_bytes(b"polluted data")
            (debug_dir / "settings.json").write_text('{"corrupted": true}', encoding="utf-8")

            # Act 2: Teardown
            rc_td, res_td, err_td = _run_env_script(
                "-Action", "Teardown",
                "-AppDataRoot", str(app_data),
                "-StateRoot", str(state_root),
                "-SkipProcessCheck",
            )
            self.assertEqual(rc_td, 0, msg=f"Teardown failed: {res_td} {err_td}")
            self.assertTrue(res_td["ok"])
            self.assertTrue(res_td["lock_released"])
            self.assertFalse(Path(res_setup["lock_file"]).exists())

            # Assert: 復元後が Setup 前と 1 バイト・1 ディレクトリ単位で完全一致すること
            after_prod = _snapshot_tree(prod_dir)
            after_debug = _snapshot_tree(debug_dir)
            self.assertEqual(after_prod, before_prod)
            self.assertEqual(after_debug, before_debug)

    def test_元ディレクトリが未存在の場合にTeardown後にクリーンな未存在状態へ復元されること(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            tmp_path = Path(tmp)
            app_data = tmp_path / "AppData"
            app_data.mkdir(parents=True)
            state_root = tmp_path / "State"

            prod_dir = app_data / "AudioEffector"
            debug_dir = app_data / "AudioEffector_Debug"
            self.assertFalse(prod_dir.exists())
            self.assertFalse(debug_dir.exists())

            # Act
            rc_setup, res_setup, err_setup = _run_env_script(
                "-Action", "Setup",
                "-RunId", "20261216_120100",
                "-AppDataRoot", str(app_data),
                "-StateRoot", str(state_root),
                "-SkipProcessCheck",
                "-SkipLaunch",
            )
            self.assertEqual(rc_setup, 0, msg=f"{res_setup} {err_setup}")
            self.assertTrue(prod_dir.is_dir())
            self.assertTrue(debug_dir.is_dir())

            rc_td, res_td, err_td = _run_env_script(
                "-Action", "Teardown",
                "-AppDataRoot", str(app_data),
                "-StateRoot", str(state_root),
                "-SkipProcessCheck",
            )
            self.assertEqual(rc_td, 0, msg=f"{res_td} {err_td}")

            # Assert: 元の未存在状態へ完全に戻り、残留物がないこと
            self.assertFalse(prod_dir.exists())
            self.assertFalse(debug_dir.exists())

    def test_二重Setup実行時に既存バックアップを上書きせず非0終了で安全停止すること(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            tmp_path = Path(tmp)
            app_data = tmp_path / "AppData"
            state_root = tmp_path / "State"
            prod_dir = app_data / "AudioEffector"
            prod_dir.mkdir(parents=True)
            (prod_dir / "precious.dat").write_bytes(b"ORIGINAL_USER_DATA_12345")

            rc1, res1, err1 = _run_env_script(
                "-Action", "Setup",
                "-RunId", "20261216_120200",
                "-AppDataRoot", str(app_data),
                "-StateRoot", str(state_root),
                "-SkipProcessCheck",
                "-SkipLaunch",
            )
            self.assertEqual(rc1, 0, msg=f"{res1} {err1}")
            backup_dir_before = _snapshot_tree(Path(res1["backup_dir"]))
            backups_count_before = len(list((state_root / "backups").iterdir()))

            # Act: 二重 Setup
            rc2, res2, _ = _run_env_script(
                "-Action", "Setup",
                "-RunId", "20261216_120201",
                "-AppDataRoot", str(app_data),
                "-StateRoot", str(state_root),
                "-SkipProcessCheck",
                "-SkipLaunch",
            )

            # Assert
            self.assertNotEqual(rc2, 0)
            self.assertFalse(res2["ok"])
            self.assertEqual(res2.get("error_code"), "ALREADY_LOCKED")
            self.assertEqual(len(list((state_root / "backups").iterdir())), backups_count_before)
            self.assertEqual(_snapshot_tree(Path(res1["backup_dir"])), backup_dir_before)

            # Cleanup via Teardown で元データが傷つかず戻ること
            rc_td, _, _ = _run_env_script(
                "-Action", "Teardown",
                "-AppDataRoot", str(app_data),
                "-StateRoot", str(state_root),
                "-SkipProcessCheck",
            )
            self.assertEqual(rc_td, 0)
            self.assertEqual((prod_dir / "precious.dat").read_bytes(), b"ORIGINAL_USER_DATA_12345")

    def test_異常中断後にRestoreアクションでロック有無にかかわらず完全復旧できること(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            tmp_path = Path(tmp)
            app_data = tmp_path / "AppData"
            state_root = tmp_path / "State"
            prod_dir = app_data / "AudioEffector"
            prod_dir.mkdir(parents=True)
            (prod_dir / "library.json").write_text('{"tracks": [1, 2, 3]}', encoding="utf-8")
            before_snap = _snapshot_tree(prod_dir)

            rc_setup, res_setup, err_setup = _run_env_script(
                "-Action", "Setup",
                "-RunId", "20261216_120300",
                "-AppDataRoot", str(app_data),
                "-StateRoot", str(state_root),
                "-SkipProcessCheck",
                "-SkipLaunch",
            )
            self.assertEqual(rc_setup, 0, msg=f"{res_setup} {err_setup}")

            # 異常中断を想定し、ロックファイルを削除＆テスト用ディレクトリも破壊
            Path(res_setup["lock_file"]).unlink()
            (prod_dir / "crash_artifact.tmp").write_text("crashed", encoding="utf-8")

            # Act: ロックなし状態で Restore（最新バックアップから自動復旧）
            rc_res, res_res, err_res = _run_env_script(
                "-Action", "Restore",
                "-AppDataRoot", str(app_data),
                "-StateRoot", str(state_root),
                "-SkipProcessCheck",
            )

            # Assert
            self.assertEqual(rc_res, 0, msg=f"{res_res} {err_res}")
            self.assertTrue(res_res["ok"])
            self.assertEqual(_snapshot_tree(prod_dir), before_snap)

    def test_バックアップファイル改ざん時にRestoreが事前検証で停止し現行ディレクトリを破壊しないこと(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            tmp_path = Path(tmp)
            app_data = tmp_path / "AppData"
            state_root = tmp_path / "State"
            prod_dir = app_data / "AudioEffector"
            prod_dir.mkdir(parents=True)
            (prod_dir / "user.dat").write_bytes(b"SAFE_DATA")

            rc_setup, res_setup, _ = _run_env_script(
                "-Action", "Setup",
                "-RunId", "20261216_120400",
                "-AppDataRoot", str(app_data),
                "-StateRoot", str(state_root),
                "-SkipProcessCheck",
                "-SkipLaunch",
            )
            self.assertEqual(rc_setup, 0)

            # バックアップ側のファイルを改ざん
            backup_user_file = Path(res_setup["backup_dir"]) / "appdata" / "AudioEffector" / "user.dat"
            backup_user_file.write_bytes(b"TAMPERED!")
            sentinel_file = prod_dir / "current_state.txt"
            sentinel_file.write_text("do_not_delete", encoding="utf-8")

            # Act
            rc_res, res_res, _ = _run_env_script(
                "-Action", "Restore",
                "-AppDataRoot", str(app_data),
                "-StateRoot", str(state_root),
                "-SkipProcessCheck",
            )

            # Assert: 非 0 で停止し、事前検証段階で中止されたため現行ディレクトリは削除されていない
            self.assertNotEqual(rc_res, 0)
            self.assertFalse(res_res["ok"])
            self.assertTrue(sentinel_file.is_file())

    def test_TeardownでNLogのERROR_WARNおよびBindingErrorを回収してerrors_summaryを生成すること(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            tmp_path = Path(tmp)
            app_data = tmp_path / "AppData"
            state_root = tmp_path / "State"
            fake_exe_dir = tmp_path / "FakeBuild"
            fake_exe_dir.mkdir(parents=True)
            fake_exe = fake_exe_dir / "AudioEffector.exe"
            fake_exe.write_bytes(b"MZ")

            rc_setup, res_setup, err_setup = _run_env_script(
                "-Action", "Setup",
                "-RunId", "20261216_120500",
                "-AppDataRoot", str(app_data),
                "-StateRoot", str(state_root),
                "-ExePath", str(fake_exe),
                "-SkipProcessCheck",
                "-SkipLaunch",
            )
            self.assertEqual(rc_setup, 0, msg=f"{res_setup} {err_setup}")

            # テスト実行中に出力される各種ログを配置
            test_log_dir = Path(res_setup["test_log_dir"])
            (test_log_dir / "app.log").write_text(
                "\n".join(
                    [
                        "2026-12-16 12:05:01.0000 | INFO | AudioEffector.App | 起動完了",
                        "2026-12-16 12:05:02.0000 | WARN | AudioEffector.Audio | バッファ調整を実行",
                        "2026-12-16 12:05:03.0000 | ERROR | AudioEffector.Library | ファイル読込エラー",
                        "2026-12-16 12:05:04.0000 | FATAL | AudioEffector.App | 致命的例外",
                    ]
                )
                + "\n",
                encoding="utf-8",
            )
            (fake_exe_dir / "logs").mkdir(parents=True)
            (fake_exe_dir / "logs" / "app.log").write_text(
                "2026-12-16 12:05:00.1000 | WARN | AudioEffector.Boot | 初期警告\n",
                encoding="utf-8",
            )
            (fake_exe_dir / "binding_errors.log").write_text(
                "\n".join(
                    [
                        "=== DataBinding Error Trace Started: 2026-12-16 12:05:00 ===",
                        "[2026-12-16 12:05:05.123] [Error] BindingExpression path error: 'MissingProp' property not found",
                        "[2026-12-16 12:05:06.456] [Warning] Cannot find source for binding",
                        "=== DataBinding Error Trace Stopped: 2026-12-16 12:05:10 ===",
                    ]
                )
                + "\n",
                encoding="utf-8",
            )

            # Act
            rc_td, res_td, err_td = _run_env_script(
                "-Action", "Teardown",
                "-AppDataRoot", str(app_data),
                "-StateRoot", str(state_root),
                "-SkipProcessCheck",
            )

            # Assert
            self.assertEqual(rc_td, 0, msg=f"{res_td} {err_td}")
            log_summary = res_td["log_summary"]
            self.assertEqual(log_summary["nlog_error_count"], 2)
            self.assertEqual(log_summary["nlog_warn_count"], 2)
            self.assertEqual(log_summary["binding_error_count"], 2)

            summary_path = Path(log_summary["errors_summary_file"])
            self.assertTrue(summary_path.is_file())
            summary_text = summary_path.read_text(encoding="utf-8")
            self.assertIn("NLogErrorCount: 2", summary_text)
            self.assertIn("NLogWarnCount: 2", summary_text)
            self.assertIn("BindingErrorCount: 2", summary_text)
            self.assertIn("ファイル読込エラー", summary_text)
            self.assertIn("MissingProp", summary_text)
            self.assertNotIn("DataBinding Error Trace Started", summary_text)

    def test_GenerateFixturesでWAV_MP3_日本語ファイル名_0バイト破損_LRCが自動生成されること(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            state_root = Path(tmp) / "State"

            # Act
            rc, res, err = _run_env_script(
                "-Action", "GenerateFixtures",
                "-StateRoot", str(state_root),
                "-CleanFixtures",
            )

            # Assert
            self.assertEqual(rc, 0, msg=f"{res} {err}")
            self.assertTrue(res["ok"])
            fixtures_dir = Path(res["fixtures_dir"])
            self.assertTrue((fixtures_dir / "fixtures_manifest.json").is_file())

            # 1. 標準正弦波 WAV の検証
            wav_path = fixtures_dir / "Album_Alpha" / "01_Sine_440Hz.wav"
            self.assertTrue(wav_path.is_file())
            with wave.open(str(wav_path), "rb") as wf:
                self.assertEqual(wf.getnchannels(), 2)
                self.assertEqual(wf.getsampwidth(), 2)
                self.assertEqual(wf.getframerate(), 44100)
                self.assertGreater(wf.getnframes(), 0)

            # 2. 対応 LRC の検証
            lrc_path = fixtures_dir / "Album_Alpha" / "01_Sine_440Hz.lrc"
            self.assertTrue(lrc_path.is_file())
            self.assertIn("[00:00.00]", lrc_path.read_text(encoding="utf-8"))

            # 2b. 長尺正弦波 WAV (30 秒) および複数タイムタグ付き LRC の検証
            long_wav_path = fixtures_dir / "Album_Alpha" / "03_Long_Sine_660Hz_30s.wav"
            self.assertTrue(long_wav_path.is_file())
            with wave.open(str(long_wav_path), "rb") as wf:
                self.assertEqual(wf.getnchannels(), 2)
                self.assertEqual(wf.getsampwidth(), 2)
                self.assertEqual(wf.getframerate(), 44100)
                duration_sec = wf.getnframes() / wf.getframerate()
                self.assertGreaterEqual(duration_sec, 28.0)
                self.assertLessEqual(duration_sec, 32.0)
            long_lrc_path = fixtures_dir / "Album_Alpha" / "03_Long_Sine_660Hz_30s.lrc"
            self.assertTrue(long_lrc_path.is_file())
            long_lrc_text = long_lrc_path.read_text(encoding="utf-8")
            self.assertIn("[ti:Long Sine 660Hz 30s]", long_lrc_text)
            for ts in ("[00:00.50]", "[00:02.50]", "[00:05.00]", "[00:07.50]", "[00:15.00]", "[00:25.00]"):
                self.assertIn(ts, long_lrc_text)

            # 3. 日本語・特殊文字ファイル名 WAV & LRC
            jp_dir = fixtures_dir / "Album_Beta_日本語アルバム"
            jp_wav = jp_dir / "01_桜と風 (Live & Acoustic) [Test].wav"
            jp_lrc = jp_dir / "01_桜と風 (Live & Acoustic) [Test].lrc"
            self.assertTrue(jp_wav.is_file())
            self.assertTrue(jp_lrc.is_file())
            self.assertIn("桜舞うテストの朝", jp_lrc.read_text(encoding="utf-8"))

            # 4. 有効 ID3v2.3 ヘッダ付き MP3
            mp3_path = jp_dir / "02_Minimal_Mp3_Frame.mp3"
            self.assertTrue(mp3_path.is_file())
            mp3_bytes = mp3_path.read_bytes()
            self.assertTrue(mp3_bytes.startswith(b"ID3\x03\x00"))
            self.assertIn(b"\xff\xfb\x90\x00", mp3_bytes)

            # 5. タグ欠損 WAV および 0 バイト破損ファイル
            edge_dir = fixtures_dir / "Album_EdgeCases"
            no_tags_wav = edge_dir / "no_tags_track.wav"
            self.assertTrue(no_tags_wav.is_file())
            self.assertNotIn(b"LIST", no_tags_wav.read_bytes())
            self.assertEqual((edge_dir / "corrupted_zero_byte.wav").stat().st_size, 0)
            self.assertEqual((edge_dir / "corrupted_zero_byte.mp3").stat().st_size, 0)

    def test_Statusアクションがロック状態を正確に返すこと(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            tmp_path = Path(tmp)
            app_data = tmp_path / "AppData"
            state_root = tmp_path / "State"

            # Act 1: 初期状態（ロックなし）
            rc1, res1, _ = _run_env_script(
                "-Action", "Status",
                "-AppDataRoot", str(app_data),
                "-StateRoot", str(state_root),
            )
            self.assertEqual(rc1, 0)
            self.assertFalse(res1["locked"])

            # Setup 後はロックあり
            rc_setup, _, _ = _run_env_script(
                "-Action", "Setup",
                "-RunId", "20261216_120600",
                "-AppDataRoot", str(app_data),
                "-StateRoot", str(state_root),
                "-SkipProcessCheck",
                "-SkipLaunch",
            )
            self.assertEqual(rc_setup, 0)

            rc2, res2, _ = _run_env_script(
                "-Action", "Status",
                "-AppDataRoot", str(app_data),
                "-StateRoot", str(state_root),
            )
            self.assertEqual(rc2, 0)
            self.assertTrue(res2["locked"])
            self.assertFalse(res2["lock_corrupted"])
            self.assertEqual(res2["lock_data"]["run_id"], "20261216_120600")

    def test_破損ロックまたは空JSONロック残存時にStatusが安全応答しRestoreで完全復旧できること(self) -> None:
        # Arrange & Act & Assert: 不正 JSON / 0 バイト / プロパティ欠損空 JSON ({}) の全パターンを検証
        for label, corrupt_content, use_explicit_backup_dir in [
            ("broken_json", "{broken json", True),
            ("zero_byte", "", False),
            ("empty_object", "{}", False),
        ]:
            with self.subTest(pattern=label):
                with tempfile.TemporaryDirectory() as tmp:
                    tmp_path = Path(tmp)
                    app_data = tmp_path / "AppData"
                    state_root = tmp_path / "State"
                    prod_dir = app_data / "AudioEffector"
                    prod_dir.mkdir(parents=True)
                    (prod_dir / "user_state.json").write_text(f'{{"case":"{label}"}}', encoding="utf-8")
                    before_snap = _snapshot_tree(prod_dir)

                    rc_setup, res_setup, err_setup = _run_env_script(
                        "-Action", "Setup",
                        "-RunId", f"20261216_corrupt_{label}",
                        "-AppDataRoot", str(app_data),
                        "-StateRoot", str(state_root),
                        "-SkipProcessCheck",
                        "-SkipLaunch",
                    )
                    self.assertEqual(rc_setup, 0, msg=f"{res_setup} {err_setup}")

                    # ロックファイルを破損状態へ上書き & AppData も汚染
                    lock_path = Path(res_setup["lock_file"])
                    lock_path.write_text(corrupt_content, encoding="utf-8")
                    (prod_dir / "polluted.tmp").write_text("dirty", encoding="utf-8")

                    # Status がクラッシュせず応答すること
                    rc_status, res_status, err_status = _run_env_script(
                        "-Action", "Status",
                        "-AppDataRoot", str(app_data),
                        "-StateRoot", str(state_root),
                    )
                    self.assertEqual(rc_status, 0, msg=f"{res_status} {err_status}")
                    self.assertTrue(res_status["ok"])
                    self.assertTrue(res_status["locked"])
                    if label in ("broken_json", "zero_byte"):
                        self.assertTrue(res_status["lock_corrupted"])

                    # Restore で完全復旧しロックが解除されること
                    restore_args = [
                        "-Action", "Restore",
                        "-AppDataRoot", str(app_data),
                        "-StateRoot", str(state_root),
                        "-SkipProcessCheck",
                    ]
                    if use_explicit_backup_dir:
                        restore_args.extend(["-BackupDir", res_setup["backup_dir"]])

                    rc_res, res_res, err_res = _run_env_script(*restore_args)
                    self.assertEqual(rc_res, 0, msg=f"{res_res} {err_res}")
                    self.assertTrue(res_res["ok"])
                    self.assertTrue(res_res["lock_released"])
                    self.assertFalse(lock_path.exists())
                    self.assertEqual(_snapshot_tree(prod_dir), before_snap)

    def test_同一ビルドでの2回連続Runで過去Runのbinding_errorsとexe配下ログが次回errors_summaryへ混入しないこと(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            tmp_path = Path(tmp)
            app_data = tmp_path / "AppData"
            state_root = tmp_path / "State"
            fake_exe_dir = tmp_path / "SharedBuild"
            fake_exe_dir.mkdir(parents=True)
            fake_exe = fake_exe_dir / "AudioEffector.exe"
            fake_exe.write_bytes(b"MZ")

            # Run 1: Setup → exe_dir にエラーログ出力 → Teardown
            rc1_s, res1_s, err1_s = _run_env_script(
                "-Action", "Setup",
                "-RunId", "20261216_run1",
                "-AppDataRoot", str(app_data),
                "-StateRoot", str(state_root),
                "-ExePath", str(fake_exe),
                "-SkipProcessCheck",
                "-SkipLaunch",
            )
            self.assertEqual(rc1_s, 0, msg=f"{res1_s} {err1_s}")

            (fake_exe_dir / "binding_errors.log").write_text(
                "=== DataBinding Error Trace Started: 2026-12-16 12:10:00 ===\n"
                "[2026-12-16 12:10:01.000] [Error] Run1OldBindingError\n"
                "=== DataBinding Error Trace Stopped: 2026-12-16 12:10:02 ===\n",
                encoding="utf-8",
            )
            (fake_exe_dir / "logs").mkdir(parents=True)
            (fake_exe_dir / "logs" / "app.log").write_text(
                "2026-12-16 12:10:01.0000 | ERROR | AudioEffector.App | Run1OldNLogError\n",
                encoding="utf-8",
            )

            rc1_t, res1_t, err1_t = _run_env_script(
                "-Action", "Teardown",
                "-AppDataRoot", str(app_data),
                "-StateRoot", str(state_root),
                "-SkipProcessCheck",
            )
            self.assertEqual(rc1_t, 0, msg=f"{res1_t} {err1_t}")
            self.assertEqual(res1_t["log_summary"]["binding_error_count"], 1)
            self.assertEqual(res1_t["log_summary"]["nlog_error_count"], 1)
            self.assertFalse((fake_exe_dir / "binding_errors.log").exists())

            # 万が一 Setup 前に過去ログが残っていたケースも同時に検証
            (fake_exe_dir / "binding_errors.log").write_text(
                "[2026-12-16 12:10:50.000] [Error] StaleBeforeRun2\n",
                encoding="utf-8",
            )

            # Act: Run 2（エラーなしの正常実行）
            rc2_s, res2_s, err2_s = _run_env_script(
                "-Action", "Setup",
                "-RunId", "20261216_run2",
                "-AppDataRoot", str(app_data),
                "-StateRoot", str(state_root),
                "-ExePath", str(fake_exe),
                "-SkipProcessCheck",
                "-SkipLaunch",
            )
            self.assertEqual(rc2_s, 0, msg=f"{res2_s} {err2_s}")
            self.assertFalse((fake_exe_dir / "binding_errors.log").exists())

            rc2_t, res2_t, err2_t = _run_env_script(
                "-Action", "Teardown",
                "-AppDataRoot", str(app_data),
                "-StateRoot", str(state_root),
                "-SkipProcessCheck",
            )

            # Assert: Run 2 には過去 Run のエラーが一切混入していないこと
            self.assertEqual(rc2_t, 0, msg=f"{res2_t} {err2_t}")
            self.assertEqual(res2_t["log_summary"]["binding_error_count"], 0)
            self.assertEqual(res2_t["log_summary"]["nlog_error_count"], 0)
            summary2 = Path(res2_t["log_summary"]["errors_summary_file"]).read_text(encoding="utf-8")
            self.assertNotIn("Run1OldBindingError", summary2)
            self.assertNotIn("StaleBeforeRun2", summary2)
            self.assertNotIn("Run1OldNLogError", summary2)

    def test_RunIdに無効文字やパストラバーサルが含まれる場合Setupが拒否されること(self) -> None:
        # Arrange & Act & Assert
        with tempfile.TemporaryDirectory() as tmp:
            tmp_path = Path(tmp)
            app_data = tmp_path / "AppData"
            state_root = tmp_path / "State"
            for bad_id in ["../escape", "sub\\dir", "sub/dir", "bad:id", ".."]:
                with self.subTest(run_id=bad_id):
                    rc, res, _ = _run_env_script(
                        "-Action", "Setup",
                        "-RunId", bad_id,
                        "-AppDataRoot", str(app_data),
                        "-StateRoot", str(state_root),
                        "-SkipProcessCheck",
                        "-SkipLaunch",
                    )
                    self.assertNotEqual(rc, 0)
                    self.assertFalse(res["ok"])
                    self.assertEqual(res.get("error_code"), "INVALID_RUN_ID")

    def test_BuildConfigurationと異なる構成のexeしか存在しない場合フォールバック誤起動せずEXE_NOT_FOUNDになること(self) -> None:
        # Arrange: Debug ビルドの exe のみ配置された擬似リポジトリ
        with tempfile.TemporaryDirectory() as tmp:
            tmp_path = Path(tmp)
            fake_repo = tmp_path / "FakeRepo"
            debug_exe = fake_repo / ".agent_build" / "bin" / "AudioEffector" / "debug" / "AudioEffector.exe"
            debug_exe.parent.mkdir(parents=True)
            debug_exe.write_bytes(b"MZ")

            app_data = tmp_path / "AppData"
            state_root = tmp_path / "State"

            # Act: Release を指定して Setup（-SkipLaunch なし）
            rc, res, _ = _run_env_script(
                "-Action", "Setup",
                "-RunId", "20261216_release_check",
                "-RepoRoot", str(fake_repo),
                "-AppDataRoot", str(app_data),
                "-StateRoot", str(state_root),
                "-BuildConfiguration", "Release",
                "-SkipProcessCheck",
            )

            # Assert: debug exe にフォールバックせず EXE_NOT_FOUND で安全停止すること
            self.assertNotEqual(rc, 0)
            self.assertFalse(res["ok"])
            self.assertEqual(res.get("error_code"), "EXE_NOT_FOUND")

    def test_GenerateFixturesのCleanFixturesで読み取り専用ファイルが存在しても削除再生成できること(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            state_root = Path(tmp) / "State"
            rc_init, res_init, err_init = _run_env_script(
                "-Action", "GenerateFixtures",
                "-StateRoot", str(state_root),
                "-CleanFixtures",
            )
            self.assertEqual(rc_init, 0, msg=f"{res_init} {err_init}")
            fixtures_dir = Path(res_init["fixtures_dir"])
            ro_file = fixtures_dir / "Album_Alpha" / "readonly_sentinel.txt"
            ro_file.write_text("readonly", encoding="utf-8")
            os.chmod(ro_file, stat.S_IREAD)
            try:
                # Act
                rc_clean, res_clean, err_clean = _run_env_script(
                    "-Action", "GenerateFixtures",
                    "-StateRoot", str(state_root),
                    "-CleanFixtures",
                )

                # Assert
                self.assertEqual(rc_clean, 0, msg=f"{res_clean} {err_clean}")
                self.assertTrue(res_clean["ok"])
                self.assertFalse(ro_file.exists())
                self.assertTrue((fixtures_dir / "Album_Alpha" / "01_Sine_440Hz.wav").is_file())
            finally:
                if ro_file.exists():
                    os.chmod(ro_file, stat.S_IREAD | stat.S_IWRITE)

    def test_remove_tree_safelyが一時的なPermissionError時にリトライして削除成功すること(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            target = Path(tmp) / "fixtures_retry"
            target.mkdir()
            (target / "sample.wav").write_bytes(b"data")
            real_rmtree = fixture_gen.shutil.rmtree
            attempts = 0

            def flaky_rmtree(path: Path, **kwargs: Any) -> None:
                nonlocal attempts
                attempts += 1
                if attempts < 3:
                    raise PermissionError(5, "Access is denied", str(path))
                real_rmtree(path, **kwargs)

            # Act
            with mock.patch.object(fixture_gen.shutil, "rmtree", side_effect=flaky_rmtree), \
                 mock.patch.object(fixture_gen.time, "sleep"):
                fixture_gen._remove_tree_safely(target, max_attempts=5, retry_delay_sec=0.01)

            # Assert
            self.assertEqual(attempts, 3)
            self.assertFalse(target.exists())

    def test_remove_tree_safelyがリトライ上限超過時にPermissionErrorを送出すること(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            target = Path(tmp) / "fixtures_fail"
            target.mkdir()

            # Act & Assert
            with mock.patch.object(
                fixture_gen.shutil,
                "rmtree",
                side_effect=PermissionError(5, "Access is denied", str(target)),
            ), mock.patch.object(fixture_gen.time, "sleep"):
                with self.assertRaises(PermissionError) as ctx:
                    fixture_gen._remove_tree_safely(target, max_attempts=3, retry_delay_sec=0.01)

            self.assertIn("3 回試行", str(ctx.exception))

    def test_remove_tree_safelyが不正なmax_attemptsと非PermissionErrorのOSErrorを適切に送出すること(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            target = Path(tmp) / "fixtures_oserr"
            target.mkdir()

            # Act & Assert: max_attempts < 1
            with self.assertRaises(ValueError):
                fixture_gen._remove_tree_safely(target, max_attempts=0)

            # Act & Assert: PermissionError 以外の OSError は元型を維持して再送出
            with mock.patch.object(
                fixture_gen.shutil,
                "rmtree",
                side_effect=OSError(28, "No space left on device"),
            ), mock.patch.object(fixture_gen.time, "sleep"):
                with self.assertRaises(OSError) as ctx:
                    fixture_gen._remove_tree_safely(target, max_attempts=2, retry_delay_sec=0.01)

            self.assertIs(type(ctx.exception), OSError)

    def test_ReadLogLinesSharedが書き込みハンドル保持中のログを共有読込できること(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            log_path = Path(tmp) / "locked_app.log"
            log_path.write_text("", encoding="utf-8")
            escaped_script = str(ENV_SCRIPT).replace("'", "''")
            escaped_log = str(log_path).replace("'", "''")
            ps_code = (
                f"$tokens = $null; $errors = $null; "
                f"$ast = [System.Management.Automation.Language.Parser]::ParseFile('{escaped_script}', [ref]$tokens, [ref]$errors); "
                f"$fnDef = $ast.Find({{ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Read-LogLinesShared' }}, $true); "
                f"Invoke-Expression $fnDef.Extent.Text; "
                f"$writerStream = [System.IO.File]::Open('{escaped_log}', [System.IO.FileMode]::Open, [System.IO.FileAccess]::Write, ([System.IO.FileShare]::ReadWrite -bor [System.IO.FileShare]::Delete)); "
                f"$writer = New-Object System.IO.StreamWriter($writerStream, (New-Object System.Text.UTF8Encoding($false))); "
                f"try {{ "
                f"  $writer.WriteLine('2026-12-26 00:00:01.0000 | WARN | AudioEffector.Test | 共有読込テスト'); "
                f"  $writer.Flush(); "
                f"  $lines = Read-LogLinesShared -FilePath '{escaped_log}'; "
                f"  ConvertTo-Json -InputObject @($lines) -Compress "
                f"}} finally {{ $writer.Dispose() }}"
            )

            # Act
            assert _SHARED_PS_SESSION is not None
            proc = _SHARED_PS_SESSION.run_command(ps_code, cwd=REPO_ROOT)

            # Assert
            self.assertEqual(proc.returncode, 0, msg=f"stderr={proc.stderr} stdout={proc.stdout}")
            lines = json.loads(proc.stdout.strip())
            self.assertEqual(len(lines), 1)
            self.assertIn("共有読込テスト", lines[0])

    def test_Teardownで日付跨ぎローテーションやサブフォルダ配下の全NLogログが上書きなく回収集計されること(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            tmp_path = Path(tmp)
            app_data = tmp_path / "AppData"
            state_root = tmp_path / "State"
            fake_exe_dir = tmp_path / "FakeBuild"
            fake_exe_dir.mkdir(parents=True)
            fake_exe = fake_exe_dir / "AudioEffector.exe"
            fake_exe.write_bytes(b"MZ")

            rc_setup, res_setup, err_setup = _run_env_script(
                "-Action", "Setup",
                "-RunId", "20261225_235900",
                "-AppDataRoot", str(app_data),
                "-StateRoot", str(state_root),
                "-ExePath", str(fake_exe),
                "-SkipProcessCheck",
                "-SkipLaunch",
            )
            self.assertEqual(rc_setup, 0, msg=f"{res_setup} {err_setup}")

            # 日付跨ぎ・サブフォルダ・同名衝突を模擬
            test_log_dir = Path(res_setup["test_log_dir"])
            (test_log_dir / "app.log").write_text(
                "2026-12-26 00:01:00.0000 | INFO | AudioEffector.App | 日付跨ぎ後起動\n",
                encoding="utf-8",
            )
            (test_log_dir / "app.0.log").write_text(
                "2026-12-25 23:59:30.0000 | WARN | AudioEffector.Library | ローテーション警告\n",
                encoding="utf-8",
            )
            (test_log_dir / "archives").mkdir(parents=True)
            (test_log_dir / "archives" / "app.2026-12-25.log").write_text(
                "2026-12-25 23:59:50.0000 | ERROR | AudioEffector.Library | アーカイブエラー\n",
                encoding="utf-8",
            )
            # 既存コピーと衝突する可能性のある名前を事前に配置
            (test_log_dir / "nlog_collected_1_app.log").write_text(
                "2026-12-25 23:59:55.0000 | WARN | AudioEffector.PreExisting | 既存衝突回避確認\n",
                encoding="utf-8",
            )

            exe_logs = fake_exe_dir / "logs"
            (exe_logs / "archives").mkdir(parents=True)
            (exe_logs / "app.log").write_text(
                "2026-12-26 00:02:00.0000 | WARN | AudioEffector.Exe | exe配下警告\n",
                encoding="utf-8",
            )
            (exe_logs / "app.0.log").write_text(
                "2026-12-25 23:58:00.0000 | ERROR | AudioEffector.Exe | exeローテーションエラー\n",
                encoding="utf-8",
            )
            (exe_logs / "archives" / "app.log").write_text(
                "2026-12-25 23:57:00.0000 | WARN | AudioEffector.ExeArchive | exeアーカイブ警告\n",
                encoding="utf-8",
            )

            # Act
            rc_td, res_td, err_td = _run_env_script(
                "-Action", "Teardown",
                "-AppDataRoot", str(app_data),
                "-StateRoot", str(state_root),
                "-SkipProcessCheck",
            )

            # Assert: 全 7 ファイル分の ERROR 2 / WARN 4 が上書きなく集計・記録されること
            self.assertEqual(rc_td, 0, msg=f"{res_td} {err_td}")
            log_summary = res_td["log_summary"]
            self.assertEqual(len(log_summary["collected_files"]), 7)
            self.assertEqual(log_summary["nlog_error_count"], 2)
            self.assertEqual(log_summary["nlog_warn_count"], 4)
            self.assertEqual(log_summary["binding_error_count"], 0)

            summary_text = Path(log_summary["errors_summary_file"]).read_text(encoding="utf-8")
            self.assertIn("## Collected Log Files", summary_text)
            self.assertIn("archives/app.2026-12-25.log", summary_text)
            self.assertIn("既存衝突回避確認", summary_text)
            self.assertIn("ローテーション警告", summary_text)
            self.assertIn("アーカイブエラー", summary_text)
            self.assertIn("exe配下警告", summary_text)
            self.assertIn("exeローテーションエラー", summary_text)
            self.assertIn("exeアーカイブ警告", summary_text)
            # Teardown 後に exe 配下の再帰ログがクリアされていること
            self.assertEqual(list(exe_logs.rglob("*.log")), [])


if __name__ == "__main__":
    unittest.main()
