# ST-MCP-001: MCP サーバーステータス表示と IPC ライブ操作の UI 即時同期

| 項目 | 内容 |
| :--- | :--- |
| **シナリオ ID** | `ST-MCP-001` |
| **対象領域 (`<AREA>`)** | `MCP`（[設計/原典/index.md](../../../../設計/原典/index.md) の領域コード） |
| **関連原典 ID** | `CN-MCP-004`, `CN-MCP-005`, `CN-MCP-INV-007` |
| **優先度** | `P1` |
| **ステータス** | `Active` |
| **想定所要時間** | 約 60 秒 |

---

## 1. 検証目的

- タイトルバー「ツール(_T)」→「MCP サーバー状態表示...」（`ToolsMcpStatusMenuItem`）から「MCP サーバー状態」ダイアログ（`McpServerStatusDialog`）を開き、稼働ステータス・Named Pipe IPC パイプ名（`PipeNameTextBox`）・コピーボタン（`CopyPipeNameButton`）が正しく表示されることを検証する（`CN-MCP-004`）。
- ステータスバーまたは IPC 経路から Audio Effector へライブ操作（再生／一時停止・ミュート切替・テーマ変更等）を送出した際、メインウィンドウの UI 状態が Dispatcher 経由でスレッドセーフかつ即座に同期反映されることを検証する（`CN-MCP-005`, `CN-MCP-INV-007`）。

---

## 2. 前提条件・テストデータ

- **環境状態**: `tools/system_test_env.ps1 -Action Setup` によりクリーン起動済み、かつ Named Pipe IPC サーバーが待機状態であること。
- **使用フィクスチャ**: `.agent_logs/system_tests/fixtures/Album_Alpha/03_Long_Sine_660Hz_30s.wav`（IPC 再生・一時停止同期を確認する場合）。
- **初期画面状態**: メインウィンドウ表示中、下部ステータスバー表示中。

---

## 3. 操作手順とエビデンス撮影ポイント

> [!IMPORTANT]
> 操作対象は `Audio Effector` のウィンドウおよび子ダイアログ（`McpServerStatusDialog`）に厳格限定する。`Snapshot`（UI ツリー取得）で要素を確認したうえで操作すること。

| 手順 | 操作内容（Windows-MCP） | 確認・期待する UI 変化 | エビデンス PNG ファイル名（任意） |
| :---: | :--- | :--- | :--- |
| 1 | タイトルバーの「ツール(_T)」→「MCP サーバー状態表示...」（`ToolsMcpStatusMenuItem`）をクリックする | 「MCP サーバー状態」ダイアログが開き、`StatusBadgeTextBlock`, `StatusDetailTextBlock`, `PipeNameTextBox` に接続待機状態とパイプ名が表示される | `ST-MCP-001_01_mcp_status_dialog.png` |
| 2 | `CopyPipeNameButton` をクリックし、ダイアログの「閉じる」ボタンで閉じる | クラッシュや例外なくパイプ名がコピーされ、メインウィンドウへ復帰する | `ST-MCP-001_02_pipe_copied_and_closed.png` |
| 3 | IPC ライブ操作が可能な環境では、表示された Named Pipe に対して状態取得（`get_status` 等）および再生／一時停止またはミュート切替コマンドを送信し、メインウィンドウの UI 変化を確認する（※IPC クライアント未起動時は手順 1〜2 の確認と設定ダイアログ内 MCP 既定起動モード表示確認に留め、備考へ記録する） | IPC 経由の操作結果が UI スレッド例外なしで即座にメインウィンドウ（再生アイコン／ミュートアイコン等）へ同期反映される | `ST-MCP-001_03_ipc_ui_synced.png` |

---

## 4. 合否判定基準

### PASS 条件（すべて満たすこと）
- [ ] 「MCP サーバー状態」ダイアログに稼働ステータスと IPC パイプ名が正しく表示されること（`CN-MCP-004`）。
- [ ] パイプ名コピーおよびダイアログ開閉でクラッシュ・フリーズが発生しないこと。
- [ ] IPC ライブ操作実行時にメインウィンドウ UI がスレッド例外なく即時同期すること（`CN-MCP-005`, `CN-MCP-INV-007`）。
- [ ] 実行中の NLog `ERROR` および XAML `BindingError` が 0 件であること。

### FAIL / BLOCKED 判定基準
- **FAIL**: MCP 状態ダイアログが開かない／パイプ名が空、IPC 操作時に UI スレッド例外・フリーズ・状態不一致、または `ERROR` / `BindingError` が発生した場合。
- **BLOCKED**: テスト実行環境で Named Pipe 接続が権限・セキュリティ制限により遮断された場合（`BLOCKED` として記録）。

---

## 5. 備考・気づき記録ガイド（Observations / Notes）

合否が `PASS` であっても、実行中に以下のような観察事項があれば必ず `results.json` の `observations` / `notes` へ記録すること：
- ステータスバッジの色・文言・説明テキストの分かりやすさ（`category: "ui_ux"`）
- IPC コマンド送出から UI 反映までの体感遅延（`category: "performance"`）
- `AudioEffector_Debug` と本番構成で Named Pipe 名が異なる点の視認性（`category: "spec_question"`）
- テスト実行中に IPC クライアントを併用する際の自動化手順メモ（`category: "test_infra"`）
