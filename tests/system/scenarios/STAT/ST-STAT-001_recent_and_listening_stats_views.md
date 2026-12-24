# ST-STAT-001: 最近再生履歴・ライブラリ構成統計・期間別統計画面表示

| 項目 | 内容 |
| :--- | :--- |
| **シナリオ ID** | `ST-STAT-001` |
| **対象領域 (`<AREA>`)** | `STAT`（[設計/原典/index.md](../../../../設計/原典/index.md) の領域コード） |
| **関連原典 ID** | `CN-STAT-001`, `CN-STAT-002`, `CN-STAT-004`, `CN-STAT-008` |
| **優先度** | `P1` |
| **ステータス** | `Active` |
| **想定所要時間** | 約 60 秒 |

---

## 1. 検証目的

- 楽曲を再生した履歴が左サイドバー「最近再生した曲」（`RecentView`）へ記録され、履歴内検索や「▶ 履歴から再生」が正常動作することを検証する（`CN-STAT-001`）。
- 左サイドバー「リスニング統計」（`LibraryStatsView`）を開き、期間切替タブ（「今週」「今月」「今年」「全期間」：`PeriodThisWeekButton`〜`PeriodAllTimeButton`）およびライブラリ構成統計・TOP ランキング表示が崩れなく描画されることを検証する（`CN-STAT-002`, `CN-STAT-004`, `CN-STAT-008`）。
- 右側下部拡張タブ「ダッシュボード」（`ListeningStatsView`）で選択中／再生中トラックの累計再生回数・累計再生時間・最終再生日時が表示されることを検証する。

---

## 2. 前提条件・テストデータ

- **環境状態**: `tools/system_test_env.ps1 -Action Setup` によりクリーン起動済み、かつ `.agent_logs/system_tests/fixtures/` をスキャン済みであること。
- **使用フィクスチャ**: `.agent_logs/system_tests/fixtures/Album_Alpha/01_Sine_440Hz.wav`（1 秒、完了まで再生しやすい）および `03_Long_Sine_660Hz_30s.wav`。
- **初期画面状態**: メインウィンドウ表示中。

---

## 3. 操作手順とエビデンス撮影ポイント

> [!IMPORTANT]
> 操作対象は `Audio Effector` のウィンドウおよび子ダイアログに厳格限定する。`Snapshot`（UI ツリー取得）で要素を確認したうえで操作すること。

| 手順 | 操作内容（Windows-MCP） | 確認・期待する UI 変化 | エビデンス PNG ファイル名（任意） |
| :---: | :--- | :--- | :--- |
| 1 | 「すべての曲」から `Sine 440Hz`（1 秒）を再生完了まで再生し、続けて `Sine 880Hz`（1 秒）を再生完了まで再生する | 2 曲の再生が完了し、再生履歴および統計カウントが内部記録される | — |
| 2 | 左サイドバー「最近再生した曲」（`RecentView`）をクリックし、`RecentListBox` の表示と「履歴内を検索...」フィルタを確認する | 再生した `Sine 880Hz`, `Sine 440Hz` が再生日時付きで一覧表示され、検索絞り込みが機能する | `ST-STAT-001_01_recent_view.png` |
| 3 | 左サイドバー「リスニング統計」（`LibraryStatsView`）をクリックし、「今週」「今月」「今年」「全期間」の各ラジオボタンを順にクリックする | 期間切替に応じて統計カード・TOP トラック・ライブラリ構成が崩れなく更新表示される | `ST-STAT-001_02_listening_stats_periods.png` |
| 4 | タイトルバー「表示(_V)」→「右側下部拡張タブ」→「ダッシュボード」（`ViewRightExtensionDashboardMenuItem`）をクリックする | `ListeningStatsView` が開き、`TotalPlayCountText`, `TotalListeningTimeText`, `LastPlayedAtText` がエラーなく表示される | `ST-STAT-001_03_dashboard_panel.png` |

---

## 4. 合否判定基準

### PASS 条件（すべて満たすこと）
- [ ] 再生済み楽曲が「最近再生した曲」一覧へ再生日時付きで表示されること（`CN-STAT-001`）。
- [ ] 「リスニング統計」画面の 4 期間切替（今週／今月／今年／全期間）でクラッシュ・見切れ・NaN 表示が発生しないこと（`CN-STAT-002`, `CN-STAT-004`, `CN-STAT-008`）。
- [ ] 右側拡張タブ「ダッシュボード」の累計再生指標が正常に表示されること。
- [ ] 実行中の NLog `ERROR` および XAML `BindingError` が 0 件であること。

### FAIL / BLOCKED 判定基準
- **FAIL**: 再生履歴が空のまま、統計画面の期間切替でクラッシュ・数値異常、または `ERROR` / `BindingError` が発生した場合。
- **BLOCKED**: オーディオ出力デバイス不在により楽曲再生完了を発生させられない場合。

---

## 5. 備考・気づき記録ガイド（Observations / Notes）

合否が `PASS` であっても、実行中に以下のような観察事項があれば必ず `results.json` の `observations` / `notes` へ記録すること：
- 統計カード・グラフ・TOP 10 リストのウィンドウ幅縮小時のレスポンシブ視認性（`category: "ui_ux"`）
- 1 秒トラック完了時の再生回数カウント計上条件（閾値秒数や完了割合）の確認（`category: "spec_question"`）
- 期間切替時の再集計・再描画レスポンス（`category: "performance"`）
- 統計データ検証に必要な最小再生時間に関するフィクスチャ知見（`category: "test_infra"`）
