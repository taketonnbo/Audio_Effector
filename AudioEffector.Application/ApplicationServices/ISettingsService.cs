using System;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Application.Settings;
using AudioEffector.Domain.Entities;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// アプリケーションのドメイン設定およびシステム運用設定の読み込み・保存を行うサービスインターフェース
/// </summary>
public interface ISettingsService
{
    /// <summary>
    /// ドメイン設定を非同期で読み込みます
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>読み込んだ不変ドメイン設定を含むタスク</returns>
    [LogDescription("アプリケーション設定を非同期で読み込みます")]
    Task<AppSettings> LoadSettingsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// ドメイン設定を非同期で保存します
    /// </summary>
    /// <param name="settings">保存するドメイン設定</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>保存処理を表す非同期タスク</returns>
    [LogDescription("アプリケーション設定を非同期で保存します")]
    Task SaveSettingsAsync(AppSettings settings, CancellationToken cancellationToken = default);

    /// <summary>
    /// 最新のドメイン設定に対して不変変換関数を適用して非同期で保存します
    /// </summary>
    /// <param name="update">現在の設定から更新後の設定を返す変換関数</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>更新処理を表すタスク</returns>
    Task UpdateSettingsAsync(Func<AppSettings, AppSettings> update, CancellationToken cancellationToken = default);

    /// <summary>
    /// システム運用設定を非同期で読み込みます
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>読み込んだ不変システム運用設定を含むタスク</returns>
    [LogDescription("システム運用設定を非同期で読み込みます")]
    Task<SystemAppSettings> LoadSystemSettingsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// システム運用設定を非同期で保存します
    /// </summary>
    /// <param name="settings">保存するシステム運用設定</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>保存処理を表す非同期タスク</returns>
    [LogDescription("システム運用設定を非同期で保存します")]
    Task SaveSystemSettingsAsync(SystemAppSettings settings, CancellationToken cancellationToken = default);

    /// <summary>
    /// 最新のシステム運用設定に対して不変変換関数を適用して非同期で保存します
    /// </summary>
    /// <param name="update">現在のシステム運用設定から更新後の設定を返す変換関数</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>更新処理を表すタスク</returns>
    Task UpdateSystemSettingsAsync(Func<SystemAppSettings, SystemAppSettings> update, CancellationToken cancellationToken = default);
}
