#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""tools/check_spec_sync.py および 設計/spec_map.json の単体テスト。"""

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

import check_spec_sync  # noqa: E402


class CheckSpecSyncUnitTests(unittest.TestCase):
    """check_spec_sync のパターン判定・解析ロジックの単体テスト。"""

    def test_matches_entry_exclude_patternsで一致ファイルを除外できる(self) -> None:
        # Arrange
        entry = {
            "id": "playback-test",
            "code_patterns": ["AudioEffector.Infrastructure/**/*Playback*"],
            "exclude_patterns": ["AudioEffector.Infrastructure/Ipc/**"],
        }

        # Act & Assert
        self.assertTrue(
            check_spec_sync.matches_entry(
                "AudioEffector.Infrastructure/Audio/NAudioPlaybackEngine.cs",
                entry,
            )
        )
        self.assertFalse(
            check_spec_sync.matches_entry(
                "AudioEffector.Infrastructure/Ipc/PlaybackIpcCommandHandler.cs",
                entry,
            )
        )

    def test_matches_entry_exclude_patterns未指定でも後方互換で動作する(self) -> None:
        # Arrange
        entry = {
            "id": "sidebar-test",
            "code_patterns": ["AudioEffector/Presentation/**/*Sidebar*"],
        }

        # Act & Assert
        self.assertTrue(
            check_spec_sync.matches_entry(
                "AudioEffector/Presentation/Views/SidebarControl.xaml",
                entry,
            )
        )
        self.assertFalse(
            check_spec_sync.matches_entry(
                "AudioEffector/Presentation/Views/MainWindow.xaml",
                entry,
            )
        )

    def test_matches_entry_patternsがNoneでも例外なく判定できる(self) -> None:
        # Arrange
        null_patterns_entry = {
            "id": "null-patterns",
            "code_patterns": None,
            "exclude_patterns": None,
        }
        null_excludes_entry = {
            "id": "null-excludes",
            "code_patterns": ["AudioEffector/Presentation/**/*Sidebar*"],
            "exclude_patterns": None,
        }

        # Act & Assert
        self.assertFalse(
            check_spec_sync.matches_entry(
                "AudioEffector/Presentation/Views/SidebarControl.xaml",
                null_patterns_entry,
            )
        )
        self.assertTrue(
            check_spec_sync.matches_entry(
                "AudioEffector/Presentation/Views/SidebarControl.xaml",
                null_excludes_entry,
            )
        )


