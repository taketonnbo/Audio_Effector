# プレイリスト内楽曲 UI仕様書

- **対応する原典（Canon）**: [プレイリスト管理 原典](../../../原典/機能要件/04_プレイリスト管理.md) / [楽曲再生・再生制御 原典](../../../原典/機能要件/01_楽曲再生・再生制御.md)
- **実装ファイル**: `PlaylistSelectorView.xaml` / `PlaylistSelectorView.xaml.cs` / `TrackListColumnLayout.cs` / `ResponsiveToolbarPanel.cs` / `PlaylistViewModel.cs`

## 1. 概要

2 ペイン統合ビュー（`PlaylistSelectorView`）の右ペインとして、選択中プレイリスト（`UserPlaylist`）のコンパクト Hero ヘッダー、楽曲内検索、およびドラッグ＆ドロップによる曲順並び替え対応の収録曲一覧（`Track` / `AllSongsTrackItem`）を表示する詳細領域の UI 仕様を定義します。
`DataContext` には `MainViewModel.Playlist`（`PlaylistViewModel`）を使用します。

## 2. 画面イメージ（ASCII モックアップ）

```text
[ワイド幅（1 行配置）]
+----------------------------------------------------------------------------------------------------------+
| +------+  Driving Beats                                                                                  |
| | 2x2  |  32 曲 • 2.2 時間 • 更新: 2026/12/23 10:00                                                      |
| | 84px |  [▶ すべて再生] [シャッフル] [名前変更] [削除]            [プレイリスト内を検索...          ✕]  |
| +------+                                                                                                 |
+----------------------------------------------------------------------------------------------------------+

[狭幅（2 段自動折り返し：1000px ウィンドウ＋左サイドバー展開時など）]
+------------------------------------------------------------------+
| +------+  Driving Beats                                          |
| | 2x2  |  32 曲 • 2.2 時間 • 更新: 2026/12/23 10:00              |
| | 84px |  [▶ すべて再生] [シャッフル] [名前変更] [削除]          |
| +------+  [プレイリスト内を検索...          ✕]                   |
+------------------------------------------------------------------+
|   |   | (☐) | [Art] | #  | ★ | タイトル                  | アーティスト      | アルバム      | 時間  | 形式 | 除外 |
|---+---+-----+-------+----+---+---------------------------+-------------------+---------------+-------+------+------|
| | | ≡ | (☐) | [▶24] | 1  | ★ | Midnight City             | M83               | Hurry Up...   | 04:03 | FLAC |  ✕   |
|   | ≡ | (☐) | [24]  | 2  | ☆ | Starboy                   | The Weeknd        | Starboy       | 03:50 | MP3  |  ✕   |
| ======== (ドラッグ中: NeonCyanBrush 水平挿入ライン) ==================================================== |
|   | ≡ | (☐) | [24]  | 3  | ★ | Get Lucky                 | Daft Punk         | Random Acc... | 06:09 | FLAC |  ✕   |
+------------------------------------------------------------------+
  ^ 左端3pxバー / ドラッグハンドル(≡) / (☐)は転送選択モード時のみ表示                                ^ 除外ボタン
```

## 3. 画面配置とペインレイアウト

- **配置位置**: `PlaylistSelectorView` の右ペイン（`Column 2`, `*`）。`HasSelectedPlaylist == false` のときは中央に未選択案内（「プレイリストを選択してください」）を表示する。
- **レイアウト構造（選択中コンテンツ 3 行 `Grid`）**:
  - `Row 0 (Auto)`: コンパクト Hero ヘッダー（通常 `Padding="16,12"`, 下部 `1px` 境界線）。左に 2×2 カバーアート（通常 `84×84px`／右ペイン幅 `< 480px` 時 `56×56px`）、右にタイトル（`TextWrapping="Wrap"`, 通常 `20pt`／狭幅 `16pt`）・サマリー（`TextWrapping="Wrap"`）・レスポンシブツールバー（`ResponsiveToolbarPanel`, `HorizontalSpacing="12"`, `VerticalSpacing="8"`）。ツールバーは操作ボタン群（`WrapPanel` 4 ボタン）と楽曲内検索ボックス（`MinWidth="160"`, `MaxWidth="280"`）で構成され、十分な幅がある場合は 1 行配置（左: ボタン群、右: 検索欄右寄せ、中間幅では `MinWidth="160"` まで縮小）、狭幅（例: 1000px ウィンドウ＋左サイドバー展開時）では自動で 2 段配置（上段: ボタン群、下段: 検索欄左寄せ・最大 `280px`）へ切り替わる。さらに右ペイン幅 `< 480px` の狭幅時はツールバーをカバーアート下の全幅行（`Grid.Row="1", Grid.ColumnSpan="2"`）へ移動する。
  - `Row 1 (Auto, Height="30")`: 固定列ヘッダー（12 列：`4` / `24` / `Auto` / `32` / `34` / `32` / `2.4*` / `1.5*` / `1.4*` / `58` / `60` / `38`）。`TrackListColumnState`（`Profile="Playlist"`）によりヘッダーと全行の列幅・表示状態を同期し、右ペイン幅 `< 680px` でアルバム列、`< 560px` で形式列、`< 440px` でアーティスト列を段階的に非表示化してタイトル列の表示幅を確保する。縦スクロールバー表示幅に応じて右余白を自動補正する。
  - `Row 2 (*)`: 楽曲リスト `PlaylistTracksListBox`（行高 `36px`, `AllowDrop="True"`）および空状態オーバーレイ。

