# 05. WPF 実レンダリング・XAML バインディング・画面結合シナリオ (`IT-UI`)

STA スレッド上の実 WPF ホスト `Window` / `UserControl` / `Dialog` 生成、テーマリソース解決、XAML バインディングエラー 0 件検証、仮想化スクロール・アニメーション、および ViewModel 実結合を検証するシナリオを定義します。

参照原典:
- [00_プロジェクト憲法.md](../../../設計/原典/共通/00_プロジェクト憲法.md)（`CN-APP-003`, `CN-APP-006`, `CN-APP-007`, `CN-APP-INV-003`）
- [01_楽曲再生・再生制御.md](../../../設計/原典/機能要件/01_楽曲再生・再生制御.md) / [03_楽曲ライブラリ管理.md](../../../設計/原典/機能要件/03_楽曲ライブラリ管理.md) / [04_プレイリスト管理.md](../../../設計/原典/機能要件/04_プレイリスト管理.md) / [05_イコライザー・オーディオエフェクト.md](../../../設計/原典/機能要件/05_イコライザー・オーディオエフェクト.md) / [07_歌詞表示・LRC自動生成.md](../../../設計/原典/機能要件/07_歌詞表示・LRC自動生成.md) / [08_スマートタグ・スマートミックス.md](../../../設計/原典/機能要件/08_スマートタグ・スマートミックス.md) / [10_設定・カスタマイズ.md](../../../設計/原典/機能要件/10_設定・カスタマイズ.md)

---

## 実装済みシナリオ

### `IT-UI-001` メインウィンドウ・ミニプレイヤー・タイトルバー・ショートカット実 WPF 結合
- **関連原典 ID**: `CN-APP-003`, `CN-PLY-013`, `CN-SET-004`, `CN-SET-007`, `CN-SET-INV-003`, `CN-SET-INV-005`
- **検証観点**:
  - `MainWindow` / `MiniPlayerWindow` の実描画・画面座標補正・アニメーション停止・再生状態共有。
  - `TitleBarView` / `SidebarControl` / `StatusBarView` / `BreadcrumbBarView` / `CommandPaletteOverlayView` およびショートカットキー処理（入力欄フォーカス中抑止・競合検知）の実 WPF 結合。
- **対応テストクラス**:
  - `AudioEffector.Tests/Presentation/Views/MainWindowTests.cs` (`MainWindowTests`)
  - `AudioEffector.Tests/Presentation/Views/MiniPlayerWindowTests.cs` (`MiniPlayerWindowTests`)
  - `AudioEffector.Tests/Presentation/Views/TitleBarViewTests.cs` (`TitleBarViewTests`)
  - `AudioEffector.Tests/Presentation/Views/SidebarControlTests.cs` (`SidebarControlTests`)
  - `AudioEffector.Tests/Presentation/Views/StatusBarViewTests.cs` (`StatusBarViewTests`)
  - `AudioEffector.Tests/Presentation/Views/BreadcrumbBarViewTests.cs` (`BreadcrumbBarViewTests`)
  - `AudioEffector.Tests/Presentation/Views/CommandPaletteOverlayViewTests.cs` (`CommandPaletteOverlayViewTests`)
  - `AudioEffector.Tests/Presentation/Views/WindowShortcutHandlerTests.cs` (`WindowShortcutHandlerTests`)
  - `AudioEffector.Tests/Presentation/Views/ShortcutKeyHelperTests.cs` (`ShortcutKeyHelperTests`)
  - `AudioEffector.Tests/Presentation/Views/ShortcutInputBoxTests.cs` (`ShortcutInputBoxTests`)

### `IT-UI-002` 機能別ビュー（ライブラリ・アルバム・EQ・歌詞・LRC・タグ・統計・機器同期）実 WPF 描画結合
- **関連原典 ID**: `CN-LIB-008`, `CN-EQ-001`, `CN-LYR-005`, `CN-LYR-010`, `CN-TAG-005`, `CN-STAT-004`, `CN-DEV-010`
- **検証観点**:
  - 各 `UserControl` のオフスクリーンホスト `Window` 上での `Show()` + `UpdateLayout()`、仮想化 `ListBox` の可視領域・自動スクロール、`Button.IsEnabled` 遷移、`StaticResource` 自己完結性。
