using System;
using System.Threading;
using System.Threading.Tasks;

namespace AudioEffector.Presentation.Settings;

/// <summary>
/// プレゼンテーション層（UI レイアウト・テーマ・描画・ウィンドウ・ショートカット）設定の読み込み・保存を行うサービスインターフェース
/// </summary>
public interface IUiSettingsService
{
    /// <summary>
    /// UI 設定を同期的に読み込みます
    /// </summary>
    /// <returns>読み込んだ UI 設定</returns>
    UiSettings LoadSettings();

    /// <summary>
    /// UI 設定を同期的に保存します
    /// </summary>
    /// <param name="settings">保存する UI 設定</param>
    void SaveSettings(UiSettings settings);

    /// <summary>
    /// UI 設定を非同期で読み込みます
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>読み込んだ UI 設定を含むタスク</returns>
    Task<UiSettings> LoadSettingsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// UI 設定を非同期で保存します
    /// </summary>
    /// <param name="settings">保存する UI 設定</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>保存処理を表す非同期タスク</returns>
    Task SaveSettingsAsync(UiSettings settings, CancellationToken cancellationToken = default);

    /// <summary>
    /// 最新の UI 設定に指定の変更を適用して保存します
    /// </summary>
    /// <param name="update">変更する項目を設定する処理</param>
    void UpdateSettings(Action<UiSettings> update);

    /// <summary>
    /// 最新の UI 設定に指定の変更を適用して非同期で保存します
    /// </summary>
    /// <param name="update">変更する項目を設定する処理</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>更新処理を表すタスク</returns>
    Task UpdateSettingsAsync(Action<UiSettings> update, CancellationToken cancellationToken = default);

    /// <summary>
    /// 保持している UI 設定のメモリキャッシュを無効化し、次回読み込み時にディスクから再取得させます
    /// </summary>
    void InvalidateCache()
    {
    }
}
