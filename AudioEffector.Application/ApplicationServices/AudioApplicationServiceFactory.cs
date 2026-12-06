using AudioEffector.Application.Common;
using AudioEffector.Domain.Repositories;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// 低レベルオーディオサービス（<see cref="IAudioService"/>）を委譲先としてラップする
/// <see cref="AudioApplicationService"/> インスタンスを生成する専用ファクトリです。
/// </summary>
public static class AudioApplicationServiceFactory
{
    /// <summary>
    /// 既存の <see cref="IAudioService"/> を委譲先として使用する <see cref="AudioApplicationService"/> を生成します
    /// （非 DI フォールバックおよび単体テスト用）。
    /// </summary>
    /// <param name="audioService">委譲先の低レベルオーディオサービス。</param>
    /// <param name="eventBus">イベントバス（省略可）。</param>
    /// <param name="trackRepository">トラックリポジトリ（省略可）。</param>
    /// <returns>生成された <see cref="AudioApplicationService"/> インスタンス。</returns>
    public static AudioApplicationService CreateForAudioService(
        IAudioService audioService,
        IEventBus? eventBus = null,
        ITrackRepository? trackRepository = null)
    {
        return new AudioApplicationService(audioService, eventBus, trackRepository);
    }
}
