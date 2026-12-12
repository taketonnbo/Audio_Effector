# MCPサーバ詳細設計書

## 1. 概要

本ドキュメントは、Audio Effector に C# / .NET 10 実装の **MCP (Model Context Protocol) サーバ機能**を追加するための技術アーキテクチャ、プロジェクト構成、トランスポート抽象化設計（`stdio` 先行 → 将来 `HTTP` 拡張）、既存 WPF アプリとのデータ整合性・リアルタイム連携方針、および MCP Tools / Resources / Prompts の拡張基盤・共通規約を定義する詳細設計書です。

本設計書は Phase 1（#296: 基盤構築・`stdio` 実装）、Phase 2（#301: 機能別 Tools / Resources の段階的追加）、および Phase 3（HTTP トランスポート対応）のすべてにおける実装基準（Single Source of Truth）となります。

上位・関連ドキュメントとして以下を参照します：
- 機能仕様書: [11_MCPサーバー連携.md](../../基本設計/機能仕様/11_MCPサーバー連携.md)
- アーキテクチャ全体設計書: [アーキテクチャ全体設計書.md](../アーキテクチャ/アーキテクチャ全体設計書.md)
- 各層詳細設計書: [ドメイン層](../アーキテクチャ/ドメイン層詳細設計書.md) / [アプリケーション層](../アーキテクチャ/アプリケーション層詳細設計書.md) / [インフラストラクチャ層](../アーキテクチャ/インフラストラクチャ層詳細設計書.md) / [プレゼンテーション層](../アーキテクチャ/プレゼンテーション層詳細設計書.md)

---

## 2. プロジェクト構成および技術選定

### 2.1 5 プロジェクト構成（4 層分割 ＋ 独立 MCP サーバ）

既存の 4 層アーキテクチャおよび名前空間構造（`AudioEffector.Domain` / `AudioEffector.Application` / `AudioEffector.Infrastructure` / `AudioEffector.Presentation`）を維持したままプロジェクト単位へ分割し、独立コンソールホスト **`AudioEffector.McpServer`** を新設する **5 プロジェクト構成（＋テストプロジェクト）** を採用します。

```mermaid
flowchart TD
    WPF["AudioEffector<br/>(WPF WinExe / net10.0-windows / UseWPF=true)<br/>Presentation層・Composition Root"]
    MCP["AudioEffector.McpServer<br/>(Console Exe / net10.0-windows / UseWPF=false)<br/>MCP Tools・Resources・Transport Host"]
    INFRA["AudioEffector.Infrastructure<br/>(Class Library / net10.0-windows / UseWPF=false)<br/>Repository・NAudio・TagLib・MTP・NLog"]
    APP["AudioEffector.Application<br/>(Class Library / net10.0)<br/>ApplicationServices・EventBus・共通I/F"]
    DOM["AudioEffector.Domain<br/>(Class Library / net10.0)<br/>Entities・ValueObjects・Events・Repository I/F"]
    TEST["AudioEffector.Tests<br/>(xUnit / net10.0-windows / UseWPF=true)"]

    WPF --> APP
    WPF --> DOM
    WPF --> INFRA
    MCP --> APP
    MCP --> DOM
    MCP --> INFRA
    INFRA --> APP
    INFRA --> DOM
    APP --> DOM
    TEST -.-> WPF
    TEST -.-> MCP
    TEST -.-> INFRA
    TEST -.-> APP
    TEST -.-> DOM
```

| プロジェクト名 | OutputType | TargetFramework | UseWPF | 参照プロジェクト | 主な責務・外部依存 |
| :--- | :--- | :--- | :---: | :--- | :--- |
| `AudioEffector.Domain` | Library | `net10.0` | `false` | なし | 純粋なドメインモデル・値オブジェクト・リポジトリ I/F。**外部 NuGet 依存ゼロ**。 |
| `AudioEffector.Application` | Library | `net10.0` | `false` | `Domain` | 各 `ApplicationService`, `IEventBus`, `IUiDispatcher`, `IMetadataExtractor`, `Result`。`Microsoft.Extensions.DependencyInjection.Abstractions` のみ参照。 |
| `AudioEffector.Infrastructure` | Library | `net10.0-windows` | `false` | `Domain`, `Application` | `Json*Repository`, `NAudioPlaybackEngine`, `AudioService`, `TagLibMetadataExtractor`, `MtpDataTransferAdapter`, `StartupManager`, `NLogService`。 |
| `AudioEffector` | WinExe | `net10.0-windows` | `true` | `Domain`, `Application`, `Infrastructure` | WPF UI（Views, ViewModels, Themes, `WpfUiDispatcher`, `ShortcutKeyHelper`）および WPF Composition Root。 |
| `AudioEffector.McpServer` | Exe | `net10.0-windows` | `false` | `Domain`, `Application`, `Infrastructure` | MCP ホスト、トランスポート抽象化（`stdio` / 将来 `HTTP`）、Tools / Resources / Prompts、エラーマッパー、IPC クライアント。 |
| `AudioEffector.Tests` | Library | `net10.0-windows` | `true` | 上記 5 プロジェクト | 4 層＋MCP サーバの単体テスト・統合テスト（xUnit + Moq）。 |

> **前提条件（サブ Issue #298 / #303 との整合）**:
> 非 Presentation 層に残存していた WPF 直接依存 5 ファイル（`Track.cs`, `Album.cs`, `DeviceAlbum.cs`, `AppSettings.cs`, `AudioService.cs`）および Application → Infrastructure 直接参照 4 箇所は、すべてサブ Issue #298 の設計および Issue #303 のリファクタリングにて解消済みです（詳細は [アーキテクチャ全体設計書 第6章](../アーキテクチャ/アーキテクチャ全体設計書.md) を参照）。Phase 1（#296）では既存の単一プロジェクトから上記 5 プロジェクトへの分割・移設をそのまま実施できます。

### 2.2 共通ビルド設定と `Directory.Build.props` 活用方針

5 プロジェクト全体でコード品質・静的解析・XML ドキュメント規約を統一し、設定の重複とドリフトを防ぐため、ソリューションルートに **`Directory.Build.props`** を配置して共通設定を集約します。

| 設定項目 | 方針・値 | 適用範囲 |
| :--- | :--- | :--- |
| `Nullable` / `ImplicitUsings` | `enable` / `enable` | 全プロジェクト |
| `EnableNETAnalyzers` / `AnalysisLevel` | `true` / `latest-recommended` | 全プロジェクト（テストプロジェクトは必要に応じて警告抑制） |
| `EnforceCodeStyleInBuild` | `true` | プロダクション 5 プロジェクト |
| `GenerateDocumentationFile` | `true` | プロダクション 5 プロジェクト（テストプロジェクトは `false`） |
| `StyleCop.Analyzers` | `1.2.0-beta.556`（`PrivateAssets="all"`） | プロダクション 5 プロジェクト（`Directory.Build.props` で一括参照） |
| `InternalsVisibleTo` | `AudioEffector.Tests` | `$(IsTestProject) != 'true'` の全プロジェクトへ自動付与 |
| `Version` | 共通バージョン管理（`AudioEffector` / `AudioEffector.McpServer` 同期） | `Directory.Build.props` で一元管理 |

### 2.3 採用 MCP SDK および NuGet パッケージ選定

MCP プロトコル（JSON-RPC 2.0、Capability Negotiation、Tool / Resource / Prompt スキーマ生成、`stdio` および Streamable HTTP トランスポート）の仕様追従コストと保守性を最小化するため、**Microsoft と共同メンテナンスされている C# 公式 MCP SDK（`ModelContextProtocol` ファミリー）**を採用します。