- **対応テストクラス**:
  - `AudioEffector.Tests/Presentation/Views/LibraryViewTests.cs` (`LibraryViewTests`)
  - `AudioEffector.Tests/Presentation/Views/AlbumDetailViewTests.cs` (`AlbumDetailViewTests`)
  - `AudioEffector.Tests/Presentation/Views/EqualizerViewTests.cs` (`EqualizerViewTests`)
  - `AudioEffector.Tests/Presentation/Views/LyricsViewTests.cs` (`LyricsViewTests`)
  - `AudioEffector.Tests/Presentation/Views/LrcGeneratorViewTests.cs` (`LrcGeneratorViewTests`)
  - `AudioEffector.Tests/Presentation/Views/SmartTagsViewTests.cs` (`SmartTagsViewTests`)
  - `AudioEffector.Tests/Presentation/Views/LibraryStatsViewTests.cs` (`LibraryStatsViewTests`)
  - `AudioEffector.Tests/Presentation/Views/ListeningStatsViewTests.cs` (`ListeningStatsViewTests`)
  - `AudioEffector.Tests/Presentation/Views/DeviceSyncViewTests.cs` (`DeviceSyncViewTests`)

### `IT-UI-003` ダイアログ群（設定・破壊的操作確認・機器管理・転送・プロパティ・MCP ステータス等）実 WPF 結合
- **関連原典 ID**: `CN-APP-007`, `CN-SET-001`, `CN-SET-005`, `CN-DEV-004`, `CN-EQ-010`, `CN-MCP-004`, `CN-STAT-009`
- **検証観点**:
  - 各ダイアログの実 WPF インスタンス化・表示・コマンド活性・破壊的操作警告文言（削除対象・非対象・復元不可）の三点突合検証。
- **対応テストクラス**:
  - `AudioEffector.Tests/Presentation/Views/SettingsDialogTests.cs` (`SettingsDialogTests`)
  - `AudioEffector.Tests/Presentation/Views/DataMigrationDialogTests.cs` (`DataMigrationDialogTests`)
  - `AudioEffector.Tests/Presentation/Views/DeviceManagerDialogTests.cs` (`DeviceManagerDialogTests`)
  - `AudioEffector.Tests/Presentation/Views/TransferConfirmationDialogTests.cs` (`TransferConfirmationDialogTests`)
  - `AudioEffector.Tests/Presentation/Views/TransferResultDialogTests.cs` (`TransferResultDialogTests`)
  - `AudioEffector.Tests/Presentation/Views/AutoEqImportDialogTests.cs` (`AutoEqImportDialogTests`)
  - `AudioEffector.Tests/Presentation/Views/CommonMessageDialogTests.cs` (`CommonMessageDialogTests`)
  - `AudioEffector.Tests/Presentation/Views/InputBoxTests.cs` (`InputBoxTests`)
  - `AudioEffector.Tests/Presentation/Views/McpServerStatusDialogTests.cs` (`McpServerStatusDialogTests`)
  - `AudioEffector.Tests/Presentation/Views/PlaylistSelectionDialogTests.cs` (`PlaylistSelectionDialogTests`)
  - `AudioEffector.Tests/Presentation/Views/TrackPropertiesDialogTests.cs` (`TrackPropertiesDialogTests`)

### `IT-UI-004` カスタムコントロール・添付プロパティ・テーマリソース・バインディングエラー検知結合
- **関連原典 ID**: `CN-APP-006`, `CN-APP-INV-003`, `CN-SET-002`
- **検証観点**:
  - Dark / Light 両テーマの `ResourceDictionary` キー完全性・コントラスト整合、`BindingErrorTraceListener` による実行時バインディングエラー 0 件検証。
  - `VirtualizingWrapPanel`・`CachedViewHost`・`MarqueeTextBlock`・`AlbumArtLoader`・`WpfStaTestHelper` の実 WPF 動作検証。
