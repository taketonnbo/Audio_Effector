# ST-TAG-002: スマートミックス生成・再生連携・プレイリスト保存

| 項目 | 内容 |
| :--- | :--- |
| **シナリオ ID** | `ST-TAG-002` |
| **対象領域 (`<AREA>`)** | `TAG`（[設計/原典/index.md](../../../../設計/原典/index.md) の領域コード） |
| **関連原典 ID** | `CN-TAG-006`, `CN-TAG-007` |
| **優先度** | `P1` |
| **ステータス** | `Active` |
| **想定所要時間** | 約 60 秒 |

---

## 1. 検証目的

- `SmartTagsView` のタグクラウドで選択したタグ条件に基づき、一致曲数（`MatchedTrackCountText`）とミックス名プレビュー（`PreviewSmartMixNameText`）が更新され、「スマートミックスを再生」（`GenerateSmartMixButton`）で直接再生および再生キュー投入ができることを検証する（`CN-TAG-006`）。
- スマートミックスのプレイリスト保存（`CN-TAG-007`）について、現行の実装経路（MCP ツール `generate_smart_mix(saveAsPlaylist: true)` 経由）で新規プレイリストとして保存した場合に、左サイドバー「プレイリスト」（`PlaylistSelectorView`）から閲覧・再生できることを検証する（※UI 単体実行時は `SmartTagsView` 上に保存ボタンがないため手順 3 は MCP 併用環境でのみ実施し、未併用時は備考へ記録する）。

---

## 2. 前提条件・テストデータ

- **環境状態**: `tools/system_test_env.ps1 -Action Setup` によりクリーン起動済み、かつ `.agent_logs/system_tests/fixtures/` をスキャン済みであること。
- **使用フィクスチャ**: `ST-TAG-001` と同様にフィクスチャ楽曲 2 曲以上へ共通タグ（例: `MixTest`）が付与済みであること（未付与なら手順開始前に付与する）。
- **初期画面状態**: 任意のフィクスチャ楽曲を再生中（または一時停止中で `CurrentTrack` が設定済み）であり、右側下部拡張タブ「タグ」（`SmartTagsView`）が表示中であること。

---

## 3. 操作手順とエビデンス撮影ポイント

> [!IMPORTANT]
> 操作対象は `Audio Effector` のウィンドウおよび子ダイアログに厳格限定する。`Snapshot`（UI ツリー取得）で要素を確認したうえで操作すること。

| 手順 | 操作内容（Windows-MCP） | 確認・期待する UI 変化 | エビデンス PNG ファイル名（任意） |
| :---: | :--- | :--- | :--- |
| 1 | `SmartTagsView` のタグクラウド（`TagCloudItemsControl`）で `MixTest` タグを選択する | 一致件数表示（`MatchedTrackCountText`）に 2 曲以上の一致件数、プレビュー表示（`PreviewSmartMixNameText`）にミックス名が表示され、「スマートミックスを再生」（`GenerateSmartMixButton`）が活性化する | `ST-TAG-002_01_smart_mix_filtered.png` |
| 2 | 「スマートミックスを再生」（`GenerateSmartMixButton`）をクリックする | 対象タグの楽曲群でスマートミックス再生が開始され、トップバーの曲情報・再生状態および再生キュー内容が更新される | `ST-TAG-002_02_smart_mix_playing.png` |
| 3 | （MCP 併用環境）MCP ツール `generate_smart_mix` を `saveAsPlaylist: true`（例: プレイリスト名 `ST_SmartMix_Playlist`）で実行し、左サイドバー「プレイリスト」（`PlaylistSelectorView`）を開く（※GUI 単体実行時は本手順をスキップし備考へ記録） | 一覧に `ST_SmartMix_Playlist` が作成され、スマートミックスで抽出された楽曲がすべて収録されている | `ST-TAG-002_03_verified_in_playlists.png` |

---

## 4. 合否判定基準

### PASS 条件（すべて満たすこと）
- [ ] タグ選択に応じて `MatchedTrackCountText` と `PreviewSmartMixNameText` が更新され、「スマートミックスを再生」（`GenerateSmartMixButton`）から直接再生・キュー投入ができること（`CN-TAG-006`）。
- [ ] （MCP 併用環境）`generate_smart_mix(saveAsPlaylist: true)` で保存したプレイリストが `PlaylistSelectorView` に正確に反映されること（`CN-TAG-007`）。
- [ ] 実行中の NLog `ERROR` および XAML `BindingError` が 0 件であること。

### FAIL / BLOCKED 判定基準
- **FAIL**: スマートミックス再生が開始されない、プレイリスト保存で空または欠落が発生する、クラッシュまたは `ERROR` / `BindingError` が発生した場合。
- **BLOCKED**: オーディオ出力デバイス不在により再生連携の検証を完遂できない場合。

---

## 5. 備考・気づき記録ガイド（Observations / Notes）

合否が `PASS` であっても、実行中に以下のような観察事項があれば必ず `results.json` の `observations` / `notes` へ記録すること：
- スマートミックス再生ボタン・プレイリスト保存ボタンの配置とラベル分かりやすさ（`category: "ui_ux"`）
- 保存完了時のフィードバック通知の有無（`category: "spec_question"`）
- ミックス生成〜再生開始までのレスポンス体感（`category: "performance"`）
- `ST-TAG-001` と連続実行する場合のタグ事前状態の整理（`category: "test_infra"`）