class SpecMapRegressionTests(unittest.TestCase):
    """実 設計/spec_map.json に対する回帰テスト。"""

    @classmethod
    def setUpClass(cls) -> None:
        cls.spec_map = check_spec_sync.load_spec_map(check_spec_sync.SPEC_MAP_PATH)

    def test_spec_mapの全仕様書パスが実在すること(self) -> None:
        # Arrange & Act
        missing = check_spec_sync.validate_spec_map(self.spec_map)

        # Assert
        self.assertEqual(missing, [], f"存在しない仕様書パスがあります: {missing}")

    def test_IPCファイル変更時にmcp_serverのみマッチしWPF再生UI仕様書が誤検知されないこと(self) -> None:
        # Arrange
        changed_files = [
            "AudioEffector.Infrastructure/Ipc/PlaybackIpcCommandHandler.cs",
            "AudioEffector.Infrastructure/Ipc/AppIpcMessages.cs",
        ]

        # Act
        result = check_spec_sync.analyze_changes(changed_files, self.spec_map)
        matched_ids = [m["id"] for m in result["matched_entries"]]
        primary_specs = {item["spec"] for item in result["primary_missing"]}

        # Assert
        self.assertEqual(matched_ids, ["mcp-server"])
        self.assertEqual(
            primary_specs,
            {
                "設計/基本設計/機能仕様/11_MCPサーバー連携.md",
                "設計/詳細設計/機能別/11_MCPサーバー連携.md",
            },
        )
        self.assertNotIn("設計/基本設計/画面設計/再生操作/再生操作UI仕様書.md", primary_specs)
        self.assertNotIn(
            "設計/基本設計/画面設計/再生キュースライドパネル/再生キュースライドパネルUI仕様書.md",
            primary_specs,
        )

    def test_将来の機能別IPCハンドラ追加時もmcp_serverのみマッチすること(self) -> None:
        # Arrange
        changed_files = [
            "AudioEffector.Infrastructure/Ipc/PlaylistIpcCommandHandler.cs",
            "AudioEffector.Infrastructure/Ipc/EqualizerIpcCommandHandler.cs",
            "AudioEffector.Infrastructure/Ipc/LibraryIpcCommandHandler.cs",
            "AudioEffector.Infrastructure/Ipc/SettingsIpcCommandHandler.cs",
            "AudioEffector.Infrastructure/Ipc/RecentIpcCommandHandler.cs",
        ]

        # Act
        result = check_spec_sync.analyze_changes(changed_files, self.spec_map)
        matched_ids = [m["id"] for m in result["matched_entries"]]

        # Assert
        self.assertEqual(matched_ids, ["mcp-server"])
        self.assertEqual(result["unmapped_code_files"], [])

    def test_Application層のPlaylist変更時にWPF画面UI仕様書がPrimary必須とならずユースケースとアプリ層設計書がPrimary検知されること(self) -> None:
        # Arrange
        changed_files = [
            "AudioEffector.Application/ApplicationServices/PlaylistApplicationService.cs",
        ]

        # Act
        result = check_spec_sync.analyze_changes(changed_files, self.spec_map)
        matched_ids = [m["id"] for m in result["matched_entries"]]
        primary_specs = {item["spec"] for item in result["primary_missing"]}
        related_specs = {item["spec"] for item in result["related_missing"]}

        # Assert
        self.assertEqual(matched_ids, ["playlists-backend", "application-usecase-playlists"])
        self.assertEqual(
            primary_specs,
            {
                "設計/基本設計/ユースケース/03_プレイリスト管理.md",
                "設計/詳細設計/アーキテクチャ/アプリケーション層詳細設計書.md",
            },
        )
        self.assertEqual(result["unmapped_code_files"], [])
        self.assertNotIn("設計/基本設計/画面設計/プレイリスト一覧/プレイリスト一覧UI仕様書.md", primary_specs)
        self.assertIn("設計/基本設計/画面設計/プレイリスト一覧/プレイリスト一覧UI仕様書.md", related_specs)

    def test_Application層のAudioApplicationService変更時にWPF再生UI仕様書がPrimary必須とならずユースケースとアプリ層設計書がPrimary検知されること(self) -> None:
        # Arrange
        changed_files = [
            "AudioEffector.Application/ApplicationServices/AudioApplicationService.cs",
            "AudioEffector.Infrastructure/Audio/AudioService.cs",
        ]

        # Act
        result = check_spec_sync.analyze_changes(changed_files, self.spec_map)
        matched_ids = [m["id"] for m in result["matched_entries"]]
        primary_specs = {item["spec"] for item in result["primary_missing"]}
        related_specs = {item["spec"] for item in result["related_missing"]}

        # Assert
        self.assertEqual(matched_ids, ["playback-backend", "application-usecase-playback"])
        self.assertEqual(
            primary_specs,
            {
                "設計/基本設計/ユースケース/01_楽曲再生・再生制御.md",
                "設計/詳細設計/アーキテクチャ/アプリケーション層詳細設計書.md",
            },
        )
        self.assertEqual(result["unmapped_code_files"], [])
        self.assertNotIn("設計/基本設計/画面設計/再生操作/再生操作UI仕様書.md", primary_specs)
        self.assertIn("設計/基本設計/機能仕様/02_再生キュー.md", related_specs)
        self.assertIn("設計/基本設計/画面設計/再生操作/再生操作UI仕様書.md", related_specs)

    def test_Presentation層のUIやViewModel変更時は従来通りUI仕様書がPrimaryとして検知されること(self) -> None:
        # Arrange
        cases = [
            (
                "AudioEffector/Presentation/ViewModels/PlaylistViewModel.cs",
                "設計/基本設計/画面設計/プレイリスト一覧/プレイリスト一覧UI仕様書.md",
            ),
            (
                "AudioEffector/Presentation/Views/PlayQueueSidePanel.xaml",
                "設計/基本設計/画面設計/再生キュースライドパネル/再生キュースライドパネルUI仕様書.md",
            ),
            (
                "AudioEffector/Presentation/ViewModels/PlayerControlViewModel.cs",
                "設計/基本設計/画面設計/再生操作/再生操作UI仕様書.md",
            ),
            (
                "AudioEffector/Presentation/ViewModels/LibraryViewModel.cs",
                "設計/基本設計/画面設計/アルバム一覧/アルバム一覧UI仕様書.md",
            ),
            (
                "AudioEffector/Presentation/Views/MainWindow.xaml",
                "設計/基本設計/画面設計/全体レイアウト・ペイン構成/全体レイアウト・ペイン構成UI仕様書.md",
            ),
            (
                "AudioEffector/Presentation/ViewModels/EqualizerViewModel.cs",
                "設計/基本設計/画面設計/イコライザー/イコライザーUI仕様書.md",
            ),
            (
                "AudioEffector/Presentation/Views/SettingsDialog.xaml",
                "設計/基本設計/画面設計/設定/設定UI仕様書.md",
            ),
        ]

        # Act & Assert
        for code_file, expected_primary in cases:
            with self.subTest(code_file=code_file):
                result = check_spec_sync.analyze_changes([code_file], self.spec_map)
                primary_specs = {item["spec"] for item in result["primary_missing"]}
                self.assertIn(expected_primary, primary_specs)

    def test_全5テストプロジェクト配下のファイル変更がignore_patternsで除外されること(self) -> None:
        # Arrange
        changed_files = [
            "AudioEffector.Tests/Presentation/ViewModels/PlaylistViewModelTests.cs",
            "AudioEffector.Domain.Tests/Entities/UserPlaylistTests.cs",
            "AudioEffector.Application.Tests/ApplicationServices/PlaylistApplicationServiceTests.cs",
            "AudioEffector.Infrastructure.Tests/Ipc/PlaybackIpcCommandHandlerTests.cs",
            "AudioEffector.McpServer.Tests/Tools/PlaylistToolsTests.cs",
        ]

        # Act
        result = check_spec_sync.analyze_changes(changed_files, self.spec_map)

        # Assert
        self.assertEqual(result["code_files"], [])
        self.assertEqual(result["matched_entries"], [])
        self.assertEqual(result["primary_missing"], [])
        self.assertEqual(result["unmapped_code_files"], [])

    def test_MCPツールとIPC変更時にMCP仕様書を更新すればPrimary未更新が0件になること(self) -> None:
        # Arrange
        changed_files = [
            "AudioEffector.McpServer/Tools/PlaylistTools.cs",
            "AudioEffector.Infrastructure/Ipc/PlaybackIpcCommandHandler.cs",
            "AudioEffector.Application/ApplicationServices/PlaylistApplicationService.cs",
            "AudioEffector.McpServer.Tests/Tools/PlaylistToolsTests.cs",
            "設計/基本設計/機能仕様/11_MCPサーバー連携.md",
            "設計/詳細設計/機能別/11_MCPサーバー連携.md",
            "設計/基本設計/ユースケース/03_プレイリスト管理.md",
            "設計/詳細設計/アーキテクチャ/アプリケーション層詳細設計書.md",
        ]

        # Act
        result = check_spec_sync.analyze_changes(changed_files, self.spec_map)

        # Assert
        self.assertEqual(result["primary_missing"], [])
        primary_updated = {item["spec"] for item in result["primary_updated"]}
        self.assertEqual(
            primary_updated,
            {
                "設計/基本設計/機能仕様/11_MCPサーバー連携.md",
                "設計/詳細設計/機能別/11_MCPサーバー連携.md",
                "設計/基本設計/ユースケース/03_プレイリスト管理.md",
                "設計/詳細設計/アーキテクチャ/アプリケーション層詳細設計書.md",
            },
        )

    def test_機器転送UI変更時にdevice_transferのみ一致し機器ストレージ管理UI仕様書がPrimary誤検知されないこと(self) -> None:
        # Arrange
        cases = [
            ["AudioEffector/Presentation/ViewModels/DeviceBrowserViewModel.cs"],
            ["AudioEffector/Presentation/Views/DeviceSyncView.xaml"],
            [
                "AudioEffector/Presentation/ViewModels/DeviceBrowserViewModel.cs",
                "AudioEffector/Presentation/Views/DeviceSyncView.xaml",
            ],
        ]

        # Act & Assert
        for changed_files in cases:
            with self.subTest(changed_files=changed_files):
                result = check_spec_sync.analyze_changes(changed_files, self.spec_map)
                matched_ids = [m["id"] for m in result["matched_entries"]]
                primary_specs = {item["spec"] for item in result["primary_missing"]}
                related_specs = {item["spec"] for item in result["related_missing"]}

                self.assertEqual(matched_ids, ["device-transfer"])
                self.assertEqual(result["unmapped_code_files"], [])
                self.assertEqual(
                    primary_specs,
                    {
                        "設計/基本設計/画面設計/機器転送/機器転送UI仕様書.md",
                        "設計/基本設計/機能仕様/06_機器転送・同期.md",
                    },
                )
                self.assertNotIn(
                    "設計/基本設計/画面設計/機器ストレージ管理/機器ストレージ管理UI仕様書.md",
                    primary_specs,
                )
                self.assertIn(
                    "設計/基本設計/画面設計/機器ストレージ管理/機器ストレージ管理UI仕様書.md",
                    related_specs,
                )

    def test_機器ストレージ管理UI変更時にdevice_managerのみ一致し機器ストレージ管理UI仕様書がPrimary検知されること(self) -> None:
        # Arrange
        cases = [
            ["AudioEffector/Presentation/ViewModels/DeviceManagerViewModel.cs"],
            ["AudioEffector/Presentation/Views/DeviceManagerDialog.xaml"],
            [
                "AudioEffector/Presentation/ViewModels/DeviceManagerViewModel.cs",
                "AudioEffector/Presentation/Views/DeviceManagerDialog.xaml",
            ],
        ]

        # Act & Assert
        for changed_files in cases:
            with self.subTest(changed_files=changed_files):
                result = check_spec_sync.analyze_changes(changed_files, self.spec_map)
                matched_ids = [m["id"] for m in result["matched_entries"]]
                primary_specs = {item["spec"] for item in result["primary_missing"]}
                related_specs = {item["spec"] for item in result["related_missing"]}

                self.assertEqual(matched_ids, ["device-manager"])
                self.assertEqual(result["unmapped_code_files"], [])
                self.assertEqual(
                    primary_specs,
                    {
                        "設計/基本設計/画面設計/機器ストレージ管理/機器ストレージ管理UI仕様書.md",
                    },
                )
                self.assertNotIn("設計/基本設計/画面設計/機器転送/機器転送UI仕様書.md", primary_specs)
                self.assertNotIn("設計/基本設計/機能仕様/06_機器転送・同期.md", primary_specs)
                self.assertIn("設計/基本設計/画面設計/機器転送/機器転送UI仕様書.md", related_specs)
                self.assertIn("設計/基本設計/機能仕様/06_機器転送・同期.md", related_specs)

    def test_AutoEqのPresentation変更時にequalizerのみマッチしイコライザーUI仕様書がPrimary検知されること(self) -> None:
        # Arrange
        cases = [
            ["AudioEffector/Presentation/Views/AutoEqImportDialog.xaml"],
            ["AudioEffector/Presentation/Views/AutoEqImportDialog.xaml.cs"],
            [
                "AudioEffector/Presentation/Views/AutoEqImportDialog.xaml",
                "AudioEffector/Presentation/Views/AutoEqImportDialog.xaml.cs",
            ],
        ]

        # Act & Assert
        for changed_files in cases:
            with self.subTest(changed_files=changed_files):
                result = check_spec_sync.analyze_changes(changed_files, self.spec_map)
                matched_ids = [m["id"] for m in result["matched_entries"]]
                primary_specs = {item["spec"] for item in result["primary_missing"]}
                related_specs = {item["spec"] for item in result["related_missing"]}

                self.assertEqual(matched_ids, ["equalizer"])
                self.assertEqual(result["unmapped_code_files"], [])
                self.assertEqual(
                    primary_specs,
                    {"設計/基本設計/画面設計/イコライザー/イコライザーUI仕様書.md"},
                )
                self.assertIn("設計/基本設計/ユースケース/04_イコライザー・エフェクト.md", related_specs)
                self.assertIn(
                    "設計/基本設計/主要オブジェクト/05_エフェクトプリセット_EqualizerPreset.md",
                    related_specs,
                )

    def test_AutoEqのApplication変更時にequalizer_backendとusecaseがマッチし未登録とならないこと(self) -> None:
        # Arrange
        changed_files = [
            "AudioEffector.Application/ApplicationServices/AutoEqProfileParser.cs",
        ]

        # Act
        result = check_spec_sync.analyze_changes(changed_files, self.spec_map)
        matched_ids = [m["id"] for m in result["matched_entries"]]
        primary_specs = {item["spec"] for item in result["primary_missing"]}
        related_specs = {item["spec"] for item in result["related_missing"]}

        # Assert
        self.assertEqual(matched_ids, ["equalizer-backend", "application-usecase-equalizer"])
        self.assertEqual(
            primary_specs,
            {
                "設計/基本設計/ユースケース/04_イコライザー・エフェクト.md",
                "設計/詳細設計/アーキテクチャ/アプリケーション層詳細設計書.md",
            },
        )
        self.assertEqual(result["unmapped_code_files"], [])
        self.assertNotIn("設計/基本設計/画面設計/イコライザー/イコライザーUI仕様書.md", primary_specs)
        self.assertIn("設計/基本設計/画面設計/イコライザー/イコライザーUI仕様書.md", related_specs)
        self.assertIn(
            "設計/基本設計/主要オブジェクト/05_エフェクトプリセット_EqualizerPreset.md",
            related_specs,
        )

    def test_OutputDeviceMonitor変更時に未登録とならず該当仕様書へマッピングされること(self) -> None:
        # Arrange
        app_interface = ["AudioEffector.Application/Common/IAudioOutputDeviceMonitor.cs"]
        infra_impl = ["AudioEffector.Infrastructure/Audio/WasapiOutputDeviceMonitor.cs"]
        all_targets = [
            "AudioEffector/Presentation/Views/AutoEqImportDialog.xaml",
            "AudioEffector/Presentation/Views/AutoEqImportDialog.xaml.cs",
            "AudioEffector.Application/ApplicationServices/AutoEqProfileParser.cs",
            "AudioEffector.Application/Common/IAudioOutputDeviceMonitor.cs",
            "AudioEffector.Infrastructure/Audio/WasapiOutputDeviceMonitor.cs",
        ]

        # Act
        res_app = check_spec_sync.analyze_changes(app_interface, self.spec_map)
        res_infra = check_spec_sync.analyze_changes(infra_impl, self.spec_map)
        res_all = check_spec_sync.analyze_changes(all_targets, self.spec_map)

        # Assert (Application 層インターフェース)
        app_matched_ids = [m["id"] for m in res_app["matched_entries"]]
        app_primary = {item["spec"] for item in res_app["primary_missing"]}
        app_related = {item["spec"] for item in res_app["related_missing"]}
        self.assertEqual(res_app["unmapped_code_files"], [])
        self.assertIn("output-device-monitor", app_matched_ids)
        self.assertIn("設計/詳細設計/アーキテクチャ/アーキテクチャ全体設計書.md", app_primary)
        self.assertIn("設計/詳細設計/アーキテクチャ/インフラストラクチャ層詳細設計書.md", app_related)
        self.assertIn("設計/詳細設計/アーキテクチャ/アプリケーション層詳細設計書.md", app_related)
        self.assertIn("設計/基本設計/ユースケース/04_イコライザー・エフェクト.md", app_related)

        # Assert (Infrastructure 層実装)
        infra_matched_ids = [m["id"] for m in res_infra["matched_entries"]]
        infra_primary = {item["spec"] for item in res_infra["primary_missing"]}
        infra_related = {item["spec"] for item in res_infra["related_missing"]}
        self.assertEqual(res_infra["unmapped_code_files"], [])
        self.assertEqual(infra_matched_ids, ["output-device-monitor"])
        self.assertEqual(infra_primary, set())
        self.assertIn("設計/詳細設計/アーキテクチャ/インフラストラクチャ層詳細設計書.md", infra_related)
        self.assertIn("設計/詳細設計/アーキテクチャ/アーキテクチャ全体設計書.md", infra_related)
        self.assertIn("設計/基本設計/ユースケース/04_イコライザー・エフェクト.md", infra_related)

        # Assert (全 5 ファイル一括指定)
        self.assertEqual(res_all["unmapped_code_files"], [])
        all_matched_ids = {m["id"] for m in res_all["matched_entries"]}
        self.assertTrue(
            {"equalizer", "equalizer-backend", "output-device-monitor"}.issubset(all_matched_ids)
        )

    def test_既存主要エンティティ変更時に対応する主要オブジェクト仕様書とドメイン層詳細設計書がPrimary検知されること(self) -> None:
        # Arrange
        cases = [
            (
                "AudioEffector.Domain/Entities/Track.cs",
                "設計/基本設計/主要オブジェクト/01_楽曲_Track.md",
                "設計/基本設計/画面設計/アルバム一覧/アルバム一覧UI仕様書.md",
            ),
            (
                "AudioEffector.Domain/Entities/Album.cs",
                "設計/基本設計/主要オブジェクト/02_アルバム_Album.md",
                "設計/基本設計/画面設計/アルバム一覧/アルバム一覧UI仕様書.md",
            ),
            (
                "AudioEffector.Domain/Entities/UserPlaylist.cs",
                "設計/基本設計/主要オブジェクト/03_プレイリスト_UserPlaylist.md",
                "設計/基本設計/画面設計/プレイリスト一覧/プレイリスト一覧UI仕様書.md",
            ),
            (
                "AudioEffector.Domain/Entities/EqualizerPreset.cs",
                "設計/基本設計/主要オブジェクト/05_エフェクトプリセット_EqualizerPreset.md",
                "設計/基本設計/画面設計/イコライザー/イコライザーUI仕様書.md",
            ),
            (
                "AudioEffector.Domain/Entities/DataTransfer/DeviceAlbum.cs",
                "設計/基本設計/主要オブジェクト/06_接続機器_Device.md",
                "設計/基本設計/画面設計/機器転送/機器転送UI仕様書.md",
            ),
            (
                "AudioEffector.Domain/Entities/DataTransfer/DeviceTrack.cs",
                "設計/基本設計/主要オブジェクト/06_接続機器_Device.md",
                "設計/基本設計/画面設計/機器転送/機器転送UI仕様書.md",
            ),
        ]

        # Act & Assert
        for code_file, expected_object_spec, excluded_ui_spec in cases:
            with self.subTest(code_file=code_file):
                result = check_spec_sync.analyze_changes([code_file], self.spec_map)
                primary_specs = {item["spec"] for item in result["primary_missing"]}
                self.assertEqual(result["unmapped_code_files"], [])
                self.assertIn(expected_object_spec, primary_specs)
                self.assertIn("設計/詳細設計/アーキテクチャ/ドメイン層詳細設計書.md", primary_specs)
                self.assertNotIn("設計/基本設計/主要オブジェクト/index.md", primary_specs)
                self.assertNotIn(excluded_ui_spec, primary_specs)

    def test_Domain_Entities配下へ未登録の新規エンティティ追加時に主要オブジェクトindexとドメイン層詳細設計書がPrimary検知されること(self) -> None:
        # Arrange
        cases = [
            "AudioEffector.Domain/Entities/NewDomainEntity.cs",
            "AudioEffector.Domain/Entities/SubDomain/NewSubEntity.cs",
        ]

        # Act & Assert
        for code_file in cases:
            with self.subTest(code_file=code_file):
                result = check_spec_sync.analyze_changes([code_file], self.spec_map)
                matched_ids = [m["id"] for m in result["matched_entries"]]
                primary_specs = {item["spec"] for item in result["primary_missing"]}
                self.assertEqual(result["unmapped_code_files"], [])
                self.assertIn("domain-entities-catchall", matched_ids)
                self.assertEqual(
                    primary_specs,
                    {
                        "設計/基本設計/主要オブジェクト/index.md",
                        "設計/詳細設計/アーキテクチャ/ドメイン層詳細設計書.md",
                    },
                )

    def test_ApplicationServices配下の既存サービスおよび新規サービスとDTO追加時にユースケース仕様書とアプリケーション層詳細設計書がPrimary検知されること(self) -> None:
        # Arrange (既存 6 領域のサービス・入出力 DTO)
        existing_cases = [
            (
                "AudioEffector.Application/ApplicationServices/AudioApplicationService.cs",
                "設計/基本設計/ユースケース/01_楽曲再生・再生制御.md",
                "設計/基本設計/画面設計/再生操作/再生操作UI仕様書.md",
            ),
            (
                "AudioEffector.Application/ApplicationServices/NextTrackResult.cs",
                "設計/基本設計/ユースケース/01_楽曲再生・再生制御.md",
                "設計/基本設計/画面設計/再生操作/再生操作UI仕様書.md",
            ),
            (
                "AudioEffector.Application/ApplicationServices/LibraryApplicationService.cs",
                "設計/基本設計/ユースケース/02_楽曲ライブラリ管理.md",
                "設計/基本設計/画面設計/アルバム一覧/アルバム一覧UI仕様書.md",
            ),
            (
                "AudioEffector.Application/ApplicationServices/TrackSearchQuery.cs",
                "設計/基本設計/ユースケース/02_楽曲ライブラリ管理.md",
                "設計/基本設計/画面設計/アルバム一覧/アルバム一覧UI仕様書.md",
            ),
            (
                "AudioEffector.Application/ApplicationServices/PlaylistApplicationService.cs",
                "設計/基本設計/ユースケース/03_プレイリスト管理.md",
                "設計/基本設計/画面設計/プレイリスト一覧/プレイリスト一覧UI仕様書.md",
            ),
            (
                "AudioEffector.Application/ApplicationServices/EqualizerApplicationService.cs",
                "設計/基本設計/ユースケース/04_イコライザー・エフェクト.md",
                "設計/基本設計/画面設計/イコライザー/イコライザーUI仕様書.md",
            ),
            (
                "AudioEffector.Application/ApplicationServices/DataTransferApplicationService.cs",
                "設計/基本設計/ユースケース/05_機器転送・同期.md",
                "設計/基本設計/画面設計/機器転送/機器転送UI仕様書.md",
            ),
            (
                "AudioEffector.Application/ApplicationServices/SettingsApplicationService.cs",
                "設計/基本設計/ユースケース/06_設定・カスタマイズ.md",
                "設計/基本設計/画面設計/設定/設定UI仕様書.md",
            ),
        ]

        # Act & Assert (既存 6 領域)
        for code_file, expected_usecase_spec, excluded_ui_spec in existing_cases:
            with self.subTest(code_file=code_file):
                result = check_spec_sync.analyze_changes([code_file], self.spec_map)
                primary_specs = {item["spec"] for item in result["primary_missing"]}
                self.assertEqual(result["unmapped_code_files"], [])
                self.assertIn(expected_usecase_spec, primary_specs)
                self.assertIn(
                    "設計/詳細設計/アーキテクチャ/アプリケーション層詳細設計書.md",
                    primary_specs,
                )
                self.assertNotIn("設計/基本設計/ユースケース/index.md", primary_specs)
                self.assertNotIn(excluded_ui_spec, primary_specs)

        # Arrange (未登録の新規 ApplicationService / 入出力 DTO)
        new_cases = [
            "AudioEffector.Application/ApplicationServices/PodcastApplicationService.cs",
            "AudioEffector.Application/ApplicationServices/PodcastSearchQuery.cs",
            "AudioEffector.Application/ApplicationServices/PodcastSearchResult.cs",
        ]

        # Act & Assert (新規領域)
        for code_file in new_cases:
            with self.subTest(code_file=code_file):
                result = check_spec_sync.analyze_changes([code_file], self.spec_map)
                matched_ids = [m["id"] for m in result["matched_entries"]]
                primary_specs = {item["spec"] for item in result["primary_missing"]}
                self.assertEqual(result["unmapped_code_files"], [])
                self.assertIn("application-usecase-catchall", matched_ids)
                self.assertEqual(
                    primary_specs,
                    {
                        "設計/基本設計/ユースケース/index.md",
                        "設計/詳細設計/アーキテクチャ/アプリケーション層詳細設計書.md",
                    },
                )

    def test_Infrastructure_Repository変更時にインフラストラクチャ層詳細設計書とデータモデル永続化設計書がPrimary検知されUI仕様書が誤検知されないこと(self) -> None:
        # Arrange
        cases = [
            "AudioEffector.Infrastructure/Repository/JsonTrackRepository.cs",
            "AudioEffector.Infrastructure/Repository/JsonNewFeatureRepository.cs",
        ]

        # Act & Assert
        for code_file in cases:
            with self.subTest(code_file=code_file):
                result = check_spec_sync.analyze_changes([code_file], self.spec_map)
                matched_ids = [m["id"] for m in result["matched_entries"]]
                primary_specs = {item["spec"] for item in result["primary_missing"]}
                self.assertEqual(result["unmapped_code_files"], [])
                self.assertIn("infrastructure-repository", matched_ids)
                self.assertEqual(
                    primary_specs,
                    {
                        "設計/詳細設計/アーキテクチャ/インフラストラクチャ層詳細設計書.md",
                        "設計/詳細設計/アーキテクチャ/データモデル・永続化設計書.md",
                    },
                )

    def test_Lyricsバックエンド変更時に歌詞表示UI仕様書がPrimary誤検知されないこと(self) -> None:
        # Arrange
        changed_files = [
            "AudioEffector.Application/ApplicationServices/LyricsApplicationService.cs",
            "AudioEffector.Infrastructure/Lyrics/LrcParser.cs",
        ]

        # Act
        result = check_spec_sync.analyze_changes(changed_files, self.spec_map)
        primary_specs = {item["spec"] for item in result["primary_missing"]}
        related_specs = {item["spec"] for item in result["related_missing"]}

        # Assert
        self.assertEqual(result["unmapped_code_files"], [])
        self.assertNotIn("設計/基本設計/画面設計/歌詞表示/歌詞表示UI仕様書.md", primary_specs)
        self.assertIn("設計/基本設計/画面設計/歌詞表示/歌詞表示UI仕様書.md", related_specs)
        self.assertIn("設計/基本設計/機能仕様/07_歌詞表示・LRC自動生成.md", primary_specs)
        self.assertIn("設計/基本設計/ユースケース/07_歌詞表示・LRC自動生成.md", primary_specs)
        self.assertIn("設計/詳細設計/アーキテクチャ/アプリケーション層詳細設計書.md", primary_specs)

    def test_実リポジトリの設計およびagents配下にMarkdown相対リンク切れが0件であること(self) -> None:
        # Arrange & Act
        broken = check_spec_sync.validate_markdown_links()

        # Assert
        self.assertEqual(broken, [], f"Markdown 相対リンク切れが検出されました: {broken}")

    def test_実リポジトリの設計toc_ymlが実在しhref不備と重複が0件であること(self) -> None:
        # Arrange & Act
        result = check_spec_sync.validate_toc_yml()

        # Assert
        self.assertTrue(result["exists"], "設計/toc.yml が存在しません。")
        self.assertGreater(result["checked_count"], 0, "設計/toc.yml の href が 0 件です。")
        self.assertEqual(result["missing_hrefs"], [], f"設計/toc.yml に不正・不存在 href があります: {result['missing_hrefs']}")
        self.assertEqual(result["duplicate_hrefs"], [], f"設計/toc.yml に重複 href があります: {result['duplicate_hrefs']}")

    def test_実リポジトリのルートREADMEにMarkdown相対リンク切れが0件であること(self) -> None:
        # Arrange & Act
        broken = check_spec_sync.validate_markdown_links(target_dirs=["README.md"])

        # Assert
        self.assertEqual(broken, [], f"ルート README.md に相対リンク切れが検出されました: {broken}")

    def test_実リポジトリのルートAGENTS_mdにMarkdown相対リンク切れが0件であること(self) -> None:
        # Arrange & Act
        broken = check_spec_sync.validate_markdown_links(target_dirs=["AGENTS.md"])

        # Assert
        self.assertEqual(broken, [], f"ルート AGENTS.md に相対リンク切れが検出されました: {broken}")

    def test_実リポジトリの設計配下から設計外への相対リンクが0件であること(self) -> None:
        # Arrange & Act
        outside = check_spec_sync.validate_outside_spec_links()

        # Assert
        self.assertEqual(
            outside,
            [],
            f"設計/ 配下から 設計/ 外への相対リンク（DocFX 警告要因）が検出されました: {outside}",
        )

    def test_設計原典と原典ドラフトがspec_mapの自動更新義務対象外であること(self) -> None:
        # Arrange & Act: ignore_patterns と mappings の登録状態を確認
        ignore_patterns = self.spec_map.get("ignore_patterns", [])
        self.assertIn("設計/原典/**", ignore_patterns)
        self.assertIn("設計/原典_draft/**", ignore_patterns)

        for entry in self.spec_map.get("mappings", []):
            for key in ("primary_specs", "related_specs"):
                for spec in entry.get(key, []):
                    self.assertFalse(
                        check_spec_sync.is_canon_sync_excluded(spec),
                        msg=f"spec_map.json の {entry.get('id')}.{key} に原典/ドラフトが登録されています: {spec}",
                    )

        # Act: 原典・ドラフトの変更ファイルは同期対象コードにも updated_specs にもならないこと
        result = check_spec_sync.analyze_changes(
            [
                "設計/原典/共通/00_プロジェクト憲法.md",
                "設計/原典_draft/機能要件/draft_sample.md",
            ],
            self.spec_map,
        )

        # Assert
        self.assertEqual(result["code_files"], [])
        self.assertEqual(result["updated_specs"], [])
        self.assertEqual(result["primary_missing"], [])
        self.assertEqual(result["unmapped_code_files"], [])

        # 防御チェック: 仮にマッピングへ原典パスが含まれていても Primary 必須として出力されないこと
        synthetic_map = {
            "ignore_patterns": ["設計/原典/**", "設計/原典_draft/**"],
            "mappings": [
                {
                    "id": "synthetic",
                    "name": "テスト",
                    "code_patterns": ["src/**"],
                    "primary_specs": [
                        "設計/原典/共通/00_プロジェクト憲法.md",
                        "設計/原典_draft/sample.md",
                        "設計/基本設計/機能仕様/サンプル.md",
                    ],
                    "related_specs": [],
                }
            ],
        }
        syn_result = check_spec_sync.analyze_changes(["src/Sample.cs"], synthetic_map)
        self.assertEqual(
            [item["spec"] for item in syn_result["primary_missing"]],
            ["設計/基本設計/機能仕様/サンプル.md"],
        )

    def test_Breadcrumb関連ファイル変更時にmain_layout_navigationへマッチし未登録とならないこと(self) -> None:
        # Arrange
        changed_files = [
            "AudioEffector/Presentation/Views/BreadcrumbBarView.xaml",
            "AudioEffector/Presentation/ViewModels/BreadcrumbBarViewModel.cs",
        ]

        # Act
        result = check_spec_sync.analyze_changes(changed_files, self.spec_map)
        matched_ids = [m["id"] for m in result["matched_entries"]]
        primary_specs = {item["spec"] for item in result["primary_missing"]}

        # Assert
        self.assertEqual(result["unmapped_code_files"], [])
        self.assertEqual(matched_ids, ["main-layout-navigation"])
        self.assertEqual(
            primary_specs,
            {
                "設計/基本設計/画面設計/全体レイアウト・ペイン構成/全体レイアウト・ペイン構成UI仕様書.md",
                "設計/基本設計/画面設計/画面遷移・ナビゲーション設計書.md",
                "設計/基本設計/画面設計/インタラクション設計書.md",
            },
        )


