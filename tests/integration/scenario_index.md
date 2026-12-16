# 結合テストシナリオ一覧 (`scenario_index.md`)

全 5 テストプロジェクトの結合テスト（`[Trait("Category", "Integration")]`：全 124 クラス）および原典要件（`設計/原典/`）との突き合わせで抽出した未カバー結合ギャップ（5 シナリオ）を一覧管理します。

- 結合テスト管理ガイド: [README.md](README.md)
- 参照原典トップ（Read-Only）: [設計/原典/index.md](../../設計/原典/index.md)

---

## 1. カバー状況サマリ

| 結合境界 | 境界ファイル | 実装済シナリオ | 未カバー（#1072 対象） | 紐づけ済テストクラス数 |
| :--- | :--- | :---: | :---: | :---: |
| DI・起動・イベント連動 (`IT-DI`) | [01_di_startup_integration.md](scenarios/01_di_startup_integration.md) | 4 | 2 | 12 |
| データ永続化・同時アクセス・移行 (`IT-PERSIST`) | [02_persistence_migration_integration.md](scenarios/02_persistence_migration_integration.md) | 6 | 2 | 26 |
| IPC・MCP サーバー連携 (`IT-IPC`) | [03_ipc_mcp_integration.md](scenarios/03_ipc_mcp_integration.md) | 5 | 1 | 16 |
| オーディオ・ネイティブ・外部 I/O (`IT-AUDIO`) | [04_audio_native_io_integration.md](scenarios/04_audio_native_io_integration.md) | 6 | 0 | 21 |
| WPF 実レンダリング・XAML・UI (`IT-UI`) | [05_wpf_ui_binding_integration.md](scenarios/05_wpf_ui_binding_integration.md) | 6 | 0 | 49 |
| **合計** | — | **27** | **5** | **124** |

---

## 2. 全結合シナリオ一覧

