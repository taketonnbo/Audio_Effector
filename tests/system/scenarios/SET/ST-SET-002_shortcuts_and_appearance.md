# ST-SET-002: キーボードショートカット割り当て・実行・外観カスタマイズ

| 項目 | 内容 |
| :--- | :--- |
| **シナリオ ID** | `ST-SET-002` |
| **対象領域 (`<AREA>`)** | `SET`（[設計/原典/index.md](../../../../設計/原典/index.md) の領域コード） |
| **関連原典 ID** | `CN-SET-004`, `CN-SET-007`, `CN-SET-INV-003` |
| **優先度** | `P1` |
| **ステータス** | `Active` |
| **想定所要時間** | 約 60 秒 |

---

## 1. 検証目的

- 設定ダイアログ（`SettingsDialog`）の「ショートカット」カテゴリでキーボードショートカットの割り当て・重複ガード（衝突検知）およびデフォルトリセットが機能し、メイン画面で割り当てたショートカットが実行できることを検証する（`CN-SET-004`, `CN-SET-INV-003`）。
- 「外観・背景」カテゴリ（`AppearanceBackgroundSettingsPanel`）で対象タブ（`TabBackgroundTargetComboBox`）と背景種別（`TabBackgroundTypeComboBox`）の切替および「共通設定に戻す」（`ResetTabBackgroundButton`）が崩れなく動作することを検証する（`CN-SET-007`）。

---

## 2. 前提条件・テストデータ

- **環境状態**: `tools/system_test_env.ps1 -Action Setup` によりクリーン起動済みであること。
- **使用フィクスチャ**: 任意（再生中・停止中いずれでも確認可能）。
- **初期画面状態**: メインウィンドウ表示中。

---

## 3. 操作手順とエビデンス撮影ポイント

> [!IMPORTANT]
> 操作対象は `Audio Effector` のメインウィンドウおよび設定ダイアログ（`SettingsDialog`）に厳格限定する。OS 全体のグローバルホットキー競合を避けるため、ローカルショートカット検証を中心に行うこと。`Snapshot`（UI ツリー取得）で要素を確認したうえで操作すること。

| 手順 | 操作内容（Windows-MCP） | 確認・期待する UI 変化 | エビデンス PNG ファイル名（任意） |
| :---: | :--- | :--- | :--- |
| 1 | 左サイドバー下部の「設定」（`SettingsSidebarButton`）を開き、左カテゴリ一覧（`CategoryListBox`）で「外観・背景」を選択する | `AppearanceBackgroundSettingsPanel` が表示され、`TabBackgroundTargetComboBox` や `TabBackgroundTypeComboBox` が操作可能である | `ST-SET-002_01_appearance_panel.png` |
| 2 | 「背景の種類」コンボボックスを切り替えて設定状態文言（`TabBackgroundStatusTextBlock`）の変化を確認した後、「共通設定に戻す」（`ResetTabBackgroundButton`）をクリックする | 選択状態に応じて UI 活性状態とステータステキストが更新され、「共通設定に戻す」で正常にリセットされる | `ST-SET-002_02_appearance_reset.png` |
| 3 | 左カテゴリ一覧で「ショートカット」を選択し、任意のアクション入力欄（`ShortcutInputBox`、例: 音量を上げる等）へ未使用のキー組み合わせを割り当てる | 入力したキー表記が `ShortcutInputBox` に反映される | `ST-SET-002_03_shortcut_assigned.png` |
| 4 | 既に他アクションへ割り当て済みのキー組み合わせを別アクションへ入力し、重複ガード挙動を確認したうえで、設定ダイアログの「閉じる」ボタンをクリックする | 重複割り当てが適切にガード／警告され（`CN-SET-INV-003`）、ダイアログを閉じた後もメインウィンドウでショートカット操作がクラッシュなく動作する | `ST-SET-002_04_shortcut_guard_and_close.png` |

---

## 4. 合否判定基準

### PASS 条件（すべて満たすこと）
- [ ] 「外観・背景」カテゴリでタブ対象・背景種別の切替および「共通設定に戻す」が正常動作すること（`CN-SET-007`）。
- [ ] 「ショートカット」カテゴリでキー割り当てが反映され、重複割り当て時に整合性ガードが働くこと（`CN-SET-004`, `CN-SET-INV-003`）。
- [ ] 設定ダイアログ終了後にメイン画面のレイアウト崩れや操作不能が発生しないこと。
- [ ] 実行中の NLog `ERROR` および XAML `BindingError` が 0 件であること。

### FAIL / BLOCKED 判定基準
- **FAIL**: カテゴリ切替でクラッシュする、重複ショートカットが無警告で二重登録される、外観設定後に UI が読めなくなる、または `ERROR` / `BindingError` が発生した場合。
- **BLOCKED**: 環境要因（MCP 接続断、OS 予約キーとの干渉等）によりキー入力手順を完遂できない場合。

---

## 5. 備考・気づき記録ガイド（Observations / Notes）

合否が `PASS` であっても、実行中に以下のような観察事項があれば必ず `results.json` の `observations` / `notes` へ記録すること：
- `ShortcutInputBox` のフォーカス状態・入力待ち表示の分かりやすさ（`category: "ui_ux"`）
- 重複キー入力時のエラー／警告メッセージ表現の明瞭さ（`category: "spec_question"`）
- 背景種別切替時のメインウィンドウ反映レスポンス（`category: "performance"`）
- Windows-MCP `Shortcut` ツールでの特殊キー送信互換性メモ（`category: "test_infra"`）
