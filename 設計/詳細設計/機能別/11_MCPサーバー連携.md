# MCP サーバー連携 詳細設計書

- **対応する原典（Canon）**: [MCPサーバー連携 原典](../../原典/機能要件/11_MCPサーバー連携.md)

## 1. 概要

独立コンソールプロセス `AudioEffector.McpServer` による `stdio`（JSON-RPC 2.0）MCP サーバー基盤、共有ストア直接連携と Windows Named Pipe IPC ライブ制御の 2 系統アーキテクチャ、Windows セッション単位のデスクトップ本体起動調停、`stdout` 汚染防止ロギング分離、および統一 JSON エンベロープ・8 種標準エラーコード契約の内部設計を定義します。

---

## 2. コンポーネント構成と責務

### 2.1 コンポーネント依存フローチャート

```mermaid
flowchart LR
    Client["MCP Client (AI Agent)"] <-->|stdio / JSON-RPC 2.0| Host["Program / StdioMcpHostRunner<br/>(AudioEffector.McpServer)"]
    Host --> Handlers["Tools/* (8クラス) /<br/>AudioEffectorResources / AudioEffectorPrompts"]
    Handlers --> Proto["McpResponseFormatter / McpErrorMapper"]
    Handlers -->|直接ストア連携| AppSvc["Library / Playlist / Equalizer /<br/>SmartTags / Stats ApplicationServices"]
    AppSvc --> Repos["Json*Repository + IJsonFileLockHelper<br/>(共有 JSON ストア)"]
    Handlers -->|ライブ制御 / 起動調停| Gw["IpcPlaybackControlGateway /<br/>WpfAppLauncher / SessionFileAppLaunchCoordinator"]
    Gw <-->|Named Pipe IPC (同一User/Session隔離)| WpfIpc["AppIpcServer → PlaybackIpcCommandHandler<br/>(WPF 本体 / IUiDispatcher)"]
```

### 2.2 主要クラス・インターフェースの責務

| 型名 | レイヤー | 責務 |
| :--- | :--- | :--- |
| `Program` / `McpServerOptions` / `StdioMcpHostRunner` / `HttpMcpHostRunner` | McpServer (Host) | CLI 引数・環境変数解析（CLI 優先）、`stdio` Generic Host 構築、`stderr` 強制ロギング、グレースフル終了（HTTP 指定時は未対応案内＋終了コード 2） |
| `McpServiceCollectionExtensions` | McpServer (DI) | `AddInfrastructureServices` + `AddApplicationServices` + `AddMcpServer()`（属性ベース自動検出 `WithToolsFromAssembly` / `WithResourcesFromAssembly` / `WithPromptsFromAssembly`）一括登録 |
| `SystemTools` / `LibraryTools` / `PlaylistTools` / `AppTools` / `PlaybackTools` / `EqualizerTools` / `SmartTagTools` / `StatsTools` | McpServer (Tools) | 入力検証・ApplicationService / Gateway 委譲・DTO 変換（業務ロジックを重複実装しない） |
| `AudioEffectorResources` / `AudioEffectorPrompts` | McpServer (Resources/Prompts) | 読み取り専用 4 リソース（`audioeffector://...`）および定型 3 プロンプトの提供 |
| `McpResponseFormatter` / `McpErrorMapper` / `McpErrorCodes` / `McpJsonOptions` | McpServer (Protocol) | 統一 JSON エンベロープ整形、`Result` / 例外から 8 種標準エラーコードへの変換、スタックトレース・機密パスの非露出 |
| `IPlaybackControlGateway` / `IpcPlaybackControlGateway` | McpServer (Gateway) | Named Pipe IPC 経由で起動中 WPF 本体へ再生・キュー・音量・シーク・お気に入り同期・リアルタイム EQ 制御・画面同期通知（`sync_playlists` / `sync_equalizer_presets` / `sync_smart_tags`）コマンドを送信 |
| `IAppLauncher` / `WpfAppLauncher` / `SessionFileAppLaunchCoordinator` / `NamedPipeIpcReadinessProbe` | McpServer (Gateway) | 実行パス解決、セッション単位 OS ファイルロックによる同時起動調停、多重起動防止、`ping` による IPC 準備完了待機 |
| `AppIpcServer` / `PlaybackIpcCommandHandler` / `IpcPipeNameResolver` | Infrastructure (IPC) | ユーザー SID ハッシュ＋セッション ID 隔離パイプ名解決、バックグラウンド待受、`IUiDispatcher` 経由での WPF UI スレッド安全実行 |
| `McpServerStatusDialog` | Presentation | WPF 本体側の IPC 待受状態・接続パイプ名・MCP 既定起動モード・データ保存先の可視化 |

