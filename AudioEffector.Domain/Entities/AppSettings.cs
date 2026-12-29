using System;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Entities;

/// <summary>
/// 音楽再生・イコライザー・ライブラリ・機器転送・LRC 生成に関するドメイン設定を束ねる不変のルート設定モデル
/// </summary>
public sealed record AppSettings
{
    /// <summary>
    /// すべての設定が既定値で構成された共有インスタンス
    /// </summary>
    public static AppSettings Default { get; } = new();

    private readonly AudioPlaybackSettings _playback = AudioPlaybackSettings.Default;
    private readonly EqualizerSettings _equalizer = EqualizerSettings.Default;
    private readonly LibrarySettings _library = LibrarySettings.Default;
    private readonly DeviceTransferSettings _deviceTransfer = DeviceTransferSettings.Default;
    private readonly LrcGenerationSettings _lrcGeneration = LrcGenerationSettings.Default;

    /// <summary>
    /// オーディオ再生・出力方式・シャッフルに関する不変設定
    /// </summary>
    public AudioPlaybackSettings Playback
    {
        get => _playback;
        init => _playback = value ?? AudioPlaybackSettings.Default;
    }

    /// <summary>
    /// イコライザー DSP・プリセット・自動切替ルールに関する不変設定
    /// </summary>
    public EqualizerSettings Equalizer
    {
        get => _equalizer;
        init => _equalizer = value ?? EqualizerSettings.Default;
    }

    /// <summary>
    /// ライブラリ参照パス・クイックアクセス・最近のスキャン履歴に関する不変設定
    /// </summary>
    public LibrarySettings Library
    {
        get => _library;
        init => _library = value ?? LibrarySettings.Default;
    }

    /// <summary>
    /// 外部機器転送時の音声変換・歌詞同梱・機器別既定転送先に関する不変設定
    /// </summary>
    public DeviceTransferSettings DeviceTransfer
    {
        get => _deviceTransfer;
        init => _deviceTransfer = value ?? DeviceTransferSettings.Default;
    }

    /// <summary>
    /// LRC 歌詞自動生成に関する不変設定
    /// </summary>
    public LrcGenerationSettings LrcGeneration
    {
        get => _lrcGeneration;
        init => _lrcGeneration = value ?? LrcGenerationSettings.Default;
    }

    /// <summary>
    /// オーディオ再生設定を置換した新しい <see cref="AppSettings"/> を返します
    /// </summary>
    /// <param name="playback">新しいオーディオ再生設定（null 時は既定値）</param>
    /// <returns>更新された <see cref="AppSettings"/></returns>
    public AppSettings WithPlayback(AudioPlaybackSettings? playback) =>
        this with { Playback = playback ?? AudioPlaybackSettings.Default };

    /// <summary>
    /// オーディオ再生設定を変換関数で更新した新しい <see cref="AppSettings"/> を返します
    /// </summary>
    /// <param name="update">現在の <see cref="AudioPlaybackSettings"/> から更新後の設定を返す関数</param>
    /// <returns>更新された <see cref="AppSettings"/></returns>
    public AppSettings WithPlayback(Func<AudioPlaybackSettings, AudioPlaybackSettings> update)
    {
        ArgumentNullException.ThrowIfNull(update);
        return this with { Playback = update(Playback) ?? AudioPlaybackSettings.Default };
    }

    /// <summary>
    /// イコライザー設定を置換した新しい <see cref="AppSettings"/> を返します
    /// </summary>
    /// <param name="equalizer">新しいイコライザー設定（null 時は既定値）</param>
    /// <returns>更新された <see cref="AppSettings"/></returns>
    public AppSettings WithEqualizer(EqualizerSettings? equalizer) =>
        this with { Equalizer = equalizer ?? EqualizerSettings.Default };

    /// <summary>
    /// イコライザー設定を変換関数で更新した新しい <see cref="AppSettings"/> を返します
    /// </summary>
    /// <param name="update">現在の <see cref="EqualizerSettings"/> から更新後の設定を返す関数</param>
    /// <returns>更新された <see cref="AppSettings"/></returns>
    public AppSettings WithEqualizer(Func<EqualizerSettings, EqualizerSettings> update)
    {
        ArgumentNullException.ThrowIfNull(update);
        return this with { Equalizer = update(Equalizer) ?? EqualizerSettings.Default };
    }

    /// <summary>
    /// ライブラリ設定を置換した新しい <see cref="AppSettings"/> を返します
    /// </summary>
    /// <param name="library">新しいライブラリ設定（null 時は既定値）</param>
    /// <returns>更新された <see cref="AppSettings"/></returns>
    public AppSettings WithLibrary(LibrarySettings? library) =>
        this with { Library = library ?? LibrarySettings.Default };

    /// <summary>
    /// ライブラリ設定を変換関数で更新した新しい <see cref="AppSettings"/> を返します
    /// </summary>
    /// <param name="update">現在の <see cref="LibrarySettings"/> から更新後の設定を返す関数</param>
    /// <returns>更新された <see cref="AppSettings"/></returns>
    public AppSettings WithLibrary(Func<LibrarySettings, LibrarySettings> update)
    {
        ArgumentNullException.ThrowIfNull(update);
        return this with { Library = update(Library) ?? LibrarySettings.Default };
    }

    /// <summary>
    /// 機器転送設定を置換した新しい <see cref="AppSettings"/> を返します
    /// </summary>
    /// <param name="deviceTransfer">新しい機器転送設定（null 時は既定値）</param>
    /// <returns>更新された <see cref="AppSettings"/></returns>
    public AppSettings WithDeviceTransfer(DeviceTransferSettings? deviceTransfer) =>
        this with { DeviceTransfer = deviceTransfer ?? DeviceTransferSettings.Default };

    /// <summary>
    /// 機器転送設定を変換関数で更新した新しい <see cref="AppSettings"/> を返します
    /// </summary>
    /// <param name="update">現在の <see cref="DeviceTransferSettings"/> から更新後の設定を返す関数</param>
    /// <returns>更新された <see cref="AppSettings"/></returns>
    public AppSettings WithDeviceTransfer(Func<DeviceTransferSettings, DeviceTransferSettings> update)
    {
        ArgumentNullException.ThrowIfNull(update);
        return this with { DeviceTransfer = update(DeviceTransfer) ?? DeviceTransferSettings.Default };
    }

    /// <summary>
    /// LRC 自動生成設定を置換した新しい <see cref="AppSettings"/> を返します
    /// </summary>
    /// <param name="lrcGeneration">新しい LRC 自動生成設定（null 時は既定値）</param>
    /// <returns>更新された <see cref="AppSettings"/></returns>
    public AppSettings WithLrcGeneration(LrcGenerationSettings? lrcGeneration) =>
        this with { LrcGeneration = lrcGeneration ?? LrcGenerationSettings.Default };

    /// <summary>
    /// LRC 自動生成設定を変換関数で更新した新しい <see cref="AppSettings"/> を返します
    /// </summary>
    /// <param name="update">現在の <see cref="LrcGenerationSettings"/> から更新後の設定を返す関数</param>
    /// <returns>更新された <see cref="AppSettings"/></returns>
    public AppSettings WithLrcGeneration(Func<LrcGenerationSettings, LrcGenerationSettings> update)
    {
        ArgumentNullException.ThrowIfNull(update);
        return this with { LrcGeneration = update(LrcGeneration) ?? LrcGenerationSettings.Default };
    }
}
