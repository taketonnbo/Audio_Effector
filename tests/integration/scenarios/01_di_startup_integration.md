# 01. DI・アプリケーション起動・クロスドメインイベント連動結合シナリオ (`IT-DI`)

DI コンテナのフル構成、起動時ライフサイクル（未処理例外・データ保存先動的解決・通知サービス）、および複数サービス／ViewModel 間のイベント連動を検証する結合シナリオを定義します。

参照原典:
- [00_プロジェクト憲法.md](../../../設計/原典/共通/00_プロジェクト憲法.md)（`CN-APP-001`, `CN-APP-005`, `CN-APP-008`, `CN-APP-009`）
- [01_楽曲再生・再生制御.md](../../../設計/原典/機能要件/01_楽曲再生・再生制御.md) / [02_再生キュー.md](../../../設計/原典/機能要件/02_再生キュー.md) / [05_イコライザー・オーディオエフェクト.md](../../../設計/原典/機能要件/05_イコライザー・オーディオエフェクト.md) / [09_リスニング統計.md](../../../設計/原典/機能要件/09_リスニング統計.md)

---

## 実装済みシナリオ

### `IT-DI-001` MainViewModel の DI フル構成経路・非 DI フォールバック経路・デバイス検知結合
- **関連原典 ID**: `CN-APP-001`, `CN-APP-006`, `CN-PLY-001`, `CN-DEV-001`
- **検証観点**:
  - `AddInfrastructureServices` を含む DI フル構成経路で全子 ViewModel・共有リポジトリ・共有サービスが同一インスタンスを共有し、イベント購読と画面遷移・データ保存先変更後リロードが成立すること。
  - 非 DI フォールバック経路でも `%APPDATA%` を汚染せず生成順序ズレによる二重生成・購読漏れが起きないこと。
  - 外部デバイス着脱イベントと `MainViewModel` 状態の連動が正しく動作すること。
- **対応テストクラス**:
  - `AudioEffector.Tests/Presentation/ViewModels/MainViewModelTests.cs` (`MainViewModelTests`)
  - `AudioEffector.Tests/Presentation/ViewModels/MainViewModelDeviceDetectionTests.cs` (`MainViewModelDeviceDetectionTests`)

### `IT-DI-002` アプリ基盤サービス DI 登録（通知・ダイアログ・ステータスバー・未処理例外）結合
- **関連原典 ID**: `CN-APP-005`, `CN-APP-007`, `CN-APP-008`
- **検証観点**:
  - `ServiceCollection` 経由での `ToastService` / `DialogService` / `StatusBarViewModel` の解決とライフサイクル整合。
  - 未処理例外発生時のクラッシュ抑止・ログ出力・ユーザー通知経路。
- **対応テストクラス**:
  - `AudioEffector.Tests/AppUnhandledExceptionTests.cs` (`AppUnhandledExceptionTests`)
  - `AudioEffector.Tests/Presentation/Services/DialogServiceTests.cs` (`DialogServiceTests`)
  - `AudioEffector.Tests/Presentation/Services/ToastServiceTests.cs` (`ToastServiceTests`)
  - `AudioEffector.Tests/Presentation/ViewModels/StatusBarViewModelTests.cs` (`StatusBarViewModelTests`)

### `IT-DI-003` MCP サーバー DI 構成および Infrastructure 共有サービス解決結合
- **関連原典 ID**: `CN-APP-001`, `CN-MCP-001`, `CN-MCP-002`
- **検証観点**:
  - `AddMcpServerServices` による全ツール・リソース・プロンプト・ゲートウェイ・Infrastructure リポジトリの DI 登録が欠落なく解決でき、カスタム `dataDirectory` が全リポジトリへ波及すること。
- **対応テストクラス**:
  - `AudioEffector.McpServer.Tests/DependencyInjection/McpServiceCollectionExtensionsTests.cs` (`McpServiceCollectionExtensionsTests`)

### `IT-DI-004` 歌詞プロバイダー・統計・LRC 生成・機器管理の DI / 複数サービス連携結合
- **関連原典 ID**: `CN-LYR-001`, `CN-LYR-007`, `CN-STAT-001`, `CN-DEV-005`
- **検証観点**:
  - `LocalLyricsProvider` の DI 解決およびファイル探索フォールバック結合。
  - `ListeningStatsViewModel` / `LrcGeneratorViewModel` / `DeviceManagerViewModel` / `DeviceBrowserViewModel` における複数サービス・DI 連携と非同期完了追跡。
- **対応テストクラス**:
  - `AudioEffector.Infrastructure.Tests/Lyrics/LocalLyricsProviderTests.cs` (`LocalLyricsProviderTests`)
  - `AudioEffector.Tests/Presentation/ViewModels/ListeningStatsViewModelTests.cs` (`ListeningStatsViewModelTests`)
  - `AudioEffector.Tests/Presentation/ViewModels/LrcGeneratorViewModelTests.cs` (`LrcGeneratorViewModelTests`)
  - `AudioEffector.Tests/Presentation/ViewModels/DeviceManagerViewModelTests.cs` (`DeviceManagerViewModelTests`)
  - `AudioEffector.Tests/Presentation/ViewModels/DeviceBrowserViewModelTests.cs` (`DeviceBrowserViewModelTests`)

---

## 未カバー結合ギャップ（#1072 対象）

### `IT-DI-005` 再生完了・再生キュー・EQ 自動切替・リスニング統計のクロスドメインイベント連動結合
- **ステータス**: 未カバー（#1072 対象）
- **関連原典 ID**: `CN-PLY-001`, `CN-PQ-001`, `CN-EQ-011`, `CN-STAT-001`, `CN-STAT-INV-006`
- **ギャップ内容**: `InMemoryEventBus` と実 `EqualizerAutoSwitchService`・実 `ListeningStatsApplicationService`・実 `JsonListeningStatsRepository`・実 `JsonRecentTrackRepository` 等を結合し、楽曲再生開始〜完了イベントの連鎖で EQ 自動切替判定と統計記録（二重計上なし）および最近再生した曲更新が一貫して連動する結合テストが未整備。

### `IT-DI-006` 設定変更・データ保存先移行後の `DataDirectoryProvider` 更新〜全リポジトリ再初期化結合
- **ステータス**: 未カバー（#1072 対象）
- **関連原典 ID**: `CN-SET-005`, `CN-SET-INV-001`, `CN-SET-INV-004`, `CN-APP-009`
- **ギャップ内容**: `DataDirectoryMigrationService` による実ファイル移行完了後、`DataDirectoryProvider` の動的パス切替を通じて DI 登録済みの全 JSON リポジトリ（トラック・プレイリスト・お気に入り・タグ・統計・最近再生した曲）が新ディレクトリから即座にデータを読み出せること、および `settings.json` が既定ディレクトリへ残留することを一貫検証する結合テストが未整備。
