# ST-PQ-001: 2 層再生キュー操作（「次に再生」「最後に再生」・任意曲再生）

| 項目 | 内容 |
| :--- | :--- |
| **シナリオ ID** | `ST-PQ-001` |
| **対象領域 (`<AREA>`)** | `PQ`（[設計/原典/index.md](../../../../設計/原典/index.md) の領域コード） |
| **関連原典 ID** | `CN-PQ-001`, `CN-PQ-004`, `CN-PQ-005`, `CN-PQ-006`, `CN-PQ-INV-004` |
| **優先度** | `P1` |
| **ステータス** | `Active` |
| **想定所要時間** | 約 60 秒 |

---

## 1. 検証目的

- 再生キュースライドパネル（`PlayQueueSidePanel`）を開き、2 層構造（優先キュー「次に再生」＋通常再生リスト）が視覚的に識別・操作できることを検証する（`CN-PQ-001`）。
- 楽曲の右クリックメニューから「次に再生」（`PlayNextCommand`）および「最後に再生（キューに追加）」（`EnqueueTrackCommand`）を実行した際、優先キューと末尾追加が期待順で反映されることを検証する（`CN-PQ-004`, `CN-PQ-005`）。
- 再生キュー内の任意曲をクリック／右クリック「再生」（`PlayFromQueueCommand`）で即座に再生切替でき、現在再生中インジケータと整合することを検証する（`CN-PQ-006`, `CN-PQ-INV-004`）。

---

## 2. 前提条件・テストデータ

- **環境状態**: `tools/system_test_env.ps1 -Action Setup` によりクリーン起動済み、かつ `.agent_logs/system_tests/fixtures/` をスキャン済みであること。
- **使用フィクスチャ**: `.agent_logs/system_tests/fixtures/` 配下の複数トラック（`Sine 440Hz`, `Sine 880Hz`, `Long Sine 660Hz 30s`, `桜と風 (Live & Acoustic)`）。
- **初期画面状態**: 左サイドバー「すべての曲」表示中、再生キューパネルは閉じた状態。

---

## 3. 操作手順とエビデンス撮影ポイント

> [!IMPORTANT]
> 操作対象は `Audio Effector` のウィンドウおよび子ダイアログに厳格限定する。`Snapshot`（UI ツリー取得）で要素を確認したうえで操作すること。

| 手順 | 操作内容（Windows-MCP） | 確認・期待する UI 変化 | エビデンス PNG ファイル名（任意） |
| :---: | :--- | :--- | :--- |
| 1 | 「すべての曲」で `Long Sine 660Hz 30s` を再生し、トップバーの再生キューボタン（ToolTip `Play Queue`）または「表示(_V)」→「再生キュースライドパネル」をクリックする | 右側から「再生キュー」スライドパネル（`PlayQueueSidePanel`）が開き、現在の再生リストが表示される | `ST-PQ-001_01_queue_panel_open.png` |
| 2 | 「すべての曲」で `桜と風 (Live & Acoustic)` を右クリック →「次に再生」をクリックする | 再生キューパネルの上部（優先キュー／次に再生領域）に `桜と風 (Live & Acoustic)` が割り込み追加される | `ST-PQ-001_02_play_next_added.png` |
| 3 | 「すべての曲」で `Minimal MP3 Frame` を右クリック →「最後に再生（キューに追加）」をクリックする | 再生キュー末尾に `Minimal MP3 Frame` が追加される | `ST-PQ-001_03_enqueue_last_added.png` |
| 4 | トップバーの「次曲」ボタンをクリックする | 優先キュー先頭の `桜と風 (Live & Acoustic)` が優先して再生される | `ST-PQ-001_04_priority_track_played.png` |
| 5 | 再生キュー内の任意曲を右クリック →「再生」（`PlayFromQueueCommand`）し、別曲で「キューから削除」をクリックする | 指定曲が即座に再生開始され、削除した曲のみがキューから取り除かれて他曲の整合が保たれる | `ST-PQ-001_05_play_and_remove_from_queue.png` |

---

## 4. 合否判定基準

### PASS 条件（すべて満たすこと）
- [ ] 「次に再生」が通常再生リストより優先して次曲再生されること（`CN-PQ-004`）。
- [ ] 「最後に再生（キューに追加）」がキュー末尾へ追加されること（`CN-PQ-005`）。
- [ ] 再生キュー内からの任意曲再生および個別削除がクラッシュや曲ズレなく動作すること（`CN-PQ-006`, `CN-PQ-INV-004`）。
- [ ] 実行中の NLog `ERROR` および XAML `BindingError` が 0 件であること。

### FAIL / BLOCKED 判定基準
- **FAIL**: 優先キュー順が無視される、キュー表示が更新されない、任意曲再生／削除で例外・`BindingError` が発生した場合。
- **BLOCKED**: オーディオ出力デバイス不在により再生切替検証を完遂できない場合。

---

## 5. 備考・気づき記録ガイド（Observations / Notes）

合否が `PASS` であっても、実行中に以下のような観察事項があれば必ず `results.json` の `observations` / `notes` へ記録すること：
- 2 層キュー（優先キュー vs 通常再生リスト）の視覚的区別の分かりやすさ（`category: "ui_ux"`）
- パネル開閉スライドアニメーションの滑らかさ（`category: "performance"`）
- 再生中トラックを削除した場合の挙動確認（`category: "spec_question"`）
- スライドパネル内アイテムの `Snapshot` 識別性（`category: "test_infra"`）
