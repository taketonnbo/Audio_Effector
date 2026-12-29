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

- `SmartTagsView` のタグクラウドで選択したタグ条件に基づき、一致曲数（`MatchedTrackCountText`）とミックス名プレビュー（`PreviewSmartMixNameText`）が更新され、「▶ スマートミックスを再生」（`GenerateSmartMixButton`）で直接再生および再生キュー投入ができることを検証する（`CN-TAG-006`）。
- 「＋ プレイリスト保存」（`SaveSmartMixAsPlaylistButton`）ボタン押下により、スマートミックスが通常のユーザープレイリスト（`Smart Mix: #...`）として保存され、完了トースト通知および左サイドバー「プレイリスト」（`PlaylistSelectorView`）への即時反映・閲覧・再生ができることを検証する（`CN-TAG-007`）。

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
| 1 | `SmartTagsView` のタグクラウド（`TagCloudItemsControl`）で `MixTest` タグを選択する | 一致件数表示（`MatchedTrackCountText`）に 2 曲以上の一致件数、プレビュー表示（`PreviewSmartMixNameText`）にミックス名が表示され、「▶ スマートミックスを再生」（`GenerateSmartMixButton`）および「＋ プレイリスト保存」（`SaveSmartMixAsPlaylistButton`）が活性化する | `ST-TAG-002_01_smart_mix_filtered.png` |
| 2 | 「▶ スマートミックスを再生」（`GenerateSmartMixButton`）をクリックする | 対象タグの楽曲群でスマートミックス再生が開始され、トップバーの曲情報・再生状態および再生キュー内容が更新される | `ST-TAG-002_02_smart_mix_playing.png` |
| 3 | 「＋ プレイリスト保存」（`SaveSmartMixAsPlaylistButton`）をクリックし、完了トースト表示後に左サイドバー「プレイリスト」（`PlaylistSelectorView`）を開く | 完了トースト（`プレイリスト「Smart Mix: #MixTest」（N 曲）を保存しました`）が表示され、一覧に `Smart Mix: #MixTest` が作成され、スマートミックスで抽出された楽曲がすべて収録されている | `ST-TAG-002_03_verified_in_playlists.png` |

---

## 4. 合否判定基準

### PASS 条件（すべて満たすこと）
- [ ] タグ選択に応じて `MatchedTrackCountText` と `PreviewSmartMixNameText` が更新され、「▶ スマートミックスを再生」（`GenerateSmartMixButton`）から直接再生・キュー投入ができること（`CN-TAG-006`）。
- [ ] 「＋ プレイリスト保存」（`SaveSmartMixAsPlaylistButton`）から保存したプレイリスト（`Smart Mix: #...`）が完了トースト通知とともに `PlaylistSelectorView` に即座に反映され、中身が一致楽曲と一致していること（`CN-TAG-007`）。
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
