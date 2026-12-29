# ST-APP-001: クリーン起動・全主要画面遷移・通常終了の安定性確認

| 項目 | 内容 |
| :--- | :--- |
| **シナリオ ID** | `ST-APP-001` |
| **対象領域 (`<AREA>`)** | `APP`（[設計/原典/index.md](../../../../設計/原典/index.md) の領域コード） |
| **関連原典 ID** | `CN-APP-003`, `CN-APP-005`, `CN-APP-INV-003` |
| **優先度** | `P0` |
| **ステータス** | `Active` |
| **想定所要時間** | 約 60 秒 |

---

## 1. 検証目的

- クリーン状態の `%APPDATA%\AudioEffector` から `AudioEffector.exe` を起動し、メインウィンドウが応答不能やレイアウト崩れなく描画されることを検証する（`CN-APP-003`）。
- 左サイドバー（`SidebarControl`）の全主要ナビゲーション画面（すべての曲・アルバム・アーティスト・フォルダ・お気に入り・プレイリスト・最近再生した曲・リスニング統計・イコライザー）を連続遷移し、各画面がクラッシュや例外なく表示されることを検証する（`CN-APP-005`, `CN-APP-INV-003`）。
- タイトルバーの「ファイル(_F)」→「アプリを終了」またはウィンドウ閉じるボタンによる通常終了がハングせず完了することを検証する。

---

## 2. 前提条件・テストデータ

- **環境状態**: `tools/system_test_env.ps1 -Action Setup` により `%APPDATA%\AudioEffector` 退避済み・クリーン状態で隔離ビルドの `AudioEffector.exe` が起動済みであること。
- **使用フィクスチャ**: なし（空ライブラリ状態での起動・画面遷移の安定性を確認）。
- **初期画面状態**: メインウィンドウが表示され、再生停止中であること。

---

## 3. 操作手順とエビデンス撮影ポイント

> [!IMPORTANT]
> 操作対象は `Audio Effector` のウィンドウおよび子ダイアログに厳格限定する。`Snapshot`（UI ツリー取得）で要素を確認したうえで操作すること。

| 手順 | 操作内容（Windows-MCP） | 確認・期待する UI 変化 | エビデンス PNG ファイル名（任意） |
| :---: | :--- | :--- | :--- |
| 1 | `Snapshot` でメインウィンドウ（`TitleBarView`, `SidebarControl`, `MainWorkspaceRootGrid`, `StatusBarView`）の描画を確認する | タイトルバー・左サイドバー・メインコンテンツ・下部ステータスバーが崩れなく表示されている | `ST-APP-001_01_clean_launch.png` |
| 2 | 左サイドバーへカーソルを移動して展開し、「すべての曲」「アルバム」「アーティスト」「フォルダ」を順にクリックする | 各ビュー（`AllSongsView`, `LibraryView`, `ArtistsView`, `FolderView`）へ滑らかに切り替わり、パンくずリスト（`BreadcrumbBarView`）が追従する | `ST-APP-001_02_library_views.png` |
| 3 | 左サイドバーの「お気に入り」「プレイリスト」「最近再生した曲」「リスニング統計」「イコライザー」を順にクリックする | 各ビュー（`FavoritesView`, `PlaylistSelectorView`, `RecentView`, `LibraryStatsView`, `EqualizerView`）がクラッシュや見切れなく表示される | `ST-APP-001_03_feature_views.png` |
| 4 | タイトルバー右側の「右側パネル開閉」トグル（`RightPanelToggleButton`）または「表示(_V)」→「右側情報パネル」をクリックして開閉を確認する | 右側情報パネルがスムーズに開閉し、レイアウト崩れが発生しない | `ST-APP-001_04_right_panel_toggle.png` |
| 5 | タイトルバーの「ファイル(_F)」→「アプリを終了」（`FileExitMenuItem`）をクリックする | 確認ダイアログ等でハングすることなくメインウィンドウが閉じ、`AudioEffector.exe` プロセスが正常終了する | — |

---

## 4. 合否判定基準

### PASS 条件（すべて満たすこと）
- [ ] クリーン起動直後にメインウィンドウが正常描画され、フリーズ・応答不能がないこと。
- [ ] 全主要サイドバー画面の連続遷移および右側パネル開閉でクラッシュ・見切れ・重なりが発生しないこと。
- [ ] 通常終了操作でプロセスが残留せず終了すること。
- [ ] 実行中の NLog `ERROR` および XAML `BindingError` が 0 件であること。

### FAIL / BLOCKED 判定基準
- **FAIL**: 起動失敗、画面遷移時のクラッシュ・フリーズ、レイアウト崩れ、終了時のハング、または想定外の `ERROR` / `BindingError` が 1 件でも発生した場合。
- **BLOCKED**: 環境要因（MCP 接続断、隔離ビルドバイナリ不在等）により手順を完遂できない場合。

---

## 5. 備考・気づき記録ガイド（Observations / Notes）

合否が `PASS` であっても、実行中に以下のような観察事項があれば必ず `results.json` の `observations` / `notes` へ記録すること：
- 初回画面遷移時の描画ちらつきや空状態メッセージの視認性（`category: "ui_ux"`）
- サイドバー自動展開・折りたたみ時の操作感やアニメーション遅延（`category: "performance"`）
- 起動直後の初期表示ビューやパンくず表記の妥当性（`category: "spec_question"`）
- `Snapshot` で認識しにくいコントロール名や `AutomationProperties.Name` 不足（`category: "test_infra"`）