| シナリオ ID | 対象結合境界 | 概要 | 関連原典 ID (`CN-*-*`) | カバー状況 | 対応テストクラスパス（主な対象） |
| :---: | :--- | :--- | :--- | :---: | :--- |
| `IT-DI-001` | DI・起動 | `MainViewModel` DI フル構成・非 DI フォールバック・デバイス検知 | `CN-APP-001`, `CN-APP-006`, `CN-PLY-001`, `CN-DEV-001` | 実装済 | `AudioEffector.Tests/Presentation/ViewModels/MainViewModelTests.cs`, `MainViewModelDeviceDetectionTests.cs` |
| `IT-DI-002` | DI・起動 | 基盤サービス DI 登録（通知・ダイアログ・ステータスバー・未処理例外） | `CN-APP-005`, `CN-APP-007`, `CN-APP-008` | 実装済 | `AudioEffector.Tests/AppUnhandledExceptionTests.cs`, `DialogServiceTests.cs`, `ToastServiceTests.cs`, `StatusBarViewModelTests.cs` |
| `IT-DI-003` | DI・起動 | MCP サーバー DI 構成・Infrastructure 共有サービス解決 | `CN-APP-001`, `CN-MCP-001`, `CN-MCP-002` | 実装済 | `AudioEffector.McpServer.Tests/DependencyInjection/McpServiceCollectionExtensionsTests.cs` |
| `IT-DI-004` | DI・起動 | 歌詞・統計・LRC 生成・機器管理の DI / 複数サービス連携 | `CN-LYR-001`, `CN-LYR-007`, `CN-STAT-001`, `CN-DEV-005` | 実装済 | `AudioEffector.Infrastructure.Tests/Lyrics/LocalLyricsProviderTests.cs`, `ListeningStatsViewModelTests.cs`, `LrcGeneratorViewModelTests.cs`, `DeviceManagerViewModelTests.cs`, `DeviceBrowserViewModelTests.cs` |
| `IT-DI-005` | DI・起動 | 再生完了・再生キュー・EQ 自動切替・リスニング統計のクロスドメインイベント連動 | `CN-PLY-001`, `CN-PQ-001`, `CN-EQ-011`, `CN-STAT-001`, `CN-STAT-INV-006` | **未カバー（#1072対象）** | —（#1072 で新規実装） |
| `IT-DI-006` | DI・起動 | 設定変更・データ保存先移行後の `DataDirectoryProvider` 更新〜全リポジトリ再初期化 | `CN-SET-005`, `CN-SET-INV-001`, `CN-SET-INV-004`, `CN-APP-009` | **未カバー（#1072対象）** | —（#1072 で新規実装） |
| `IT-PERSIST-001` | 永続化・移行 | 各 JSON リポジトリの実ファイル保存・復元・破損耐性 | `CN-APP-INV-004`, `CN-LIB-002`, `CN-PL-INV-006`, `CN-TAG-008`, `CN-STAT-010`, `CN-SET-INV-002` | 実装済 | `AudioEffector.Infrastructure.Tests/Repository/Json*RepositoryTests.cs`（7 クラス）, `UiSettingsServiceTests.cs`, `SettingsSyncRunnerTests.cs` |
| `IT-PERSIST-002` | 永続化・移行 | ファイルロック排他・並行書き込み・DI 動的パス追従 | `CN-APP-009`, `CN-APP-INV-004`, `CN-SET-005` | 実装済 | `JsonFileLockHelperTests.cs`, `JsonRepositoryConcurrencyAndDiTests.cs`, `JsonRepositoryDynamicPathTests.cs`, `DataDirectoryProviderTests.cs` |
| `IT-PERSIST-003` | 永続化・移行 | プレイリスト永続化・楽曲 ID 統一マイグレーション | `CN-DOM-INV-001`, `CN-DOM-INV-002`, `CN-PL-INV-002`, `CN-PL-INV-003` | 実装済 | `PlaylistPersistenceIntegrationTests.cs`, `TrackIdUnificationPersistenceTests.cs` |
| `IT-PERSIST-004` | 永続化・移行 | データ保存先ディレクトリ移行・ロールバック | `CN-SET-005`, `CN-SET-INV-001`, `CN-SET-INV-004` | 実装済 | `DataDirectoryMigrationServiceTests.cs`, `SettingsApplicationServiceTests.cs` |
| `IT-PERSIST-005` | 永続化・移行 | ライブラリ実スキャン・メタデータ抽出・ハッシュ・アートワークキャッシュ | `CN-LIB-001`, `CN-LIB-004`, `CN-LIB-006`, `CN-LIB-INV-001`, `CN-LIB-INV-002` | 実装済 | `LibraryApplicationServiceTests.cs`, `AlbumArtDiskCacheTests.cs`, `AlbumArtLoaderTests.cs`, `FastAudioContentHashCalculatorTests.cs`, `TagLibMetadataExtractorTests.cs`, `TabBackgroundImageLoaderTests.cs` |
| `IT-PERSIST-006` | 永続化・移行 | EQ プリセット入出力・ログ設定・バインディングエラーログ I/O | `CN-EQ-010`, `CN-SET-006`, `CN-APP-005` | 実装済 | `EqualizerApplicationServiceTests.cs`, `LogConfigurationManagerTests.cs`, `BindingErrorDebugListenerTests.cs` |
| `IT-PERSIST-007` | 永続化・移行 | ライブラリ・プレイリスト・お気に入り・スマートタグ横断永続化と再スキャン復帰 | `CN-LIB-004`, `CN-LIB-005`, `CN-PL-INV-002`, `CN-TAG-008`, `CN-DOM-INV-002` | **未カバー（#1072対象）** | —（#1072 で新規実装） |
| `IT-PERSIST-008` | 永続化・移行 | 本体 WPF リポジトリ ⇔ MCP サーバーリポジトリ間の横断同時更新・整合性 | `CN-APP-001`, `CN-APP-009`, `CN-APP-INV-004`, `CN-MCP-002` | **未カバー（#1072対象）** | —（#1072 で新規実装） |
| `IT-IPC-001` | IPC・MCP | Named Pipe IPC サーバー・クライアント・起動疎通プローブ | `CN-MCP-002`, `CN-MCP-004`, `CN-MCP-INV-003`, `CN-MCP-INV-006` | 実装済 | `AppIpcServerTests.cs`, `PlaybackIpcCommandHandlerTests.cs`, `IpcPlaybackControlGatewayTests.cs`, `NamedPipeIpcReadinessProbeTests.cs` |
| `IT-IPC-002` | IPC・MCP | MCP ホストランナー（`stdio` / HTTP）・E2E JSON-RPC 疎通 | `CN-MCP-001`, `CN-MCP-INV-001`, `CN-MCP-INV-002` | 実装済 | `StdioMcpHostRunnerTests.cs`, `HttpMcpHostRunnerTests.cs`, `StdioMcpIntegrationTests.cs` |
| `IT-IPC-003` | IPC・MCP | デスクトップ本体起動・多重起動防止・システム状態ツール | `CN-APP-002`, `CN-MCP-003`, `CN-MCP-004`, `CN-MCP-INV-005` | 実装済 | `WpfAppLauncherTests.cs`, `AppToolsTests.cs`, `SystemToolsTests.cs` |
| `IT-IPC-004` | IPC・MCP | MCP ドメインツール群と実ファイルストア連携 | `CN-MCP-002`, `CN-MCP-006`, `CN-MCP-007`, `CN-MCP-009` | 実装済 | `LibraryToolsTests.cs`, `PlaylistToolsTests.cs`, `EqualizerToolsTests.cs`, `SmartTagToolsTests.cs`, `StatsToolsTests.cs` |
| `IT-IPC-005` | IPC・MCP | MCP 読み取り専用リソースの実ストア参照 | `CN-MCP-008`, `CN-MCP-INV-004` | 実装済 | `AudioEffectorResourcesTests.cs` |
| `IT-IPC-006` | IPC・MCP | 実 Named Pipe 経由の Gateway ⇔ Server ⇔ Handler 往復結合 | `CN-MCP-002`, `CN-MCP-005`, `CN-MCP-009`, `CN-MCP-INV-006`, `CN-PLY-001` | **未カバー（#1072対象）** | —（#1072 で新規実装） |
| `IT-AUDIO-001` | オーディオ・I/O | 出力ファクトリ・再生エンジン・連続曲切替 | `CN-PLY-007`, `CN-PLY-008`, `CN-PLY-009`, `CN-PLY-014`, `CN-PLY-INV-001`, `CN-PLY-INV-003` | 実装済 | `AudioOutputFactoryTests.cs`, `AudioServicePlayTrackAsyncTests.cs`, `NAudioPlaybackEngineTests.cs` |
| `IT-AUDIO-002` | オーディオ・I/O | `ISampleProvider` / DSP / `WaveBuffer` 互換パイプライン | `CN-PLY-010`, `CN-EQ-001`, `CN-EQ-004`, `CN-EQ-006`, `CN-EQ-INV-002`, `CN-EQ-INV-004` | 実装済 | `BufferedAsyncSampleProviderTests.cs`, `EqualizerDspTests.cs`, `SampleToPcmWaveProviderTests.cs` |
| `IT-AUDIO-003` | オーディオ・I/O | DSD / DoP 読み込み・MediaFoundation トランスコード | `CN-PLY-008`, `CN-PLY-INV-005`, `CN-DEV-007` | 実装済 | `DsdAudioFileReaderTests.cs`, `DsdDoPWaveProviderTests.cs`, `MediaFoundationAudioTranscodeServiceTests.cs` |
| `IT-AUDIO-004` | オーディオ・I/O | ネイティブランタイムスモーク結合 | `CN-LYR-007`, `CN-LYR-011`, `CN-LYR-INV-004` | 実装済 | `NativeRuntimeIntegrationSmokeTests.cs` |
| `IT-AUDIO-005` | オーディオ・I/O | LRC 自動生成パイプライン（PCM デコード・文字コード・Whisper・モデル管理） | `CN-LYR-007`, `CN-LYR-008`, `CN-LYR-010`, `CN-LYR-011`, `CN-LYR-INV-001`, `CN-LYR-INV-002` | 実装済 | `LrcGenerationApplicationServiceTests.cs`, `LrcGenerationHelperTests.cs`, `CompanionLrcResolverTests.cs`, `AudioPcmDecoderTests.cs`, `TextEncodingServiceTests.cs`, `WhisperLocalAlignmentEngineTests.cs`, `WhisperModelManagerTests.cs` |
| `IT-AUDIO-006` | オーディオ・I/O | 機器転送・逆取り込み実 I/O・パス境界防御 | `CN-DEV-005`, `CN-DEV-006`, `CN-DEV-008`, `CN-DEV-009`, `CN-DEV-011`, `CN-DEV-INV-001`〜`CN-DEV-INV-005` | 実装済 | `DataTransferApplicationServiceTests.cs`, `DevicePathHelperTests.cs`, `MtpDataTransferAdapterTests.cs`, `PortableDeviceStorageGatewayTests.cs` |
| `IT-UI-001` | WPF・UI | メイン／ミニプレイヤー・タイトルバー・ショートカット実 WPF 結合 | `CN-APP-003`, `CN-PLY-013`, `CN-SET-004`, `CN-SET-007`, `CN-SET-INV-003`, `CN-SET-INV-005` | 実装済 | `MainWindowTests.cs`, `MiniPlayerWindowTests.cs`, `TitleBarViewTests.cs`, `SidebarControlTests.cs`, `StatusBarViewTests.cs`, `BreadcrumbBarViewTests.cs`, `CommandPaletteOverlayViewTests.cs`, `WindowShortcutHandlerTests.cs`, `ShortcutKeyHelperTests.cs`, `ShortcutInputBoxTests.cs` |
| `IT-UI-002` | WPF・UI | 機能別ビュー 9 画面の実 WPF 描画・仮想化・活性結合 | `CN-LIB-008`, `CN-EQ-001`, `CN-LYR-005`, `CN-LYR-010`, `CN-TAG-005`, `CN-STAT-004`, `CN-DEV-010` | 実装済 | `LibraryViewTests.cs`, `AlbumDetailViewTests.cs`, `EqualizerViewTests.cs`, `LyricsViewTests.cs`, `LrcGeneratorViewTests.cs`, `SmartTagsViewTests.cs`, `LibraryStatsViewTests.cs`, `ListeningStatsViewTests.cs`, `DeviceSyncViewTests.cs` |
| `IT-UI-003` | WPF・UI | ダイアログ群 11 画面の実 WPF 結合・破壊的操作警告三点突合 | `CN-APP-007`, `CN-SET-001`, `CN-SET-005`, `CN-DEV-004`, `CN-EQ-010`, `CN-MCP-004`, `CN-STAT-009` | 実装済 | `SettingsDialogTests.cs`, `DataMigrationDialogTests.cs`, `DeviceManagerDialogTests.cs`, `TransferConfirmationDialogTests.cs`, `TransferResultDialogTests.cs`, `AutoEqImportDialogTests.cs`, `CommonMessageDialogTests.cs`, `InputBoxTests.cs`, `McpServerStatusDialogTests.cs`, `PlaylistSelectionDialogTests.cs`, `TrackPropertiesDialogTests.cs` |
| `IT-UI-004` | WPF・UI | カスタムコントロール・添付プロパティ・テーマ・バインディングエラー検知 | `CN-APP-006`, `CN-APP-INV-003`, `CN-SET-002` | 実装済 | `ThemeResourceTests.cs`, `BindingErrorDetectionTests.cs`, `CachedViewHostTests.cs`, `MarqueeTextBlockTests.cs`, `VirtualizingWrapPanelTests.cs`, `AlbumArtLoaderTests.cs`, `WpfStaTestHelperTests.cs` |
| `IT-UI-005` | WPF・UI | ライブラリ・プレイリスト・お気に入り・最近再生系 ViewModel 実結合 | `CN-LIB-008`, `CN-LIB-009`, `CN-PL-001`〜`CN-PL-007`, `CN-STAT-002` | 実装済 | `LibraryViewModelTests.cs`, `AlbumDetailViewModelTests.cs`, `AllSongsViewModelTests.cs`, `ArtistsViewModelTests.cs`, `FavoritesViewModelTests.cs`, `FolderViewModelTests.cs`, `PlaylistViewModelTests.cs`, `RecentViewModelTests.cs` |
| `IT-UI-006` | WPF・UI | EQ・スマートタグ・設定・コマンド基盤 ViewModel 実結合 | `CN-EQ-008`, `CN-EQ-010`, `CN-TAG-005`, `CN-TAG-006`, `CN-SET-001`, `CN-SET-005` | 実装済 | `EqualizerViewModelTests.cs`, `SmartTagsViewModelTests.cs`, `SettingsViewModelTests.cs`, `RelayCommandTests.cs` |

