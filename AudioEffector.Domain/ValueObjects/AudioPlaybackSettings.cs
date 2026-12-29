using System;
using AudioEffector.Domain.Enums;

namespace AudioEffector.Domain.ValueObjects;

/// <summary>
/// オーディオ再生・出力方式・シャッフルに関する不変の設定値オブジェクト
/// </summary>
public sealed record AudioPlaybackSettings
{
    /// <summary>既定のマスター音量（0.0〜1.0）</summary>
    public const float DefaultVolumeValue = 1.0f;

    /// <summary>既定のサンプリングレート（Hz）</summary>
    public const int DefaultSampleRate = 44100;

    /// <summary>既定のオーディオバッファサイズ（ミリ秒）</summary>
    public const int DefaultAudioBufferSizeMs = 100;

    /// <summary>
    /// 既定値で構成された共有インスタンス
    /// </summary>
    public static AudioPlaybackSettings Default { get; } = new();

    private readonly Volume _volume = Volume.FromFloat(DefaultVolumeValue);
    private readonly int _sampleRate = DefaultSampleRate;
    private readonly int _audioBufferSizeMs = DefaultAudioBufferSizeMs;
    private readonly AudioOutputMode _audioOutputMode = AudioOutputMode.WasapiShared;
    private readonly DsdOutputMode _dsdOutputMode = DsdOutputMode.PcmConversion;
    private readonly string? _outputDeviceId;
    private readonly string? _outputDeviceName;
    private readonly ShuffleSettings _shuffleSettings = ShuffleSettings.Default;

    /// <summary>
    /// マスター音量（0.0〜1.0、既定: 1.0）
    /// </summary>
    public Volume Volume
    {
        get => _volume;
        init => _volume = NormalizeVolume(value);
    }

    /// <summary>
    /// オーディオのサンプリングレート（Hz、既定: 44100）
    /// </summary>
    public int SampleRate
    {
        get => _sampleRate;
        init => _sampleRate = value > 0 ? value : DefaultSampleRate;
    }

    /// <summary>
    /// オーディオ再生のバッファサイズ（ミリ秒、既定: 100）
    /// </summary>
    public int AudioBufferSizeMs
    {
        get => _audioBufferSizeMs;
        init => _audioBufferSizeMs = value > 0 ? value : DefaultAudioBufferSizeMs;
    }

    /// <summary>
    /// オーディオ出力モード（既定: WASAPI 共有モード）
    /// </summary>
    public AudioOutputMode AudioOutputMode
    {
        get => _audioOutputMode;
        init => _audioOutputMode = Enum.IsDefined(value) ? value : AudioOutputMode.WasapiShared;
    }

    /// <summary>
    /// 楽曲本来のサンプリングレートへ自動追従し不要なリサンプリングをバイパスするかどうか
    /// </summary>
    public bool FollowSourceSampleRate { get; init; }

    /// <summary>
    /// DSD 音源の出力方式（既定: リアルタイム PCM 変換）
    /// </summary>
    public DsdOutputMode DsdOutputMode
    {
        get => _dsdOutputMode;
        init => _dsdOutputMode = Enum.IsDefined(value) ? value : DsdOutputMode.PcmConversion;
    }

    /// <summary>
    /// 音声出力デバイスの識別子（WASAPI <c>MMDevice.ID</c>。<see langword="null"/> または空白はシステム既定デバイスを意味する）
    /// </summary>
    public string? OutputDeviceId
    {
        get => _outputDeviceId;
        init => _outputDeviceId = NormalizeOptionalText(value);
    }

    /// <summary>
    /// 選択済み音声出力デバイスの表示名（未接続時の UI 案内用。システム既定時は <see langword="null"/>）
    /// </summary>
    public string? OutputDeviceName
    {
        get => _outputDeviceName;
        init => _outputDeviceName = NormalizeOptionalText(value);
    }

    /// <summary>
    /// ノーマライズ（音量正規化）を有効にするかどうか
    /// </summary>
    public bool EnableNormalize { get; init; }

    /// <summary>
    /// アルバム再生終了後に次のアルバムへ自動移行（再生キュー追加・再生継続）するかどうか（既定: true）
    /// </summary>
    public bool AutoPlayNextAlbum { get; init; } = true;

    /// <summary>
    /// シャッフル再生のカスタマイズ設定（モード、連続性・分散、再生回数バランス）
    /// </summary>
    public ShuffleSettings ShuffleSettings
    {
        get => _shuffleSettings;
        init => _shuffleSettings = value ?? ShuffleSettings.Default;
    }

    /// <summary>
    /// マスター音量を更新した新しい <see cref="AudioPlaybackSettings"/> を返します
    /// </summary>
    /// <param name="volume">新しい音量値オブジェクト</param>
    /// <returns>更新された <see cref="AudioPlaybackSettings"/></returns>
    public AudioPlaybackSettings WithVolume(Volume volume) => this with { Volume = volume };

    /// <summary>
    /// float 値のマスター音量を更新した新しい <see cref="AudioPlaybackSettings"/> を返します
    /// </summary>
    /// <param name="volume">新しい音量値（0.0〜1.0）</param>
    /// <returns>更新された <see cref="AudioPlaybackSettings"/></returns>
    public AudioPlaybackSettings WithVolume(float volume) =>
        this with { Volume = NormalizeVolume(Volume.FromFloat(float.IsFinite(volume) ? volume : DefaultVolumeValue)) };