## 4. 適用するデザインシステム要素

- **サーフェス区分**:
  - **透過対象サーフェス**: コンパクト Hero ヘッダーおよび固定列ヘッダー（`SurfacePanelBorderStyle`）、右ペインおよび `ListBox` 背景は `Transparent`。
  - **不透明維持サーフェス**: 楽曲内検索ボックス（`SearchBoxBorderStyle` / `SearchBoxTextBoxStyle`）、`84×84px` カバーアート枠・`24×24px` サムネイル枠（`ControlBackgroundBrush` / `BorderBrush`）、操作ボタン・形式バッジ・コンテキストメニュー。
- **主要カラートークン**:
  - `NeonCyanBrush`（左端 `3px` 縦バー、お気に入り `★`、再生中曲名、D&D 挿入インジケーター `QueueInsertionAdorner`）
  - `AlwaysNeonCyanBrush` / `OverlaySurfaceBrush`（サムネイル暗幕上の再生中 `▶` アイコン）
  - `DangerBrush`（行末除外 `✕` ボタン前景色、削除ボタン文字・枠線）
  - `TextForegroundBrush`（プレイリスト名 `20pt / Bold`・曲名 `13pt / SemiBold`）、`SecondaryTextForegroundBrush`（サマリー・アーティスト・形式バッジ文字）、`MutedTextForegroundBrush`（ドラッグハンドル `≡`・連番・アルバム・時間・未登録 `☆`）
- **共通コントロールスタイル**:
  - `SurfacePanelBorderStyle`、`PrimaryButtonStyle`、`SecondaryButtonStyle`、`DestructiveButtonStyle`、`HelpInfoButtonStyle`（`HelpInfoButton` / `IconHelp`）、`SearchBoxBorderStyle`、`SearchBoxTextBoxStyle`、`ColumnHeaderTextStyle`、`FormatBadgeBorderStyle`、`StandardListBoxItemStyle`。

## 5. 構成要素と状態表現

- **コンパクト Hero ヘッダー**:
  - `84×84px` 角丸 `6px` 2×2 カバーアート（フォールバック `♪`）、プレイリスト名（`HeroPlaylistTitleText`）および右隣に配置するヘルプボタン `PlaylistTracksHelpButton`（`HelpInfoButton`、`18×18px` / `IconSize="12"`、`PopupPlacement="Left"`。永続識別子による参照維持・追加時重複自動スキップ・ドラッグ＆ドロップ並べ替え制約〔検索中／1 曲以下で無効〕・オフライン楽曲保持と除外可否・名称制約〔最大 100 文字・空不可・同名重複不可（大文字・小文字区別なし）〕を案内。仮想化楽曲行テンプレート内には配置しない）、曲数・総時間サマリー（`SelectedPlaylistSummaryText`：読込前は `読込中...`、読込後の合計再生時間は `TrackDisplayFormatter.FormatTotalDuration` に従い 0 秒以下は `0 分`、0 秒超〜1 分未満は `1分未満`、1 分以上〜1 時間未満は `{0} 分`〔四捨五入整数分〕、1 時間以上は `{0:F1} 時間` で表示）。
  - アクション 4 ボタン：`▶ すべて再生`（`PrimaryButtonStyle`）、`シャッフル`・`名前変更`（`SecondaryButtonStyle`、`InputBox` による最大 100 文字〔`UserPlaylist.MaxNameLength` 統一〕・重複バリデーション付き）、`削除`（`DestructiveButtonStyle`）。一括再生・シャッフル再生はオフライン状態の楽曲を除外して利用可能楽曲のみを対象とする。
  - 楽曲内検索ボックス（クリア `✕` ボタン付き）。1 行・2 段いずれの配置でも `MinWidth="160"` / `MaxWidth="280"` の制約下でクリアボタンの視認性・操作性を維持する。
