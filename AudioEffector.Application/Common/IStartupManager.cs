namespace AudioEffector.Application.Common;

/// <summary>
/// OS 起動時のアプリケーション自動起動設定を抽象化するポートインターフェース
/// </summary>
public interface IStartupManager
{
    /// <summary>
    /// OS 起動時の自動起動状態を設定します
    /// </summary>
    /// <param name="enable">有効にする場合は <see langword="true"/>、無効にする場合は <see langword="false"/></param>
    void SetAutoStart(bool enable);
}