class MarkdownLinkValidationTests(unittest.TestCase):
    """Markdown 相対リンク切れ検証ロジックおよび CLI オプションの単体テスト。"""

    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory(prefix="ae_spec_links_")
        self.root = Path(self._tmp.name)

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def _write(self, rel_path: str, content: str) -> Path:
        path = self.root / rel_path
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(content, encoding="utf-8")
        return path

    def test_正常な相対リンクとアンカーやタイトル付きリンクが誤検知されないこと(self) -> None:
        # Arrange
        self._write("設計/概要.md", "# 概要\n")
        self._write("設計/詳細設計/共通.md", "# 共通\n")
        self._write("設計/詳細設計/日本語ファイル.md", "# 日本語\n")
        self._write("設計/詳細設計/assets/img.png", "dummy")
        self._write(
            "設計/詳細設計/非機能設計/路線A.md",
            "\n".join([
                "# 路線 A",
                "- [同階層](./路線A.md)",
                "- [親階層](../共通.md)",
                "- [2階層上](../../概要.md)",
                "- [アンカー付き](../共通.md#セクション1)",
                '- [タイトル付き](../共通.md "共通仕様")',
                "- [ディレクトリ参照](../assets/)",
                "- ![画像](../assets/img.png)",
                "- [`コード付き`](../共通.md)",
                "- [URLエンコード](../%E6%97%A5%E6%9C%AC%E8%AA%9E%E3%83%95%E3%82%A1%E3%82%A4%E3%83%AB.md)",
            ]) + "\n",
        )

        # Act
        broken = check_spec_sync.validate_markdown_links(repo_root=self.root)

        # Assert
        self.assertEqual(broken, [])

    def test_外部URLとアンカーのみとコードブロックおよびプレースホルダーが除外されること(self) -> None:
        # Arrange
        self._write(
            ".agents/skills/sample/SKILL.md",
            "\n".join([
                "# Sample Skill",
                "- [HTTP](http://example.com/missing.md)",
                "- [HTTPS](https://example.com/missing.md)",
                "- [Mail](mailto:test@example.com)",
                "- [File](file:///C:/nonexistent/file.md)",
                "- [Anchor](#overview)",
                "- [Placeholder1](../機能仕様/<機能名>.md)",
                "- [Placeholder2](<画面名>)",
                "- [Placeholder3](../issues/<Issue番号>.md)",
                "- インラインコード `[壊れ1](../missing_inline1.md)` と ``[壊れ2](../missing_inline2.md)``",
                "```markdown",
                "[フェンス内1](../missing_fence1.md)",
                "```",
                "````markdown",
                "```",
                "[ネストフェンス内](../missing_nested_fence.md)",
                "```",
                "````",
                "~~~",
                "[チルダフェンス内](../missing_tilde.md)",
                "~~~",
            ]) + "\n",
        )

        # Act
        broken = check_spec_sync.validate_markdown_links(repo_root=self.root)

        # Assert
        self.assertEqual(broken, [])

    def test_リンク切れのファイルパスと行番号とリンク先が正確に検知されること(self) -> None:
        # Arrange
        self._write("設計/既存.md", "# 既存\n")
        self._write(
            "設計/詳細設計/壊れテスト.md",
            "\n".join([
                "# テスト",
                "[正常](../既存.md)",
                "[壊れ1](../存在しない.md)",
                "[壊れ2](../存在しない2.md#section)",
                "![壊れ画像](./missing.png)",
            ]) + "\n",
        )

        # Act
        broken = check_spec_sync.validate_markdown_links(repo_root=self.root)

        # Assert
        self.assertEqual(len(broken), 3)
        self.assertEqual(broken[0]["source_file"], "設計/詳細設計/壊れテスト.md")
        self.assertEqual(broken[0]["line"], 3)
        self.assertEqual(broken[0]["target"], "../存在しない.md")
        self.assertEqual(broken[0]["resolved_path"], "設計/存在しない.md")

        self.assertEqual(broken[1]["source_file"], "設計/詳細設計/壊れテスト.md")
        self.assertEqual(broken[1]["line"], 4)
        self.assertEqual(broken[1]["target"], "../存在しない2.md#section")
        self.assertEqual(broken[1]["resolved_path"], "設計/存在しない2.md")

        self.assertEqual(broken[2]["source_file"], "設計/詳細設計/壊れテスト.md")
        self.assertEqual(broken[2]["line"], 5)
        self.assertEqual(broken[2]["target"], "./missing.png")
        self.assertEqual(broken[2]["resolved_path"], "設計/詳細設計/missing.png")

    def test_CLIのvalidateとcheck_linksオプションが正常時exit0およびリンク切れ時exit1とJSON出力を返すこと(self) -> None:
        # Arrange
        self._write("設計/既存.md", "# 既存\n")
        self._write(
            "設計/spec_map.json",
            json.dumps(
                {
                    "mappings": [
                        {
                            "id": "sample",
                            "code_patterns": ["src/**"],
                            "primary_specs": ["設計/既存.md"],
                            "related_specs": [],
                        }
                    ]
                },
                ensure_ascii=False,
            ),
        )
        self._write(".agents/rules/sample.md", "[OK](../../設計/既存.md)\n")
        script_path = TOOLS_DIR / "check_spec_sync.py"

        # Act (正常ケース)
        res_ok_val = subprocess.run(
            [sys.executable, "-B", str(script_path), "--repo-root", str(self.root), "--validate", "--json"],
            capture_output=True,
            text=True,
            encoding="utf-8",
            check=False,
        )
        res_ok_links = subprocess.run(
            [sys.executable, "-B", str(script_path), "--repo-root", str(self.root), "--check-links", "--json"],
            capture_output=True,
            text=True,
            encoding="utf-8",
            check=False,
        )

        # Assert (正常ケース)
        self.assertEqual(res_ok_val.returncode, 0, msg=res_ok_val.stdout + res_ok_val.stderr)
        ok_val_json = json.loads(res_ok_val.stdout)
        self.assertTrue(ok_val_json["valid"])
        self.assertEqual(ok_val_json["missing_specs"], [])
        self.assertEqual(ok_val_json["broken_link_count"], 0)
        self.assertEqual(ok_val_json["broken_links"], [])

        self.assertEqual(res_ok_links.returncode, 0, msg=res_ok_links.stdout + res_ok_links.stderr)
        ok_links_json = json.loads(res_ok_links.stdout)
        self.assertTrue(ok_links_json["valid"])
        self.assertEqual(ok_links_json["broken_link_count"], 0)

        # Arrange (リンク切れ追加)
        self._write("設計/壊れ.md", "# タイトル\n[壊れ](./不存在.md)\n")

        # Act (異常ケース)
        res_ng_val = subprocess.run(
            [sys.executable, "-B", str(script_path), "--repo-root", str(self.root), "--validate", "--json"],
            capture_output=True,
            text=True,
            encoding="utf-8",
            check=False,
        )
        res_ng_links = subprocess.run(
            [sys.executable, "-B", str(script_path), "--repo-root", str(self.root), "--check-links", "--json"],
            capture_output=True,
            text=True,
            encoding="utf-8",
            check=False,
        )

        # Assert (異常ケース)
        self.assertEqual(res_ng_val.returncode, 1, msg=res_ng_val.stdout + res_ng_val.stderr)
        ng_val_json = json.loads(res_ng_val.stdout)
        self.assertFalse(ng_val_json["valid"])
        self.assertEqual(ng_val_json["missing_specs"], [])
        self.assertEqual(ng_val_json["broken_link_count"], 1)
        self.assertEqual(ng_val_json["broken_links"][0]["source_file"], "設計/壊れ.md")
        self.assertEqual(ng_val_json["broken_links"][0]["line"], 2)
        self.assertEqual(ng_val_json["broken_links"][0]["target"], "./不存在.md")

        self.assertEqual(res_ng_links.returncode, 1, msg=res_ng_links.stdout + res_ng_links.stderr)
        ng_links_json = json.loads(res_ng_links.stdout)
        self.assertFalse(ng_links_json["valid"])
        self.assertEqual(ng_links_json["broken_link_count"], 1)
        self.assertEqual(ng_links_json["broken_links"][0]["source_file"], "設計/壊れ.md")
        self.assertEqual(ng_links_json["broken_links"][0]["line"], 2)
        self.assertEqual(ng_links_json["broken_links"][0]["target"], "./不存在.md")

    def test_設計原典配下のMarkdown相対リンク切れがvalidateとcheck_linksで検出されること(self) -> None:
        # Arrange
        self._write("設計/原典/共通/00_プロジェクト憲法.md", "# 憲法\n")
        self._write(
            "設計/原典/index.md",
            "# 原典インデックス\n- [正常](共通/00_プロジェクト憲法.md)\n- [切れ](共通/存在しない原典.md)\n",
        )
        self._write(
            "設計/spec_map.json",
            json.dumps({"ignore_patterns": ["設計/原典/**", "設計/原典_draft/**"], "mappings": []}, ensure_ascii=False),
        )
        script_path = TOOLS_DIR / "check_spec_sync.py"

        # Act
        res_val = subprocess.run(
            [sys.executable, "-B", str(script_path), "--repo-root", str(self.root), "--validate", "--json"],
            capture_output=True,
            text=True,
            encoding="utf-8",
            check=False,
        )
        res_links = subprocess.run(
            [sys.executable, "-B", str(script_path), "--repo-root", str(self.root), "--check-links", "--json"],
            capture_output=True,
            text=True,
            encoding="utf-8",
            check=False,
        )

        # Assert
        self.assertEqual(res_val.returncode, 1, msg=res_val.stdout + res_val.stderr)
        val_json = json.loads(res_val.stdout)
        self.assertFalse(val_json["valid"])
        self.assertEqual(val_json["broken_link_count"], 1)
        self.assertEqual(val_json["broken_links"][0]["source_file"], "設計/原典/index.md")
        self.assertEqual(val_json["broken_links"][0]["target"], "共通/存在しない原典.md")

        self.assertEqual(res_links.returncode, 1, msg=res_links.stdout + res_links.stderr)
        links_json = json.loads(res_links.stdout)
        self.assertFalse(links_json["valid"])
        self.assertEqual(links_json["broken_link_count"], 1)
        self.assertEqual(links_json["broken_links"][0]["source_file"], "設計/原典/index.md")

    def test_ルートREADMEの正常リンクとリンク切れが既定検証で検知されlink_dirs明示指定との互換性を維持すること(self) -> None:
        # Arrange
        self._write("LICENSE", "MIT\n")
        self._write("設計/index.md", "# トップ\n")
        self._write(
            "設計/spec_map.json",
            json.dumps({"mappings": []}, ensure_ascii=False),
        )
        self._write(
            "README.md",
            "\n".join([
                "# Audio Effector",
                "- [ライセンス](LICENSE)",
                "- [設計トップ](設計/index.md)",
            ]) + "\n",
        )
        script_path = TOOLS_DIR / "check_spec_sync.py"

        # Act & Assert (正常ケース)
        self.assertEqual(check_spec_sync.validate_markdown_links(repo_root=self.root), [])
        res_ok = subprocess.run(
            [sys.executable, "-B", str(script_path), "--repo-root", str(self.root), "--validate", "--json"],
            capture_output=True,
            text=True,
            encoding="utf-8",
            check=False,
        )
        self.assertEqual(res_ok.returncode, 0, msg=res_ok.stdout + res_ok.stderr)
        ok_json = json.loads(res_ok.stdout)
        self.assertTrue(ok_json["valid"])
        self.assertIn("README.md", ok_json["target_dirs"])

        # Arrange (README.md にリンク切れを追加)
        self._write(
            "README.md",
            "\n".join([
                "# Audio Effector",
                "- [ライセンス](LICENSE)",
                "- [切れた仕様書](設計/存在しない仕様書.md)",
            ]) + "\n",
        )

        # Act (既定検証および --link-dirs 明示指定)
        broken = check_spec_sync.validate_markdown_links(repo_root=self.root)
        res_ng = subprocess.run(
            [sys.executable, "-B", str(script_path), "--repo-root", str(self.root), "--validate", "--json"],
            capture_output=True,
            text=True,
            encoding="utf-8",
            check=False,
        )
        res_scoped = subprocess.run(
            [
                sys.executable,
                "-B",
                str(script_path),
                "--repo-root",
                str(self.root),
                "--validate",
                "--link-dirs",
                "設計",
                "--json",
            ],
            capture_output=True,
            text=True,
            encoding="utf-8",
            check=False,
        )

        # Assert
        self.assertEqual(len(broken), 1)
        self.assertEqual(broken[0]["source_file"], "README.md")
        self.assertEqual(broken[0]["line"], 3)
        self.assertEqual(broken[0]["target"], "設計/存在しない仕様書.md")
        self.assertEqual(broken[0]["resolved_path"], "設計/存在しない仕様書.md")

        self.assertEqual(res_ng.returncode, 1, msg=res_ng.stdout + res_ng.stderr)
        ng_json = json.loads(res_ng.stdout)
        self.assertFalse(ng_json["valid"])
        self.assertEqual(ng_json["broken_link_count"], 1)
        self.assertEqual(ng_json["broken_links"][0]["source_file"], "README.md")

        # --link-dirs 明示指定時は README.md を含めない後方互換挙動を維持
        self.assertEqual(res_scoped.returncode, 0, msg=res_scoped.stdout + res_scoped.stderr)
        scoped_json = json.loads(res_scoped.stdout)
        self.assertTrue(scoped_json["valid"])
        self.assertEqual(scoped_json["target_dirs"], ["設計"])

    def test_ルートAGENTS_mdの正常リンクとリンク切れが既定検証で検知されlink_dirs明示指定との互換性を維持すること(self) -> None:
        # Arrange
        self._write("Directory.Build.props", "<Project />\n")
        self._write("設計/index.md", "# トップ\n")
        self._write(
            "設計/spec_map.json",
            json.dumps({"mappings": []}, ensure_ascii=False),
        )
        self._write(
            "AGENTS.md",
            "\n".join([
                "# Audio Effector — AI Agent Guide",
                "- [ビルド設定](Directory.Build.props)",
                "- [設計トップ](設計/index.md)",
            ]) + "\n",
        )
        script_path = TOOLS_DIR / "check_spec_sync.py"

        # Act & Assert (正常ケース)
        self.assertEqual(check_spec_sync.validate_markdown_links(repo_root=self.root), [])
        self.assertEqual(check_spec_sync.validate_outside_spec_links(repo_root=self.root), [])
        res_ok = subprocess.run(
            [sys.executable, "-B", str(script_path), "--repo-root", str(self.root), "--validate", "--json"],
            capture_output=True,
            text=True,
            encoding="utf-8",
            check=False,
        )
        self.assertEqual(res_ok.returncode, 0, msg=res_ok.stdout + res_ok.stderr)
        ok_json = json.loads(res_ok.stdout)
        self.assertTrue(ok_json["valid"])
        self.assertIn("AGENTS.md", ok_json["target_dirs"])
        self.assertEqual(ok_json["outside_spec_link_count"], 0)

        # Arrange (AGENTS.md にリンク切れを追加)
        self._write(
            "AGENTS.md",
            "\n".join([
                "# Audio Effector — AI Agent Guide",
                "- [ビルド設定](Directory.Build.props)",
                "- [切れたルール](.agents/rules/存在しないルール.md)",
            ]) + "\n",
        )

        # Act (既定検証および --link-dirs 明示指定)
        broken = check_spec_sync.validate_markdown_links(repo_root=self.root)
        res_ng = subprocess.run(
            [sys.executable, "-B", str(script_path), "--repo-root", str(self.root), "--validate", "--json"],
            capture_output=True,
            text=True,
            encoding="utf-8",
            check=False,
        )
        res_scoped = subprocess.run(
            [
                sys.executable,
                "-B",
                str(script_path),
                "--repo-root",
                str(self.root),
                "--validate",
                "--link-dirs",
                "設計",
                "--json",
            ],
            capture_output=True,
            text=True,
            encoding="utf-8",
            check=False,
        )

        # Assert
        self.assertEqual(len(broken), 1)
        self.assertEqual(broken[0]["source_file"], "AGENTS.md")
        self.assertEqual(broken[0]["line"], 3)
        self.assertEqual(broken[0]["target"], ".agents/rules/存在しないルール.md")
        self.assertEqual(broken[0]["resolved_path"], ".agents/rules/存在しないルール.md")

        self.assertEqual(res_ng.returncode, 1, msg=res_ng.stdout + res_ng.stderr)
        ng_json = json.loads(res_ng.stdout)
        self.assertFalse(ng_json["valid"])
        self.assertEqual(ng_json["broken_link_count"], 1)
        self.assertEqual(ng_json["broken_links"][0]["source_file"], "AGENTS.md")
        self.assertEqual(ng_json["broken_links"][0]["line"], 3)
        self.assertEqual(ng_json["outside_spec_link_count"], 0)

        # --link-dirs 明示指定時は AGENTS.md を含めない後方互換挙動を維持
        self.assertEqual(res_scoped.returncode, 0, msg=res_scoped.stdout + res_scoped.stderr)
        scoped_json = json.loads(res_scoped.stdout)
        self.assertTrue(scoped_json["valid"])
        self.assertEqual(scoped_json["target_dirs"], ["設計"])

    def test_設計配下から設計外への相対リンクが検知されコードスパンやフェンスや設計外ファイル発リンクは除外されること(self) -> None:
        # Arrange
        self._write("LICENSE", "MIT\n")
        self._write("README.md", "[ライセンス](LICENSE)\n[設計](設計/index.md)\n")
        self._write("AudioEffector/App.xaml.cs", "// app\n")
        self._write(".agents/rules/sample.md", "[コード](../../AudioEffector/App.xaml.cs)\n[設計](../../設計/index.md)\n")
        self._write("設計_backup/old.md", "# old\n")
        self._write("設計/index.md", "# トップ\n")
        self._write(
            "設計/spec_map.json",
            json.dumps({"mappings": []}, ensure_ascii=False),
        )
        self._write(
            "設計/詳細設計/正常.md",
            "\n".join([
                "# 正常サンプル",
                "- [設計内リンク](../index.md)",
                "- [設計ルート](../)",
                "- [外部URL](https://example.com/App.xaml.cs)",
                "- [アンカーのみ](#sec)",
                "- [プレースホルダー](../../<project>/App.xaml.cs)",
                "- インラインコード `[コード参照](../../AudioEffector/App.xaml.cs)` と ``[コード2](../../README.md)``",
                "```markdown",
                "[フェンス内参照](../../AudioEffector/App.xaml.cs)",
                "```",
                "~~~markdown",
                "[チルダフェンス内参照](../../.agents/rules/sample.md)",
                "~~~",
            ]) + "\n",
        )
        script_path = TOOLS_DIR / "check_spec_sync.py"

        # Act & Assert (正常系: 違反 0 件)
        self.assertEqual(check_spec_sync.validate_outside_spec_links(repo_root=self.root), [])
        res_ok = subprocess.run(
            [sys.executable, "-B", str(script_path), "--repo-root", str(self.root), "--validate", "--json"],
            capture_output=True,
            text=True,
            encoding="utf-8",
            check=False,
        )
        self.assertEqual(res_ok.returncode, 0, msg=res_ok.stdout + res_ok.stderr)
        ok_json = json.loads(res_ok.stdout)
        self.assertTrue(ok_json["valid"])
        self.assertEqual(ok_json["outside_spec_link_count"], 0)
        self.assertEqual(ok_json["outside_spec_links"], [])

        # Arrange (実在する 設計/ 外ファイルへの相対リンクを追加)
        self._write(
            "設計/詳細設計/違反.md",
            "\n".join([
                "# 違反サンプル",
                "- [ソース参照](../../AudioEffector/App.xaml.cs)",
                "- [ルール参照](../../.agents/rules/sample.md)",
                "- [ルートREADME](../../README.md)",
                "- [ルート相対](/README.md)",
                "- [別ディレクトリ](../../設計_backup/old.md)",
            ]) + "\n",
        )

        # Act
        broken = check_spec_sync.validate_markdown_links(repo_root=self.root)
        outside = check_spec_sync.validate_outside_spec_links(repo_root=self.root)
        res_ng_val = subprocess.run(
            [sys.executable, "-B", str(script_path), "--repo-root", str(self.root), "--validate", "--json"],
            capture_output=True,
            text=True,
            encoding="utf-8",
            check=False,
        )
        res_ng_links = subprocess.run(
            [sys.executable, "-B", str(script_path), "--repo-root", str(self.root), "--check-links", "--json"],
            capture_output=True,
            text=True,
            encoding="utf-8",
            check=False,
        )

        # Assert (実在ファイルのため broken_links は 0 件だが outside_spec_links に 5 件検知)
        self.assertEqual(broken, [])
        self.assertEqual(len(outside), 5)
        self.assertEqual(
            [(item["line"], item["target"], item["resolved_path"]) for item in outside],
            [
                (2, "../../AudioEffector/App.xaml.cs", "AudioEffector/App.xaml.cs"),
                (3, "../../.agents/rules/sample.md", ".agents/rules/sample.md"),
                (4, "../../README.md", "README.md"),
                (5, "/README.md", "README.md"),
                (6, "../../設計_backup/old.md", "設計_backup/old.md"),
            ],
        )

        self.assertEqual(res_ng_val.returncode, 1, msg=res_ng_val.stdout + res_ng_val.stderr)
        ng_val_json = json.loads(res_ng_val.stdout)
        self.assertFalse(ng_val_json["valid"])
        self.assertEqual(ng_val_json["broken_link_count"], 0)
        self.assertEqual(ng_val_json["outside_spec_link_count"], 5)

        self.assertEqual(res_ng_links.returncode, 1, msg=res_ng_links.stdout + res_ng_links.stderr)
        ng_links_json = json.loads(res_ng_links.stdout)
        self.assertFalse(ng_links_json["valid"])
        self.assertEqual(ng_links_json["broken_link_count"], 0)
        self.assertEqual(ng_links_json["outside_spec_link_count"], 5)