---

## 3. 未カバー結合ギャップ一覧（#1072 入力）

| 優先度 | シナリオ ID | 結合境界 | 関連原典 ID | 実装予定先テストプロジェクト |
| :---: | :---: | :--- | :--- | :--- |
| 高 | `IT-PERSIST-008` | 本体 WPF リポジトリ ⇔ MCP サーバーリポジトリ横断同時更新 | `CN-APP-001`, `CN-APP-009`, `CN-APP-INV-004`, `CN-MCP-002` | `AudioEffector.McpServer.Tests` |
| 高 | `IT-DI-006` | データ保存先移行後の `DataDirectoryProvider` 更新〜全リポジトリ再初期化 | `CN-SET-005`, `CN-SET-INV-001`, `CN-SET-INV-004`, `CN-APP-009` | `AudioEffector.Infrastructure.Tests` |
| 高 | `IT-IPC-006` | 実 Named Pipe 経由の Gateway ⇔ Server ⇔ Handler 往復結合 | `CN-MCP-002`, `CN-MCP-005`, `CN-MCP-009`, `CN-MCP-INV-006`, `CN-PLY-001` | `AudioEffector.McpServer.Tests` |
| 高 | `IT-DI-005` | 再生完了・再生キュー・EQ 自動切替・リスニング統計イベント連動 | `CN-PLY-001`, `CN-PQ-001`, `CN-EQ-011`, `CN-STAT-001`, `CN-STAT-INV-006` | `AudioEffector.Infrastructure.Tests` |
| 高 | `IT-PERSIST-007` | ライブラリ・プレイリスト・お気に入り・スマートタグ横断永続化と再スキャン復帰 | `CN-LIB-004`, `CN-LIB-005`, `CN-PL-INV-002`, `CN-TAG-008`, `CN-DOM-INV-002` | `AudioEffector.Infrastructure.Tests` |