---

## 3. 主要処理シーケンス・スレッド制御

### 3.1 直接ストア連携および Named Pipe IPC ライブ制御シーケンス

```mermaid
sequenceDiagram
    actor McpClient
    participant Host as StdioMcpHostRunner
    participant LibSvc as LibraryApplicationService
    participant Repo as JsonTrackRepository
    participant Ipc as AppIpcServer
    participant Boundary as FileSystem / NamedPipe

    Note over McpClient,Boundary: 系統 A: 直接ストア連携（MCP プロセス単体動作）
    McpClient->>Host: tools/call (例: search_tracks)
    Host->>LibSvc: SearchTracksAsync(query)
    LibSvc->>Repo: GetAllAsync() (.lock + FileMetadataSnapshot 鮮度検知)
    Repo->>Boundary: JSON ファイル I/O
    Host-->>McpClient: 統一 JSON 応答 (ok: true)

    Note over McpClient,Boundary: 系統 B: ライブ制御（起動中 WPF 本体へ委譲）
    McpClient->>Host: tools/call (例: play_track / set_volume)
    Host->>Boundary: IpcPlaybackControlGateway → Named Pipe 接続 (接続 500ms / 応答 3,000ms)
    alt WPF 本体起動中
        Boundary->>Ipc: NDJSON Request
        Note over Ipc: WPF プロセス: バックグラウンド待受 → IUiDispatcher で UI スレッド実行 (上限 5,000ms)
        Ipc-->>Boundary: NDJSON Response (UI 表示即時同期済)
        Host-->>McpClient: 統一 JSON 応答 (ok: true)
    else WPF 本体未起動
        Host-->>McpClient: エラー応答 (code: WPF_APP_NOT_RUNNING / launch_app 案内)
    end
```

### 3.2 スレッド境界・排他制御・ライフサイクル

- **`stdout` 汚染の完全禁止**: `StdioMcpHostRunner` で `LogToStandardErrorThreshold = LogLevel.Trace` を設定し、`Program.cs` 最初期に専用 NLog 設定 `nlog.mcp.config`（`%LocalAppData%\AudioEffector\logs\mcp-server.log`、`Console` ターゲット禁止）を明示ロードする。共有層を含め `Console.Write*` 呼び出しを禁止する。
- **IPC 隔離とデッドライン管理**: パイプ名は `AudioEffector.Ipc.v1.<CurrentUserSidHash>.s<SessionId>` とし、同一ログオンユーザーかつ同一 Windows セッションへ隔離する。クライアント接続 500ms・コマンド 3,000ms・サーバー実行 5,000ms のタイムアウトによりハングを防ぐ。
- **複数クライアント同時起動調停**: `SessionFileAppLaunchCoordinator` が Windows セッション単位の OS ファイルロック＋共有状態ファイルで同時 `launch_app` 要求を直列化し、既存起動確認・多重起動防止・IPC 準備完了待機（既定最大 10 秒）を行う。
- **グレースフル終了**: `stdin` EOF・`SIGINT`・`SIGTERM` で `IHost` 配下の全 `IDisposable` を解放し、`finally` で `NLog.LogManager.Shutdown()` を実行する（起動済み WPF 本体は独立継続）。
- **サーバーバージョン解決**: `McpServiceCollectionExtensions.GetServerVersion` は `AssemblyInformationalVersionAttribute`（メタデータ `+sha` 除去）を優先し、未設定時はアセンブリバージョンの 3 桁表記、それも取得不可の場合は `"0.1.0"` をフォールバック返却する。