    /// <summary>
    /// サンプリングレートを更新した新しい <see cref="AudioPlaybackSettings"/> を返します
    /// </summary>
    /// <param name="sampleRate">新しいサンプリングレート（Hz）</param>
    /// <returns>更新された <see cref="AudioPlaybackSettings"/></returns>
    public AudioPlaybackSettings WithSampleRate(int sampleRate) => this with { SampleRate = sampleRate };

    /// <summary>
    /// オーディオバッファサイズを更新した新しい <see cref="AudioPlaybackSettings"/> を返します
    /// </summary>
    /// <param name="audioBufferSizeMs">新しいバッファサイズ（ミリ秒）</param>
    /// <returns>更新された <see cref="AudioPlaybackSettings"/></returns>
    public AudioPlaybackSettings WithAudioBufferSizeMs(int audioBufferSizeMs) => this with { AudioBufferSizeMs = audioBufferSizeMs };

    /// <summary>
    /// オーディオ出力モードを更新した新しい <see cref="AudioPlaybackSettings"/> を返します
    /// </summary>
    /// <param name="audioOutputMode">新しい出力モード</param>
    /// <returns>更新された <see cref="AudioPlaybackSettings"/></returns>
    public AudioPlaybackSettings WithAudioOutputMode(AudioOutputMode audioOutputMode) => this with { AudioOutputMode = audioOutputMode };

    /// <summary>
    /// ソースサンプルレート追従設定を更新した新しい <see cref="AudioPlaybackSettings"/> を返します
    /// </summary>
    /// <param name="followSourceSampleRate">自動追従を有効にする場合は true</param>
    /// <returns>更新された <see cref="AudioPlaybackSettings"/></returns>
    public AudioPlaybackSettings WithFollowSourceSampleRate(bool followSourceSampleRate) =>
        this with { FollowSourceSampleRate = followSourceSampleRate };

    /// <summary>
    /// DSD 出力方式を更新した新しい <see cref="AudioPlaybackSettings"/> を返します
    /// </summary>
    /// <param name="dsdOutputMode">新しい DSD 出力方式</param>
    /// <returns>更新された <see cref="AudioPlaybackSettings"/></returns>
    public AudioPlaybackSettings WithDsdOutputMode(DsdOutputMode dsdOutputMode) => this with { DsdOutputMode = dsdOutputMode };

    /// <summary>
    /// 音声出力デバイス識別子および表示名を更新した新しい <see cref="AudioPlaybackSettings"/> を返します
    /// </summary>
    /// <param name="outputDeviceId">出力デバイス識別子（<see langword="null"/> または空白時はシステム既定デバイス）</param>
    /// <param name="outputDeviceName">出力デバイス表示名（システム既定時は自動的に <see langword="null"/> に正規化）</param>
    /// <returns>更新された <see cref="AudioPlaybackSettings"/></returns>
    public AudioPlaybackSettings WithOutputDevice(string? outputDeviceId, string? outputDeviceName = null)
    {
        string? normalizedId = NormalizeOptionalText(outputDeviceId);
        return this with
        {
            OutputDeviceId = normalizedId,
            OutputDeviceName = normalizedId is null ? null : NormalizeOptionalText(outputDeviceName),
        };
    }

    /// <summary>
    /// ノーマライズ設定を更新した新しい <see cref="AudioPlaybackSettings"/> を返します
    /// </summary>
    /// <param name="enableNormalize">ノーマライズを有効にする場合は true</param>
    /// <returns>更新された <see cref="AudioPlaybackSettings"/></returns>
    public AudioPlaybackSettings WithEnableNormalize(bool enableNormalize) => this with { EnableNormalize = enableNormalize };

    /// <summary>
    /// 次アルバム自動再生設定を更新した新しい <see cref="AudioPlaybackSettings"/> を返します
    /// </summary>
    /// <param name="autoPlayNextAlbum">自動再生を有効にする場合は true</param>
    /// <returns>更新された <see cref="AudioPlaybackSettings"/></returns>
    public AudioPlaybackSettings WithAutoPlayNextAlbum(bool autoPlayNextAlbum) => this with { AutoPlayNextAlbum = autoPlayNextAlbum };

    /// <summary>
    /// シャッフル設定を更新した新しい <see cref="AudioPlaybackSettings"/> を返します
    /// </summary>
    /// <param name="shuffleSettings">新しいシャッフル設定（null 時は既定値）</param>
    /// <returns>更新された <see cref="AudioPlaybackSettings"/></returns>
    public AudioPlaybackSettings WithShuffleSettings(ShuffleSettings? shuffleSettings) =>
        this with { ShuffleSettings = shuffleSettings ?? ShuffleSettings.Default };

    /// <summary>
    /// 音量値を安全に正規化します（NaN / Infinity は既定値 1.0 へフォールバック）
    /// </summary>
    /// <param name="value">正規化対象の音量値オブジェクト</param>
    /// <returns>正規化済みの <see cref="Volume"/></returns>
    public static Volume NormalizeVolume(Volume value)
    {
        if (!float.IsFinite(value.Value))
        {
            return Volume.FromFloat(DefaultVolumeValue, value.IsMuted);
        }

        return Volume.FromFloat(value.Value, value.IsMuted);
    }

    private static string? NormalizeOptionalText(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