- **対応テストクラス**:
  - `AudioEffector.Tests/Presentation/Themes/ThemeResourceTests.cs` (`ThemeResourceTests`)
  - `AudioEffector.Tests/Presentation/Diagnostics/BindingErrorDetectionTests.cs` (`BindingErrorDetectionTests`)
  - `AudioEffector.Tests/Presentation/Controls/CachedViewHostTests.cs` (`CachedViewHostTests`)
  - `AudioEffector.Tests/Presentation/Controls/MarqueeTextBlockTests.cs` (`MarqueeTextBlockTests`)
  - `AudioEffector.Tests/Presentation/Controls/VirtualizingWrapPanelTests.cs` (`VirtualizingWrapPanelTests`)
  - `AudioEffector.Tests/Presentation/AttachedProperties/AlbumArtLoaderTests.cs` (`AlbumArtLoaderTests`)
  - `AudioEffector.Tests/Presentation/Helpers/WpfStaTestHelperTests.cs` (`WpfStaTestHelperTests`)

### `IT-UI-005` ライブラリ・プレイリスト・お気に入り・最近再生系 ViewModel と実リポジトリ／STA 結合
- **関連原典 ID**: `CN-LIB-008`, `CN-LIB-009`, `CN-PL-001`〜`CN-PL-007`, `CN-STAT-002`
- **検証観点**:
  - 実 JSON リポジトリ同期や STA `Dispatcher`・`CommandManager` と結合した ViewModel の非同期初期化・共有タスクキャンセル分離・並び替え・フィルタ更新。
- **対応テストクラス**:
  - `AudioEffector.Tests/Presentation/ViewModels/LibraryViewModelTests.cs` (`LibraryViewModelTests`)
  - `AudioEffector.Tests/Presentation/ViewModels/AlbumDetailViewModelTests.cs` (`AlbumDetailViewModelTests`)
  - `AudioEffector.Tests/Presentation/ViewModels/AllSongsViewModelTests.cs` (`AllSongsViewModelTests`)
  - `AudioEffector.Tests/Presentation/ViewModels/ArtistsViewModelTests.cs` (`ArtistsViewModelTests`)
  - `AudioEffector.Tests/Presentation/ViewModels/FavoritesViewModelTests.cs` (`FavoritesViewModelTests`)
  - `AudioEffector.Tests/Presentation/ViewModels/FolderViewModelTests.cs` (`FolderViewModelTests`)
  - `AudioEffector.Tests/Presentation/ViewModels/PlaylistViewModelTests.cs` (`PlaylistViewModelTests`)
  - `AudioEffector.Tests/Presentation/ViewModels/RecentViewModelTests.cs` (`RecentViewModelTests`)

### `IT-UI-006` EQ・スマートタグ・設定・コマンド基盤 ViewModel と実ファイル／STA 結合
- **関連原典 ID**: `CN-EQ-008`, `CN-EQ-010`, `CN-TAG-005`, `CN-TAG-006`, `CN-SET-001`, `CN-SET-005`
- **検証観点**:
  - EQ プリセット上書き／ファイル同期、スマートタグのフィルタ・ミックス実永続化結合、設定変更・データ移行フロー、および `RelayCommand` の `CommandManager` 連動。
- **対応テストクラス**:
  - `AudioEffector.Tests/Presentation/ViewModels/EqualizerViewModelTests.cs` (`EqualizerViewModelTests`)
  - `AudioEffector.Tests/Presentation/ViewModels/SmartTagsViewModelTests.cs` (`SmartTagsViewModelTests`)
  - `AudioEffector.Tests/Presentation/ViewModels/SettingsViewModelTests.cs` (`SettingsViewModelTests`)
  - `AudioEffector.Tests/Presentation/ViewModels/RelayCommandTests.cs` (`RelayCommandTests`)