---

## 4. アルゴリズム・データ契約

### 4.1 ツール・リソース・プロンプト構成とエラー正規化

- **提供インターフェース（As-Is）**:
  - **Tools（8 クラス）**: `SystemTools`（`ping`, `get_server_info` ※`IIpcReadinessProbe` により実 IPC 疎通を確認し `wpfIpcStatus` に `"connected"` / `"disconnected"` / 未構成時 `"not_configured"` を返却）, `AppTools`（`launch_app`）, `LibraryTools`（検索・お気に入り）, `PlaylistTools`（検索・CRUD）, `PlaybackTools`（状態・キュー・再生・トランスポート・音量・ミュート・シーク・現在曲お気に入り）, `EqualizerTools`（一覧・状態・適用・バンド設定・保存・削除）, `SmartTagTools`（一覧・取得・一括付与/削除・`SmartTagsApplicationService.GenerateSmartMixAsync` 委譲による拡張ミックス生成）, `StatsTools`（曲別・TOP・期間別ライブラリ統計；期間別サマリ `PeriodListeningStatsDto` では日平均再生時間 `dailyAverageListeningSeconds` / `dailyAverageListeningDurationString` を返却し、期間別 TOP N ランキングは累計再生時間降順 → 再生回数降順で整列・`RatioPercent` も累計再生時間基準［全件 0 時間時は再生回数基準］で算出）。
  - **Resources（4 種）**: `audioeffector://playback/now-playing`（未起動時は停止スナップショット返却）, `audioeffector://library/summary`, `audioeffector://tags/cloud`, `audioeffector://playlists/list`。
  - **Prompts（3 種）**: `create_mood_playlist`, `analyze_listening_habits`, `tune_equalizer_for_current_track`。
- **ページネーション共通規約**: 検索・一覧系は `limit`（1〜200、既定 50）・`offset`（0 以上、既定 0）を統一適用する。
- **プレイリスト名バリデーション統一**: `PlaylistTools`（`create_playlist` / `rename_playlist`）および `SmartTagTools`（`generate_smart_mix` の `playlistName` 入力検証、および `SmartTagsApplicationService.GenerateSmartMixAsync` への委譲による自動生成名切り詰め）は、`PlaylistApplicationService.MAX_PLAYLIST_NAME_LENGTH`（`= UserPlaylist.MaxNameLength = 100`）を参照し、前後空白除去後 1〜100 文字の上限を全層と統一適用する。
- **8 種標準エラーコード（`McpErrorCodes`）**: `INVALID_PARAMETER`, `NOT_FOUND`, `FILE_NOT_FOUND`, `WPF_APP_NOT_RUNNING`, `IPC_CONNECTION_FAILED`, `CONFLICT_LOCK_TIMEOUT`, `OPERATION_CANCELLED`, `INTERNAL_ERROR`。すべての例外・`Result` 失敗は `McpErrorMapper` で上記へ正規化し、スタックトレース・内部例外詳細・機密パスは `stderr` / NLog のみへ記録する。

### 4.2 永続化・外部 I/F 契約

- **CLI 引数 / 環境変数（CLI 優先）**: `--transport` (`AUDIOEFFECTOR_MCP__TRANSPORT`, 既定 `stdio`), `--data-dir` (`AUDIOEFFECTOR_MCP__DATADIRECTORY`), `--log-level` (`AUDIOEFFECTOR_MCP__MINLOGLEVEL`, 既定 `Information`), `--wpf-app-path` (`AUDIOEFFECTOR_MCP__WPFAPPPATH`), および将来 HTTP 互換の `--host` / `--port`。不正引数時は `stderr` 出力＋終了コード `1`。
- **統一応答 JSON エンベロープ（`McpJsonOptions.Default`: `camelCase`, `null` 省略, `JsonStringEnumConverter`, 日本語非エスケープ）**:
  ```json
  {
    "ok": true,
    "data": { "status": "ok" }
  }
  ```
  ```json
  {
    "ok": false,
    "error": {
      "code": "WPF_APP_NOT_RUNNING",
      "message": "Audio Effector 本体が起動していません。launch_app を実行してください。"
    }
  }
  ```
