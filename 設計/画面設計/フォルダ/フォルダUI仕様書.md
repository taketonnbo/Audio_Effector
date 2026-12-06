# フォルダ UI仕様書

## 1. 概要 (Overview)

ローカルストレージ内のフォルダ階層を探索し、指定フォルダ内の音声ファイルを直接ブラウズ・スキャン・再生するファイルエクスプローラー画面。

- **主要操作対象オブジェクト**: ローカルディレクトリ、[楽曲 (`Track`)](../../主要オブジェクト/01_楽曲_Track.md)
- **ユーザー体験**: タグ付けが未整理な音源ファイルの直接再生、新規音楽フォルダの追加スキャン、フォルダ構造に基づいた直感的なブラウジング。

---

## 2. 実装イメージ（モックアップ）

### 2.1 ASCIIモックアップ

```text
+--------------------------------------------------------------------------------------------------------------------+
| [📁 フォルダをスキャン / 追加]    パス: C:\Users\Music\Hi-Res Audio                     [▶ フォルダ内全曲を再生]   |
+------------------------------------+-------------------------------------------------------------------------------+
| フォルダツリー                     | 含まれる楽曲ファイル (18 ファイル)                                            |
|------------------------------------|-------------------------------------------------------------------------------|
| v [📁] Hi-Res Audio                |    | #  | ファイル名                    | タイトル         | アーティスト | 時間  |
|   > [📁] 2024 New Releases         |----+----+-------------------------------+------------------+--------------+-------|
|   v [📁] Electronic & Synth        | || | 01 | 01_Midnight_City.flac         | Midnight City    | M83          | 04:03 |
|       [📁] Daft Punk               |    | 02 | 02_Get_Lucky.flac             | Get Lucky        | Daft Punk    | 06:09 |
|       [📁] M83                     |    | 03 | 03_Instant_Crush.flac         | Instant Crush    | Daft Punk    | 05:37 |
|   > [📁] Rock & Alternative        |    | 04 | 04_Lose_Yourself.flac         | Lose Yourself    | Daft Punk    | 05:53 |
|   > [📁] Soundtracks               |    | 05 | 05_Giorgio_by_Moroder.flac    | Giorgio by M...  | Daft Punk    | 09:04 |
|                                    |    | ...| ...                           | ...              | ...          | ...   |
+------------------------------------+-------------------------------------------------------------------------------+
  ^ 階層ツリー (TreeView)              ^ 選択フォルダ内ファイルデータグリッド (UI仮想化対応)
```

> **構想要素に関する注記**: 上記ASCIIモックアップの2ペイン型フォルダツリー・ファイル一覧エクスプローラーは拡張構想（関連Issue: #233）です。`FolderView.xaml` / `FolderViewModel.cs`（Issue #171 / #732）では現在指定済みフォルダ（`CurrentFolderPath` / `DisplayFolderPath`）の表示カード、「`SELECT FOLDER`」（フォルダ選択のみ）・「クイックアクセスに登録」・「フォルダを指定してスキャン」・「指定済みのフォルダをスキャン」（差分再スキャン同期）の操作ボタン、スキャン進捗インジケーター（`ProgressBar` および進捗率・同期結果ステータステキスト）、**クイックアクセスフォルダ一覧**（複数フォルダ登録・カスタム命名・名称変更・削除・ワンクリック切替スキャン）、**最近スキャンしたフォルダ履歴**（最大10件の自動記録・再スキャン・クイックアクセス登録・個別削除・確認付き全クリア）、ならびに `AppSettings`（`LastLibraryPath` / `QuickAccessFolders` / `RecentScannedFolders`）への永続化を提供します。

