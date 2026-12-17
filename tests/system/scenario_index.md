# システムテスト シナリオ一覧 (`scenario_index.md`)

本ファイルは `tests/system/scenarios/` 配下で管理するシステムテストシナリオの全体一覧です。
特定の領域数に固定せず、[設計/原典/index.md](../../設計/原典/index.md) の領域コード（`<AREA>`）の増減に合わせて必要な領域のみ段階的に追加・更新します。

## 運用ルール

- **シナリオ ID 規則**: `ST-<AREA>-NNN`（例: `ST-PLY-001`, `ST-PL-001`, `ST-APP-001`）
- **優先度**:
  - `P0`: スモーク・リリースブロッカー（起動・再生・ユーザーデータ保護等の最重要フロー）
  - `P1`: 主要機能フロー（各領域の基本ユースケース）
  - `P2`: 境界値・異常系・サブフロー
- **ステータス**: `Active`（現行有効） / `Draft`（作成中） / `Deprecated`（廃止）
- **追加手順**: [templates/scenario_template.md](templates/scenario_template.md) をコピーして `scenarios/<AREA>/ST-<AREA>-NNN_<説明>.md` を作成し、下表へ追記する。

---

## 登録済みシナリオ一覧

| シナリオ ID | 領域 (`<AREA>`) | シナリオ名 | 関連原典 ID | 優先度 | ステータス | ファイル |
| :--- | :---: | :--- | :--- | :---: | :---: | :--- |
| `ST-APP-001` | APP | クリーン起動・全主要画面遷移・通常終了の安定性確認 | `CN-APP-003`, `CN-APP-005`, `CN-APP-INV-003` | P0 | Active | [ST-APP-001_clean_launch_and_navigation.md](scenarios/APP/ST-APP-001_clean_launch_and_navigation.md) |
| `ST-LIB-001` | LIB | フィクスチャフォルダのスキャンとライブラリ表示 | `CN-LIB-001`, `CN-LIB-006`, `CN-LIB-007`, `CN-LIB-008` | P0 | Active | [ST-LIB-001_scan_fixture_library.md](scenarios/LIB/ST-LIB-001_scan_fixture_library.md) |
| `ST-PLY-001` | PLY | 楽曲再生・一時停止・再開・停止・シークの基本フロー | `CN-PLY-001`, `CN-PLY-004`, `CN-PLY-012` | P0 | Active | [ST-PLY-001_basic_playback_and_seek.md](scenarios/PLY/ST-PLY-001_basic_playback_and_seek.md) |
| `ST-PLY-002` | PLY | 音量調整・ミュート連動とスペクトラム独立性 | `CN-PLY-005`, `CN-PLY-006`, `CN-PLY-INV-006` | P0 | Active | [ST-PLY-002_volume_mute_and_spectrum.md](scenarios/PLY/ST-PLY-002_volume_mute_and_spectrum.md) |
| `ST-PLY-003` | PLY | メイン画面 ⇔ ミニプレイヤー切替の連続再生 | `CN-PLY-013`, `CN-APP-003` | P0 | Active | [ST-PLY-003_mini_player_continuity.md](scenarios/PLY/ST-PLY-003_mini_player_continuity.md) |
| `ST-PL-001` | PL | プレイリスト新規作成・楽曲追加・再生 | `CN-PL-001`, `CN-PL-004`, `CN-PL-007` | P0 | Active | [ST-PL-001_create_playlist_and_play.md](scenarios/PL/ST-PL-001_create_playlist_and_play.md) |
| `ST-SET-001` | SET | 設定ダイアログ表示とテーマ（Light / Dark）即時切替 | `CN-SET-001`, `CN-SET-002` | P0 | Active | [ST-SET-001_theme_switching.md](scenarios/SET/ST-SET-001_theme_switching.md) |
| `ST-PLY-004` | PLY | 次曲・前曲操作（3 秒ルール）と連続スキップ安定性 | `CN-PLY-002`, `CN-PLY-003`, `CN-PLY-014` | P1 | Active | [ST-PLY-004_next_prev_and_rapid_skip.md](scenarios/PLY/ST-PLY-004_next_prev_and_rapid_skip.md) |
| `ST-PQ-001` | PQ | 2 層再生キュー操作（「次に再生」「最後に再生」・任意曲再生） | `CN-PQ-001`, `CN-PQ-004`, `CN-PQ-005`, `CN-PQ-006`, `CN-PQ-INV-004` | P1 | Active | [ST-PQ-001_two_layer_queue_operations.md](scenarios/PQ/ST-PQ-001_two_layer_queue_operations.md) |
| `ST-PQ-002` | PQ | シャッフル ON/OFF・リピート・セッション履歴の連動 | `CN-PQ-009`, `CN-PQ-012`, `CN-PQ-013`, `CN-PQ-INV-002` | P1 | Active | [ST-PQ-002_shuffle_repeat_and_history.md](scenarios/PQ/ST-PQ-002_shuffle_repeat_and_history.md) |
| `ST-LIB-002` | LIB | 検索・ソート・クイックアクセス・お気に入り登録 | `CN-LIB-003`, `CN-LIB-008`, `CN-LIB-009` | P1 | Active | [ST-LIB-002_search_sort_and_favorites.md](scenarios/LIB/ST-LIB-002_search_sort_and_favorites.md) |
| `ST-LIB-003` | LIB | 楽曲プロパティ表示とコマンドパレット操作 | `CN-LIB-006`, `CN-APP-006` | P1 | Active | [ST-LIB-003_track_properties_and_command_palette.md](scenarios/LIB/ST-LIB-003_track_properties_and_command_palette.md) |
| `ST-PL-002` | PL | プレイリスト編集（名称変更・曲順変更・除外・削除） | `CN-PL-003`, `CN-PL-005`, `CN-PL-006`, `CN-APP-007` | P1 | Active | [ST-PL-002_edit_reorder_and_delete_playlist.md](scenarios/PL/ST-PL-002_edit_reorder_and_delete_playlist.md) |
| `ST-EQ-001` | EQ | 10 バンド EQ 調整・バイパス・A/B 比較・プリアンプ／リミッター | `CN-EQ-001`〜`CN-EQ-007`, `CN-EQ-INV-003` | P1 | Active | [ST-EQ-001_realtime_eq_bypass_ab_compare.md](scenarios/EQ/ST-EQ-001_realtime_eq_bypass_ab_compare.md) |
| `ST-EQ-002` | EQ | EQ プリセット切替とカスタムプリセット作成・削除 | `CN-EQ-008`, `CN-EQ-009`, `CN-EQ-INV-001` | P1 | Active | [ST-EQ-002_eq_presets_management.md](scenarios/EQ/ST-EQ-002_eq_presets_management.md) |
| `ST-LYR-001` | LYR | 外部 `.lrc` 同期表示・アクティブ行追従・行クリックシーク | `CN-LYR-001`, `CN-LYR-005`, `CN-LYR-006` | P1 | Active | [ST-LYR-001_lrc_sync_display_and_click_seek.md](scenarios/LYR/ST-LYR-001_lrc_sync_display_and_click_seek.md) |
| `ST-LYR-002` | LYR | LRC エディタ画面での既存 `.lrc` 読み込みと手動編集 | `CN-LYR-009`, `CN-LYR-010`, `CN-LYR-INV-002` | P1 | Active | [ST-LYR-002_lrc_editor_manual_edit.md](scenarios/LYR/ST-LYR-002_lrc_editor_manual_edit.md) |
| `ST-TAG-001` | TAG | スマートタグ付与・正規化・タグクラウド・AND/OR フィルタ | `CN-TAG-001`, `CN-TAG-002`, `CN-TAG-004`, `CN-TAG-005` | P1 | Active | [ST-TAG-001_smart_tags_and_filtering.md](scenarios/TAG/ST-TAG-001_smart_tags_and_filtering.md) |
| `ST-TAG-002` | TAG | スマートミックス生成・再生連携・プレイリスト保存 | `CN-TAG-006`, `CN-TAG-007` | P1 | Active | [ST-TAG-002_smart_mix_and_playlist_save.md](scenarios/TAG/ST-TAG-002_smart_mix_and_playlist_save.md) |
| `ST-STAT-001` | STAT | 最近再生履歴・ライブラリ構成統計・期間別統計画面表示 | `CN-STAT-001`, `CN-STAT-002`, `CN-STAT-004`, `CN-STAT-008` | P1 | Active | [ST-STAT-001_recent_and_listening_stats_views.md](scenarios/STAT/ST-STAT-001_recent_and_listening_stats_views.md) |
| `ST-SET-002` | SET | キーボードショートカット割り当て・実行・外観カスタマイズ | `CN-SET-004`, `CN-SET-007`, `CN-SET-INV-003` | P1 | Active | [ST-SET-002_shortcuts_and_appearance.md](scenarios/SET/ST-SET-002_shortcuts_and_appearance.md) |
| `ST-MCP-001` | MCP | MCP サーバーステータス表示と IPC ライブ操作の UI 即時同期 | `CN-MCP-004`, `CN-MCP-005`, `CN-MCP-INV-007` | P1 | Active | [ST-MCP-001_mcp_status_and_ipc_ui_sync.md](scenarios/MCP/ST-MCP-001_mcp_status_and_ipc_ui_sync.md) |
| `ST-APP-002` | APP | 多重起動防止（単一インスタンス制御） | `CN-APP-002` | P2 | Active | [ST-APP-002_single_instance_guard.md](scenarios/APP/ST-APP-002_single_instance_guard.md) |
| `ST-LIB-004` | LIB | 破損ファイル混在スキャン・存在しないフォルダ指定・手動除外 | `CN-LIB-001`, `CN-LIB-010`, `CN-APP-010`, `CN-LIB-INV-001` | P2 | Active | [ST-LIB-004_corrupt_files_and_manual_exclude.md](scenarios/LIB/ST-LIB-004_corrupt_files_and_manual_exclude.md) |
| `ST-PQ-003` | PQ | 空キュー操作耐性と破壊的クリアの確認ガード | `CN-PLY-INV-002`, `CN-PQ-008`, `CN-APP-007` | P2 | Active | [ST-PQ-003_empty_queue_and_clear_confirmation.md](scenarios/PQ/ST-PQ-003_empty_queue_and_clear_confirmation.md) |
| `ST-EQ-003` | EQ | AutoEQ テキスト取込とプリセット JSON エクスポート／インポート | `CN-EQ-010` | P2 | Active | [ST-EQ-003_autoeq_and_preset_io.md](scenarios/EQ/ST-EQ-003_autoeq_and_preset_io.md) |
| `ST-LYR-003` | LYR | LRC 自動生成の初回利用ガイドライン承諾ガード | `CN-LYR-011`, `CN-LYR-012` | P2 | Active | [ST-LYR-003_lrc_generator_guideline_guard.md](scenarios/LYR/ST-LYR-003_lrc_generator_guideline_guard.md) |
| `ST-STAT-002` | STAT | リスニング統計の確認付き全リセットと他データ非破壊 | `CN-STAT-009`, `CN-STAT-INV-002` | P2 | Active | [ST-STAT-002_stats_reset_confirmation_and_safety.md](scenarios/STAT/ST-STAT-002_stats_reset_confirmation_and_safety.md) |
| `ST-SET-003` | SET | オーディオ出力モード／デバイス設定変更とデータ保存先移行ダイアログ | `CN-PLY-007`, `CN-SET-003`, `CN-SET-005`, `CN-SET-008` | P2 | Active | [ST-SET-003_audio_output_and_data_migration_dialog.md](scenarios/SET/ST-SET-003_audio_output_and_data_migration_dialog.md) |
| `ST-DEV-001` | DEV | 機器転送画面の未接続時安全表示（※実機器接続時は `ST-DEV-002` として任意拡張） | `CN-DEV-001`, `CN-DEV-004`, `CN-DEV-010` | P2 | Active | [ST-DEV-001_device_sync_disconnected_safety.md](scenarios/DEV/ST-DEV-001_device_sync_disconnected_safety.md) |

---

## 記述例（追加時の参考）

```markdown
| ST-APP-001 | APP | クリーン起動と通常終了の安定性確認 | CN-APP-002, CN-APP-005 | P0 | Active | [ST-APP-001_clean_launch.md](scenarios/APP/ST-APP-001_clean_launch.md) |
| ST-PL-001 | PL | プレイリスト新規作成と楽曲追加 | CN-PL-001, CN-APP-INV-003 | P1 | Active | [ST-PL-001_create_playlist.md](scenarios/PL/ST-PL-001_create_playlist.md) |
```