| パッケージ名 | 導入フェーズ | 採用バージョン | .NET 10 互換 | 用途・選定理由 |
| :--- | :---: | :---: | :---: | :--- |
| **`ModelContextProtocol`** | Phase 1 (#310) | `2.4.0` | 互換あり | 公式 C# MCP SDK 本体。`Microsoft.Extensions.DependencyInjection` / `Hosting` とネイティブ統合され、`AddMcpServer()`, `WithStdioServerTransport()`, `WithToolsFromAssembly()`, `[McpServerToolType]` / `[McpServerTool]` 属性による宣言的ツール定義と JSON Schema 自動生成を提供。 |
| **`Microsoft.Extensions.Hosting`** | Phase 1 (#310) | `10.0.15` | 互換あり（`10.x`） | 汎用ホスト（`Host.CreateApplicationBuilder`）、DI、構成（CLI 引数・環境変数）、ロギング、および `CancellationToken` / `SIGINT` によるグレースフルシャットダウン基盤を提供。 |
| **`ModelContextProtocol.AspNetCore`** | Phase 3 | 未定 | 互換あり | 公式 SDK の ASP.NET Core 統合パッケージ。`app.MapMcp()` により Streamable HTTP エンドポイントを提供し、Phase 1・Phase 2 で実装した `[McpServerToolType]` 群を無修正で HTTP 公開できる。 |

- **バージョン管理方針**: `.NET 10` 互換の安定版（`ModelContextProtocol 2.4.0`、`Microsoft.Extensions.Hosting 10.0.15`）を明示バージョン指定で導入し、ビルド再現性を担保しています。

---

## 3. アーキテクチャとトランスポート抽象化設計（`stdio` → 将来 `HTTP` 拡張）

### 3.1 トランスポート非依存アーキテクチャ構成図

Tool / Resource / Prompt の定義・ハンドラと、トランスポート起動処理（`stdio` / 将来の Streamable HTTP）を明確に分離し、**トランスポートを変更・追加しても業務ハンドラおよびスキーマ定義を一切変更せずに再利用できる構造**とします。

```mermaid
flowchart TD
    Entry["Program.cs<br/>(CLI引数解析・McpServerOptions生成)"] --> Selector{"Transport選択<br/>(--transport)"}

    Selector -- "stdio (Phase 1)" --> StdioHost["StdioMcpHostRunner<br/>(Generic Host + WithStdioServerTransport)"]
    Selector -- "http (Phase 3)" --> HttpHost["HttpMcpHostRunner<br/>(ASP.NET Core + MapMcp / 127.0.0.1)"]

    StdioHost --> CommonReg["McpServiceCollectionExtensions<br/>AddAudioEffectorMcpCore()"]
    HttpHost --> CommonReg

    subgraph SharedCore["トランスポート非依存コア (AudioEffector.McpServer)"]
        CommonReg --> AutoReg["属性ベース自動登録<br/>WithToolsFromAssembly / WithResourcesFromAssembly / WithPromptsFromAssembly"]
        AutoReg --> Tools["Tools/*<br/>(SystemTools, LibraryTools, PlaybackTools 等)"]
        AutoReg --> Resources["Resources/*<br/>(AudioEffectorResources)"]
        AutoReg --> Prompts["Prompts/*<br/>(AudioEffectorPrompts)"]
        Tools --> Formatter["McpResponseFormatter / McpErrorMapper<br/>(Result・例外 → 統一JSON/MCPエラー変換)"]
        Resources --> Formatter
    end

    Tools --> AppSvc["AudioEffector.Application<br/>(Library / Playlist / Equalizer / Settings)"]
    Tools --> PlayGw["IPlaybackControlGateway<br/>(Phase 2: Named Pipe IPC 経由 WPF 連携)"]
    AppSvc --> Infra["AudioEffector.Infrastructure<br/>(Json*Repository / NLog)"]
```

### 3.2 主要クラス・インターフェースと責務

```mermaid
classDiagram
    class McpServerOptions {
        +McpTransportMode Transport
        +string Host
        +int Port
        +string? DataDirectory
        +LogLevel MinLogLevel
        +bool AllowHeadlessPlayback
    }

    class IMcpHostRunner {
        <<interface>>
        +Task~int~ RunAsync(McpServerOptions options, CancellationToken cancellationToken)
    }

    class StdioMcpHostRunner {
        +Task~int~ RunAsync(McpServerOptions options, CancellationToken cancellationToken)
    }

    class HttpMcpHostRunner {
        +Task~int~ RunAsync(McpServerOptions options, CancellationToken cancellationToken)
    }

    class McpServiceCollectionExtensions {
        <<static>>
        +AddAudioEffectorMcpCore(IServiceCollection, McpServerOptions) IServiceCollection
    }

    class McpResponseFormatter {
        <<static>>
        +Success~T~(T data) CallToolResult
        +SerializeSuccess~T~(T data) string
        +FromResult~T~(Result~T~ result) CallToolResult
        +FromException(Exception ex) CallToolResult
        +Error(string code, string message, object? details) CallToolResult
    }

    class IPlaybackControlGateway {
        <<interface>>
        +Task~Result~PlaybackStatusDto~~ GetStatusAsync(CancellationToken)
        +Task~Result~PlaybackStatusDto~~ PlayTrackAsync(TrackId?, string?, CancellationToken)
    }

    IMcpHostRunner <|.. StdioMcpHostRunner
    IMcpHostRunner <|.. HttpMcpHostRunner
    StdioMcpHostRunner --> McpServiceCollectionExtensions
    HttpMcpHostRunner --> McpServiceCollectionExtensions
    StdioMcpHostRunner --> McpServerOptions
    HttpMcpHostRunner --> McpServerOptions
```

| コンポーネント | 配置パス（`AudioEffector.McpServer/`） | 責務 |
| :--- | :--- | :--- |
| `Program.cs` | `Program.cs` | エントリポイント。CLI 引数・環境変数から `McpServerOptions` を構築し、対応する `IMcpHostRunner` を選択・実行して終了コードを返す。 |
| `McpServerOptions` / `McpTransportMode` | `Configuration/McpServerOptions.cs` | `stdio` / `http` 双方の起動設定を保持する将来互換設定モデル。 |
| `IMcpHostRunner` / `StdioMcpHostRunner` | `Hosting/StdioMcpHostRunner.cs` | Generic Host を構築し、`stderr` 専用ロギング、`AddAudioEffectorMcpCore()`、および `WithStdioServerTransport()` を構成して実行する。 |
| `HttpMcpHostRunner`（Phase 3 拡張点） | `Hosting/HttpMcpHostRunner.cs` | Phase 1 では未実装スタブ（明確なエラーメッセージ＋終了コード `2`）とし、Phase 3 で ASP.NET Core + `ModelContextProtocol.AspNetCore`（`MapMcp()`）へ差し替える。 |
| `McpServiceCollectionExtensions` | `DependencyInjection/McpServiceCollectionExtensions.cs` | `AddInfrastructureServices()` + `AddApplicationServices()` + `AddMcpServer().WithToolsFromAssembly().WithResourcesFromAssembly().WithPromptsFromAssembly()` を一括登録。`IUiDispatcher` は既定の `ImmediateUiDispatcher` を利用。 |
| `McpJsonOptions` / `McpErrorCodes` | `Protocol/McpJsonOptions.cs`, `Protocol/McpErrorCodes.cs` | 共通 `JsonSerializerOptions`（`camelCase` / `null` 省略 / `JsonStringEnumConverter` / 日本語非エスケープ）および標準エラーコード定数を定義。 |
| `McpResponseFormatter` / `McpErrorMapper` | `Protocol/McpResponseFormatter.cs`, `Protocol/McpErrorMapper.cs` | 正常応答 JSON のシリアライズ、`Result` / `Result<T>` 失敗および例外の統一エラーコード変換・機密詳細の非露出とログ記録を担当。 |
| `SystemTools` / `SystemDtos` | `Tools/SystemTools.cs`, `Dtos/SystemDtos.cs` | Phase 1 の疎通確認用リファレンス実装（`ping`, `get_server_info`）および応答 DTO。 |
| `LibraryTools` / `LibraryDtos` | `Tools/LibraryTools.cs`, `Dtos/LibraryDtos.cs` | Phase 2 の楽曲・アルバム検索ツール（`search_tracks`, `search_albums`）および応答 DTO（`SearchTracksResponse`, `TrackSummaryDto`, `SearchAlbumsResponse`, `AlbumSummaryDto`）。 |
| `PlaylistTools` / `PlaylistDtos` | `Tools/PlaylistTools.cs`, `Dtos/PlaylistDtos.cs` | Phase 2 のプレイリスト検索・作成・編集・削除ツール（`search_playlists`, `create_playlist`, `add_tracks_to_playlist`, `remove_tracks_from_playlist`, `reorder_playlist_track`, `rename_playlist`, `delete_playlist`）および応答 DTO（`SearchPlaylistsResponse`, `CreatePlaylistResponse`, `UpdatePlaylistResponse`, `DeletePlaylistResponse`, `PlaylistSummaryDto`）。 |
| `AppTools` / `AppDtos` | `Tools/AppTools.cs`, `Dtos/AppDtos.cs` | Phase 2 のアプリ起動ツール（`launch_app`）および応答 DTO（`LaunchAppResponse`）。 |
| `IAppLauncher` / `WpfAppLauncher` | `Gateways/IAppLauncher.cs`, `Gateways/WpfAppLauncher.cs` | WPF 本体の実行ファイルパス解決・多重起動防止確認・起動中プロセス追跡・IPC 待受準備完了待機を担う起動ゲートウェイ。 |
| `IAppLaunchCoordinator` / `SessionFileAppLaunchCoordinator` | `Gateways/IAppLaunchCoordinator.cs`, `Gateways/SessionFileAppLaunchCoordinator.cs` | Windows セッション単位の OS ファイルロックと共有状態ファイルにより、複数の独立 MCP プロセス間の WPF 起動を調停するコーディネータ。 |
| `IIpcReadinessProbe` / `NamedPipeIpcReadinessProbe` | `Gateways/IIpcReadinessProbe.cs`, `Gateways/NamedPipeIpcReadinessProbe.cs` | Named Pipe IPC（`AudioEffector.Ipc.v1.<CurrentUserSidHash>.s<SessionId>`）へ `ping` を送信し、WPF 本体の待受準備完了を確認するプローブ。 |
| `PlaybackTools` / `PlaybackDtos` | `Tools/PlaybackTools.cs`, `Dtos/PlaybackDtos.cs` | Phase 2 の再生状態・キュー参照・再生制御ツール（`get_playback_state`, `get_playback_queue`, `enqueue_tracks`, `pause_playback`, `resume_playback`, `stop_playback`, `next_track`, `previous_track`, `play_track`, `play_album`, `play_playlist`）および応答 DTO（`PlaybackStateResponse`, `PlaybackQueueResponse`, `EnqueueTracksResponse`, `PlaybackActionResponse`, `PlayTrackResponse`, `PlayCollectionResponse`, `PlayedTrackDto`）。 |
| `EqualizerTools` / `EqualizerDtos` | `Tools/EqualizerTools.cs`, `Dtos/EqualizerDtos.cs` | Phase 2 のイコライザー・プリセット制御ツール（`list_equalizer_presets`, `get_equalizer_state`, `apply_equalizer_preset`, `set_equalizer_bands`, `save_equalizer_preset`, `delete_equalizer_preset`）および応答 DTO（`EqualizerBandDto`, `EqualizerPresetSummaryDto`, `ListEqualizerPresetsResponse`, `EqualizerStateResponse`, `SaveEqualizerPresetResponse`, `DeleteEqualizerPresetResponse`）。 |
| `AudioEffectorResources` / `ResourceDtos` | `Resources/AudioEffectorResources.cs`, `Dtos/ResourceDtos.cs` | Phase 2 の読み取り専用 JSON リソース群（`audioeffector://playback/now-playing`, `audioeffector://library/summary`, `audioeffector://tags/cloud`, `audioeffector://playlists/list`）および応答 DTO（`NowPlayingResourceDto`, `LibrarySummaryResourceDto`, `TagCloudResourceDto`, `PlaylistListResourceDto`）。 |
| `AudioEffectorPrompts` | `Prompts/AudioEffectorPrompts.cs` | Phase 2 の定型ワークフロープロンプト群（`create_mood_playlist`, `analyze_listening_habits`, `tune_equalizer_for_current_track`）。 |
| `IPlaybackControlGateway` / `IpcPlaybackControlGateway` | `Gateways/IPlaybackControlGateway.cs`, `Gateways/IpcPlaybackControlGateway.cs` | Named Pipe IPC 経由で起動中 WPF 本体へ再生制御・イコライザー制御コマンドを送信する抽象化ゲートウェイおよび実装。 |

### 3.3 CLI オプション・設定モデル（将来互換インターフェース）

Phase 1 時点から Phase 3（HTTP）互換の CLI オプションおよび環境変数バインドを定義します。

| CLI オプション | 環境変数 | 型・既定値 | 説明 |
| :--- | :--- | :--- | :--- |
| `--transport` | `AUDIOEFFECTOR_MCP__TRANSPORT` | `string` (`stdio`) | 通信トランスポート（`stdio` \| `http`）。Phase 1 で `http` 指定時は `stderr` へ未実装案内を出力し終了コード `2` で終了。 |
| `--host` | `AUDIOEFFECTOR_MCP__HOST` | `string` (`127.0.0.1`) | HTTP モード時のバインドアドレス（Phase 3 用）。 |
| `--port` | `AUDIOEFFECTOR_MCP__PORT` | `int` (`51890`) | HTTP モード時の待受ポート番号（Phase 3 用）。 |
| `--data-dir` | `AUDIOEFFECTOR_MCP__DATADIRECTORY` | `string?` (`null`) | JSON データディレクトリの明示指定（未指定時は `%APPDATA%\AudioEffector`）。テストや隔離検証で利用。 |
| `--log-level` | `AUDIOEFFECTOR_MCP__MINLOGLEVEL` | `LogLevel` (`Information`) | `stderr` へ出力する最小ログレベル。 |
| `--wpf-app-path` | `AUDIOEFFECTOR_MCP__WPFAPPPATH` | `string?` (`null`) | `AudioEffector.exe` の明示パス（未指定時は `AudioEffector.McpServer.exe` と同一ディレクトリ配下の `AudioEffector.exe` を既定解決）。 |

- **データディレクトリ指定の DI 連携方針（Phase 1 実装事項）**:
  - 環境変数名は `Microsoft.Extensions.Configuration` の自動バインド規約に合わせ、`McpServerOptions` のプロパティ名（`DataDirectory`, `MinLogLevel` 等）と完全一致させます。
  - `AddInfrastructureServices(string? dataDirectory = null)` により `IDataDirectoryProvider`（`DataDirectoryProvider`）および `IJsonFileLockHelper`（`JsonFileLockHelper.Default`）を登録し、未指定時は既定パス、指定時は全 `Json*Repository` へ同一ディレクトリ配下の JSON パスを注入する構成とします。
  - `SettingsApplicationService` は `IDataDirectoryProvider` および `IJsonFileLockHelper` を受け取り、`IsCustomDirectory == true`（`--data-dir` 指定時等）の場合は指定ディレクトリ配下の `settings.json` を一貫して参照・保存します（未指定時は既存互換の `#if DEBUG` 分岐を維持）。

### 3.4 `stdout` 汚染防止とロギング分離方針

`stdio` トランスポートでは、**標準出力（`stdout`）は MCP の JSON-RPC 2.0 メッセージ専用チャネル**です。ログやデバッグ文字列が 1 バイトでも `stdout` へ混入するとクライアント側で JSON パースエラーが発生し接続が切断されるため、以下を厳格に義務付けます。

1. **`Microsoft.Extensions.Logging` の `stderr` 強制**:
   - `StdioMcpHostRunner` 構築時に `builder.Logging.ClearProviders()` を実行したうえで、コンソールロガーへ **`LogToStandardErrorThreshold = LogLevel.Trace`** を必ず設定します。これにより `Trace`〜`Critical` の全ログが `stderr` へ出力されます。
2. **既存 `NLog`（`nlog.config` / `NLogService`）との棲み分けと明示ロード**:
   - 既存 `AudioEffector/nlog.config` は `File`（`logs/app.log`）と `Debugger` ターゲットのみであり `Console` ターゲットを持たないため原則 `stdout` を汚染しません。
   - ただし WPF 本体と MCP サーバが同時起動した際のログファイルロック競合を防ぐため、`AudioEffector.McpServer` には専用設定 **`nlog.mcp.config`**（`.csproj` で `CopyToOutputDirectory=PreserveNewest`）を配置し、出力先を **`logs/mcp-server.log`**（ローリング管理）へ分離します。
   - NLog は既定で `nlog.config` / `<App>.dll.nlog` のみを自動検索し `nlog.mcp.config` を自動検出しないため、**`Program.cs` 起動時の最初期（DI 構築および `NLogService` 解決前）に `LogManager.Setup().LoadConfigurationFromFile("nlog.mcp.config")` を明示的に呼び出す**ことを必須とします。
   - `nlog.mcp.config` に `Console` / `ColoredConsole`（`stderr="false"`）ターゲットを追加することを禁止します。
3. **`Console.Write` / `Console.WriteLine` の禁止**:
   - `AudioEffector.McpServer` および共有ライブラリ（`Domain` / `Application` / `Infrastructure`）内で `Console.Write*` を直接呼び出すことを禁止します（必要な場合は必ず `ILogger` または `Console.Error` を使用）。

### 3.5 グレースフルシャットダウンとライフサイクル管理

- クライアントからの `stdin` EOF、`SIGINT`（Ctrl+C）、`SIGTERM`、またはホスト停止要求を受信した際、`IHost.RunAsync()` の終了シーケンスを通じて DI コンテナ配下の全 `IDisposable` / `IAsyncDisposable`（各 `Json*Repository` の `SemaphoreSlim`、`NAudioPlaybackEngine`、IPC クライアント等）を安全に解放します。
- `Program.cs` の `finally` ブロックで `NLog.LogManager.Shutdown()` を呼び出し、バッファリングされたログを確実にフラッシュします。

### 3.6 将来 HTTP 対応（Phase 3）のセキュリティ要件

Phase 3 で `ModelContextProtocol.AspNetCore` を用いた Streamable HTTP トランスポート（単一 `/mcp` エンドポイント）を追加する際は、MCP セキュリティガイドラインに基づき以下を必須要件とします。

- **ループバック限定バインド**: 既定のバインドアドレスは `127.0.0.1`（ローカルホスト）に限定し、`0.0.0.0` や外部インターフェースへの公開は明示的な許可フラグなしでは拒否します。
- **`Origin` / `Host` ヘッダ検証**: ブラウザ経由の DNS Rebinding 攻撃および CSRF を防止するため、許可されたローカルオリジン以外からのリクエストをミドルウェアで `403 Forbidden` 拒否します。
- **認証方針**: ローカルループバック専用運用時は `Origin` 検証＋任意トークン設定とし、将来的にローカル外アクセスを許可する場合は Bearer トークン（または API キー）認証を必須とします。

---

## 4. 既存 WPF アプリとのデータ整合性・リアルタイム連携方針

### 4.1 JSON 永続化データの競合・キャッシュ鮮度対策

#### 現状構造と課題
既存の 5 リポジトリ（`JsonTrackRepository`, `JsonPlaylistRepository`, `JsonFavoriteRepository`, `JsonRecentTrackRepository`, `JsonSettingsRepository`）はいずれも `%APPDATA%\AudioEffector\*.json` を対象とし、以下の構造を持っています。
- プロセス内オンメモリキャッシュ（`_isLoaded` フラグ＋メモリコレクション）と、プロセス内スレッド排他（`SemaphoreSlim(1, 1)`）。
- 書き込み時は `{_filePath}.tmp` へ書き出して `File.Move(tempPath, _filePath, overwrite: true)` で置換。

WPF 本体と `AudioEffector.McpServer` の 2 プロセスが同時起動すると、以下の 2 つの課題が発生します：
1. **キャッシュ鮮度（Stale Cache）**: 一方のプロセスが JSON を更新しても、他方のプロセスは `_isLoaded == true` のため古いメモリキャッシュを返し続ける。
2. **プロセス間同時書き込み競合**: 同一パス `{_filePath}.tmp` への同時書き込みや Read-Modify-Write による `IOException`・ロストアップデート。

#### 確定対策（2 層整合性モデル）

`AudioEffector.Infrastructure` の各 `Json*Repository` に対して、共通のファイル同期ヘルパー（`JsonFileLockHelper` / `IJsonFileLockHelper`、`FileMetadataSnapshot`、`FileLockTimeoutException`）を導入し、以下を標準適用します（Phase 1-2 #309 で実装）。

1. **ファイル更新メタデータ監視による自動リロード（キャッシュ鮮度維持）**:
   - 各リポジトリは最終読み込み時の `LastWriteTimeUtc` とファイルサイズ（`FileInfo.Length`）を保持する。
   - 読み込みメソッド実行時（`EnsureLoadedAsync` 内）に、対象ファイルの現在の `LastWriteTimeUtc` / `Length` を確認し、変化（またはファイル新規作成／削除）を検知した場合のみ JSON を再読み込みしてメモリキャッシュを最新化する。
   - 変化がない場合は既存の高速オンメモリキャッシュをそのまま利用するため、WPF 側の通常パフォーマンスへの影響は極小（`FileInfo` 参照のみ）に抑えられる。
2. **OS ファイルロック（`.lock`） ＋ 一意一時ファイルによるプロセス間排他（`async`/`await` 安全設計）**:
   - 既存の `Json*Repository` は `await File.ReadAllTextAsync` / `await File.WriteAllTextAsync` による非同期実装であるため、スレッドアフィニティを持つ `System.Threading.Mutex`（`await` 跨ぎの `ReleaseMutex()` で `ApplicationException` が発生するリスク）は**採用せず**、**`{_filePath}.lock` を `FileShare.None` で排他オープンする OS ファイルロック（`FileStream` ＋ 短いジッター付き非同期リトライ `Task.Delay`）** を採用します。
   - この方式はスレッドアフィニティがなく `async`/`await` および `CancellationToken` と安全に併用でき、さらにプロセスが異常終了した場合も OS によってファイルハンドル（ロック）が自動的に解放されます（待機タイムアウト既定 `5000ms`、タイムアウト時は `CONFLICT_LOCK_TIMEOUT` へ変換）。
   - 一時ファイル名を固定 `*.tmp` から **`{_filePath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp`** へ変更し、複数プロセス間の一時ファイル名衝突を根絶します。
   - 書き込み系操作は「`.lock` ファイル排他取得 → 最新ファイル再読込 → 変更適用 → 一意一時ファイル書出 → `File.Move(overwrite: true)` → メタデータ更新 → `FileStream.Dispose()` によるロック解放」の Read-Modify-Write 手順を徹底します。
   - ※ `SettingsApplicationService` が直接 `settings.json` を読み書きしている箇所についても、同様に本ファイルロック・原子的書き込みヘルパーを適用し、WPF・MCP 間の設定競合を防止します。

### 4.2 再生制御・再生キューのリアルタイム連携方針

`IAudioService` / `AudioService` / `NAudioPlaybackEngine` はプロセス内のメモリ状態（再生キュー・現在再生中トラック・オーディオデバイスハンドル・イコライザー DSP・UI 連動）を管理しています。MCP サーバが独自に `NAudioPlaybackEngine` を起動すると、WPF 本体との二重再生や UI 状態の不整合が生じます。

そのため、機能特性に応じて以下の 2 系統の連携方式を採用します。

| 機能分類 | 連携方式 | WPF 起動必須 | 対象機能例 |
| :--- | :--- | :---: | :--- |
| **データ参照・永続化系** | `AudioEffector.McpServer` から直接 `ApplicationService` / `Json*Repository` を呼び出し（4.1 のプロセス間整合性モデルで同期） | 不要 | 楽曲検索（#305）、アルバム・アーティスト参照、お気に入り・履歴参照、プレイリスト管理、設定参照 |
| **リアルタイム再生制御系** | **Windows 名前付きパイプ（Named Pipe）IPC ブリッジ**経由で、起動中の WPF 本体の `IAudioService` / `AudioApplicationService` へ委譲 | 原則必須 | 曲の再生（#306）、一時停止・再開・スキップ、再生中状態取得、再生キュー操作、リアルタイム EQ 変更 |

#### Named Pipe IPC ブリッジ設計方針（Phase 2 再生系ツール導入時に実装）

- **パイプ名規約**: `AudioEffector.Ipc.v1.<CurrentUserSidHash>.s<SessionId>`（同一ログオンユーザーかつ同一 Windows セッション内に限定し、他ユーザーおよび同一アカウントの別セッションからの干渉を OS レベル＋セッション ID で遮断）。
- **プロトコル**: 改行区切り JSON（NDJSON）または長さプレフィックス付き UTF-8 JSON の軽量リクエスト／レスポンス（タイムアウト既定 `3000ms`）。
- **WPF 側ホスト**: `AudioEffector`（WPF 起動時）がバックグラウンドで `PlaybackIpcServer` を起動し、受信コマンドを `IUiDispatcher` 経由で `IAudioService` / `AudioApplicationService` へディスパッチする。これにより、ミニプレイヤー・再生バー・再生キュースライドパネル・スペクトラムアナライザが完全リアルタイムに連動する。
- **WPF 未起動時の挙動**: `IpcPlaybackControlGateway` が名前付きパイプ接続タイムアウト（`TimeoutException` / `FileNotFoundException`）を検知した場合、既定では **`WPF_APP_NOT_RUNNING`** エラーを返却し、意図しないバックグラウンド再生を防止する。将来的に CLI オプション `--allow-headless-playback` によるヘッドレス再生へ拡張できるよう、MCP ツール側は必ず `IPlaybackControlGateway` インターフェースのみに依存する。

```mermaid
sequenceDiagram
    autonumber
    actor Client as MCP Client (AI Agent)
    participant Mcp as AudioEffector.McpServer
    participant Repo as Json*Repository (ファイルロック+鮮度検知)
    participant Json as %APPDATA%/AudioEffector/*.json
    participant Pipe as Named Pipe IPC
    participant Wpf as AudioEffector (WPF本体)

    Note over Client,Json: パターンA: データ参照・検索系 (例: search_tracks)
    Client ->> Mcp: tools/call (search_tracks)
    Mcp ->> Repo: LibraryApplicationService.SearchTracksAsync()
    Repo ->> Json: タイムスタンプ確認・必要時リロード
    Json -->> Repo: 最新トラックデータ
    Repo -->> Mcp: IReadOnlyList<Track>
    Mcp -->> Client: 統一JSON応答 (ok: true)

    Note over Client,Wpf: パターンB: リアルタイム再生制御系 (例: play_track)
    Client ->> Mcp: tools/call (play_track)
    Mcp ->> Pipe: IPlaybackControlGateway.PlayTrackAsync()
    alt WPF本体が起動中
        Pipe ->> Wpf: IPC Request (play_track)
        Wpf ->> Wpf: IUiDispatcher → IAudioService.PlayTrack()
        Wpf -->> Pipe: IPC Response (PlaybackStatus)
        Pipe -->> Mcp: Result.Success(PlaybackStatus)
        Mcp -->> Client: 統一JSON応答 (ok: true)
    else WPF本体が未起動
        Pipe -->> Mcp: Result.Failure(WPF_APP_NOT_RUNNING)
        Mcp -->> Client: 統一エラー応答 (ok: false, code: WPF_APP_NOT_RUNNING)
    end
```

---

## 5. MCP Tools / Resources / Prompts 拡張基盤および共通規約

Phase 2（#301）以降で機能カテゴリごとに子 Issue（#305, #306 等）を順次追加していく際、既存コードへの変更を最小化し、AI エージェントにとって一貫性の高いインターフェースを維持するため、以下の共通規約を定めます。

### 5.1 拡張基盤・自動登録方式

- **ディレクトリ規約**:
  - `AudioEffector.McpServer/Tools/<Category>Tools.cs`（例: `SystemTools.cs`, `LibraryTools.cs`, `PlaybackTools.cs`, `PlaylistTools.cs`, `EqualizerTools.cs`, `SettingsTools.cs`）
  - `AudioEffector.McpServer/Resources/<Category>Resources.cs`
  - `AudioEffector.McpServer/Prompts/<Category>Prompts.cs`
  - `AudioEffector.McpServer/Dtos/<Category>Dtos.cs`
- **属性ベース自動検出＋DI 注入**:
  - クラスへ `[McpServerToolType]`（リソースは `[McpServerResourceType]`、プロンプトは `[McpServerPromptType]`）、公開メソッドへ `[McpServerTool(Name = "...")]` / `[McpServerResource(UriTemplate = "...", MimeType = "application/json")]` / `[McpServerPrompt(Name = "...")]` と `[Description("...")]` を付与する。
  - `McpServiceCollectionExtensions` の `WithToolsFromAssembly()` / `WithResourcesFromAssembly()` / `WithPromptsFromAssembly()` により自動検出されるため、**新規ツール／リソース／プロンプト追加時に `Program.cs` やトランスポート層の修正は一切不要**とする。
  - ツールクラスはインスタンスクラスとして定義し、コンストラクタインジェクション（または SDK のメソッド引数 DI）で `LibraryApplicationService` 等のアプリケーションサービスや `IPlaybackControlGateway`、`ILogger<T>` を受け取る。
  - 業務ロジックはツールクラス内に重複実装せず、必ず `AudioEffector.Application` のサービス層またはゲートウェイへ委譲する。

### 5.2 命名規約およびパラメータ・スキーマ記述ルール

| 項目 | 規約 | 例 |
| :--- | :--- | :--- |
| **Tool 名** | `snake_case`（小文字英数字＋`_`）。原則 `<verb>_<noun>` 形式（例外: `ping`）。 | `ping`, `get_server_info`, `search_tracks`, `play_track`, `list_playlists`, `create_playlist` |
| **Resource URI** | `audioeffector://<category>/<resource>` | `audioeffector://playback/now-playing`, `audioeffector://library/summary`, `audioeffector://tags/cloud`, `audioeffector://playlists/list` |
| **Prompt 名** | `snake_case`（小文字英数字＋`_`） | `create_mood_playlist`, `analyze_listening_habits`, `tune_equalizer_for_current_track` |
| **入力パラメータ名** | `camelCase`（C# 引数名と JSON スキーマを一致） | `keyword`, `artist`, `isFavoriteOnly`, `trackId`, `filePath`, `limit`, `offset` |
| **説明文属性** | 全 Tool メソッドおよび全引数へ `[Description("...")]` を必須付与。既定値・許容範囲・単位を明記。 | `[Description("返却する最大件数（1〜200、既定値: 50）")]` |
| **非同期・キャンセル** | I/O やサービス呼び出しを行う全 Tool は `async Task<...>` とし、末尾に `CancellationToken cancellationToken = default` を受け取る。 | `SearchTracksAsync(..., CancellationToken cancellationToken = default)` |
| **ページネーション規約** | 一覧・検索系 Tool は共通で `limit`（既定 `50`、上限 `200`）および `offset`（既定 `0`、0 以上）を採用する。 | `totalCount`, `count`, `offset`, `limit` |

### 5.3 戻り値 JSON 共通構造とエラー応答変換ルール

#### シリアライズ共通設定
全 Tool / Resource の JSON シリアライズは `McpJsonOptions.Default`（`PropertyNamingPolicy = JsonNamingPolicy.CamelCase`, `DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull`, `JsonStringEnumConverter` 登録、日本語エスケープ緩和 `JavaScriptEncoder.UnsafeRelaxedJsonEscaping`）で統一します。

#### 正常応答フォーマット
正常終了時は `CallToolResult`（`IsError = false`）のテキストコンテンツとして以下の統一 JSON エンベロープを返却します。

```json
{
  "ok": true,
  "data": {
    "status": "ok"
  }
}
```

#### エラー応答フォーマットおよび変換ルール
`Result` / `Result<T>` の失敗（`IsFailure == true`）、パラメータ検証エラー、および実行時例外は、すべて `McpResponseFormatter` / `McpErrorMapper` を通じて `CallToolResult`（`IsError = true`）＋以下の構造化 JSON へ変換します。**スタックトレースや機密パス等の内部詳細をクライアント応答へ露出せず、詳細情報は `stderr` / NLog へ記録します。**

```json
{
  "ok": false,
  "error": {
    "code": "INVALID_PARAMETER",
    "message": "limit は 1〜200 の範囲で指定してください。",
    "details": {
      "parameter": "limit",
      "min": 1,
      "max": 200
    }
  }
}
```

| 標準エラーコード | 発生元（例外 / 状態） | 想定ユースケース・対処指針 |
| :--- | :--- | :--- |
| `INVALID_PARAMETER` | `ArgumentException` / バリデーション失敗 | 必須項目未指定、GUID 形式不正、`limit` / `offset` 範囲外 |
| `NOT_FOUND` | `Result.Failure`（対象未存在） / `KeyNotFoundException` | 指定 `trackId` やプレイリストが存在しない |
| `FILE_NOT_FOUND` | `FileNotFoundException` / `DirectoryNotFoundException` | 対象音声ファイルがディスク上に存在しない |
| `WPF_APP_NOT_RUNNING` | IPC 接続先パイプ未存在 | WPF 本体未起動状態で再生制御ツールを実行した |
| `IPC_CONNECTION_FAILED` | `IOException` / `TimeoutException`（IPC 通信時） | WPF 本体との IPC 通信タイムアウト・切断 |
| `CONFLICT_LOCK_TIMEOUT` | OS ファイルロック（`.lock`）待機タイムアウト | 同時ファイル操作の競合によりロック取得に失敗 |
| `OPERATION_CANCELLED` | `OperationCanceledException` | クライアント側からのキャンセル要求 |
| `INTERNAL_ERROR` | その他の未捕捉例外・未分類の `Result.Failure` | 予期しない内部エラー（詳細はログ参照） |

### 5.4 疎通確認用ミニマルツール仕様（Phase 1 リファレンス実装）

Phase 1（#296）では、MCP 基盤・DI・リポジトリ疎通・エラーハンドリングのリファレンス実装として `SystemTools` に以下の 2 ツールを実装します。

1. **`ping`**:
   - **説明**: MCP サーバの稼働状態と接続疎通を確認します。
   - **入力**: `message`（任意 / `string?` — エコー確認用メッセージ）
   - **出力（`data`）**:
     ```json
     {
       "status": "ok",
       "serverName": "AudioEffector.McpServer",
       "version": "19.0.0",
       "transport": "stdio",
       "echo": "hello",
       "timestampUtc": "2026-11-24T12:00:00Z"
     }
     ```
2. **`get_server_info`**:
   - **説明**: MCP サーバの構成情報・ライブラリ登録件数・WPF 本体との連携状態を取得します。
   - **入力**: なし
   - **出力（`data`）**:
     ```json
     {
       "serverName": "AudioEffector.McpServer",
       "version": "19.0.0",
       "transport": "stdio",
       "dataDirectory": "%APPDATA%\\AudioEffector",
       "libraryTrackCount": 1240,
       "wpfIpcStatus": "not_configured"
     }
     ```
   - ※ `libraryTrackCount` は `ITrackRepository`（または `LibraryApplicationService`）経由で取得し、DI および JSON リポジトリ接続の健全性確認を兼ねます。`wpfIpcStatus` は Phase 1 では `"not_configured"`、Phase 2 の IPC 導入後は `"connected"` / `"disconnected"` を返却します。

### 5.5 楽曲ライブラリ検索ツール仕様（Phase 2 #305 実装）

`LibraryTools`（`AudioEffector.McpServer/Tools/LibraryTools.cs`）に、楽曲ライブラリを複合条件およびページネーションで検索する **`search_tracks`** ツールを実装します。業務ロジックは `LibraryApplicationService.SearchTracksAsync(TrackSearchQuery, CancellationToken)` へ集約し、ツール層は入力バリデーション・DTO 変換・共通エラー変換のみを担当します。

#### 入力パラメータ

| パラメータ名 | 型 | 必須 | 既定値 | 制約・説明 |
| :--- | :--- | :---: | :---: | :--- |
| `keyword` | `string?` | 任意 | `null` | タイトル・アーティスト・アルバムを対象とした部分一致キーワード（大文字・小文字区別なし、前後空白トリム）。未指定・空白時は全件を対象とする。 |
| `artist` | `string?` | 任意 | `null` | アーティスト名での部分一致絞り込み（大文字・小文字区別なし）。 |
| `album` | `string?` | 任意 | `null` | アルバム名での部分一致絞り込み（大文字・小文字区別なし）。 |
| `genre` | `string?` | 任意 | `null` | ジャンル名での部分一致絞り込み（大文字・小文字区別なし）。 |
| `isFavoriteOnly` | `bool` | 任意 | `false` | `true` の場合、お気に入り登録済みの楽曲のみに絞り込む。 |
| `limit` | `int` | 任意 | `50` | 返却する最大件数（`1〜200`）。範囲外は `INVALID_PARAMETER` エラー。 |
| `offset` | `int` | 任意 | `0` | ページネーション用の取得開始位置（`0` 以上）。負数は `INVALID_PARAMETER` エラー。 |

#### 出力（`data`）JSON スキーマ

```json
{
  "totalCount": 12,
  "count": 1,
  "offset": 0,
  "limit": 50,
  "tracks": [
    {
      "id": "11111111-2222-3333-4444-555555555555",
      "title": "Blue Note Morning",
      "artist": "Miles Trio",
      "album": "Midnight Sessions",
      "durationSeconds": 225.5,
      "durationString": "03:45",
      "trackNumber": 3,
      "year": 2024,
      "genre": "Jazz",
      "format": "FLAC",
      "bitrate": 1411,
      "sampleRate": 96000,
      "bitsPerSample": 24,
      "isFavorite": true,
      "filePath": "C:\\Music\\Jazz\\BlueNote.flac"
    }
  ]
}
```

#### 実装詳細・整合性・エラーケース

- **リポジトリ鮮度・お気に入り照合**:
  - WPF 側の通常読み込み・再スキャン（`LibraryViewModel.LoadLibraryAsync`）および削除操作で確定した楽曲一覧は、`LibraryApplicationService.SyncLibraryTracksAsync`（内部で `TrackIdentityResolver` の 5 段階多段照合により既存 `TrackId` を維持しつつ `ITrackRepository.SyncAvailabilityAsync` により利用可能状態を同期・非検出曲はオフライン保持）を通じて `tracks.json` へ同期されます。スキャン対象拡張子は `LibraryApplicationService.SupportedAudioExtensions`（`.mp3`, `.wav`, `.aiff`, `.aif`, `.wma`, `.m4a`, `.mp4`, `.flac`, `.aac`, `.ogg`, `.opus`, `.alac`, `.dsf`, `.dff`）として WPF・Application 間で共通化しています。
  - `ITrackRepository.GetAvailableAsync`（および `SystemTools` の `GetVerifiedAvailableCountAsync`）により `JsonTrackRepository` のメタデータ鮮度監視を通じて現在利用可能な最新トラックを取得します（オフライン保持曲は検索・統計件数から除外）。
  - 検索条件で候補集合を狭める前に、全トラックと `IFavoriteRepository.GetAllAsync`（`favorites.json`）を `LibraryTrackStateHelper.ApplyFavorites`（`TrackId` 集合の $O(N)$ 突き合わせ）で読み取り専用照合し、お気に入り対応先のトラック ID 集合および各トラックの `IsFavorite` を一貫して確定させます。
  - お気に入り確定後に `keyword` / `artist` / `album` / `genre` / `isFavoriteOnly` の各フィルタ条件を適用します。
- **決定的なソート順**: ページネーション（`offset` / `limit`）時の重複・欠落を防ぐため、フィルタ適用後に `Artist` → `Album` → `TrackNumber` → `Title` → `Id` 順で安定ソートします。
- **エラーケース**:
  - `limit < 1` または `limit > 200` → `INVALID_PARAMETER`（`details: { parameter: "limit", min: 1, max: 200 }`）
  - `offset < 0` → `INVALID_PARAMETER`（`details: { parameter: "offset", min: 0 }`）
  - `FileLockTimeoutException` → `CONFLICT_LOCK_TIMEOUT`
  - `OperationCanceledException` → `OPERATION_CANCELLED`
  - その他の未捕捉例外 → `INTERNAL_ERROR`（内部詳細・ファイルパスを非露出とし `ILogger` へ記録）

### 5.6 アプリ起動ツール仕様（Phase 2 #316, #318 実装）

`AppTools`（`AudioEffector.McpServer/Tools/AppTools.cs`）に、Audio Effector（WPF 本体）を通常起動またはミニプレイヤー起動する **`launch_app`** ツールを実装します。プロセス起動・実行ファイルパス解決・起動排他・準備完了待機は `IAppLauncher` / `WpfAppLauncher`（`AudioEffector.McpServer/Gateways/`）へ委譲し、ツール層は入力バリデーション・省略時のアプリ設定参照（`ISettingsService`）・DTO 変換・共通エラー変換を担当します。

#### 入力パラメータ

| パラメータ名 | 型 | 必須 | 既定値 | 制約・説明 |
| :--- | :--- | :---: | :---: | :--- |
| `mode` | `string?` | 任意 | `null`（設定値参照） | 起動モード（`"mini_player"` または `"normal"`、大文字・小文字区別なし・前後空白トリム）。省略（`null` または空白）時は `ISettingsService.LoadSystemSettingsAsync` で取得した `SystemAppSettings.McpDefaultLaunchMode`（初期値: `McpLaunchMode.MiniPlayer`）を参照する。非空白の不正値は `INVALID_PARAMETER` エラー。 |
| `waitForReady` | `bool` | 任意 | `true` | 起動後（既起動時を含む）、WPF 本体の Named Pipe IPC 待受へ接続・疎通確認できるまで待機するかどうか。 |

#### 出力（`data`）JSON スキーマ

```json
{
  "launched": true,
  "alreadyRunning": false,
  "mode": "mini_player",
  "ipcReady": true
}
```

- `alreadyRunning == true`（起動済み）の場合：`launched: false`, `alreadyRunning: true`, `mode: "existing"` を返し、新規起動を行わず既存ウィンドウ状態をそのまま維持します（`waitForReady == true` の場合は IPC 接続可能になるまで待機して `ipcReady: true` を返却し、タイムアウト時は `IPC_CONNECTION_FAILED` エラー）。

#### 実装詳細・WPF 側連携・エラーケース

- **既定起動モードの設定参照（#318）**:
  - `AppTools` は DI コンテナから `ISettingsService`（`SettingsApplicationService`）を受け取り、`mode` が省略（`null` または空白）された場合に `await _settingsService.LoadSystemSettingsAsync(cancellationToken)` で取得した `SystemAppSettings.McpDefaultLaunchMode`（`AudioEffector.Application.Settings.McpLaunchMode`：`MiniPlayer` / `Normal`、未定義値や旧 `settings.json` でキー欠落時は `MiniPlayer` へフォールバック）を参照して `AppLaunchMode` を決定します（#894 で非同期単一公開 API へ統一）。
  - `SettingsApplicationService.LoadSettingsAsync` / `LoadSystemSettingsAsync` は `FileMetadataSnapshot` による鮮度監視付きキャッシュとプロセス間ファイルロックを用いて `settings.json` から最新内容を読み込むため、WPF 設定画面での変更直後でも MCP サーバを再起動せずに反映されます。
  - `mode` が明示指定された場合（`"mini_player"` / `"normal"`）は設定読み込みを行わずツール引数の指定を優先します。
- **実行ファイルパス解決**: `McpServerOptions.WpfAppPath`（CLI `--wpf-app-path` / 環境変数 `AUDIOEFFECTOR_MCP__WPFAPPPATH`）が指定されていればそのパスを使用し、未指定時は `AppContext.BaseDirectory` 配下の `AudioEffector.exe` を既定パスとして解決します。
- **起動排他・独立 MCP プロセス間起動調停およびライフサイクル**: `WpfAppLauncher` はプロセス内の `SemaphoreSlim`・起動中プロセス追跡に加え、Windows セッション単位の `IAppLaunchCoordinator`（`SessionFileAppLaunchCoordinator` による OS ファイルロック＋共有状態ファイル）を併用します。同一 MCP プロセスからの連続呼び出しだけでなく、複数の独立した stdio MCP サーバプロセスから Mutex 確立前に同時呼び出しされた場合も先行起動へ合流させ、多重起動・二重 `launched: true`・後発終了による誤エラーを防止します。起動された `AudioEffector.exe` は独立プロセスとして動作し、MCP サーバ終了後も継続動作します。
- **IPC 待受準備完了確認**:
  - WPF 本体（`AudioEffector/App.xaml.cs`）は起動時に `AudioEffector.Infrastructure.Ipc.AppIpcServer`（パイプ名 `AudioEffector.Ipc.v1.<CurrentUserSidHash>.s<SessionId>`、`PipeOptions.CurrentUserOnly`）のバックグラウンド待受を開始し、`OnExit` で安全に解放します。
  - MCP サーバ側は DI 登録された `IIpcReadinessProbe`（`NamedPipeIpcReadinessProbe`）で Named Pipe へ `{"command":"ping"}` を送信して `{"ok":true}` 応答を確認します。`waitForReady == true` の場合は新規起動・既起動を問わず IPC 接続成功またはタイムアウト（既定 10 秒、`IPC_CONNECTION_FAILED`）まで待機します。
- **WPF 側起動オプション（`--mini-player` / `--normal`）および単一インスタンス制御**:
  - `AudioEffector/AppStartupOptions.cs` にて CLI 引数 `--mini-player` / `--normal` を解析します。
  - `AudioEffector/App.xaml.cs` の `OnStartup` 最初期で同一ユーザーセッション内スコープの名前付き Mutex（`Local\AudioEffector.SingleInstance`）を取得し、すでに起動中の場合は既存インスタンスのウィンドウ状態を変更せず安全に `Shutdown(0)` します（`OnExit` で確実に解放・破棄）。
  - `--mini-player` 指定時は `MainWindow.StartInMiniPlayerMode()` によりメインウィンドウを表示せず直ちに `MiniPlayerWindow` を表示します。`--normal` 指定時は `MainWindow.StartInNormalMode()` により `SystemAppSettings.StartMinimized` を抑止して通常ウィンドウで初回表示します（引数なしの直接起動時は従来どおり `StartMinimized` 設定を適用）。
- **エラーケース**:
  - 不正な `mode` 指定 → `INVALID_PARAMETER`（`details: { parameter: "mode", allowedValues: ["mini_player", "normal"] }`）
  - 設定ファイルロック待機タイムアウト（`FileLockTimeoutException`）→ `CONFLICT_LOCK_TIMEOUT`
  - `AudioEffector.exe` 未存在（`FileNotFoundException`）→ `FILE_NOT_FOUND`（パス非露出）
  - 起動待機タイムアウト（`TimeoutException`、既定 10 秒）→ `IPC_CONNECTION_FAILED`
  - プロセス起動失敗・待機前終了（`InvalidOperationException`）→ `INTERNAL_ERROR`
  - キャンセル要求（`OperationCanceledException`）→ `OPERATION_CANCELLED`

### 5.7 楽曲再生ツール仕様（Phase 2 #306 実装）

`PlaybackTools`（`AudioEffector.McpServer/Tools/PlaybackTools.cs`）に、起動中の Audio Effector（WPF 本体）で指定楽曲の再生を開始する **`play_track`** ツールを実装します。IPC 通信は `IPlaybackControlGateway` / `IpcPlaybackControlGateway`（`AudioEffector.McpServer/Gateways/`）へ委譲し、WPF 側の `AppIpcServer` / `PlaybackIpcCommandHandler`（`AudioEffector.Infrastructure/Ipc/`）が `IUiDispatcher` 経由で UI スレッド上の `IAudioService.PlayTrack` を呼び出します。

#### 入力パラメータ

| パラメータ名 | 型 | 必須 | 既定値 | 制約・説明 |
| :--- | :--- | :---: | :---: | :--- |
| `trackId` | `string?` | 条件付き必須 | `null` | 再生対象トラックの `TrackId`（有効な非空 GUID 文字列）。`filePath` 未指定時は必須。両方指定時は `trackId` を優先する。 |
| `filePath` | `string?` | 条件付き必須 | `null` | 再生対象音声ファイルの絶対パス（前後空白トリム）。`trackId` 未指定時に使用する。 |

#### 出力（`data`）JSON スキーマ

```json
{
  "playbackState": "playing",
  "track": {
    "id": "11111111-2222-3333-4444-555555555555",
    "title": "Blue Note Morning",
    "artist": "Miles Trio",
    "album": "Midnight Sessions",
    "durationSeconds": 225.5,
    "durationString": "03:45",
    "filePath": "C:\\Music\\Jazz\\BlueNote.flac"
  }
}
```

#### Named Pipe IPC プロトコル詳細および WPF 画面同期

- **パイプ名・トランスポート**: 既存 `AppIpcServer` と同一のユーザー／セッション限定 Named Pipe（`AudioEffector.Ipc.v1.<CurrentUserSidHash>.s<SessionId>`、`PipeOptions.CurrentUserOnly`）上で改行区切り UTF-8 JSON（NDJSON）を送受信します。
- **リクエスト JSON**:
  ```json
  {"command":"play_track","trackId":"11111111-2222-3333-4444-555555555555","deadlineUtc":"2026-11-25T12:00:03Z"}
  ```
- **レスポンス JSON（成功時）**:
  ```json
  {"ok":true,"playbackState":"playing","track":{"id":"...","title":"...","artist":"...","album":"...","durationSeconds":225.5,"durationString":"03:45","filePath":"..."}}
  ```
- **レスポンス JSON（失敗時）**:
  ```json
  {"ok":false,"errorCode":"NOT_FOUND","error":"..."}
  ```
- **タイムアウト分離・期限伝播・応答検証**:
  - `IpcPlaybackControlGateway` はパイプ接続確立（既定 `500ms`）とコマンド送受信（既定 `3000ms`）を分離して監視し、リクエストにクライアント有効期限（`deadlineUtc`）を付与して WPF 側へ伝播します。接続確立前のタイムアウト・未存在は **`WPF_APP_NOT_RUNNING`**（`launch_app` 案内付き）、接続後の応答タイムアウト・切断・必須項目（`playbackState` / `track`）欠損等の不正応答は **`IPC_CONNECTION_FAILED`** へ分類します。
  - `--data-dir` によるカスタムデータディレクトリ使用時は、MCP 側リポジトリ（`ITrackRepository`）で `trackId` から `filePath` を解決して WPF 側へ送信し、成功応答の `track.id` には MCP 側で解決した `trackId` を引き継ぐことで、検索と再生のライブラリ参照先および再利用可能な ID を一致させます。
- **WPF 側トラック解決・再生開始待機・画面同期**:
  - `AudioEffector/App.xaml.cs` は `ITrackRepository`・`LibraryApplicationService`・`IAudioService`・`IUiDispatcher` を注入した `PlaybackIpcCommandHandler` を `AppIpcServer` へ登録して待受開始します。
  - `trackId` 指定時は `ITrackRepository.GetByIdAsync` で取得し、`filePath` 指定時は絶対パス検証（`Path.IsPathFullyQualified`）およびファイル存在確認後に `LibraryApplicationService.GetTrackByPathAsync`（リポジトリ優先＋メタデータ抽出フォールバック）でトラックを解決します。
  - `AppIpcServer` および `PlaybackIpcCommandHandler` は `deadlineUtc` に連動したキャンセル制御を行い、`IUiDispatcher.Invoke` 上で再生を開始する直前にも期限超過を再確認してタイムアウト後の遅延再生を防止します。
  - 再生要求は `IAudioService.PlayTrackAsync` によりデコードおよび出力デバイス初期化・再生開始完了まで非同期で待機し、破損ファイル等で再生開始に失敗した場合は `INTERNAL_ERROR` を返却します。正常開始時は `IAudioService` の `TrackChanged` / `PlaylistChanged` / `PlaybackStateChanged` イベント経由で `MainViewModel`・`PlayerControlViewModel`・再生キュー・ミニプレイヤー・スペクトラムアナライザが完全リアルタイム同期され、ウィンドウ状態（通常メイン画面／ミニプレイヤー）は変更せずそのまま維持します。

#### エラーケース

- `trackId`・`filePath` 両方未指定、`trackId` が無効・空 GUID、または `filePath` に相対パスを指定 → `INVALID_PARAMETER`
- WPF 本体未起動（パイプ接続不可）→ `WPF_APP_NOT_RUNNING`（`launch_app` ツールでの事前起動案内メッセージ付き）
- 指定 `trackId` に一致するトラック未存在 → `NOT_FOUND`
- 対象音声ファイルがディスク上に未存在 → `FILE_NOT_FOUND`
- IPC 応答タイムアウト・切断・不正応答 → `IPC_CONNECTION_FAILED`
- キャンセル要求（`OperationCanceledException`）→ `OPERATION_CANCELLED`
- その他の未捕捉例外 → `INTERNAL_ERROR`（内部診断・ファイルパス非露出、詳細は `ILogger` へ記録）

### 5.8 アルバム・プレイリスト検索ツール仕様（Phase 2 #331 実装）

#### 5.8.1 アルバム検索ツール（`search_albums`）

`LibraryTools`（`AudioEffector.McpServer/Tools/LibraryTools.cs`）に、楽曲ライブラリからアルバム単位で検索する **`search_albums`** ツールを実装します。業務ロジック（集約・代表年算出・フィルタ・ページネーション）は `LibraryApplicationService.SearchAlbumsAsync(AlbumSearchQuery, CancellationToken)` へ集約します。

##### 入力パラメータ

| パラメータ名 | 型 | 必須 | 既定値 | 制約・説明 |
| :--- | :--- | :---: | :---: | :--- |
| `keyword` | `string?` | 任意 | `null` | アルバム名・アーティスト名を対象とした部分一致キーワード（大文字・小文字区別なし、前後空白トリム）。 |
| `artist` | `string?` | 任意 | `null` | アーティスト名での部分一致絞り込み（大文字・小文字区別なし）。 |
| `genre` | `string?` | 任意 | `null` | 収録楽曲のジャンル名での部分一致絞り込み（大文字・小文字区別なし）。 |
| `year` | `int?` | 任意 | `null` | 代表リリース年での一致絞り込み（`0` 以上）。負数は `INVALID_PARAMETER` エラー。 |
| `includeTracks` | `bool` | 任意 | `false` | `true` の場合、各アルバムの収録トラック一覧（`TrackSummaryDto` 配列）を含める。 |
| `limit` | `int` | 任意 | `50` | 返却する最大件数（`1〜200`）。範囲外は `INVALID_PARAMETER` エラー。 |
| `offset` | `int` | 任意 | `0` | ページネーション用の取得開始位置（`0` 以上）。負数は `INVALID_PARAMETER` エラー。 |

##### 出力（`data`）JSON スキーマ

```json
{
  "totalCount": 3,
  "count": 1,
  "offset": 0,
  "limit": 50,
  "albums": [
    {
      "id": "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee",
      "name": "Midnight Sessions",
      "artist": "Miles Trio",
      "year": 2024,
      "trackCount": 2,
      "totalDurationSeconds": 420.0,
      "totalDurationString": "07:00",
      "containsHiRes": true,
      "containsLossless": true,
      "tracks": [
        {
          "id": "11111111-2222-3333-4444-555555555555",
          "title": "Opening",
          "artist": "Miles Trio",
          "album": "Midnight Sessions",
          "durationSeconds": 180.0,
          "durationString": "03:00",
          "trackNumber": 1,
          "year": 2024,
          "genre": "Jazz",
          "format": "FLAC",
          "bitrate": 1411,
          "sampleRate": 96000,
          "bitsPerSample": 24,
          "isFavorite": true,
          "filePath": "C:\\Music\\Midnight\\01.flac"
        }
      ]
    }
  ]
}
```

- `includeTracks: false` の場合、`tracks` プロパティは `null` となり `McpJsonOptions.Default` により JSON 出力から省略されます。また、概要のみの取得時は `favorites.json` の読み込み・お気に入り照合を行わず、お気に入りファイルのロックから独立して動作します（`includeTracks: true` の場合のみ全曲を対象とした読み取り専用のお気に入り照合を行い、`tracks[].isFavorite` に最新状態を反映します）。
- **集約・代表年算出・ソート順**: `AlbumGroupingResolver.ResolveAndApply` で決定論的 `AlbumId` とアルバムアーティストを確定し、収録トラックの `Year > 0` の最頻値（同数時は最小の年、すべて 0 の場合は 0）を代表リリース年として `Album.Year` に反映します。フィルタ適用後は `Name` → `Artist` → `Id` 順で安定ソートします。

#### 5.8.2 プレイリスト検索ツール（`search_playlists`）

`PlaylistTools`（`AudioEffector.McpServer/Tools/PlaylistTools.cs`）を新設し、ユーザー作成プレイリストを検索する **`search_playlists`** ツールを実装します。検索および `IncludeTracks: true` 時の収録トラック解決ロジックは `PlaylistApplicationService.SearchPlaylistsAsync`（`PlaylistSearchQuery` / `PlaylistSearchResult`）へ集約します。

##### 入力パラメータ

| パラメータ名 | 型 | 必須 | 既定値 | 制約・説明 |
| :--- | :--- | :---: | :---: | :--- |
| `keyword` | `string?` | 任意 | `null` | プレイリスト名を対象とした部分一致キーワード（大文字・小文字区別なし、前後空白トリム）。 |
| `includeTracks` | `bool` | 任意 | `false` | `true` の場合、各プレイリストの収録トラック一覧（`TrackSummaryDto` 配列）を順序通りに含める。 |
| `limit` | `int` | 任意 | `50` | 返却する最大件数（`1〜200`）。範囲外は `INVALID_PARAMETER` エラー。 |
| `offset` | `int` | 任意 | `0` | ページネーション用の取得開始位置（`0` 以上）。負数は `INVALID_PARAMETER` エラー。 |

##### 出力（`data`）JSON スキーマ

```json
{
  "totalCount": 2,
  "count": 1,
  "offset": 0,
  "limit": 50,
  "playlists": [
    {
      "id": "99999999-8888-7777-6666-555555555555",
      "name": "Night Jazz",
      "trackCount": 1,
      "createdAt": "2026-11-01T10:00:00Z",
      "updatedAt": "2026-11-20T15:30:00Z",
      "tracks": [
        {
          "id": "11111111-2222-3333-4444-555555555555",
          "title": "Blue Note",
          "artist": "Miles Trio",
          "album": "Midnight Sessions",
          "durationSeconds": 200.0,
          "durationString": "03:20",
          "trackNumber": 1,
          "year": 2024,
          "genre": "Jazz",
          "format": "FLAC",
          "bitrate": 1411,
          "sampleRate": 44100,
          "bitsPerSample": 16,
          "isFavorite": false,
          "filePath": "C:\\Music\\blue.flac"
        }
      ]
    }
  ]
}
```

- `includeTracks: false` の場合は `ITrackRepository` および `IFavoriteRepository` へアクセスせず、`tracks` プロパティを省略します。
- `includeTracks: true` の場合は `UserPlaylist.TrackIds` を `ITrackRepository.GetAllAsync` から一括解決し、全曲を対象に `IFavoriteRepository` との読み取り専用お気に入り照合を行って最新の `isFavorite` を反映したうえで、プレイリスト内の順序を維持して返却します。
- **WPF・MCP 間の永続化形式共通化と整合性保護**: `PlaylistApplicationService` の正規ユースケース API（`GetAllPlaylistsAsync` / `CreatePlaylistAsync` / `DeletePlaylistAsync` / `AddTracksAsync` / `RemoveTracksAsync` / `ReorderTrackAsync` / `RenamePlaylistAsync` / `SearchPlaylistsAsync` / `GetPlaylistTracksAsync`）は `IPlaylistRepository`（`JsonPlaylistRepository`）経由で `Id` / `Name` / `TrackIds` / `CreatedAt` / `UpdatedAt` を共通管理します（#809 で旧 `TrackPaths` 二重管理を廃止、#837 / #893 で旧同期・重複・内部保存 API を整理）。書き込みはファイル置換成功後にのみキャッシュを確定し、単一プレイリスト単位の保存・更新（`SaveAsync` / `UpdateAsync` / `DeleteAndReturnAsync`）により他プレイリストの消失を防ぎます。
- **ソート順・エラーケース**: フィルタ適用後は `Name` → `Id` 順で安定ソートします。`limit` / `offset` / `year` 範囲外は `INVALID_PARAMETER`、ファイルロックタイムアウトは `CONFLICT_LOCK_TIMEOUT`、キャンセルは `OPERATION_CANCELLED`、その他例外は `INTERNAL_ERROR` へ変換します。

### 5.9 アルバム・プレイリスト再生ツール仕様（Phase 2 #330 実装）

`PlaybackTools`（`AudioEffector.McpServer/Tools/PlaybackTools.cs`）に、起動中の Audio Effector（WPF 本体）でアルバムまたはユーザー作成プレイリストの再生・キュー展開・シャッフル／リピート適用を行う **`play_album`** および **`play_playlist`** ツールを実装します。IPC 通信は `IPlaybackControlGateway` / `IpcPlaybackControlGateway` へ委譲し、WPF 側の `PlaybackIpcCommandHandler` が `IUiDispatcher` 経由で `IAudioService.PlayPlaylistAsync` を呼び出します。

#### 5.9.1 アルバム再生ツール（`play_album`）入力パラメータ

| パラメータ名 | 型 | 必須 | 既定値 | 制約・説明 |
| :--- | :--- | :---: | :---: | :--- |
| `albumId` | `string?` | 条件付き必須 | `null` | 再生対象アルバムの `AlbumId`（有効な非空 GUID 文字列）。`albumName` 未指定時は必須。両方指定時は `albumId` 優先。 |
| `albumName` | `string?` | 条件付き必須 | `null` | 再生対象アルバム名（大文字・小文字区別なし、前後空白トリム）。`albumId` 未指定時は必須。 |
| `artist` | `string?` | 任意 | `null` | `albumName` 指定時の同名アルバム絞り込み用アーティスト名（大文字・小文字区別なし）。 |
| `startTrackId` | `string?` | 任意 | `null` | 途中曲から再生する場合の開始トラック ID（有効な非空 GUID 文字列、`startTrackIndex` より優先）。 |
| `startTrackIndex` | `int?` | 任意 | `null` | 途中曲から再生する場合の 0 始まりインデックス（0 以上、再生可能トラック件数未満）。 |
| `shuffle` | `bool?` | 任意 | `null` | シャッフル再生の有効／無効（省略時は WPF 本体の現在設定を維持）。 |
| `repeat` | `bool?` | 任意 | `null` | リピート再生の有効／無効（省略時は WPF 本体の現在設定を維持）。 |

#### 5.9.2 プレイリスト再生ツール（`play_playlist`）入力パラメータ

| パラメータ名 | 型 | 必須 | 既定値 | 制約・説明 |
| :--- | :--- | :---: | :---: | :--- |
| `playlistId` | `string?` | 条件付き必須 | `null` | 再生対象プレイリストの `PlaylistId`（有効な非空 GUID 文字列）。`playlistName` 未指定時は必須。両方指定時は `playlistId` 優先。 |
| `playlistName` | `string?` | 条件付き必須 | `null` | 再生対象プレイリスト名（大文字・小文字区別なし、前後空白トリム）。`playlistId` 未指定時は必須。 |
| `startTrackId` | `string?` | 任意 | `null` | 途中曲から再生する場合の開始トラック ID（有効な非空 GUID 文字列、`startTrackIndex` より優先）。 |
| `startTrackIndex` | `int?` | 任意 | `null` | 途中曲から再生する場合の 0 始まりインデックス（0 以上、再生可能トラック件数未満）。 |
| `shuffle` | `bool?` | 任意 | `null` | シャッフル再生の有効／無効（省略時は WPF 本体の現在設定を維持）。 |
| `repeat` | `bool?` | 任意 | `null` | リピート再生の有効／無効（省略時は WPF 本体の現在設定を維持）。 |

#### 5.9.3 出力（`data`）JSON スキーマ（`PlayCollectionResponse`）

```json
{
  "sourceType": "album",
  "sourceId": "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee",
  "sourceName": "Midnight Sessions",
  "playbackState": "playing",
  "totalTracks": 8,
  "isShuffleEnabled": true,
  "isRepeatEnabled": false,
  "track": {
    "id": "11111111-2222-3333-4444-555555555555",
    "title": "Blue Note Morning",
    "artist": "Miles Trio",
    "album": "Midnight Sessions",
    "durationSeconds": 225.5,
    "durationString": "03:45",
    "filePath": "C:\\Music\\Jazz\\BlueNote.flac"
  }
}
```

#### 5.9.4 Named Pipe IPC プロトコル拡張および WPF 画面同期

- **IPC コマンド**: `AppIpcServer.COMMAND_PLAY_ALBUM`（`"play_album"`）および `AppIpcServer.COMMAND_PLAY_PLAYLIST`（`"play_playlist"`）を追加。`AppIpcRequest` / `AppIpcResponse` はすべて任意（nullable）フィールド＋`WhenWritingNull` で拡張し、既存コマンド（`ping` / `play_track`）との後方互換性を維持します。
- **コレクション解決ロジック（`PlaybackIpcCommandHandler` / `IpcPlaybackControlGateway`）**:
  - `play_album`: `albumId` 指定時は `LibraryApplicationService.GetAlbumByIdAsync` で一意特定。`albumName` 指定時は `GetAllAlbumsAsync` から大文字・小文字区別なしで検索し、`artist` で絞り込む。同名アルバムが複数候補に残る場合は `INVALID_PARAMETER` と構造化理由コード `AMBIGUOUS_ALBUM` を返し、クライアントへ `albumId` または `artist` の指定案内を返却。再生可能な実在ファイルをトラック番号順に並べて再生対象とします。
  - `play_playlist`: `PlaylistApplicationService` を DI 注入し、`playlistId`（優先）または `playlistName` で `UserPlaylist` を特定（同名複数時は `INVALID_PARAMETER` + `AMBIGUOUS_PLAYLIST` で `playlistId` 指定案内を返却）。`GetPlaylistTracksAsync` により `UserPlaylist.TrackIds` から順序通りに解決し、欠損ファイルをスキップして再生対象とします。
  - `--data-dir` によるカスタムデータディレクトリ使用時は、`IpcPlaybackControlGateway` が MCP 側の `LibraryApplicationService` / `PlaylistApplicationService` で対象コレクション・曲順・開始位置を事前解決し、`trackFilePaths`・`sourceId`・`sourceName`・`startTrackIndex` として WPF 側へ送信することで、検索と再生のライブラリ参照先を一致させます。
- **トランザクショナル再生と UI 同期**:
  - `IAudioService.PlayPlaylistAsync` は、開始曲（`startTrackIndex` 指定時は同一トラック重複を含め出現位置を保持、未指定かつシャッフル有効時はランダム選出、通常時は先頭曲）のデコード・出力デバイス開始が確定したタイミングで、キュー（`AlbumQueue` / `UserQueue`）と `IsShuffleEnabled` / `IsRepeatEnabled` を一括コミットします。
  - `IAudioService` に `ShuffleChanged` / `RepeatChanged` / `QueueSourceNameChanged` イベントを追加し、`PlayerControlViewModel` が購読して `MainViewModel`・ミニプレイヤーのシャッフル／リピートボタン表示およびキュー見出し（`AlbumQueueSourceName` / `AlbumQueueTitle`）をリアルタイム同期します（通知直前に `Stop()` が割り込んだ場合も最新のシャッフル／リピート状態は同期維持）。起動済み WPF 本体のウィンドウ状態（通常メイン画面／ミニプレイヤー）は維持します。
- **エラーケース**:
  - 必須識別子未指定、不正・空 GUID、負数／範囲外 `startTrackIndex`、同名アルバム／プレイリストの曖昧一致 → `INVALID_PARAMETER`
  - 対象アルバム・プレイリスト・指定 `startTrackId` 未存在、空プレイリスト → `NOT_FOUND`
  - コレクション内にディスク実在する再生可能音声ファイルが 0 件 → `FILE_NOT_FOUND`
  - WPF 本体未起動 → `WPF_APP_NOT_RUNNING`（`launch_app` 案内付き）
  - IPC 応答タイムアウト・切断・必須項目欠損 → `IPC_CONNECTION_FAILED`
  - 期限超過（`deadlineUtc`）またはキャンセル要求 → `OPERATION_CANCELLED`

### 5.10 再生状態取得ツール仕様（Phase 2 #328 実装）

`PlaybackTools`（`AudioEffector.McpServer/Tools/PlaybackTools.cs`）に、起動中の Audio Effector（WPF 本体）の現在の再生状態を副作用なく取得する読み取り専用ツール **`get_playback_state`** を実装します。IPC 通信は `IPlaybackControlGateway.GetPlaybackStateAsync` / `IpcPlaybackControlGateway` へ委譲し、WPF 側の `PlaybackIpcCommandHandler` が `IUiDispatcher.Invoke` 経由で UI スレッド上の `IAudioService` から状態スナップショットを取得します。

#### 入力パラメータ

入力パラメータはありません（`CancellationToken` のみ）。

#### 出力（`data`）JSON スキーマ（`PlaybackStateResponse`）

- 再生中／一時停止中：
  ```json
  {
    "playbackState": "playing",
    "track": {
      "id": "11111111-2222-3333-4444-555555555555",
      "title": "Blue Note Morning",
      "artist": "Miles Trio",
      "album": "Midnight Sessions",
      "durationSeconds": 225.5,
      "durationString": "03:45",
      "filePath": "C:\\Music\\Jazz\\BlueNote.flac"
    },
    "positionSeconds": 83.457,
    "positionString": "01:23",
    "durationSeconds": 225.5,
    "durationString": "03:45",
    "volume": 0.75,
    "isShuffleEnabled": true,
    "isRepeatEnabled": false,
    "userQueueCount": 1,
    "albumQueueCount": 5,
    "isMuted": false
  }
  ```
- 停止中・トラック未選択時：
  ```json
  {
    "playbackState": "stopped",
    "track": null,
    "positionSeconds": 0,
    "positionString": "00:00",
    "durationSeconds": 0,
    "durationString": "00:00",
    "volume": 0.8,
    "isShuffleEnabled": false,
    "isRepeatEnabled": false,
    "userQueueCount": 0,
    "albumQueueCount": 0,
    "isMuted": false
  }
  ```
- `PlaybackStateResponse.Track` は `[JsonIgnore(Condition = JsonIgnoreCondition.Never)]` を付与し、停止中も明示的に `"track": null` を返却します。

#### Named Pipe IPC プロトコル拡張および WPF 側実装詳細

- **IPC コマンド**: `AppIpcServer.COMMAND_GET_PLAYBACK_STATE`（`"get_playback_state"`）。`AppIpcResponse` に `PositionSeconds` / `PositionString` / `DurationSeconds` / `DurationString` / `Volume` / `IsMuted` / `UserQueueCount` / `AlbumQueueCount`（すべて nullable・`WhenWritingNull` 互換）および `AppIpcResponse.SuccessPlaybackState(...)` を追加。
- **`IAudioService` 参照 API 拡張**: `Track? CurrentTrack { get; }` および `bool IsPaused { get; }` を追加（`AudioService` では `_lock` 保護下で `_currentlyPlayingTrack` および `_outputDevice?.PlaybackState == PlaybackState.Paused` を返却）。
- **状態判定（`PlaybackIpcCommandHandler`）**:
  - `IUiDispatcher.Invoke` 上で期限超過・キャンセルを再確認したうえで `IAudioService` のスナップショットを取得する（再生・一時停止・停止等の状態変更は一切行わない）。
  - `IsPlaying && CurrentTrack != null` → `"playing"`、`IsPaused && CurrentTrack != null` → `"paused"`、それ以外 → `"stopped"`（`track: null`, `position: 0`, `duration: 0`）。
  - 再生位置は `0`〜`duration` へクランプし、`1 時間以上` は `h:mm:ss`、未満は `mm:ss` でフォーマットする。
- **エラーケース**:
  - WPF 本体未起動（パイプ接続不可）→ `WPF_APP_NOT_RUNNING`（`launch_app` ツールでの事前起動案内付き）
  - IPC 応答タイムアウト・切断・不正状態文字列・必須フィールド欠損（`playing` / `paused` 時の `track` 欠損含む）→ `IPC_CONNECTION_FAILED`
  - 期限超過（`deadlineUtc`）またはキャンセル要求 → `OPERATION_CANCELLED`
  - その他の未捕捉例外 → `INTERNAL_ERROR`（内部診断非露出、詳細は `ILogger` へ記録）

### 5.11 基本再生制御（トランスポート操作）ツール仕様（Phase 2 #329 実装）

`PlaybackTools`（`AudioEffector.McpServer/Tools/PlaybackTools.cs`）に、起動中の Audio Effector（WPF 本体）の再生状態を操作する基本再生制御ツール 5 種（**`pause_playback`**, **`resume_playback`**, **`stop_playback`**, **`next_track`**, **`previous_track`**）を実装します。IPC 通信は `IPlaybackControlGateway` / `IpcPlaybackControlGateway` へ委譲し、WPF 側の `PlaybackIpcCommandHandler` が `IUiDispatcher.Invoke` 経由で UI スレッド上の `IAudioService` を操作します。

#### 入力パラメータ

5 ツールすべて入力パラメータはありません（`CancellationToken` のみ）。

#### 出力（`data`）JSON スキーマ（`PlaybackActionResponse`）

- 再生中／一時停止中への遷移（例: `pause_playback` / `resume_playback` / `next_track` / `previous_track`）：
  ```json
  {
    "action": "pause_playback",
    "playbackState": "paused",
    "track": {
      "id": "11111111-2222-3333-4444-555555555555",
      "title": "Blue Note Morning",
      "artist": "Miles Trio",
      "album": "Midnight Sessions",
      "durationSeconds": 225.5,
      "durationString": "03:45",
      "filePath": "C:\\Music\\Jazz\\BlueNote.flac"
    }
  }
  ```
- 停止状態への遷移（例: `stop_playback`、または `next_track` で次曲なし）：
  ```json
  {
    "action": "stop_playback",
    "playbackState": "stopped",
    "track": null
  }
  ```
- `PlaybackActionResponse.Track` には `[JsonIgnore(Condition = JsonIgnoreCondition.Never)]` を付与し、停止時・次曲なし時も明示的に `"track": null` を返却します。

#### Named Pipe IPC プロトコル拡張および状態遷移・冪等性仕様

- **IPC コマンド定数（`AppIpcServer`）**: `COMMAND_PAUSE_PLAYBACK`（`"pause_playback"`）、`COMMAND_RESUME_PLAYBACK`（`"resume_playback"`）、`COMMAND_STOP_PLAYBACK`（`"stop_playback"`）、`COMMAND_NEXT_TRACK`（`"next_track"`）、`COMMAND_PREVIOUS_TRACK`（`"previous_track"`）。
- **IPC 応答・理由コード（`AppIpcMessages`）**: `AppIpcResponse.SuccessPlaybackControl(playbackState, track)` および `AppIpcErrorReasons.NO_ACTIVE_TRACK`（`"NO_ACTIVE_TRACK"`）を追加。
- **`IAudioService` 拡張（`AudioEffector.Application` / `AudioEffector.Infrastructure`）**:
  - `bool Pause()`: 再生中なら一時停止して `PlaybackStateChanged(false)` を発火し `true`、すでに一時停止中なら冪等に `true`、停止中は `false` を返す。
  - `Task<bool> ResumeAsync(CancellationToken)`: すでに再生中なら冪等に `true`、一時停止中なら再開して `PlaybackStateChanged(true)` を発火し `true`、停止中でも `CurrentTrack` またはキューに曲があればトランザクショナルに再生開始完了まで待機して成否を返し、対象がなければ `false` を返す。
  - `Task<NextTrackResult> NextAsync(CancellationToken)`: 次曲（`UserQueue` 優先 → `AlbumQueue` → リピート時は `_originalAlbumTracks` 先頭）へ遷移し再生開始完了まで待機して `Started` を返す。キュー末尾で `PlaylistEnded` ハンドラ（次アルバム自動遷移等）により新しい再生へ移行した場合は `DelegatedToPlaylistEnded`、次曲が存在せず末尾で停止した場合は `StoppedAtEnd`、次曲の再生開始に失敗した場合は `Failed` を返す。
  - `Task<bool> PreviousAsync(CancellationToken)`: 再生位置が 3 秒超なら先頭へシークして `true`、3 秒以内で先頭曲かつリピート有効なら末尾曲へ循環して再生完了待機、その他現在曲ありなら現在曲を先頭から再再生、トラック未選択時は `false` を返す。
- **状態遷移とエッジケース（`PlaybackIpcCommandHandler`）**:
  - すべてのコマンドは `IUiDispatcher.Invoke` 上で実行し、起動済み WPF 本体のウィンドウ状態（通常メイン画面／ミニプレイヤー）を変更しない。`DeadlineUtc` および `CancellationToken` の超過・キャンセルチェックを適用する。
  - `pause_playback`: 再生中 → `paused`、一時停止中 → 冪等に `paused`、停止中（トラック未ロード）→ `NOT_FOUND`（`reason: NO_ACTIVE_TRACK`）。
  - `resume_playback`: 一時停止中 → `playing`、再生中 → 冪等に `playing`、停止中かつ待機曲／キューあり → `playing`、対象トラック・キューなし → `NOT_FOUND`（`reason: NO_ACTIVE_TRACK`、`play_track` 等での開始案内付き）。
  - `stop_playback`: 再生中／一時停止中 → `Stop()` 実行して `stopped` (`track: null`)、すでに停止中 → 冪等に `stopped` (`track: null`)。
  - `next_track`: 次曲へ遷移成功（`Started`）または `PlaylistEnded` ハンドラによる次アルバム自動遷移（`DelegatedToPlaylistEnded`）→ `playing` + 新トラック、次曲なし停止（`StoppedAtEnd`）→ `stopped` (`track: null`)、次曲の再生開始失敗（`Failed`）→ `INTERNAL_ERROR`。
  - `previous_track`: 現在曲あり → 3 秒超先頭シーク（現在状態維持）または再再生／末尾循環、トラック未選択 → `NOT_FOUND`（`reason: NO_ACTIVE_TRACK`）。
- **エラーケース**:
  - WPF 本体未起動（パイプ接続不可）→ `WPF_APP_NOT_RUNNING`（`launch_app` ツールでの事前起動案内付き）
  - 対象トラック未存在による状態エラー（停止中の `pause_playback` / `resume_playback` / `previous_track`）→ `NOT_FOUND`（`details: { reason: "NO_ACTIVE_TRACK" }`）
  - IPC 応答タイムアウト・切断・不正状態文字列・`playing`/`paused` 時の `track` 欠損 → `IPC_CONNECTION_FAILED`
  - 期限超過（`deadlineUtc`）またはキャンセル要求 → `OPERATION_CANCELLED`
  - その他の未捕捉例外 → `INTERNAL_ERROR`（内部診断非露出、詳細は `ILogger` へ記録）

### 5.12 再生キュー参照ツール仕様（Phase 2 #333 実装）

`PlaybackTools`（`AudioEffector.McpServer/Tools/PlaybackTools.cs`）に、起動中の Audio Effector（WPF 本体）の現在の再生キューを副作用なく取得する読み取り専用ツール **`get_playback_queue`** を実装します。IPC 通信は `IPlaybackControlGateway.GetPlaybackQueueAsync` / `IpcPlaybackControlGateway` へ委譲し、WPF 側の `PlaybackIpcCommandHandler` が `IUiDispatcher.Invoke` 経由で UI スレッド上の `IAudioService` からスナップショットを取得します。

#### 入力パラメータ

| パラメータ名 | 型 | 必須 | 既定値 | 制約・説明 |
| :--- | :--- | :---: | :---: | :--- |
| `limit` | `int` | 任意 | `50` | `userQueue` / `albumQueue` それぞれで返却する最大トラック件数（`1〜200`）。範囲外は `INVALID_PARAMETER` エラー。総件数（`userQueueCount` / `albumQueueCount`）は常に全件数を返却。 |

#### 出力（`data`）JSON スキーマ（`PlaybackQueueResponse`）

- 再生中かつキューに楽曲が存在する場合：
  ```json
  {
    "currentTrack": {
      "id": "11111111-2222-3333-4444-555555555555",
      "title": "Blue Note Morning",
      "artist": "Miles Trio",
      "album": "Midnight Sessions",
      "durationSeconds": 225.5,
      "durationString": "03:45",
      "filePath": "C:\\Music\\Jazz\\BlueNote.flac"
    },
    "limit": 50,
    "userQueueCount": 1,
    "albumQueueCount": 2,
    "userQueue": [
      {
        "id": "22222222-3333-4444-5555-666666666666",
        "title": "Autumn Leaves",
        "artist": "Miles Trio",
        "album": "Standards",
        "durationSeconds": 240.0,
        "durationString": "04:00",
        "filePath": "C:\\Music\\Jazz\\AutumnLeaves.flac"
      }
    ],
    "albumQueue": [
      {
        "id": "33333333-4444-5555-6666-777777777777",
        "title": "Midnight Walk",
        "artist": "Miles Trio",
        "album": "Midnight Sessions",
        "durationSeconds": 210.0,
        "durationString": "03:30",
        "filePath": "C:\\Music\\Jazz\\MidnightWalk.flac"
      }
    ]
  }
  ```
- 停止中・キュー空時：
  ```json
  {
    "currentTrack": null,
    "limit": 50,
    "userQueueCount": 0,
    "albumQueueCount": 0,
    "userQueue": [],
    "albumQueue": []
  }
  ```
- `PlaybackQueueResponse.CurrentTrack` は `[JsonIgnore(Condition = JsonIgnoreCondition.Never)]` を付与し、停止・未選択時も明示的に `"currentTrack": null` を返却します。

#### Named Pipe IPC プロトコル拡張および WPF 側実装詳細

- **IPC コマンド定数（`AppIpcServer`）**: `COMMAND_GET_PLAYBACK_QUEUE`（`"get_playback_queue"`）。
- **IPC メッセージ拡張（`AppIpcMessages`）**:
  - `AppIpcRequest` に任意パラメータ `Limit`（`int?`、`WhenWritingNull` 互換）を追加。
  - `AppIpcResponse` に `UserQueue`（`IReadOnlyList<AppIpcTrackInfo>?`）・`AlbumQueue`（`IReadOnlyList<AppIpcTrackInfo>?`）および `AppIpcResponse.SuccessPlaybackQueue(...)` を追加（現在トラックは既存 `Track`、総件数は既存 `UserQueueCount` / `AlbumQueueCount` を再利用）。
- **スナップショット取得（`PlaybackIpcCommandHandler`）**:
  - 入口で `DeadlineUtc`・`CancellationToken` チェックおよび `limit` の `1〜200` 検証を行う。
  - `IUiDispatcher.Invoke` 上で期限超過・キャンセルを再確認したうえで、`IAudioService.CurrentTrack`・`UserQueue`・`AlbumQueue` を順序通りに読み取り、`userQueue` / `albumQueue` の配列は最大 `limit` 件へ切り詰めつつ、総件数（`userQueueCount` / `albumQueueCount`）は全件数を返却する（再生状態・キュー・ウィンドウ状態に対する副作用なし）。
- **エラーケース**:
  - `limit < 1` または `limit > 200` → `INVALID_PARAMETER`（`details: { parameter: "limit", min: 1, max: 200 }`）
  - WPF 本体未起動（パイプ接続不可）→ `WPF_APP_NOT_RUNNING`（`launch_app` ツールでの事前起動案内付き）
  - IPC 応答タイムアウト・切断・必須フィールド欠損（`userQueueCount` / `albumQueueCount` / `userQueue` / `albumQueue` 欠損または負数）→ `IPC_CONNECTION_FAILED`
  - 期限超過（`deadlineUtc`）またはキャンセル要求 → `OPERATION_CANCELLED`
  - その他の未捕捉例外 → `INTERNAL_ERROR`（内部診断非露出、詳細は `ILogger` へ記録）

### 5.13 再生キュー追加ツール仕様（Phase 2 #334 実装）

`PlaybackTools`（`AudioEffector.McpServer/Tools/PlaybackTools.cs`）に、起動中の Audio Effector（WPF 本体）の再生キューへ楽曲またはアルバムを追加するツール **`enqueue_tracks`** を実装します。IPC 通信は `IPlaybackControlGateway.EnqueueTracksAsync` / `IpcPlaybackControlGateway` へ委譲し、WPF 側の `PlaybackIpcCommandHandler` が `IUiDispatcher.Invoke` 経由で UI スレッド上の `IAudioService.EnqueueTracks(tracks, playNext)` を実行します。

#### 入力パラメータ

| パラメータ名 | 型 | 必須 | 既定値 | 制約・説明 |
| :--- | :--- | :---: | :---: | :--- |
| `trackIds` | `string[]` | 任意（※） | `null` | キューへ追加するトラック ID（GUID 文字列）の一覧。空要素や不正 GUID は `INVALID_PARAMETER`。 |
| `filePaths` | `string[]` | 任意（※） | `null` | キューへ追加する音声ファイルの絶対パス一覧。空要素や相対パスは `INVALID_PARAMETER`。 |
| `albumId` | `string` | 任意（※） | `null` | アルバム単位でキューへ追加する場合の決定論的 `AlbumId`（GUID 文字列）。不正 GUID は `INVALID_PARAMETER`。 |
| `position` | `string` | 任意 | `"last"` | `"next"`（次に再生、`playNext: true`）または `"last"`（キュー末尾に追加、`playNext: false`）。大文字・小文字区別なし。左記以外は `INVALID_PARAMETER`。 |

※ `trackIds`・`filePaths`・`albumId` の少なくとも 1 つを 1 件以上指定する必要があります（すべて未指定または空配列の場合は `INVALID_PARAMETER`）。複数種別が同時に指定された場合は `trackIds` → `filePaths` → `albumId` の順に解決して結合します。

#### 出力（`data`）JSON スキーマ（`EnqueueTracksResponse`）

```json
{
  "position": "next",
  "addedCount": 2,
  "userQueueCount": 3,
  "albumQueueCount": 1,
  "addedTracks": [
    {
      "id": "11111111-2222-3333-4444-555555555555",
      "title": "Blue Note Morning",
      "artist": "Miles Trio",
      "album": "Midnight Sessions",
      "durationSeconds": 225.5,
      "durationString": "03:45",
      "filePath": "C:\\Music\\Jazz\\BlueNote.flac"
    },
    {
      "id": "22222222-3333-4444-5555-666666666666",
      "title": "Autumn Leaves",
      "artist": "Miles Trio",
      "album": "Standards",
      "durationSeconds": 240.0,
      "durationString": "04:00",
      "filePath": "C:\\Music\\Jazz\\AutumnLeaves.flac"
    }
  ]
}
```

#### Named Pipe IPC プロトコル拡張および WPF 側実装詳細

- **IPC コマンド定数（`AppIpcServer`）**: `COMMAND_ENQUEUE_TRACKS`（`"enqueue_tracks"`）。
- **IPC メッセージ拡張（`AppIpcMessages`）**:
  - `AppIpcRequest` に任意パラメータ `TrackIds`（`IReadOnlyList<string>?`）・`FilePaths`（`IReadOnlyList<string>?`）・`PlayNext`（`bool?`）を追加（`AlbumId` は既存フィールドを再利用、`WhenWritingNull` 互換）。
  - `AppIpcResponse` に `Position`（`string?`）・`AddedCount`（`int?`）・`AddedTracks`（`IReadOnlyList<AppIpcTrackInfo>?`）および `AppIpcResponse.SuccessEnqueueTracks(...)` を追加（`UserQueueCount` / `AlbumQueueCount` は既存フィールドを再利用）。
- **カスタムデータディレクトリ（`--data-dir`）対応（`IpcPlaybackControlGateway`）**:
  - `IDataDirectoryProvider.IsCustomDirectory == true` の場合、MCP 側の `ITrackRepository` / `LibraryApplicationService` で `trackIds` および `albumId` を音声ファイル絶対パス一覧（`filePaths`）へ事前解決してから WPF 側へ送信し、応答の `addedTracks` にローカル側の `TrackId` を復元します。
- **対象解決と UI スレッドディスパッチ（`PlaybackIpcCommandHandler`）**:
  - 入口および各解決ステップで `DeadlineUtc`・`CancellationToken` チェックを実施する。
  - `trackIds` は `ITrackRepository.GetByIdAsync`、`filePaths` は `LibraryApplicationService.GetTrackByPathAsync`、`albumId` は `LibraryApplicationService.GetAlbumByIdAsync`（収録曲を `TrackNumber` → `Title` → `Id` 昇順で決定論ソート）で解決し、ファイル存在確認を行う。
  - `IUiDispatcher.Invoke` 上で期限超過・キャンセルを再確認したうえで `IAudioService.EnqueueTracks(resolvedTracks, playNext)` を実行する。現在再生中の楽曲およびウィンドウ状態（通常メイン画面／ミニプレイヤー）は中断・変更せず、`PlaylistChanged` により再生キュースライドパネル・再生キューダイアログ等の WPF 画面をリアルタイム同期する。
- **エラーケース**:
  - 対象未指定・空配列・不正 GUID・相対パス・不正 `position` → `INVALID_PARAMETER`
  - 指定された `trackId` または `albumId` がライブラリに存在しない → `NOT_FOUND`
  - 対象の音声ファイルがディスク上に存在しない、またはアルバム内に再生可能ファイルが 0 件 → `FILE_NOT_FOUND`
  - WPF 本体未起動（パイプ接続不可）→ `WPF_APP_NOT_RUNNING`（`launch_app` ツールでの事前起動案内付き）
  - IPC 応答タイムアウト・切断・必須フィールド欠損（`position` / `addedCount` / `userQueueCount` / `albumQueueCount` / `addedTracks` 不正または欠損）→ `IPC_CONNECTION_FAILED`
  - 期限超過（`deadlineUtc`）またはキャンセル要求 → `OPERATION_CANCELLED`
  - その他の未捕捉例外 → `INTERNAL_ERROR`（内部診断非露出、詳細は `ILogger` へ記録）

### 5.14 プレイリスト自動作成ツール仕様（Phase 2 #335 実装）

`PlaylistTools`（`AudioEffector.McpServer/Tools/PlaylistTools.cs`）に、指定したプレイリスト名および任意の初期トラック一覧（`trackIds` / `filePaths`）から新しいユーザープレイリストを作成・永続化する **`create_playlist`** ツールを実装します。業務ロジックは `PlaylistApplicationService.CreatePlaylistAsync` へ集約し、Audio Effector（WPF 本体）が未起動の状態でも `JsonPlaylistRepository` のプロセス間ファイルロック・原子的書き込み基盤（#309）経由で安全に永続化します（#837 で旧 `CreatePlaylistWithTracksAsync` 等を統合）。

#### 入力パラメータ

| パラメータ名 | 型 | 必須 | 既定値 | 制約・説明 |
| :--- | :--- | :---: | :---: | :--- |
| `name` | `string` | 必須 | — | 作成するプレイリスト名（前後空白トリム、1〜200 文字）。空・空白のみ、または 200 文字超過は `INVALID_PARAMETER` エラー。同名プレイリストは WPF 本体仕様に合わせ許可し、`PlaylistId`（GUID）で一意に識別する。 |
| `trackIds` | `string[]?` | 任意 | `null` | 初期登録するトラック ID（GUID 文字列）の一覧（`search_tracks` の結果をそのまま指定可能）。空要素・不正 GUID・`Guid.Empty` は `INVALID_PARAMETER` エラー。 |
| `filePaths` | `string[]?` | 任意 | `null` | 初期登録する音声ファイルの絶対パス一覧。空要素・相対パスは `INVALID_PARAMETER` エラー。`trackIds` と併用時は `trackIds` → `filePaths` の順に解決して結合する。 |

#### 出力（`data`）JSON スキーマ（`CreatePlaylistResponse`）

```json
{
  "playlist": {
    "id": "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee",
    "name": "Night Drive Jazz",
    "trackCount": 2,
    "createdAt": "2026-11-27T00:30:00Z",
    "updatedAt": "2026-11-27T00:30:00Z",
    "tracks": [
      {
        "id": "11111111-2222-3333-4444-555555555555",
        "title": "Blue Note Morning",
        "artist": "Miles Trio",
        "album": "Midnight Sessions",
        "durationSeconds": 225.5,
        "durationString": "03:45",
        "trackNumber": 3,
        "year": 2024,
        "genre": "Jazz",
        "format": "FLAC",
        "bitrate": 1411,
        "sampleRate": 96000,
        "bitsPerSample": 24,
        "isFavorite": true,
        "filePath": "C:\\Music\\Jazz\\BlueNote.flac"
      }
    ]
  },
  "addedCount": 2,
  "skippedItems": []
}
```

#### 実装詳細・整合性・エラーケース

- **厳格なトラック解決と不完全データ防止**:
  - `trackIds` / `filePaths` が 1 件以上指定された場合、`ITrackRepository.GetAllAsync` で最新ライブラリを取得し、`IFavoriteRepository` が登録されている場合は `LibraryTrackStateHelper.ApplyFavorites`（`TrackId` 一致）で `IsFavorite` を最新化する。
  - 指定された `trackId` または `filePath`（大文字・小文字区別なし一致）が 1 件でもライブラリに存在しない場合は `KeyNotFoundException`（MCP 応答 `NOT_FOUND`）で即座に失敗させ、`IPlaylistRepository.SaveAsync` を実行しない（不完全なプレイリストの残留を防止）。
- **重複指定の扱い**:
  - 同一トラックが `trackIds` 内・`filePaths` 内・または双方を跨いで重複指定された場合は、初出の順序を維持して 1 回のみ収録し、重複した識別子を `skippedItems` に記録する。
- **永続化と WPF 互換性**:
  - 構築する `UserPlaylist` には解決済み `TrackIds` を順序通りに格納し、`IPlaylistRepository.SaveAsync`（`JsonPlaylistRepository` の `.lock` 排他＋原子的書き込み）で 1 回で永続化する。保存後に `PlaylistUpdatedEvent` を発行する。
  - `trackIds` / `filePaths` ともに未指定（空プレイリスト作成）の場合は `ITrackRepository` へアクセスせず直接保存する。
- **エラーケース**:
  - `name` 空・空白・200 文字超過、`trackIds` 不正 GUID / 空 GUID、`filePaths` 空文字 / 相対パス → `INVALID_PARAMETER`
  - 指定された `trackId` / `filePath` がライブラリに未登録 → `NOT_FOUND`（内部ファイルパス非露出）
  - `FileLockTimeoutException` → `CONFLICT_LOCK_TIMEOUT`
  - `OperationCanceledException` → `OPERATION_CANCELLED`
  - その他の未捕捉例外 → `INTERNAL_ERROR`（内部詳細非露出、詳細は `ILogger` へ記録）

### 5.15 プレイリスト自動編集ツール仕様（Phase 2 #336 実装）

`PlaylistTools`（`AudioEffector.McpServer/Tools/PlaylistTools.cs`）に、既存ユーザープレイリストの楽曲追加・削除・曲順並び替え・名称変更を行う 4 ツールを実装します。業務ロジックは `PlaylistApplicationService`（`AddTracksAsync`, `RemoveTracksAsync`, `ReorderTrackAsync`, `RenamePlaylistAsync`）へ集約し、すべて `IPlaylistRepository.UpdateAsync`（`JsonPlaylistRepository` の `.lock` 排他＋原子的書き込み基盤）経由で永続化し、変更発生時のみ `PlaylistUpdatedEvent` を発行します。Audio Effector（WPF 本体）が未起動の状態でも利用可能です（#837 で旧 `ReorderPlaylistTrackAsync` を `ReorderTrackAsync` へ統合）。

#### 5.15.1 各ツールの入力パラメータ

1. **`add_tracks_to_playlist`**（`operation: "add_tracks"`）

| パラメータ名 | 型 | 必須 | 既定値 | 制約・説明 |
| :--- | :--- | :---: | :---: | :--- |
| `playlistId` | `string` | 必須 | — | 編集対象プレイリストの GUID。不正・空 GUID は `INVALID_PARAMETER`、未存在は `NOT_FOUND`。 |
| `trackIds` | `string[]?` | 条件付き必須 | `null` | 追加するトラック ID（GUID 文字列）一覧。`filePaths` とどちらか 1 件以上必須。不正・空 GUID は `INVALID_PARAMETER`。 |
| `filePaths` | `string[]?` | 条件付き必須 | `null` | 追加する音声ファイルの絶対パス一覧。空文字・相対パスは `INVALID_PARAMETER`。`trackIds` と併用時は `trackIds` → `filePaths` 順で解決。 |

2. **`remove_tracks_from_playlist`**（`operation: "remove_tracks"`）

| パラメータ名 | 型 | 必須 | 既定値 | 制約・説明 |
| :--- | :--- | :---: | :---: | :--- |
| `playlistId` | `string` | 必須 | — | 編集対象プレイリストの GUID。不正・空 GUID は `INVALID_PARAMETER`、未存在は `NOT_FOUND`。 |
| `indices` | `int[]?` | 条件付き必須 | `null` | 削除する 0 始まりインデックス一覧。`trackIds` とどちらか 1 件以上必須。負数・収録範囲外は `INVALID_PARAMETER`（複数指定時は降順処理でインデックスずれを防止）。 |
| `trackIds` | `string[]?` | 条件付き必須 | `null` | 削除するトラック ID（GUID 文字列）一覧。不正・空 GUID は `INVALID_PARAMETER`。プレイリスト内に未収録の ID は `skippedItems` へ記録。 |

3. **`reorder_playlist_track`**（`operation: "reorder_track"`）

| パラメータ名 | 型 | 必須 | 既定値 | 制約・説明 |
| :--- | :--- | :---: | :---: | :--- |
| `playlistId` | `string` | 必須 | — | 編集対象プレイリストの GUID。不正・空 GUID は `INVALID_PARAMETER`、未存在は `NOT_FOUND`。 |
| `fromIndex` | `int` | 必須 | — | 移動元の 0 始まりインデックス。負数・収録範囲外は `INVALID_PARAMETER`。 |
| `toIndex` | `int` | 必須 | — | 移動先の 0 始まりインデックス。負数・収録範囲外は `INVALID_PARAMETER`。`fromIndex == toIndex` の場合は変更なし（`changedCount: 0`）。 |

4. **`rename_playlist`**（`operation: "rename"`）

| パラメータ名 | 型 | 必須 | 既定値 | 制約・説明 |
| :--- | :--- | :---: | :---: | :--- |
| `playlistId` | `string` | 必須 | — | 編集対象プレイリストの GUID。不正・空 GUID は `INVALID_PARAMETER`、未存在は `NOT_FOUND`。 |
| `newName` | `string` | 必須 | — | 新しいプレイリスト名（前後空白トリム、1〜200 文字）。空・空白・200 文字超過は `INVALID_PARAMETER`。 |

#### 5.15.2 出力（`data`）JSON スキーマ（`UpdatePlaylistResponse`）

```json
{
  "operation": "add_tracks",
  "playlist": {
    "id": "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee",
    "name": "Night Drive Jazz",
    "trackCount": 3,
    "createdAt": "2026-11-27T00:30:00Z",
    "updatedAt": "2026-11-27T00:45:00Z",
    "tracks": [
      {
        "id": "11111111-2222-3333-4444-555555555555",
        "title": "Blue Note Morning",
        "artist": "Miles Trio",
        "album": "Midnight Sessions",
        "durationSeconds": 225.5,
        "durationString": "03:45",
        "trackNumber": 3,
        "year": 2024,
        "genre": "Jazz",
        "format": "FLAC",
        "bitrate": 1411,
        "sampleRate": 96000,
        "bitsPerSample": 24,
        "isFavorite": true,
        "filePath": "C:\\Music\\Jazz\\BlueNote.flac"
      }
    ]
  },
  "changedCount": 2,
  "skippedItems": []
}
```

#### 5.15.3 整合性・エラーケース

- **`TrackIds` 正本による順序整合性維持**: 追加・削除・並び替えのすべてで `UserPlaylist.TrackIds`（`IReadOnlyList<TrackId>`）の順序整合性と重複防止を維持して安全に編集・永続化を行う（#809）。
- **厳格な事前検証**:
  - `add_tracks_to_playlist`: 追加対象の `trackId` / `filePath` が 1 件でもライブラリ未登録の場合は `KeyNotFoundException`（`NOT_FOUND`）で即座に失敗させ、プレイリストを変更しない。既存収録曲との重複・入力内重複は `skippedItems` へ記録して重複登録を防ぐ。
  - `remove_tracks_from_playlist`: 指定 `indices` のいずれかが範囲外の場合は `ArgumentOutOfRangeException`（`INVALID_PARAMETER`）で即座に失敗させ、一部のみ削除された不整合状態を作らない。
- **エラーコード一覧**:
  - 不正・空 GUID、必須対象未指定、空・相対パス、負数／範囲外インデックス、`newName` 空・200 文字超過 → `INVALID_PARAMETER`
  - 対象プレイリスト未存在、または `add_tracks_to_playlist` の追加対象トラック未登録 → `NOT_FOUND`
  - `FileLockTimeoutException` → `CONFLICT_LOCK_TIMEOUT`
  - `OperationCanceledException` → `OPERATION_CANCELLED`
  - その他の未捕捉例外 → `INTERNAL_ERROR`（内部詳細非露出、詳細は `ILogger` へ記録）

### 5.16 プレイリスト削除ツール仕様（Phase 2 #337 実装）

`PlaylistTools`（`AudioEffector.McpServer/Tools/PlaylistTools.cs`）に、指定したユーザープレイリストを安全に削除・永続化する **`delete_playlist`** ツールを実装します。業務ロジックは `PlaylistApplicationService.DeletePlaylistAsync(PlaylistId, CancellationToken)` へ集約し、Audio Effector（WPF 本体）が未起動の状態でも `IPlaylistRepository.DeleteAndReturnAsync`（`JsonPlaylistRepository` の単一 `.lock` 排他区間内での最新読み込み・存在確認＆削除・原子的書き込み）経由で TOCTOU 競合なく安全に削除し、実際に削除された場合のみ `PlaylistUpdatedEvent` を発行します（#837 で旧 `DeletePlaylistWithResultAsync` を統合）。

#### 入力パラメータ

| パラメータ名 | 型 | 必須 | 既定値 | 制約・説明 |
| :--- | :--- | :---: | :---: | :--- |
| `playlistId` | `string?` | 条件付き必須 | `null` | 削除対象プレイリストの ID（GUID 文字列）。`playlistName` 未指定時は必須。両方指定時は `playlistId` を優先する。不正 GUID・空 GUID は `INVALID_PARAMETER` エラー。 |
| `playlistName` | `string?` | 条件付き必須 | `null` | 削除対象プレイリスト名（`playlistId` 未指定時の指定手段、前後空白トリム、大文字・小文字区別なし完全一致）。同名のプレイリストが複数存在する場合は誤削除防止のため削除を実行せず `INVALID_PARAMETER` エラーを返す。 |

#### 出力（`data`）JSON スキーマ（`DeletePlaylistResponse`）

```json
{
  "deleted": true,
  "deletedPlaylistId": "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee",
  "deletedPlaylistName": "Night Drive Jazz",
  "deletedTrackCount": 3
}
```

#### 誤削除防止ルール・整合性・エラーケース

- **破壊的操作の明示**: ツールの `[Description]` に破壊的操作で取り消せない旨、および事前に `search_playlists` で対象 ID を確認し `playlistId` を指定することを推奨する旨を明記する。
- **`playlistId` 優先とフォールバック禁止**: `playlistId` が指定された場合は `playlistName` を無視し、`playlistId` が不正 GUID であっても `playlistName` へフォールバックせず即座に `INVALID_PARAMETER` を返す。
- **同名複数一致時の曖昧削除禁止**: `playlistName` のみ指定時に大文字・小文字区別なし完全一致で 2 件以上ヒットした場合は削除を実行せず、`INVALID_PARAMETER`（`details: { parameter: "playlistName", matchCount: <件数> }` および `playlistId` 指定を促すメッセージ）を返す。
- **エラーコード一覧**:
  - `playlistId` / `playlistName` 両方未指定、不正 GUID / 空 GUID、または `playlistName` 同名複数一致 → `INVALID_PARAMETER`
  - 対象プレイリストが存在しない → `NOT_FOUND`
  - `FileLockTimeoutException` → `CONFLICT_LOCK_TIMEOUT`
  - `OperationCanceledException` → `OPERATION_CANCELLED`
  - その他の未捕捉例外 → `INTERNAL_ERROR`（内部詳細非露出、詳細は `ILogger` へ記録）

### 5.17 イコライザー・プリセット制御ツール仕様（Phase 2 #637 実装）

`EqualizerTools`（`AudioEffector.McpServer/Tools/EqualizerTools.cs`）に、10 バンドイコライザーおよびカスタムプリセットを制御する 6 ツールを実装します。

- **永続化系（WPF 未起動でも利用可能）**: `list_equalizer_presets`, `save_equalizer_preset`, `delete_equalizer_preset` は `EqualizerApplicationService`（`GetPresetsAsync`, `SaveCustomPresetAsync`, `DeleteCustomPresetAsync`）を直接呼び出し、`JsonFileLockHelper` によるプロセス間ファイルロック・原子的書き込み付きで `presets.json` を参照・更新します。
- **リアルタイム制御系（WPF 起動必須・Named Pipe IPC 経由）**: `get_equalizer_state`, `apply_equalizer_preset`, `set_equalizer_bands` は `IPlaybackControlGateway` / `IpcPlaybackControlGateway` 経由で WPF 本体側の `AppIpcServer` / `PlaybackIpcCommandHandler` へ送信し、`IUiDispatcher.Invoke` 経由で `EqualizerApplicationService` を操作してオーディオ出力およびイコライザー画面（`EqualizerPresetChangedEvent` / `EqualizerParametersChangedEvent` 経由で 10 バンド・カーブ・バイパス・プリアンプ・リミッター・カスタムプリセット一覧／選択状態）とリアルタイム同期します（現在の再生・ウィンドウ状態は中断・変更しません）。

#### 5.17.1 Named Pipe IPC コマンド拡張

| IPC コマンド定数（`AppIpcServer`） | `AppIpcRequest` 任意フィールド | `AppIpcResponse` 返却フィールド |
| :--- | :--- | :--- |
| `COMMAND_GET_EQUALIZER_STATE` (`"get_equalizer_state"`) | `deadlineUtc` | `equalizerPresetName`, `isEqualizerCustom`, `isEqualizerEnabled`, `equalizerPreampDb`, `isEqualizerLimiterEnabled`, `equalizerBands` (`AppIpcEqualizerBandInfo[]`) |
| `COMMAND_APPLY_EQUALIZER_PRESET` (`"apply_equalizer_preset"`) | `presetName`, `deadlineUtc` | 同上（適用後の最新状態スナップショット） |
| `COMMAND_SET_EQUALIZER_BANDS` (`"set_equalizer_bands"`) | `bandGains`, `bandIndex`, `bandGainDb`, `isEqualizerEnabled`, `preampDb`, `isLimiterEnabled`, `deadlineUtc` | 同上（適用後の最新状態スナップショット） |

#### 5.17.2 各ツールの入力パラメータ

1. **`list_equalizer_presets`**: パラメータなし（組み込み 9 種＋カスタムプリセット一覧を返却）。
2. **`get_equalizer_state`**: パラメータなし（起動中 WPF 本体の現在イコライザー状態を取得）。
3. **`apply_equalizer_preset`**:
   - `presetName`（`string`、必須）: 適用対象プリセット名（前後空白トリム、大文字・小文字区別なし完全一致）。未存在時は `NOT_FOUND`。
4. **`set_equalizer_bands`**:
   - `bandGains`（`float[]?`、任意）: 全 10 バンドのゲイン値配列（`-12.0`〜`+12.0` dB、31.25Hz〜16kHz 順）。`bandIndex`/`bandGainDb` と同時指定不可。
   - `bandIndex`（`int?`、任意）: 単一バンド調整時のインデックス（`0`〜`9`）。`bandGainDb` と必ずセット指定。
   - `bandGainDb`（`float?`、任意）: 単一バンド調整時のゲイン値（`-12.0`〜`+12.0` dB）。`bandIndex` と必ずセット指定。
   - `enabled`（`bool?`、任意）: イコライザー有効（`true`）／バイパス（`false`）。
   - `preampDb`（`float?`、任意）: プリアンプゲイン（`-12.0`〜`+12.0` dB）。バンド適用後に設定することで AutoGain による上書きを防止。
   - `limiterEnabled`（`bool?`、任意）: ソフトリミッター有効／無効。
   - ※ 上記いずれか 1 つ以上必須。
5. **`save_equalizer_preset`**:
   - `name`（`string`、必須）: カスタムプリセット名（前後空白トリム、1〜100 文字）。組み込みプリセットと同名（大文字・小文字区別なし）は保護のため `INVALID_PARAMETER` で拒否。既存カスタムプリセットと同名の場合は上書き更新（`overwritten: true`）。
   - `bandGains`（`float[]`、必須）: 要素数 10、各値 `-12.0`〜`+12.0` dB の有限浮動小数点配列。
6. **`delete_equalizer_preset`**:
   - `name`（`string`、必須）: 削除対象のカスタムプリセット名（前後空白トリム、大文字・小文字区別なし完全一致）。組み込みプリセット指定時は `INVALID_PARAMETER`、未存在時は `NOT_FOUND`。

#### 5.17.3 出力（`data`）JSON スキーマ例

- **`EqualizerStateResponse`**（`get_equalizer_state` / `apply_equalizer_preset` / `set_equalizer_bands`）:
```json
{
  "presetName": "Jazz",
  "isCustom": false,
  "isEnabled": true,
  "preampDb": -2.0,
  "isLimiterEnabled": true,
  "bands": [
    { "index": 0, "frequencyHz": 31.25, "gainDb": 3.0 },
    { "index": 1, "frequencyHz": 62.5, "gainDb": 2.0 }
  ]
}
```

- **`ListEqualizerPresetsResponse`**（`list_equalizer_presets`）: `totalCount`, `builtInCount`, `customCount`, `presets`（`name`, `isCustom`, `bands`）。
- **`SaveEqualizerPresetResponse`**（`save_equalizer_preset`）: `overwritten`, `preset`（`name`, `isCustom`, `bands`）。
- **`DeleteEqualizerPresetResponse`**（`delete_equalizer_preset`）: `deleted`, `deletedPresetName`。

#### 5.17.4 エラーケース

- 空プリセット名・100 文字超過・要素数 10 以外の `bandGains`・範囲外または非有限値のゲイン／プリアンプ・`bandIndex` 範囲外・`bandIndex`/`bandGainDb` 片側指定・`bandGains` と `bandIndex` 同時指定・全パラメータ未指定・組み込みプリセットの上書き／削除試行 → `INVALID_PARAMETER`
- 存在しないプリセット名の適用または削除 → `NOT_FOUND`
- リアルタイム制御系実行時の WPF 本体未起動 → `WPF_APP_NOT_RUNNING`（`launch_app` 案内付き）
- IPC 応答タイムアウト・切断・必須フィールド欠損 → `IPC_CONNECTION_FAILED`
- `FileLockTimeoutException` → `CONFLICT_LOCK_TIMEOUT`
- 期限超過（`deadlineUtc`）またはキャンセル要求 → `OPERATION_CANCELLED`
- その他の未捕捉例外 → `INTERNAL_ERROR`（内部診断非露出、詳細は `ILogger` へ記録）

### 5.18 音量変更・ミュート切替・再生位置シークツール仕様（Phase 2 #638 実装）

`PlaybackTools`（`AudioEffector.McpServer/Tools/PlaybackTools.cs`）に、起動中の Audio Effector（WPF 本体）の音量変更（**`set_volume`**）、ミュート切替（**`toggle_mute`**）、再生位置シーク（**`seek_playback`**）を行う 3 ツールを実装します。IPC 通信は `IPlaybackControlGateway` / `IpcPlaybackControlGateway` へ委譲し、WPF 側の `PlaybackIpcCommandHandler` が `IUiDispatcher.Invoke` 経由で UI スレッド上の `IAudioService` を操作します（起動済みウィンドウ状態は変更しません）。

#### 5.18.1 ミュート状態管理および WPF 画面との双方向リアルタイム同期

- `IAudioService`（`AudioEffector.Application`）および `AudioService`（`AudioEffector.Infrastructure`）へ `IsMuted` プロパティ、`MutedChanged` イベント、`PositionChanged` イベント、`SetMuted(bool)`・`ToggleMute()` を追加し、ミュート状態とミュート前音量（`_preMuteVolume`）の単一情報源を `AudioService` 側へ整理します。
- `AudioService.Volume` へ `0` より大きい音量が設定された場合は自動的にミュートを解除し、`VolumeChanged` および `MutedChanged(false)` を発火します。
- `AudioService.SeekTo(double percentage)` はシーク完了後に `PositionChanged(targetTime)` を発火します。
- `PlayerControlViewModel` は `VolumeChanged` / `MutedChanged` / `PositionChanged` を購読して UI プロパティ（`Volume`, `VolumePercent`, `IsMuted`, `Progress`, `CurrentTimeDisplay`, `TotalTimeDisplay`）へ即時同期します。イベントハンドラ内では対象フィールドと差分がある場合のみ更新し、シーク同期時は `_isUpdatingProgressInternally = true` で囲むことで再入・無限ループを防止します。

#### 5.18.2 Named Pipe IPC コマンド拡張

| IPC コマンド定数（`AppIpcServer`） | `AppIpcRequest` 任意フィールド | `AppIpcResponse` 返却フィールド |
| :--- | :--- | :--- |
| `COMMAND_SET_VOLUME` (`"set_volume"`) | `volume`, `volumeDelta`, `deadlineUtc` | `volume`, `isMuted`, `previousVolume` |
| `COMMAND_TOGGLE_MUTE` (`"toggle_mute"`) | `muted`, `deadlineUtc` | `volume`, `isMuted`, `previousVolume` |
| `COMMAND_SEEK_PLAYBACK` (`"seek_playback"`) | `positionSeconds`, `percentage`, `offsetSeconds`, `deadlineUtc` | `playbackState`, `track`, `positionSeconds`, `positionString`, `durationSeconds`, `durationString`, `percentage` |

#### 5.18.3 各ツールの入力パラメータ

1. **`set_volume`**:
   - `volume`（`float?`、任意）: 絶対音量値（`0.0`〜`1.0`）。`delta` と同時指定不可。
   - `delta`（`float?`、任意）: 現在音量からの相対増減値（`-1.0`〜`+1.0`、結果は `0.0`〜`1.0` にクランプ）。`volume` と同時指定不可。
   - ※ 両方未指定・両方同時指定・範囲外・非有限値は `INVALID_PARAMETER`。
2. **`toggle_mute`**:
   - `muted`（`bool?`、任意）: `true` でミュート、`false` でミュート解除（冪等）、省略時は現在状態を反転。解除時はミュート前の音量を復元。
3. **`seek_playback`**:
   - `positionSeconds`（`double?`、任意）: シーク先秒数（`0.0` 以上の有限値、曲長超過時は末尾へクランプ）。
   - `percentage`（`double?`、任意）: シーク先割合（`0.0`〜`1.0` の有限値）。
   - `offsetSeconds`（`double?`、任意）: 現在位置からの相対秒数（正負の有限値、結果は `0`〜曲長へクランプ）。
   - ※ 上記 3 パラメータのうち **ちょうど 1 つ** を指定（0 個・2 個以上・範囲外・非有限値は `INVALID_PARAMETER`）。

#### 5.18.4 出力（`data`）JSON スキーマ例

- **`VolumeActionResponse`**（`set_volume` / `toggle_mute`）:
```json
{
  "action": "set_volume",
  "volume": 0.3,
  "isMuted": false,
  "previousVolume": 0.75
}
```

- **`SeekPlaybackResponse`**（`seek_playback`）:
```json
{
  "positionSeconds": 80.0,
  "positionString": "01:20",
  "durationSeconds": 225.5,
  "durationString": "03:45",
  "percentage": 0.3548,
  "playbackState": "playing",
  "track": {
    "id": "11111111-2222-3333-4444-555555555555",
    "title": "Blue Note Morning",
    "artist": "Miles Trio",
    "album": "Midnight Sessions",
    "durationSeconds": 225.5,
    "durationString": "03:45",
    "filePath": "C:\\Music\\Jazz\\BlueNote.flac"
  }
}
```

#### 5.18.5 エラーケース

- パラメータ未指定・排他パラメータ同時指定・範囲外／非有限値 → `INVALID_PARAMETER`
- 停止中（再生中・一時停止中のアクティブトラックなし）または総再生時間 0 秒時の `seek_playback` → `NOT_FOUND`（`details: { reason: "NO_ACTIVE_TRACK" }`）
- WPF 本体未起動（パイプ接続不可）→ `WPF_APP_NOT_RUNNING`（`launch_app` 案内付き）
- IPC 応答タイムアウト・切断・必須フィールド欠損 → `IPC_CONNECTION_FAILED`
- 期限超過（`deadlineUtc`）またはキャンセル要求 → `OPERATION_CANCELLED`
- その他の未捕捉例外 → `INTERNAL_ERROR`（内部診断非露出、詳細は `ILogger` へ記録）

### 5.19 スマートタグ管理・スマートミックス生成ツール仕様（Phase 2 #639 実装）

`SmartTagTools`（`AudioEffector.McpServer/Tools/SmartTagTools.cs`）および `SmartTagDtos`（`AudioEffector.McpServer/Dtos/SmartTagDtos.cs`）に、カスタムスマートタグの参照・一括更新およびスマートミックス生成を行う 5 ツールを実装します。

- **既存業務ロジックの再利用と WPF 未起動時動作**:
  - `SmartTagsApplicationService`（`GetTagsForTrack`, `AddTagToTracks`, `RemoveTagFromTracks`, `GetTagCloud`, `FilterTracks`, `GenerateShuffledMix`）、`TagName.Normalize`、および `SmartTagsMixHelper.BuildSmartMixPlaylistName` に加え `ITrackRepository` / `PlaylistApplicationService` を直接利用し、業務ロジックを重複実装しません。
  - タグ永続化は `JsonTagRepository`（`IDataDirectoryProvider` による動的パス解決、`IJsonFileLockHelper` によるプロセス間ファイルロック・原子的書き込み、`FileMetadataSnapshot` による外部更新鮮度検知・自動再読込）を経由するため、Audio Effector（WPF 本体）が未起動の状態でも安全に読み書きできます。

#### 5.19.1 各ツールの入力パラメータ

1. **`list_tags`**:
   - `limit`（`int?`、任意）: 返却する最大タグ件数（`1`〜`200`、省略時は全件返却）。範囲外は `INVALID_PARAMETER`。
2. **`get_track_tags`**:
   - `trackId`（`string?`、条件付き必須）: 対象楽曲の GUID（`filePath` 未指定時は必須。両方指定時は `trackId` 優先、フォールバック禁止）。不正・空 GUID は `INVALID_PARAMETER`、未存在は `NOT_FOUND`。
   - `filePath`（`string?`、条件付き必須）: 対象楽曲の音声ファイル絶対パス（`trackId` 未指定時は必須）。相対パスは `INVALID_PARAMETER`、未存在は `NOT_FOUND`。
3. **`add_tags_to_tracks`** / **`remove_tags_from_tracks`**:
   - `tags`（`string[]`、必須）: 追加／削除するスマートタグ名一覧（1 件以上、前後空白および先頭 `#` / `＃` を自動正規化、入力内重複は非区別で排除）。空配列または正規化後に空となる不正タグ（空白のみ・`#` のみ等）を含む場合は `INVALID_PARAMETER`。
   - `trackIds`（`string[]?`、条件付き必須）: 対象トラック GUID 一覧（`filePaths` 未指定時は必須）。不正・空 GUID は `INVALID_PARAMETER`。
   - `filePaths`（`string[]?`、条件付き必須）: 対象音声ファイル絶対パス一覧（`trackIds` 未指定時は必須）。空・相対パスは `INVALID_PARAMETER`。
   - ※ 指定された `trackIds` / `filePaths` のうち 1 件でもライブラリに存在しない場合は、部分更新を行わず即座に `NOT_FOUND` を返す。
4. **`generate_smart_mix`**:
   - `includeTags`（`string[]`、必須）: 抽出対象スマートタグ一覧（1 件以上）。空配列・不正タグは `INVALID_PARAMETER`。
   - `excludeTags`（`string[]?`、任意）: 除外スマートタグ一覧（いずれか 1 つでも付与されている楽曲を結果から除外）。不正タグを含む場合は `INVALID_PARAMETER`。
   - `matchMode`（`string`、任意、既定 `"all"`）: `"all"`（AND）または `"any"`（OR、大文字・小文字非区別）。それ以外は `INVALID_PARAMETER`。
   - `maxTracks`（`int`、任意、既定 `30`）: 返却・保存する最大楽曲数（`1`〜`200`）。範囲外は `INVALID_PARAMETER`。
   - `saveAsPlaylist`（`bool`、任意、既定 `false`）: `true` の場合、抽出楽曲（1 件以上のとき）を `PlaylistApplicationService.CreatePlaylistAsync` 経由でユーザープレイリストとして永続化する（一致 0 件時は保存せず `savedAsPlaylist: false` で正常応答）。
   - `playlistName`（`string?`、任意）: `saveAsPlaylist: true` 時の保存プレイリスト名（省略時は `SmartTagsMixHelper.BuildSmartMixPlaylistName` で自動生成、最大 200 文字超過時は切り詰め）。明示指定時に空白のみまたは 200 文字超過の場合は `INVALID_PARAMETER`。

#### 5.19.2 出力（`data`）JSON スキーマ例

- **`ListTagsResponse`**（`list_tags`）:
```json
{
  "totalTagCount": 12,
  "count": 2,
  "tags": [
    { "tagName": "Chill", "trackCount": 18 },
    { "tagName": "夜作業", "trackCount": 9 }
  ]
}
```

- **`GetTrackTagsResponse`**（`get_track_tags`）: `trackId`, `title`, `artist`, `filePath`, `tagCount`, `tags`。
- **`UpdateTrackTagsResponse`**（`add_tags_to_tracks` / `remove_tags_from_tracks`）: `operation`（`"add_tags"` / `"remove_tags"`）, `targetTrackCount`, `normalizedTags`, `changedCount`, `skippedCount`。
- **`GenerateSmartMixResponse`**（`generate_smart_mix`）: `matchMode`, `includeTags`, `excludeTags`, `totalMatchedCount`, `count`, `suggestedPlaylistName`, `savedAsPlaylist`, `savedPlaylistId`（保存時のみ）, `savedPlaylistName`（保存時のみ）, `tracks`（`TrackSummaryDto[]`）。

#### 5.19.3 エラーケース

- 空配列・不正タグ（空文字／空白のみ／`#` のみ）・対象未指定・不正／空 GUID・相対パス・`limit` / `maxTracks` 範囲外・不正 `matchMode`・空白のみまたは 200 文字超過の `playlistName` → `INVALID_PARAMETER`
- 対象トラックが 1 件でもライブラリに存在しない → `NOT_FOUND`
- `FileLockTimeoutException` → `CONFLICT_LOCK_TIMEOUT`
- `OperationCanceledException` → `OPERATION_CANCELLED`
- その他の未捕捉例外 → `INTERNAL_ERROR`（内部診断非露出、詳細は `ILogger` へ記録）

### 5.20 リスニング統計・ライブラリ統計ツール仕様（Phase 2 #640 実装）

`StatsTools`（`AudioEffector.McpServer/Tools/StatsTools.cs`）および `StatsDtos`（`AudioEffector.McpServer/Dtos/StatsDtos.cs`）に、リスニング統計・よく聴く曲ランキング・ライブラリ全体統計を読み取り専用で取得する 3 ツールを実装します。

- **既存業務ロジックの再利用とキャッシュ鮮度検知**:
  - `ListeningStatsApplicationService`（`GetTrackStat`, `GetTopPlayedTracks`, `GetTopPlayedTracksForAlbum`, `GetAllStatsSnapshot` → `ListeningStatsSnapshot` 返却）および `LibraryStatsApplicationService`（`GetStats(LibraryStatsQuery)`）を呼び出し、集計ロジックを重複実装しません（#870 で `ListeningStatsSnapshot` ReadModel へ追従、#893 で `LibraryStatsQuery` 単一窓口へ統合、MCP 出力 JSON スキーマ不変）。
  - 両サービスが依存する `JsonListeningStatsRepository`（および `JsonTrackRepository`）は `FileMetadataSnapshot` による外部更新鮮度検知・自動再読込と `IJsonFileLockHelper` によるプロセス間ファイルロックを実装しているため、WPF 本体側が `ListeningStats.json` を更新した直後でも MCP サーバを再起動せずに最新の統計データを参照できます。
  - Audio Effector（WPF 本体）が未起動の状態でも全 3 ツールが安全に動作し、データ 0 件時もエラーとせず空配列・0 件の正常応答を返却します。

#### 5.20.1 各ツールの入力パラメータ

1. **`get_listening_stats`**:
   - `trackId`（`string?`、任意）: 対象楽曲の GUID（`filePath` と両方指定時は `trackId` 優先、フォールバック禁止）。不正・空 GUID は `INVALID_PARAMETER`、未存在は `NOT_FOUND`。
   - `filePath`（`string?`、任意）: 対象楽曲の音声ファイル絶対パス。相対パスは `INVALID_PARAMETER`、未存在は `NOT_FOUND`。
   - ※ 両方省略時はライブラリ全体のリスニング統計サマリ（`scope: "overall"`）を返却する。
2. **`get_top_played_tracks`**:
   - `limit`（`int`、任意、既定 `20`）: 取得件数上限（`1`〜`100`）。範囲外は `INVALID_PARAMETER`。
   - `albumId`（`string?`、任意）: 絞り込み対象アルバムの決定論的 GUID。不正・空 GUID は `INVALID_PARAMETER`、未存在は `NOT_FOUND`。
3. **`get_library_stats`**:
   - `range`（`string`、任意、既定 `"all"`）: 集計期間プリセット（`all` / `7d` / `30d` / `90d` / `365d` / `this_week` / `this_month` / `this_year`、大文字・小文字非区別）。空文字や未定義値は `INVALID_PARAMETER`。

#### 5.20.2 出力（`data`）JSON スキーマ例

- **`GetListeningStatsResponse`**（`get_listening_stats`、`scope: "overall"` または `"track"`）:
```json
{
  "scope": "overall",
  "summary": {
    "totalPlayCount": 142,
    "totalListeningSeconds": 31245.5,
    "totalListeningDurationString": "8:40:45",
    "recordedTrackCount": 38,
    "playEventCount": 142,
    "lastPlayedAt": "2026-05-20T21:15:00",
    "recentTracks": [
      {
        "trackId": "11111111-2222-3333-4444-555555555555",
        "title": "Blue Note Morning",
        "artist": "Miles Trio",
        "album": "Midnight Sessions",
        "filePath": "C:\\Music\\Jazz\\BlueNote.flac",
        "playCount": 12,
        "totalListeningSeconds": 2706.0,
        "totalListeningDurationString": "45:06",
        "lastPlayedAt": "2026-05-20T21:15:00"
      }
    ]
  }
}
```

- **`GetTopPlayedTracksResponse`**（`get_top_played_tracks`）: `scope`（`"overall"` / `"album"`）, `albumId`（アルバム指定時のみ）, `albumName`（アルバム指定時のみ）, `limit`, `count`, `tracks`（`rank`, `trackId`, `title`, `artist`, `album`, `filePath`, `playCount`, `totalListeningSeconds`, `totalListeningDurationString`, `lastPlayedAt`）。
- **`GetLibraryStatsResponse`**（`get_library_stats`）:
  - `range`, `startInclusive`（全期間時省略）, `endExclusive`（全期間時省略）
  - `library`: `totalTrackCount`, `totalAlbumCount`, `totalArtistCount`, `favoriteTrackCount`, `totalDurationSeconds`, `totalDurationString`, `qualityDistribution`（`hiResTrackCount`, `losslessTrackCount`, `standardTrackCount`, `hiResRatioPercent`, `losslessOrHigherRatioPercent`）, `genreDistribution`（`genre`, `trackCount`, `ratioPercent`）, `formatDistribution`（`format`, `trackCount`, `ratioPercent`）
  - `listening`: `hasData`, `totalPlayCount`, `dailyAveragePlayCount`, `totalListeningSeconds`, `totalListeningDurationString`, `uniqueTrackCount`, `uniqueArtistCount`, `uniqueAlbumCount`, `topArtistName`, `topArtistPlayCount`, `peakHour`, `peakHourPlayCount`, `peakDayOfWeek`, `peakDayOfWeekPlayCount`, `topTracks`, `topArtists`, `topAlbums`

#### 5.20.3 エラーケース

- 不正／空 GUID（`trackId` / `albumId`）・相対 `filePath`・`limit` 範囲外（`1`〜`100` 外）・不正／空 `range` → `INVALID_PARAMETER`
- 存在しない `trackId` / `filePath` / `albumId` → `NOT_FOUND`
- `FileLockTimeoutException` → `CONFLICT_LOCK_TIMEOUT`
- `OperationCanceledException` → `OPERATION_CANCELLED`
- その他の未捕捉例外 → `INTERNAL_ERROR`（内部診断非露出、詳細は `ILogger` へ記録）

### 5.21 お気に入り登録・解除ツール仕様（Phase 2 #641 実装）

`PlaybackTools`（`AudioEffector.McpServer/Tools/PlaybackTools.cs`）に再生中／一時停止中トラック向けの **`favorite_current_track`**、`LibraryTools`（`AudioEffector.McpServer/Tools/LibraryTools.cs`）に任意トラック指定向けの **`set_track_favorite`** を実装します。

#### 5.21.1 Named Pipe IPC コマンド拡張と WPF リアルタイム同期

| IPC コマンド定数（`AppIpcServer`） | `AppIpcRequest` 任意フィールド | `AppIpcResponse` 返却フィールド |
| :--- | :--- | :--- |
| `COMMAND_SET_FAVORITE` (`"set_favorite"`) | `isFavorite`, `targetCurrentTrack`, `trackId`, `filePath`, `deadlineUtc` | `track`, `isFavorite`, `changed` |

- `LibraryApplicationService.SetFavoriteStateAsync(Track, bool, CancellationToken)` は `IFavoriteRepository.ContainsAsync(TrackId)` で現在状態を判定し、期待状態と異なる場合のみ `AddAsync(TrackId)` / `RemoveAsync(TrackId)` を実行して `changed`（`bool`）を返却します（すでに期待状態の場合は反転せず `changed: false` で冪等に成功）。
- WPF 側 `PlaybackIpcCommandHandler` は以下を実施します（ウィンドウ状態・再生状態は変更しません）：
  - `targetCurrentTrack: true` の場合、UI スレッド上で `IAudioService.CurrentTrack` および再生状態（`IsPlaying || IsPaused`）を確認し、完全停止中は `NOT_FOUND`（`AppIpcErrorReasons.NO_ACTIVE_TRACK`）を返却します。
  - `LibraryApplicationService.SetFavoriteStateAsync` による永続化後、UI スレッド上で `CurrentTrack`・`UserQueue`・`AlbumQueue` 内の同一トラックへ `SetFavorite(isFavorite)` を即時反映し、さらに `App.xaml.cs` から注入される `onFavoriteSynced` コールバックで `LibraryViewModel.ReloadFavoritesFromRepository()` および `FavoritesViewModel.NotifyFavoritesChanged()` を実行して全画面へリアルタイム同期します。
- `set_track_favorite` は、既定データディレクトリ使用かつ WPF 起動中は `IPlaybackControlGateway.SetTrackFavoriteAsync` 経由で IPC 実行（永続化＋UI 同期）し、WPF 未起動（`WPF_APP_NOT_RUNNING`）またはカスタム `--data-dir` 使用時は `LibraryApplicationService` 経由で直接 `favorites.json` をプロセス間ファイルロック付きで更新します。

#### 5.21.2 各ツールの入力パラメータ

1. **`favorite_current_track`**（`PlaybackTools`）:
   - `isFavorite`（`bool`、任意、既定値 `true`）: `true` でお気に入り登録、`false` でお気に入り解除。
2. **`set_track_favorite`**（`LibraryTools`）:
   - `trackId`（`string?`、条件付き必須）: 対象トラックの GUID（`filePath` 未指定時は必須。両方指定時は `trackId` 優先）。不正・空 GUID は `INVALID_PARAMETER`。
   - `filePath`（`string?`、条件付き必須）: 対象音声ファイルの絶対パス（`trackId` 未指定時は必須）。相対パスは `INVALID_PARAMETER`。
   - `isFavorite`（`bool`、任意、既定値 `true`）: `true` でお気に入り登録、`false` でお気に入り解除。

#### 5.21.3 出力（`data`）JSON スキーマ例

- **`FavoriteTrackResponse`**（`favorite_current_track` / `set_track_favorite` 共通）:
```json
{
  "track": {
    "id": "11111111-2222-3333-4444-555555555555",
    "title": "Blue Note Morning",
    "artist": "Miles Trio",
    "album": "Midnight Sessions",
    "durationSeconds": 225.5,
    "durationString": "03:45",
    "filePath": "C:\\Music\\Jazz\\BlueNote.flac"
  },
  "isFavorite": true,
  "changed": true
}
```

#### 5.21.4 エラーケース

- `trackId`・`filePath` 両方未指定、不正／空 GUID、相対パス → `INVALID_PARAMETER`
- 完全停止中（アクティブトラックなし）の `favorite_current_track` → `NOT_FOUND`（`details: { reason: "NO_ACTIVE_TRACK" }`）
- 指定された `trackId` がライブラリに存在しない → `NOT_FOUND`
- ライブラリ未登録かつディスク上に存在しない `filePath` 指定 → `FILE_NOT_FOUND`
- WPF 本体未起動時の `favorite_current_track` → `WPF_APP_NOT_RUNNING`（`launch_app` 案内付き）
- IPC 応答タイムアウト・切断・必須フィールド欠損 → `IPC_CONNECTION_FAILED`
- `FileLockTimeoutException` → `CONFLICT_LOCK_TIMEOUT`
- 期限超過（`deadlineUtc`）またはキャンセル要求 → `OPERATION_CANCELLED`
- その他の未捕捉例外 → `INTERNAL_ERROR`（内部診断非露出、詳細は `ILogger` へ記録）

### 5.22 MCP Resources / Prompts 仕様（Phase 2 #642 実装）

`McpServiceCollectionExtensions.AddAudioEffectorMcpCore` へ `.WithPromptsFromAssembly(mcpAssembly)` を追加し、`Tools` / `Resources` / `Prompts` の 3 要素すべてをトランスポート非依存（`stdio` / 将来 `HTTP` 両対応）で自動登録します。

#### 5.22.1 MCP Resources（`AudioEffectorResources` / `ResourceDtos`）

`AudioEffector.McpServer/Resources/AudioEffectorResources.cs`（`[McpServerResourceType]`）および `AudioEffector.McpServer/Dtos/ResourceDtos.cs` に、読み取り専用・副作用なし・`mimeType: "application/json"`・`McpJsonOptions.Default` 統一フォーマットの 4 リソースを実装します。すべてのメソッドは `Task<ResourceContents>`（実体は `TextResourceContents`）を返却します。

| URI | Name | 主な接続先 | WPF 未起動時の挙動 |
| :--- | :--- | :--- | :--- |
| `audioeffector://playback/now-playing` | `now_playing` | `IPlaybackControlGateway.GetPlaybackStateAsync` | エラー終了せず `{ "appRunning": false, "playbackState": "stopped", "track": null }` の安全スナップショットを返却（予期しない例外時もログ記録の上で同スナップショットへフォールバック、`OperationCanceledException` は伝播） |
| `audioeffector://library/summary` | `library_summary` | `ITrackRepository`, `LibraryApplicationService`, `LibraryStatsApplicationService` | そのまま利用可能（総曲数・総アルバム数・アーティスト数・お気に入り曲数・総再生時間・ハイレゾ／ロスレス曲数・累計再生概要・上位 10 ジャンル） |
| `audioeffector://tags/cloud` | `tags_cloud` | `ITrackRepository`, `SmartTagsApplicationService.GetTagCloud` | そのまま利用可能（`totalTagCount` および使用件数降順の `tags`） |
| `audioeffector://playlists/list` | `playlists_list` | `PlaylistApplicationService.GetAllPlaylistsAsync` | そのまま利用可能（`totalCount` および `UpdatedAt` 降順・`Name` 昇順の `playlists`） |

- **`audioeffector://playback/now-playing` の出力例（WPF 未起動時）**:
```json
{
  "appRunning": false,
  "playbackState": "stopped",
  "track": null
}
```
※ `NowPlayingResourceDto.Track` には `[JsonIgnore(Condition = JsonIgnoreCondition.Never)]` を付与し、`McpJsonOptions.Default` の `WhenWritingNull` 設定下でも `track: null` を明示出力します。WPF 起動中は `appRunning: true` に加え `positionSeconds`, `positionString`, `durationSeconds`, `durationString`, `volume`, `isMuted`, `isShuffleEnabled`, `isRepeatEnabled`, `userQueueCount`, `albumQueueCount` を含みます。

#### 5.22.2 MCP Prompts（`AudioEffectorPrompts`）

`AudioEffector.McpServer/Prompts/AudioEffectorPrompts.cs`（`[McpServerPromptType]`）に、定型ワークフローを呼び出せる 3 種のプロンプトテンプレートを実装します。すべて `PromptMessage`（`Role = Role.User`, `TextContentBlock`）を返却し、不正／省略引数時も例外を投げず安全な既定値へフォールバックします。

| Prompt 名 | 引数 | ワークフロー概要 |
| :--- | :--- | :--- |
| `create_mood_playlist` | `mood`（必須、空白時は `"おまかせの気分"` へフォールバック）, `trackCount`（任意、文字列、既定 `"15"`、`1`〜`200` 範囲外・非数値は `15` へフォールバック） | `audioeffector://library/summary`・`audioeffector://tags/cloud`・`search_tracks`・`list_tags` で探索 → 候補選定 → `create_playlist` → 必要に応じ `launch_app` & `play_playlist` |
| `analyze_listening_habits` | `focus`（任意、例: `"隠れた名曲の発掘"`, `"ジャンル偏り分析"`） | `audioeffector://library/summary`・`audioeffector://playlists/list`・`get_library_stats`・`get_top_played_tracks`・`get_listening_stats` で傾向分析レポートおよびおすすめプレイリスト案を提示 |
| `tune_equalizer_for_current_track` | `preference`（任意、例: `"低音重視"`, `"ボーカル明瞭"`, `"深夜リスニング"`） | `audioeffector://playback/now-playing` で再生中トラックと起動状態を確認 → `list_equalizer_presets` / `get_equalizer_state` 参照 → 10 バンド EQ 設定提案および `apply_equalizer_preset` / `set_equalizer_bands` / `save_equalizer_preset` による適用 |

### 5.23 将来拡張候補カテゴリ一覧（Phase 2 以降の指針）

個別ツールの詳細スキーマ・バリデーション・実装仕様は Phase 2 親 Issue（#301）配下の各子 Issue にて順次策定し、実装に合わせて本設計書および機能仕様書へ追記します。

| カテゴリ | 想定ツール / リソース例 | 主な接続先 | 関連子 Issue |
| :--- | :--- | :--- | :--- |
| **アプリ起動・ライフサイクル** | `launch_app` | `IAppLauncher` → WPF `AudioEffector.exe` | #316（アプリの起動） |
| **楽曲ライブラリ参照・検索・お気に入り** | `search_tracks`, `search_albums`, `set_track_favorite`, `get_track`, `list_artists`, `list_favorites`, `list_recent_tracks` | `LibraryApplicationService` / `IPlaybackControlGateway` | #305（曲の検索）, #331（アルバム・プレイリスト検索）, #641（お気に入り登録・解除）ほか |
| **プレイリスト管理** | `search_playlists`, `create_playlist`, `add_tracks_to_playlist`, `remove_tracks_from_playlist`, `reorder_playlist_track`, `rename_playlist`, `delete_playlist` | `PlaylistApplicationService` | #331（アルバム・プレイリスト検索）, #335（プレイリスト自動作成）, #336（プレイリスト自動編集）, #337（プレイリスト削除） |
| **スマートタグ・スマートミックス** | `list_tags`, `get_track_tags`, `add_tags_to_tracks`, `remove_tags_from_tracks`, `generate_smart_mix` | `SmartTagsApplicationService` / `ITrackRepository` / `PlaylistApplicationService` | #639（スマートタグ管理・スマートミックス生成） |
| **リスニング統計・ライブラリ統計** | `get_listening_stats`, `get_top_played_tracks`, `get_library_stats` | `ListeningStatsApplicationService` / `LibraryStatsApplicationService` / `LibraryApplicationService` / `ITrackRepository` | #640（リスニング統計・ライブラリ統計） |
| **イコライザー・プリセット** | `list_equalizer_presets`, `get_equalizer_state`, `apply_equalizer_preset`, `set_equalizer_bands`, `save_equalizer_preset`, `delete_equalizer_preset` | `EqualizerApplicationService` / `IPlaybackControlGateway` | #637（イコライザー・プリセット制御） |
| **MCP Resources / Prompts** | `audioeffector://playback/now-playing`, `audioeffector://library/summary`, `audioeffector://tags/cloud`, `audioeffector://playlists/list`, `create_mood_playlist`, `analyze_listening_habits`, `tune_equalizer_for_current_track` | `AudioEffectorResources` / `AudioEffectorPrompts` | #642（MCP Resources / Prompts 導入） |
| **アプリ設定** | `get_settings`, `update_settings` | `SettingsApplicationService` / `ISettingsService` | 順次起票 |
| **再生制御・再生キュー連携** | `get_playback_state`, `get_playback_queue`, `enqueue_tracks`, `pause_playback`, `resume_playback`, `stop_playback`, `next_track`, `previous_track`, `set_volume`, `toggle_mute`, `seek_playback`, `favorite_current_track`, `play_track`, `play_album`, `play_playlist` | `IPlaybackControlGateway` → WPF `IAudioService` / `AudioApplicationService` / `LibraryApplicationService` | #306（曲の再生）, #328（再生状態の取得）, #329（基本再生制御）, #330（アルバム・プレイリスト再生）, #333（再生キューの参照）, #334（再生キューの追加）, #638（音量・ミュート・シーク）, #641（お気に入り登録・解除）ほか |

---

## 6. テスト・品質保証方針

テスト方針（[.agents/rules/test_rules.md](../../../.agents/rules/test_rules.md) および GitHub Wiki「テスト仕様」）に従い、`AudioEffector.McpServer.Tests/` 配下へテストを対称配置します。

1. **ツールハンドラ単体テスト（トランスポート非依存）**:
   - 各 `*Tools` クラスを直接インスタンス化し、依存する `ApplicationService` / `ITrackRepository` / `IPlaybackControlGateway` を Moq で差し替えてテストする。
   - 正常系（返却 JSON 構造・フィールド名 camelCase・件数）、異常系（バリデーションエラー、`Result.Failure`、例外からの標準エラーコード変換）、および `CancellationToken` 伝播を網羅する。
2. **`stdio` プロトコルおよび `stdout` 汚染防止テスト**:
   - メモリストリーム（または子プロセス起動）を用いて JSON-RPC 2.0 の `initialize` → `tools/list` → `tools/call`（`ping` / `get_server_info`）の往復を検証する。
   - 実行中の `stdout` 出力がすべて有効な JSON-RPC メッセージのみで構成され、ログ文字列が一切混入していないことをアサートする。
3. **JSON リポジトリプロセス間整合性テスト**:
   - 同一 JSON ファイルを指す 2 つの `Json*Repository` インスタンス間で、一方の更新後に他方が自動リロードで最新データを取得できること、および並行書き込み時にファイル破損が発生しないことを検証する。

---

## 7. 関連ドキュメント・Issue

- **機能仕様書**: [MCPサーバー連携 機能仕様書](../../基本設計/機能仕様/11_MCPサーバー連携.md)
- **アーキテクチャ設計**:
  - [アーキテクチャ全体設計書](../アーキテクチャ/アーキテクチャ全体設計書.md)
  - [ドメイン層詳細設計書](../アーキテクチャ/ドメイン層詳細設計書.md)
  - [アプリケーション層詳細設計書](../アーキテクチャ/アプリケーション層詳細設計書.md)
  - [インフラストラクチャ層詳細設計書](../アーキテクチャ/インフラストラクチャ層詳細設計書.md)
  - [プレゼンテーション層詳細設計書](../アーキテクチャ/プレゼンテーション層詳細設計書.md)
- **関連 Issue**: [#294](https://github.com/taketonnbo/Audio_Effector/issues/294), [#295](https://github.com/taketonnbo/Audio_Effector/issues/295), [#296](https://github.com/taketonnbo/Audio_Effector/issues/296), [#298](https://github.com/taketonnbo/Audio_Effector/issues/298), [#301](https://github.com/taketonnbo/Audio_Effector/issues/301), [#303](https://github.com/taketonnbo/Audio_Effector/issues/303), [#305](https://github.com/taketonnbo/Audio_Effector/issues/305), [#306](https://github.com/taketonnbo/Audio_Effector/issues/306), [#308](https://github.com/taketonnbo/Audio_Effector/issues/308), [#309](https://github.com/taketonnbo/Audio_Effector/issues/309), [#310](https://github.com/taketonnbo/Audio_Effector/issues/310), [#311](https://github.com/taketonnbo/Audio_Effector/issues/311), [#316](https://github.com/taketonnbo/Audio_Effector/issues/316), [#328](https://github.com/taketonnbo/Audio_Effector/issues/328), [#329](https://github.com/taketonnbo/Audio_Effector/issues/329), [#330](https://github.com/taketonnbo/Audio_Effector/issues/330), [#331](https://github.com/taketonnbo/Audio_Effector/issues/331), [#333](https://github.com/taketonnbo/Audio_Effector/issues/333), [#334](https://github.com/taketonnbo/Audio_Effector/issues/334), [#335](https://github.com/taketonnbo/Audio_Effector/issues/335), [#336](https://github.com/taketonnbo/Audio_Effector/issues/336), [#337](https://github.com/taketonnbo/Audio_Effector/issues/337), [#637](https://github.com/taketonnbo/Audio_Effector/issues/637), [#638](https://github.com/taketonnbo/Audio_Effector/issues/638), [#639](https://github.com/taketonnbo/Audio_Effector/issues/639), [#640](https://github.com/taketonnbo/Audio_Effector/issues/640), [#641](https://github.com/taketonnbo/Audio_Effector/issues/641), [#642](https://github.com/taketonnbo/Audio_Effector/issues/642), [#814](https://github.com/taketonnbo/Audio_Effector/issues/814)（統計ドメインモデルからの `RatioPercent` 分離に伴い `StatsTools.BuildPeriodListeningStats` で 1 位対比比率を算出する形へ適合。DTO 出力仕様に変更なし）, [#818](https://github.com/taketonnbo/Audio_Effector/issues/818)（`Track.FilePath` の `AudioPath` 統一に伴う `IpcPlaybackControlGateway` / `StatsTools` の文字列抽出適合。IPC 契約・DTO 出力仕様に変更なし）

- **エンティティ UI 関心事分離同期（#811）**: `Track.DurationString` 廃止に伴い、`PlaybackIpcCommandHandler`・`LibraryDtos`・`PlaybackDtos` で `Track.Duration` から直接フォーマットする形へ適合（IPC 契約・DTO 出力仕様に変更なし）。
- **内部型同期（#868）**: 統計・タグ集計モデルの `AudioEffector.Domain.ReadModels` 分離、`RankedTrackStat.FilePath` の `AudioPath` VO 化、および値オブジェクト整理に伴い `StatsTools` / `SmartTagTools` / `AudioEffectorResources` / `SmartTagDtos` の参照を追従（IPC 契約・DTO 出力仕様に変更なし）。
