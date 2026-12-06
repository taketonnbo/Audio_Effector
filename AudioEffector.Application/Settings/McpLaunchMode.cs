namespace AudioEffector.Application.Settings;

/// <summary>
/// MCP ツール経由でアプリを起動する際の既定起動モード
/// </summary>
public enum McpLaunchMode
{
    /// <summary>ミニプレイヤー状態で起動（既定値）</summary>
    MiniPlayer,

    /// <summary>通常のメインウィンドウで起動</summary>
    Normal
}
