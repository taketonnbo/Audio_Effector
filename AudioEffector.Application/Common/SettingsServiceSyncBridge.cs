using System;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Domain.Entities;

namespace AudioEffector.Application.Common;

/// <summary>
/// 同期契約を維持する内部・既存補助コードから <see cref="ISettingsService"/> の非同期 API をデッドロックなしで実行するための内部ブリッジ
/// </summary>
internal static class SettingsServiceSyncBridge
{
    /// <summary>
    /// 現在の設定を同期的に読み込みます。
    /// </summary>
    /// <param name="settingsService">設定サービス</param>
    /// <returns>読み込まれたアプリ設定</returns>
    internal static AppSettings LoadSettings(ISettingsService settingsService)
    {
        ArgumentNullException.ThrowIfNull(settingsService);
        return RunSync(() => settingsService.LoadSettingsAsync());
    }

    /// <summary>
    /// 設定変更を同期的に反映して保存します。
    /// </summary>
    /// <param name="settingsService">設定サービス</param>
    /// <param name="update">設定更新デリゲート</param>
    internal static void UpdateSettings(ISettingsService settingsService, Func<AppSettings, AppSettings> update)
    {
        ArgumentNullException.ThrowIfNull(settingsService);
        ArgumentNullException.ThrowIfNull(update);
        RunSync(() => settingsService.UpdateSettingsAsync(update));
    }

    private static T RunSync<T>(Func<Task<T>> asyncFunc)
    {
        if (SynchronizationContext.Current == null)
        {
            return asyncFunc().GetAwaiter().GetResult();
        }

        return Task.Run(asyncFunc).GetAwaiter().GetResult();
    }

    private static void RunSync(Func<Task> asyncFunc)
    {
        if (SynchronizationContext.Current == null)
        {
            asyncFunc().GetAwaiter().GetResult();
            return;
        }

        Task.Run(asyncFunc).GetAwaiter().GetResult();
    }
}
