using System;

namespace AudioEffector.Application.Settings;

/// <summary>
/// ログ出力・データ保存先・OS 自動起動・MCP 既定起動モード等のシステム運用設定を保持する不変モデル
/// </summary>
public sealed record SystemAppSettings
{
    /// <summary>
    /// 既定のログ出力レベル
    /// </summary>
    public const string DefaultLogLevel = "Info";

    /// <summary>
    /// 既定値で構成された共有インスタンス
    /// </summary>
    public static SystemAppSettings Default { get; } = new();

    private readonly string _logLevel = DefaultLogLevel;
    private readonly McpLaunchMode _mcpDefaultLaunchMode = McpLaunchMode.MiniPlayer;

    /// <summary>
    /// ユーザープリセット・プレイリスト・お気に入り・再生履歴などのデータファイル保存先ディレクトリパス（未指定時は既定の AppData\AudioEffector）
    /// </summary>
    public string? DataDirectoryPath { get; init; }

    /// <summary>
    /// デバッグ用ログの出力レベル（Trace / Debug / Info / Warn / Error / Off、既定値は Info）
    /// </summary>
    public string LogLevel
    {
        get => _logLevel;
        init => _logLevel = string.IsNullOrWhiteSpace(value) ? DefaultLogLevel : value.Trim();
    }

    /// <summary>
    /// デバッグ用ログファイルの保存先ディレクトリパス（未指定時は実行フォルダ配下の logs）
    /// </summary>
    public string? LogDirectoryPath { get; init; }

    /// <summary>
    /// OS 起動時に自動起動するかどうか
    /// </summary>
    public bool AutoStart { get; init; }

    /// <summary>
    /// アプリ起動時に最小化状態で開始するかどうか
    /// </summary>
    public bool StartMinimized { get; init; }

    /// <summary>
    /// MCP ツール（launch_app）から起動する際の既定起動モード
    /// </summary>
    public McpLaunchMode McpDefaultLaunchMode
    {
        get => _mcpDefaultLaunchMode;
        init => _mcpDefaultLaunchMode = Enum.IsDefined(value) ? value : McpLaunchMode.MiniPlayer;
    }

    /// <summary>
    /// データ保存先ディレクトリパスを更新した新しい <see cref="SystemAppSettings"/> を返します
    /// </summary>
    /// <param name="dataDirectoryPath">新しいデータ保存先ディレクトリパス</param>
    /// <returns>更新された <see cref="SystemAppSettings"/></returns>
    public SystemAppSettings WithDataDirectoryPath(string? dataDirectoryPath) =>
        this with { DataDirectoryPath = dataDirectoryPath };

    /// <summary>
    /// ログ出力レベルを更新した新しい <see cref="SystemAppSettings"/> を返します
    /// </summary>
    /// <param name="logLevel">新しいログ出力レベル</param>
    /// <returns>更新された <see cref="SystemAppSettings"/></returns>
    public SystemAppSettings WithLogLevel(string? logLevel) =>
        this with { LogLevel = string.IsNullOrWhiteSpace(logLevel) ? DefaultLogLevel : logLevel.Trim() };

    /// <summary>
    /// ログ保存先ディレクトリパスを更新した新しい <see cref="SystemAppSettings"/> を返します
    /// </summary>
    /// <param name="logDirectoryPath">新しいログ保存先ディレクトリパス</param>
    /// <returns>更新された <see cref="SystemAppSettings"/></returns>
    public SystemAppSettings WithLogDirectoryPath(string? logDirectoryPath) =>
        this with { LogDirectoryPath = logDirectoryPath };

    /// <summary>
    /// OS 自動起動設定を更新した新しい <see cref="SystemAppSettings"/> を返します
    /// </summary>
    /// <param name="autoStart">自動起動を有効にする場合は true</param>
    /// <returns>更新された <see cref="SystemAppSettings"/></returns>
    public SystemAppSettings WithAutoStart(bool autoStart) =>
        this with { AutoStart = autoStart };

    /// <summary>
    /// 最小化起動設定を更新した新しい <see cref="SystemAppSettings"/> を返します
    /// </summary>
    /// <param name="startMinimized">最小化状態で起動する場合は true</param>
    /// <returns>更新された <see cref="SystemAppSettings"/></returns>
    public SystemAppSettings WithStartMinimized(bool startMinimized) =>
        this with { StartMinimized = startMinimized };

    /// <summary>
    /// MCP 既定起動モードを更新した新しい <see cref="SystemAppSettings"/> を返します
    /// </summary>
    /// <param name="launchMode">新しい MCP 既定起動モード</param>
    /// <returns>更新された <see cref="SystemAppSettings"/></returns>
    public SystemAppSettings WithMcpDefaultLaunchMode(McpLaunchMode launchMode) =>
        this with { McpDefaultLaunchMode = launchMode };
}
