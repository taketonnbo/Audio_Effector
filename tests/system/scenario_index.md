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

---

## 記述例（追加時の参考）

```markdown
| ST-APP-001 | APP | クリーン起動と通常終了の安定性確認 | CN-APP-002, CN-APP-005 | P0 | Active | [ST-APP-001_clean_launch.md](scenarios/APP/ST-APP-001_clean_launch.md) |
| ST-PL-001 | PL | プレイリスト新規作成と楽曲追加 | CN-PL-001, CN-APP-INV-003 | P1 | Active | [ST-PL-001_create_playlist.md](scenarios/PL/ST-PL-001_create_playlist.md) |
```