class TocYmlValidationTests(unittest.TestCase):
    """設計/toc.yml 検証ロジックおよび CLI 統合の単体テスト。"""

    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory(prefix="ae_spec_toc_")
        self.root = Path(self._tmp.name)

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def _write(self, rel_path: str, content: str) -> Path:
        path = self.root / rel_path
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(content, encoding="utf-8")
        return path

    def test_正常なtoc_ymlでファイルとディレクトリとクォートとインラインコメントと外部URLとブロックスカラー内偽hrefが正しく処理されること(self) -> None:
        # Arrange
        self._write("設計/index.md", "# トップ\n")
        self._write("設計/基本設計/機能仕様/01_再生.md", "# 再生\n")
        self._write("設計/基本設計/機能仕様/02_キュー.md", "# キュー\n")
        self._write("設計/基本設計/詳細/日本語ファイル.md", "# 日本語\n")
        self._write(
            "設計/toc.yml",
            "\n".join([
                "# 設計仕様書 TOC",
                "- name: トップ",
                "  href: index.md # インラインコメント",
                "- href: '基本設計/機能仕様/01_再生.md'",
                "  name: 再生",
                "- name: 機能仕様フォルダ",
                '  href: "基本設計/機能仕様/"',
                "- name: アンカー付き",
                "  href: 基本設計/機能仕様/02_キュー.md#overview",
                "- name: URLエンコード",
                "  href: 基本設計/詳細/%E6%97%A5%E6%9C%AC%E8%AA%9E%E3%83%95%E3%82%A1%E3%82%A4%E3%83%AB.md",
                "- name: 外部サイト",
                "  href: https://example.com/docs",
                "- description: |",
                "    href: 存在しないブロックスカラー内.md",
                "  name: 説明のみ",
            ]) + "\n",
        )

        # Act
        result = check_spec_sync.validate_toc_yml(repo_root=self.root)

        # Assert
        self.assertTrue(result["exists"])
        self.assertEqual(result["checked_count"], 5)
        self.assertEqual(result["missing_hrefs"], [])
        self.assertEqual(result["duplicate_hrefs"], [])

    def test_toc_ymlのhref不存在と設計外参照と空hrefが検知されること(self) -> None:
        # Arrange
        self._write("README.md", "# Root\n")
        self._write("設計/index.md", "# トップ\n")
        self._write(
            "設計/toc.yml",
            "\n".join([
                "- name: 正常",
                "  href: index.md",
                "- name: 不存在ファイル",
                "  href: 基本設計/存在しない.md",
                "- name: 設計外参照",
                "  href: ../README.md",
                "- name: 空href",
                '  href: ""',
                "- name: コメントのみhref",
                "  href: # 値なし",
            ]) + "\n",
        )

        # Act
        result = check_spec_sync.validate_toc_yml(repo_root=self.root)

        # Assert
        self.assertTrue(result["exists"])
        self.assertEqual(result["checked_count"], 5)
        self.assertEqual(result["duplicate_hrefs"], [])
        self.assertEqual(len(result["missing_hrefs"]), 4)
        self.assertEqual(
            [(item["line"], item["reason"], item["href"]) for item in result["missing_hrefs"]],
            [
                (4, "missing", "基本設計/存在しない.md"),
                (6, "outside_spec_dir", "../README.md"),
                (8, "empty", ""),
                (10, "empty", ""),
            ],
        )

    def test_toc_ymlの正規化後の重複hrefが検知されること(self) -> None:
        # Arrange
        self._write("設計/index.md", "# トップ\n")
        self._write("設計/基本設計/機能仕様/01_再生.md", "# 再生\n")
        self._write(
            "設計/toc.yml",
            "\n".join([
                "- name: トップ1",
                "  href: index.md",
                "- name: トップ2（./付き）",
                "  href: ./index.md",
                "- name: トップ3（..経由）",
                "  href: 基本設計/../index.md",
                "- name: フォルダ1",
                "  href: 基本設計/機能仕様/",
                "- name: フォルダ2（末尾スラッシュなし）",
                "  href: 基本設計/機能仕様",
                "- name: 再生1",
                "  href: 基本設計/機能仕様/01_再生.md",
                "- name: 再生2（バックスラッシュ＆アンカー）",
                "  href: 基本設計\\機能仕様\\01_再生.md#sec",
            ]) + "\n",
        )

        # Act
        result = check_spec_sync.validate_toc_yml(repo_root=self.root)

        # Assert
        self.assertTrue(result["exists"])
        self.assertEqual(result["missing_hrefs"], [])
        self.assertEqual(len(result["duplicate_hrefs"]), 4)
        self.assertEqual(
            [
                (item["line"], item["first_line"], item["normalized_href"])
                for item in result["duplicate_hrefs"]
            ],
            [
                (4, 2, "index.md"),
                (6, 2, "index.md"),
                (10, 8, "基本設計/機能仕様"),
                (14, 12, "基本設計/機能仕様/01_再生.md"),
            ],
        )

    def test_CLIのvalidateでtoc_ymlの不存在hrefおよび重複hrefがexit1とJSON出力で検知されること(self) -> None:
        # Arrange
        self._write("設計/index.md", "# トップ\n")
        self._write(
            "設計/spec_map.json",
            json.dumps({"mappings": []}, ensure_ascii=False),
        )
        self._write(
            "設計/toc.yml",
            "\n".join([
                "- name: トップ",
                "  href: index.md",
                "- name: 重複トップ",
                "  href: ./index.md",
                "- name: 不存在",
                "  href: 基本設計/不存在.md",
            ]) + "\n",
        )
        script_path = TOOLS_DIR / "check_spec_sync.py"

        # Act
        res_json = subprocess.run(
            [sys.executable, "-B", str(script_path), "--repo-root", str(self.root), "--validate", "--json"],
            capture_output=True,
            text=True,
            encoding="utf-8",
            check=False,
        )
        res_text = subprocess.run(
            [sys.executable, "-B", str(script_path), "--repo-root", str(self.root), "--validate"],
            capture_output=True,
            text=True,
            encoding="utf-8",
            check=False,
        )

        # Assert
        self.assertEqual(res_json.returncode, 1, msg=res_json.stdout + res_json.stderr)
        payload = json.loads(res_json.stdout)
        self.assertFalse(payload["valid"])
        self.assertTrue(payload["toc_exists"])
        self.assertEqual(payload["toc_error_count"], 2)
        self.assertEqual(len(payload["toc_missing_hrefs"]), 1)
        self.assertEqual(payload["toc_missing_hrefs"][0]["href"], "基本設計/不存在.md")
        self.assertEqual(len(payload["toc_duplicate_hrefs"]), 1)
        self.assertEqual(payload["toc_duplicate_hrefs"][0]["normalized_href"], "index.md")

        self.assertEqual(res_text.returncode, 1, msg=res_text.stdout + res_text.stderr)
        self.assertIn("設計/toc.yml", res_text.stdout)
        self.assertIn("基本設計/不存在.md", res_text.stdout)
        self.assertIn("重複した href", res_text.stdout)


if __name__ == "__main__":
    unittest.main()