- **楽曲リスト行（`PlaylistTracksListBox`）**:
  - 左端 `3px` 選択／再生中アクセントバー、ドラッグハンドル `≡`（並び替え可能時 `Cursor="SizeNS"`, `Opacity="0.85"`／検索フィルタ中等 `CanReorderTracks == false` 時は `Cursor="Arrow"`, `Opacity="0.3"`）、機器転送選択 `CheckBox`（`IsSelectionMode == true` 時のみ表示・転送中無効）、`24×24px` サムネイル＋再生中暗幕 `▶`、連番、お気に入り星トグル（`☆`/`★`）、曲名（再生中 `NeonCyanBrush`）、アーティスト、アルバム、時間、形式バッジ（`FormatBadgeBorderStyle`）、プレイリスト除外 `✕` ボタン（`DangerBrush`）。
- **空状態（Empty State）**: `IsTrackListEmpty == true` 時は `TrackListEmptyTitle` / `TrackListEmptySubtitle` を中央表示する（空プレイリスト時と検索 0 件時を出し分け）。未選択時および楽曲 0 件時のいずれの文言にも `TextWrapping="Wrap"`・`TextAlignment="Center"` を適用する。

## 6. インタラクション

- **操作トリガー**:
  - **ダブルクリック再生**: 対象楽曲が利用可能（`IsAvailable == true`）な場合のみ、ダブルクリックでプレイリスト内の利用可能楽曲をコンテキストとして再生開始する（`PlayTrackFromPlaylistCommand`）。オフライン楽曲および子ボタン・`CheckBox`・スクロールバー・余白起点の操作は再生しない。
  - **ドラッグ＆ドロップ曲順並び替え**: `CanReorderTracks == true` のとき左ドラッグ移動がシステム閾値を超えると開始し、`QueueInsertionAdorner`（`NeonCyanBrush` 水平ライン）と上下端 `28px` 進入時の自動スクロール（`14px`/ステップ）を表示、ドロップ時に `ReorderTrackAsync` で即時永続化・サムネイル再計算する。
  - **除外と削除の区別**: 行末 `✕` または右クリック「プレイリストから除外」（`RemoveFromPlaylistCommand`）は、オフライン状態の楽曲を含め `CommonMessageDialog` 確認後に当該プレイリストからのみ除外して情報トーストを発行し、右クリック「ライブラリから削除」（`DeleteTrackCommand`）はライブラリ全体から除外する。
  - **右クリックメニュー**: 再生、次に再生、最後に再生（キューに追加）、お気に入りに追加／解除、プレイリストに追加...（`PlaylistSelectionDialog`）、プレイリストから除外、プロパティ（`TrackPropertiesDialog`）、ファイルの場所を開く、ライブラリから削除。本画面から開く全サブダイアログ（`InputBox` / `CommonMessageDialog` / `PlaylistSelectionDialog` / `TrackPropertiesDialog`）の OS 標準タイトルバーは `WindowThemeHelper` で現在の UI テーマへ即時追従する。オフライン状態の楽曲（`IsAvailable == false`）に対しては、再生・次に再生・最後に再生・プロパティ・ファイルの場所を開くコマンドが無効化および実行抑止される（プロパティ・ファイルの場所を開くは実ファイル不在時も抑止）。
  - **手動リフレッシュ・MCP IPC 自動同期**: 手動画面リフレッシュおよび MCP サーバからの IPC 通知（`sync_playlists` → `SyncPlaylistsFromRepositoryAsync`）時は、現在の楽曲内検索キーワード（`TrackSearchKeyword`）を維持したまま最新のプレイリスト名・収録曲一覧を再同期する。選択中プレイリストが外部から削除されていた場合は選択を解除し、`ViewType.PlaylistTracks` 表示中であれば `ViewType.Playlists` へフォールバックする。また、並び替え・除外・追加等の永続化操作で例外が発生した場合は、元例外を NLog へ記録したうえで `UserFacingErrorMessageResolver` による日本語エラーメッセージを通知し、生の英語例外文字列を露出させない。
  - **Undo / Redo 連携**: 楽曲追加（重複スキップ分を除く差分）・除外（元位置・オフライン曲維持）・曲順並び替え・名称変更・削除（同一 `PlaylistId` スナップショット復元）の UI 操作を共通 `IUndoRedoService` へ記録し、復元後は `SyncPlaylistsFromRepositoryAsync` で表示と永続データを即時同期する（再生キューは変更しない）。
