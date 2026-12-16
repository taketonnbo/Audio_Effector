# 03. IPC・MCP サーバー連携結合シナリオ (`IT-IPC`)

Named Pipe を用いたデスクトップ本体 ⇔ MCP サーバー間の IPC 通信、MCP ホスト（`stdio` / HTTP）起動、および MCP ツール／リソース経由の実データ・ライブ制御連携を検証する結合シナリオを定義します。

参照原典:
- [00_プロジェクト憲法.md](../../../設計/原典/共通/00_プロジェクト憲法.md)（`CN-APP-001`, `CN-APP-002`, `CN-APP-009`）
- [11_MCPサーバー連携.md](../../../設計/原典/機能要件/11_MCPサーバー連携.md)（`CN-MCP-001`〜`CN-MCP-009`, `CN-MCP-INV-001`〜`CN-MCP-INV-007`）

---

## 実装済みシナリオ

### `IT-IPC-001` Named Pipe IPC サーバー・クライアント・起動疎通プローブ結合
- **関連原典 ID**: `CN-MCP-002`, `CN-MCP-004`, `CN-MCP-INV-003`, `CN-MCP-INV-006`
- **検証観点**:
  - `AppIpcServer` の実 Named Pipe 待受・応答・停止ライフサイクル、同一ユーザーセッション隔離。
  - `NamedPipeIpcReadinessProbe` の起動待機ポーリング・タイムアウト・停止後非応答検知。
  - `IpcPlaybackControlGateway` と `PlaybackIpcCommandHandler` 間の再生・キュー・音量・シークコマンド送受信とエラーコード変換。
- **対応テストクラス**:
  - `AudioEffector.Infrastructure.Tests/Ipc/AppIpcServerTests.cs` (`AppIpcServerTests`)
  - `AudioEffector.Infrastructure.Tests/Ipc/PlaybackIpcCommandHandlerTests.cs` (`PlaybackIpcCommandHandlerTests`)
  - `AudioEffector.McpServer.Tests/Gateways/IpcPlaybackControlGatewayTests.cs` (`IpcPlaybackControlGatewayTests`)
  - `AudioEffector.McpServer.Tests/Gateways/NamedPipeIpcReadinessProbeTests.cs` (`NamedPipeIpcReadinessProbeTests`)

### `IT-IPC-002` MCP ホストランナー（`stdio` / HTTP）および E2E JSON-RPC 疎通結合
- **関連原典 ID**: `CN-MCP-001`, `CN-MCP-INV-001`, `CN-MCP-INV-002`
- **検証観点**:
  - `StdioMcpHostRunner` / `HttpMcpHostRunner` の起動・キャンセルによるグレースフル終了。
  - `StdioMcpIntegrationTests` における `stdio` JSON-RPC 初期化・ツール一覧取得・呼び出しおよび `stdout` への非 JSON-RPC ログ非混入保証。
- **対応テストクラス**:
  - `AudioEffector.McpServer.Tests/Hosting/StdioMcpHostRunnerTests.cs` (`StdioMcpHostRunnerTests`)
  - `AudioEffector.McpServer.Tests/Hosting/HttpMcpHostRunnerTests.cs` (`HttpMcpHostRunnerTests`)
  - `AudioEffector.McpServer.Tests/Hosting/StdioMcpIntegrationTests.cs` (`StdioMcpIntegrationTests`)

### `IT-IPC-003` デスクトップ本体起動（`WpfAppLauncher` / `AppTools` / `SystemTools`）結合
- **関連原典 ID**: `CN-APP-002`, `CN-MCP-003`, `CN-MCP-004`, `CN-MCP-INV-005`
- **検証観点**:
  - `WpfAppLauncher` による本体実行ファイル解決・多重起動防止排他調停・IPC 疎通確認。
  - `AppTools` / `SystemTools` による起動要求・システム状態取得・統一応答契約。
- **対応テストクラス**:
  - `AudioEffector.McpServer.Tests/Gateways/WpfAppLauncherTests.cs` (`WpfAppLauncherTests`)
  - `AudioEffector.McpServer.Tests/Tools/AppToolsTests.cs` (`AppToolsTests`)
  - `AudioEffector.McpServer.Tests/Tools/SystemToolsTests.cs` (`SystemToolsTests`)

### `IT-IPC-004` MCP ドメインツール群と実ファイルストア連携結合
- **関連原典 ID**: `CN-MCP-002`, `CN-MCP-006`, `CN-MCP-007`, `CN-MCP-009`
- **検証観点**:
  - `LibraryTools` / `PlaylistTools` / `EqualizerTools` / `SmartTagTools` / `StatsTools` が実 JSON リポジトリと結合してデータ鮮度維持・CRUD・エラー契約を満たすこと。
- **対応テストクラス**:
  - `AudioEffector.McpServer.Tests/Tools/LibraryToolsTests.cs` (`LibraryToolsTests`)
  - `AudioEffector.McpServer.Tests/Tools/PlaylistToolsTests.cs` (`PlaylistToolsTests`)
  - `AudioEffector.McpServer.Tests/Tools/EqualizerToolsTests.cs` (`EqualizerToolsTests`)
  - `AudioEffector.McpServer.Tests/Tools/SmartTagToolsTests.cs` (`SmartTagToolsTests`)
  - `AudioEffector.McpServer.Tests/Tools/StatsToolsTests.cs` (`StatsToolsTests`)

### `IT-IPC-005` MCP 読み取り専用リソースの実ストア参照結合
- **関連原典 ID**: `CN-MCP-008`, `CN-MCP-INV-004`
- **検証観点**:
  - `AudioEffectorResources` が実データディレクトリ配下の各ストアからライブラリ・プレイリスト・統計・EQ 状態を読み取り専用で返却し、副作用を起こさないこと。
- **対応テストクラス**:
  - `AudioEffector.McpServer.Tests/Resources/AudioEffectorResourcesTests.cs` (`AudioEffectorResourcesTests`)

---

## 未カバー結合ギャップ（#1072 対象）

### `IT-IPC-006` 実 Named Pipe 経由の `IpcPlaybackControlGateway` ⇔ `AppIpcServer` ⇔ `PlaybackIpcCommandHandler` 往復結合
- **ステータス**: 未カバー（#1072 対象）
- **関連原典 ID**: `CN-MCP-002`, `CN-MCP-005`, `CN-MCP-009`, `CN-MCP-INV-006`, `CN-PLY-001`
- **ギャップ内容**: `AppIpcServer`・`PlaybackIpcCommandHandler`・`IpcPlaybackControlGateway` を単一テスト内で実 Named Pipe 経由で直結し、ステータス照会・再生制御・音量変更・シーク・キュー操作・異常コマンド時の構造化エラー応答までをエンドツーエンドで往復検証する結合テストが未整備。