### 2.2 Figmaモックアップ
- [Figmaデザイン（準備中 / 別タスクにて作成予定）](#)

---

## 3. 画面配置とペインレイアウト

- **位置付け**: `MainWindow` の中央ワークスペース列（`CurrentViewType = Folders`、`DataContext = MainViewModel.Folder`）。
- **基本レイアウト (`FolderView.xaml` / `FolderViewModel.cs`)**:
  - ワークスペース全体を `ScrollViewer`（縦スクロール対応）でラップし、最大幅 `760px` の中央カラムに以下のセクションを縦配置する：
    1. **現在の指定済みフォルダカード**: `DisplayFolderPath`（未設定時は案内文言、設定時はフルパス＋ToolTip）、「`SELECT FOLDER`」ボタン（`OpenFolderCommand` / `SelectFolderCommand`：フォルダを選択し `AppSettings.Library.LastLibraryPath` へ保存）、および「クイックアクセスに登録」ボタン（`PinCurrentFolderToQuickAccessCommand`）。
    2. **ライブラリスキャン操作カード**: 「フォルダを指定してスキャン」ボタン（`ScanNewFolderCommand`：フォルダ選択＋保存＋即時スキャン）と「指定済みのフォルダをスキャン」ボタン（`RescanCurrentFolderCommand`：現在のフォルダを対象に差分再スキャンし、追加・削除・更新された楽曲およびアルバムを同期）。
    3. **スキャン進捗インジケーター領域**: `IsScanning = True` の間のみ表示される `ProgressBar`（`ScanProgress` `0.0`〜`1.0`、`ScanProgress <= 0` の間は `IsIndeterminate = True`）とパーセント表示（`ScanProgressPercent`）。また、フォルダタブ表示中は `MainWindow` 側の全画面 `LOADING...` オーバーレイを抑止し、本インジケーターのみで進捗を表示する。
    4. **ステータスメッセージバナー**: `ScanStatusText` に応じて同期完了サマリー（追加・削除・更新曲数および総曲数・総アルバム数）または警告メッセージを表示。
    5. **クイックアクセスフォルダカード**: 「＋ フォルダを追加」ボタン（`AddQuickAccessFolderCommand`）および登録済みフォルダ一覧（`QuickAccessFolders`）。各行にカスタム命名された表示名（`DisplayName`）・フルパス（`Path`）・現在選択中アクセントバー（`IsCurrent`）・「スキャン」（`ScanQuickAccessFolderCommand`）・「名前変更」（`RenameQuickAccessFolderCommand`）・「削除」（`RemoveQuickAccessFolderCommand`）を配置し、`AppSettings.Library.QuickAccessFolders` へ永続化する。
    6. **最近スキャンしたフォルダ履歴カード**: 「履歴をクリア」ボタン（`ClearRecentFoldersCommand`、破壊的操作確認ダイアログ付き）および履歴一覧（`RecentScannedFolders`、最大 `LibrarySettings.MaxRecentScannedFolders` 件・新しい順）。各行にフォルダ名・最終スキャン日時・フルパス・「スキャン」（`ScanRecentFolderCommand`）・「登録／登録済み」（`PinRecentFolderToQuickAccessCommand`）・「削除」（`RemoveRecentFolderCommand`）を配置し、`AppSettings.Library.RecentScannedFolders` へ永続化する。
- **2ペイン拡張設計時（Issue #233）のグリッド構造**:
  - 行0 (`Auto`): ツールバー（フォルダ追加・スキャンボタン、現在パス表示、一括再生ボタン）。
  - 行1 (`*`): 2列構成（列0: フォルダツリー `280px / Auto`、列Splitter: `4px`、列1: 楽曲ファイル一覧 `*`）。
- **サイズ要件**: ワークスペースの幅・高さに100%追従。

---

## 4. デザイントークンの適用

| トークン名 | カラー見本 (Preview) | カラーコード | 用途 |
| :--- | :---: | :--- | :--- |
| `WindowBackgroundBrush` | <span style="background-color:#161920;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #161920</span> | `#161920` | 背面ワークスペースおよびタブ背景オーバーレイ（ルート `Grid` は `Transparent` とし Issue #130 のタブ背景レイヤーを透過表示） |
| `PanelBackgroundBrush` | <span style="background-color:#1B2028;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #1B2028</span> | `#1B2028` | ツールバーおよびツリー背景 |
| `ControlBackgroundHighlightBrush` | <span style="background-color:#2F3746;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #2F3746</span> | `#2F3746` | ツリーノードおよび行ホバー背景 |
| `NeonCyanBrush` | <span style="background-color:#00FFFF;color:#161920;padding:2px 8px;border-radius:3px;">■ #00FFFF</span> | `#00FFFF` | 主要操作ボタン、選択バー（3px） |
| `BorderBrush` | <span style="background-color:#343E4E;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #343E4E</span> | `#343E4E` | スプリッターおよび境界線 |
| `TextForegroundBrush` | <span style="background-color:#F0F4F8;color:#161920;padding:2px 8px;border-radius:3px;">■ #F0F4F8</span> | `#F0F4F8` | 主要テキスト |
| `MutedTextForegroundBrush` | <span style="background-color:#718096;color:#161920;padding:2px 8px;border-radius:3px;">■ #718096</span> | `#718096` | ファイル名、パス表示 |

---

## 5. 構成要素と共通コントロール

1. **ツールバー**:
   - `PrimaryButton`: 「フォルダをスキャン / 追加」（ダイアログを開きライブラリ対象フォルダを指定）。
   - パス表示: 現在選択されているフォルダのフルパス表示。
   - `SecondaryButton`: 「フォルダ内全曲を再生」。
2. **左ペイン（フォルダツリー）**:
   - 階層型 `TreeView`（展開/折りたたみアイコン、フォルダアイコン、フォルダ名）。
   - 選択時ネオンシアンハイライト。
3. **右ペイン（ファイル一覧）**:
   - `VirtualizedListBox` / `DataGrid`: ファイル名、トラック番号、曲名、アーティスト、再生時間、ファイルサイズ、形式。
   - 行選択時の左端ネオンシアンアクセント縦バー（幅3px）。

---

## 6. アニメーションとインタラクション

- **ツリーノードクリック**: 対象フォルダ内の音声ファイルを右ペインへ即時ロード。
- **ファイル行ダブルクリック**: 該当音声ファイルを即時再生（`PlayTrackCommand`）。
- **右クリック（フォルダツリー）**:
  - 「フォルダ内全曲を再生」「次に再生」「最後に再生（キューに追加）」
  - 「エクスプローラーで開く」
- **右クリック（ファイル行）**:
  - 「再生」「キューに追加」「プレイリストに追加」「プロパティ」「ファイルの場所を開く」
- **ドラッグ＆ドロップ (D&D)**:
  - 外部エクスプローラーからフォルダまたは音声ファイルをウィンドウへD&Dして即時インポート。
  - 選択した楽曲ファイルを右側再生キューパネルへD&D。

---

## 7. パフォーマンス最適化要件

- 大規模なディレクトリ構造でも快適に操作できるよう、フォルダツリーはオンデマンド遅延読み込み（Lazy Loading）を採用。
- 右ペインの楽曲一覧にはUI仮想化を必須適用：
  ```xml
  VirtualizingPanel.IsVirtualizing="True"
  VirtualizingPanel.VirtualizationMode="Recycling"
  VirtualizingPanel.ScrollUnit="Pixel"
  ScrollViewer.CanContentScroll="True"
  ```
- 高負荷エフェクトは排除。

---

## 8. 関連Issue・仕様書

- [主要オブジェクト仕様: 楽曲 (`Track`)](../../主要オブジェクト/01_楽曲_Track.md)
- [インタラクション標準化ガイドライン](../../主要オブジェクト/インタラクション標準化ガイドライン.md)
- [ユースケース: 楽曲ライブラリ管理](../../ユースケース/02_楽曲ライブラリ管理.md)
- [デザイントークン仕様書](../../デザインシステム/01_デザイントークン仕様書.md)
- [共通コントロールスタイル仕様書](../../デザインシステム/02_共通コントロールスタイル仕様書.md)
- [共通パフォーマンス設計方針](../../詳細設計/速度改善/00_共通パフォーマンス設計方針.md)
- 共通スタイル同期（#749）: FolderView.xaml の設定カード・進捗パネルへ SurfacePanelBorderStyle、バナー・履歴行へ SurfaceCardBorderStyle を適用。
- 共通スタイル同期（#750）: `FolderView.xaml` の重複ボタンスタイルを撤去し、`PrimaryButtonStyle` / `SecondaryButtonStyle` / `AccentOutlineButtonStyle` へ統一。
- 二重透過解消同期（#755）: `FolderView.xaml` のクイックアクセス／最近スキャン履歴行における入れ子透過サーフェスを `ZebraOddBackgroundBrush`＋`SurfaceCardBorderBrush` へ変更し、二重透過による過度な暗転・白飛びを防止。

- レイヤー境界分離同期（#820）: `FolderViewModel` のディレクトリ存在確認を `IFileSystemService` ポート経由へ移譲（UI 仕様への変更なし）。
- UI 関心事分離同期（#814）: `QuickAccessFolderEntry`・`RecentScannedFolderEntry` から表示整形プロパティを削除し、Presentation 層の `QuickAccessFolderItemViewModel` / `FolderHistoryItemViewModel` へ一本化（UI 仕様への変更なし）。
- 内部型同期（#868）: `QuickAccessFolderEntry`・`RecentScannedFolderEntry` の `AudioEffector.Domain.ValueObjects` 移設・不変化（`FolderPath` VO 採用）に伴い `FolderViewModel` / アイテム ViewModel を追従（UI 仕様への変更なし）。
- 1 対 1 リファクタリング同期（#894）: `ISettingsService` の非同期単一公開統一に伴い、`FolderViewModel` の設定読み書きを `SettingsSyncRunner`（`LoadSettingsAsync` / `UpdateSettingsAsync`）へ追従（UI 仕様への変更なし）。
