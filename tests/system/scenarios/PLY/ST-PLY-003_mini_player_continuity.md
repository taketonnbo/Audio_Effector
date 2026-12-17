# ST-PLY-003: メイン画面 ⇔ ミニプレイヤー切替の連続再生

| 項目 | 内容 |
| :--- | :--- |
| **シナリオ ID** | `ST-PLY-003` |
| **対象領域 (`<AREA>`)** | `PLY`（[設計/原典/index.md](../../../../設計/原典/index.md) の領域コード） |
| **関連原典 ID** | `CN-PLY-013`, `CN-APP-003` |
| **優先度** | `P0` |
| **ステータス** | `Active` |
| **想定所要時間** | 約 60 秒 |

---

## 1. 検証目的

- メインウィンドウで楽曲を再生中に「ウィンドウ(_W)」→「ミニプレイヤーへ切替」（`WindowMiniPlayerMenuItem`）を実行した際、再生が途切れずミニプレイヤー（`MiniPlayerWindow`）へシームレスに引き継がれることを検証する（`CN-PLY-013`）。
- ミニプレイヤー上から再生／一時停止（`BarPlayPauseButton`）や元に戻すボタン（`StandardRestoreButton`）でメインウィンドウへ復帰した際も、再生状態と楽曲情報が整合しウィンドウ表示崩れがないことを検証する（`CN-PLY-013`, `CN-APP-003`）。

---

## 2. 前提条件・テストデータ

- **環境状態**: `tools/system_test_env.ps1 -Action Setup` によりクリーン起動済み、かつ `.agent_logs/system_tests/fixtures/` をスキャン済みであること。
- **使用フィクスチャ**: `.agent_logs/system_tests/fixtures/Album_Alpha/03_Long_Sine_660Hz_8s.wav`（再生時間 8 秒の正弦波 WAV）。
- **初期画面状態**: メインウィンドウ表示中、リピート ON にしておくと 8 秒経過後も再生状態を安定して確認しやすい。

---

## 3. 操作手順とエビデンス撮影ポイント

> [!IMPORTANT]
> 操作対象は `Audio Effector` のメインウィンドウおよびミニプレイヤーウィンドウ（`MiniPlayerWindow`）に厳格限定する。`Snapshot`（UI ツリー取得）で要素を確認したうえで操作すること。

| 手順 | 操作内容（Windows-MCP） | 確認・期待する UI 変化 | エビデンス PNG ファイル名（任意） |
| :---: | :--- | :--- | :--- |
| 1 | 「すべての曲」から `Long Sine 660Hz 8s` の再生を開始する | トップバーに再生中曲情報が表示され、経過時間が進行する | `ST-PLY-003_01_main_playing.png` |
| 2 | タイトルバーの「ウィンドウ(_W)」→「ミニプレイヤーへ切替」（`WindowMiniPlayerMenuItem`）をクリックする | メインウィンドウが非表示になり、ミニプレイヤー（タイトル `Mini Player`）が表示され、同一曲の再生が途切れず継続する | `ST-PLY-003_02_mini_player_active.png` |
| 3 | ミニプレイヤー上の再生／一時停止ボタン（`BarPlayPauseButton`、ToolTip「再生 / 一時停止」）を 2 回クリックして一時停止・再開を確認する | ミニプレイヤー上のボタン操作で一時停止・再開が正しく切り替わる | `ST-PLY-003_03_mini_player_controls.png` |
| 4 | ミニプレイヤー上の「元に戻す」ボタン（`StandardRestoreButton`、ToolTip「元に戻す」）をクリックする | ミニプレイヤーが閉じてメインウィンドウが復帰し、再生状態および曲情報・経過時間が引き継がれている | `ST-PLY-003_04_restored_to_main.png` |

---

## 4. 合否判定基準

### PASS 条件（すべて満たすこと）
- [ ] メイン画面 → ミニプレイヤー切替時に再生が停止・リセットされず継続すること。
- [ ] ミニプレイヤー上の再生／一時停止および「元に戻す」操作が正常に機能すること。
- [ ] メインウィンドウ復帰後にウィンドウ座標・レイアウト崩れや二重表示がないこと。
- [ ] 実行中の NLog `ERROR` および XAML `BindingError` が 0 件であること。

### FAIL / BLOCKED 判定基準
- **FAIL**: 切替時に再生が止まる、ミニプレイヤーが表示されない／メイン画面へ戻せない、クラッシュまたは `ERROR` / `BindingError` が発生した場合。
- **BLOCKED**: オーディオ出力デバイス不在により再生が開始できない、または環境要因でウィンドウ切替操作が完遂できない場合。

---

## 5. 備考・気づき記録ガイド（Observations / Notes）

合否が `PASS` であっても、実行中に以下のような観察事項があれば必ず `results.json` の `observations` / `notes` へ記録すること：
- ミニプレイヤー切替・復帰時のウィンドウ表示位置やちらつき（`category: "ui_ux"`）
- 切替アニメーションや復帰レスポンスの体感遅延（`category: "performance"`）
- 標準デザインと正方形デザインでの操作要素差異に関する確認点（`category: "spec_question"`）
- ミニプレイヤーウィンドウの `Snapshot` 取得・フォーカス切替の安定性（`category: "test_infra"`）