- **共有ストア整合契約**: 全 `Json*Repository` は `IJsonFileLockHelper` による OS ファイルロック（`{_filePath}.lock`・待機タイムアウト既定 `5000ms`、超過時は `CONFLICT_LOCK_TIMEOUT`）・一意一時ファイル（`{_filePath}.{ProcessId}.{Guid}.tmp`）原子的置換・`FileMetadataSnapshot` 鮮度検知による自動リロードを統一適用する。
- **永続化データ更新後の WPF 画面自動同期契約**:
  - **プレイリスト**: `PlaylistTools`（`create_playlist` / `add_tracks_to_playlist` / `remove_tracks_from_playlist` / `reorder_playlist_track` / `rename_playlist` / `delete_playlist`）および `SmartTagTools.GenerateSmartMixAsync`（`saveAsPlaylist: true` 時）は、`playlists.json` 永続化成功後、既定データディレクトリ使用中（`IDataDirectoryProvider.IsCustomDirectory == false`）であれば `IPlaybackControlGateway.NotifyPlaylistsChangedAsync`（IPC コマンド `sync_playlists`）をベストエフォート送信する。WPF 本体側は `PlaybackIpcCommandHandler`（`onPlaylistsSynced`）経由で `PlaylistViewModel.SyncPlaylistsFromRepositoryAsync()` を非同期実行し、一覧・検索・ソート条件・選択中プレイリスト詳細を最新化する（選択中プレイリスト削除時は選択解除し、`PlaylistTracks` 表示中なら `Playlists` へフォールバック）。
  - **イコライザーカスタムプリセット**: `EqualizerTools`（`save_equalizer_preset`〔10 バンドゲインおよび任意 `preampDb`（`-12.0`〜`+12.0 dB`）を `EqualizerPreset.PreampDb` として永続化、`EqualizerPresetSummaryDto` にも `preampDb` を含める〕 / `delete_equalizer_preset`）は、`presets.json` 永続化成功後、既定データディレクトリ使用中であれば `IPlaybackControlGateway.NotifyEqualizerPresetsChangedAsync`（IPC コマンド `sync_equalizer_presets`）をベストエフォート送信する。WPF 本体側は `PlaybackIpcCommandHandler`（`onEqualizerPresetsSynced`）経由で `EqualizerViewModel.SyncPresetsFromRepositoryAsync()` を非同期実行し、現在適用中の DSP ゲイン・プリアンプ・カスタム調整状態を破壊せずに `Presets` 一覧（およびタイトルバー EQ プリセットメニュー）のみを最新化する。
  - **スマートタグ**: `SmartTagTools`（`add_tags_to_tracks` / `remove_tags_from_tracks`）は、タグ名の正規化・重複排除を大文字・小文字区別（`StringComparer.Ordinal`）で行い、実際にタグ変更が発生（変更件数 1 件以上）し `TrackTags.json` 永続化成功後、既定データディレクトリ使用中であれば `IPlaybackControlGateway.NotifySmartTagsChangedAsync`（IPC コマンド `sync_smart_tags`）をベストエフォート送信する。WPF 本体側は `PlaybackIpcCommandHandler`（`onSmartTagsSynced`）経由で `SmartTagsViewModel.SyncFromRepository()` を実行し、タグパネル表示中は即時再描画、非表示時は次回表示時の遅延再描画を予約する。
  - いずれも WPF 未起動時や IPC 通知失敗時はログ出力にとどめ、永続化済みの成功応答を維持する。
