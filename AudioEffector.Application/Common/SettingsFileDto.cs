using System;
using System.Collections.Generic;
using System.Linq;
using AudioEffector.Application.Settings;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.Common;

/// <summary>
/// 既存のフラットな <c>settings.json</c> 形式との完全な後方互換性を維持するための永続化 DTO。
/// Domain 層の不変設定モデル（<see cref="AppSettings"/>）および Application 層のシステム運用設定（<see cref="SystemAppSettings"/>）と相互変換します。
/// </summary>
public sealed class SettingsFileDto
{
    /// <summary>最後に開いていたライブラリのパス</summary>
    public string? LastLibraryPath { get; set; }

    /// <summary>フォルダ管理画面に登録されたクイックアクセスフォルダ一覧</summary>
    public List<QuickAccessFolderEntry>? QuickAccessFolders { get; set; } = new();

    /// <summary>最近スキャンしたフォルダの履歴一覧</summary>
    public List<RecentScannedFolderEntry>? RecentScannedFolders { get; set; } = new();

    /// <summary>再スキャン時に更新日時が変更された既存ファイルのメタデータを再解析するかどうか</summary>
    public bool DetectMetadataChangesOnRescan { get; set; }

    /// <summary>マスター音量（0.0〜1.0）</summary>
    public float Volume { get; set; } = AudioPlaybackSettings.DefaultVolumeValue;

    /// <summary>ノーマライズ（音量正規化）を有効にするかどうか</summary>
    public bool EnableNormalize { get; set; }

    /// <summary>アルバム再生終了後に次のアルバムへ自動移行するかどうか</summary>
    public bool AutoPlayNextAlbum { get; set; } = true;

    /// <summary>OS 起動時に自動起動するかどうか</summary>
    public bool AutoStart { get; set; }

    /// <summary>アプリ起動時に最小化状態で開始するかどうか</summary>
    public bool StartMinimized { get; set; }

    /// <summary>MCP ツール（launch_app）から起動する際の既定起動モード</summary>
    public McpLaunchMode McpDefaultLaunchMode { get; set; } = McpLaunchMode.MiniPlayer;

    /// <summary>オーディオのサンプリングレート（Hz）</summary>
    public int SampleRate { get; set; } = AudioPlaybackSettings.DefaultSampleRate;

    /// <summary>オーディオ再生のバッファサイズ（ミリ秒）</summary>
    public int AudioBufferSizeMs { get; set; } = AudioPlaybackSettings.DefaultAudioBufferSizeMs;

    /// <summary>オーディオ出力モード</summary>
    public AudioOutputMode AudioOutputMode { get; set; } = AudioOutputMode.WasapiShared;

    /// <summary>楽曲本来のサンプリングレートへ自動追従するかどうか</summary>
    public bool FollowSourceSampleRate { get; set; }

    /// <summary>DSD 音源の出力方式</summary>
    public DsdOutputMode DsdOutputMode { get; set; } = DsdOutputMode.PcmConversion;

    /// <summary>音声出力デバイスの識別子（WASAPI MMDevice.ID。null または空白時はシステム既定デバイス）</summary>
    public string? OutputDeviceId { get; set; }

    /// <summary>選択済み音声出力デバイスの表示名（未接続時の UI 案内用）</summary>
    public string? OutputDeviceName { get; set; }

    /// <summary>前回終了時に適用されていたエフェクトプリセットの名前</summary>
    public string? LastUsedEffectPreset { get; set; }

    /// <summary>イコライザーが有効かどうか</summary>
    public bool IsEqualizerEnabled { get; set; } = true;

    /// <summary>イコライザーのプリアンプゲイン（dB）</summary>
    public float EqualizerPreampDb { get; set; }

    /// <summary>イコライザーの最大ブースト量に応じてプリアンプを自動減衰するかどうか</summary>
    public bool EnableEqualizerAutoGain { get; set; } = true;

    /// <summary>イコライザー出力のソフトリミッターを有効にするかどうか</summary>
    public bool EnableEqualizerLimiter { get; set; } = true;

    /// <summary>出力デバイス・スマートタグ・ジャンルに応じたイコライザープリセットの自動切替を有効にするかどうか</summary>
    public bool EnableEqualizerAutoSwitch { get; set; }

    /// <summary>音声出力デバイス識別子／フレンドリ名とイコライザープリセット名の紐づけ辞書</summary>
    public Dictionary<string, string>? EqualizerDevicePresetMappings { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>スマートタグ名とイコライザープリセット名の紐づけ辞書</summary>
    public Dictionary<string, string>? EqualizerTagPresetMappings { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>楽曲ジャンル名とイコライザープリセット名の紐づけ辞書</summary>
    public Dictionary<string, string>? EqualizerGenrePresetMappings { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>データファイル保存先ディレクトリパス</summary>
    public string? DataDirectoryPath { get; set; }

    /// <summary>デバッグ用ログの出力レベル</summary>
    public string LogLevel { get; set; } = SystemAppSettings.DefaultLogLevel;

    /// <summary>デバッグ用ログファイルの保存先ディレクトリパス</summary>
    public string? LogDirectoryPath { get; set; }

    /// <summary>機器転送時に MP4 ファイルを M4A 形式へ自動変換するかどうか</summary>
    public bool ConvertMp4ToM4a { get; set; }

    /// <summary>機器転送時に FLAC ファイルを MP3 形式へ自動変換するかどうか</summary>
    public bool ConvertFlacToMp3 { get; set; }

    /// <summary>LRC 自動生成機能の著作権・利用ガイドラインを確認・承諾済みかどうか</summary>
    public bool HasAcceptedLrcCopyrightGuideline { get; set; }

    /// <summary>LRC 自動生成完了時に初期適用する全体オフセットのデフォルト値（秒）</summary>
    public double LrcDefaultOffsetSeconds { get; set; }

    /// <summary>機器転送時に手動・外部取得 .lrc 歌詞ファイルを同梱転送するかどうか</summary>
    public bool TransferManualLrcFiles { get; set; }

    /// <summary>機器転送時にテキスト強制アライメント生成 .lrc 歌詞ファイルを同梱転送するかどうか</summary>
    public bool TransferTextAlignedLrcFiles { get; set; }

    /// <summary>機器転送時に音声文字起こし生成 .lrc 歌詞ファイルを同梱転送するかどうか</summary>
    public bool TransferTranscribedLrcFiles { get; set; }

    /// <summary>接続機器識別子ごとの既定転送先フォルダパス辞書</summary>
    public Dictionary<string, string>? DeviceDefaultTransferFolders { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>シャッフル再生のカスタマイズ設定</summary>
    public ShuffleSettings? ShuffleSettings { get; set; } = ShuffleSettings.Default;

    /// <summary>
    /// 本 DTO から Domain 層の不変 <see cref="AppSettings"/> を構築します
    /// </summary>
    /// <returns>正規化済みの不変 <see cref="AppSettings"/></returns>
    public AppSettings ToDomainSettings() => new()
    {
        Playback = new AudioPlaybackSettings
        {
            Volume = AudioPlaybackSettings.NormalizeVolume(
                Domain.ValueObjects.Volume.FromFloat(float.IsFinite(Volume) ? Volume : AudioPlaybackSettings.DefaultVolumeValue)),
            SampleRate = SampleRate,
            AudioBufferSizeMs = AudioBufferSizeMs,
            AudioOutputMode = AudioOutputMode,
            FollowSourceSampleRate = FollowSourceSampleRate,
            DsdOutputMode = DsdOutputMode,
            OutputDeviceId = OutputDeviceId,
            OutputDeviceName = string.IsNullOrWhiteSpace(OutputDeviceId) ? null : OutputDeviceName,
            EnableNormalize = EnableNormalize,
            AutoPlayNextAlbum = AutoPlayNextAlbum,
            ShuffleSettings = ShuffleSettings ?? ShuffleSettings.Default,
        },
        Equalizer = new EqualizerSettings
        {
            IsEqualizerEnabled = IsEqualizerEnabled,
            LastUsedEffectPreset = LastUsedEffectPreset,
            PreampGain = Gain.FromDecibels(EqualizerSettings.NormalizePreampDb(EqualizerPreampDb)),
            EnableAutoGain = EnableEqualizerAutoGain,
            EnableLimiter = EnableEqualizerLimiter,
            EnableAutoSwitch = EnableEqualizerAutoSwitch,
            DevicePresetMappings = EqualizerDevicePresetMappings is not null
                ? EqualizerDevicePresetMappings
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            TagPresetMappings = EqualizerTagPresetMappings is not null
                ? EqualizerTagPresetMappings
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            GenrePresetMappings = EqualizerGenrePresetMappings is not null
                ? EqualizerGenrePresetMappings
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
        },
        Library = new LibrarySettings
        {
            LastLibraryPath = FolderPath.TryCreate(LastLibraryPath),
            QuickAccessFolders = QuickAccessFolders ?? new List<QuickAccessFolderEntry>(),
            RecentScannedFolders = RecentScannedFolders ?? new List<RecentScannedFolderEntry>(),
            DetectMetadataChangesOnRescan = DetectMetadataChangesOnRescan,
        },
        DeviceTransfer = new DeviceTransferSettings
        {
            ConvertMp4ToM4a = ConvertMp4ToM4a,
            ConvertFlacToMp3 = ConvertFlacToMp3,
            TransferManualLrcFiles = TransferManualLrcFiles,
            TransferTextAlignedLrcFiles = TransferTextAlignedLrcFiles,
            TransferTranscribedLrcFiles = TransferTranscribedLrcFiles,
            DeviceDefaultTransferFolders = DeviceDefaultTransferFolders is not null
                ? DeviceDefaultTransferFolders
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
        },
        LrcGeneration = new LrcGenerationSettings
        {
            HasAcceptedCopyrightGuideline = HasAcceptedLrcCopyrightGuideline,
            DefaultOffsetSeconds = LrcDefaultOffsetSeconds,
        },
    };

    /// <summary>
    /// 本 DTO から Application 層の不変 <see cref="SystemAppSettings"/> を構築します
    /// </summary>
    /// <returns>正規化済みの不変 <see cref="SystemAppSettings"/></returns>
    public SystemAppSettings ToSystemSettings() => new()
    {
        DataDirectoryPath = DataDirectoryPath,
        LogLevel = LogLevel,
        LogDirectoryPath = LogDirectoryPath,
        AutoStart = AutoStart,
        StartMinimized = StartMinimized,
        McpDefaultLaunchMode = McpDefaultLaunchMode,
    };

    /// <summary>
    /// Domain 層の <see cref="AppSettings"/> を本 DTO の該当プロパティへ反映します（システム運用設定項目は保持します）
    /// </summary>
    /// <param name="domainSettings">反映元のドメイン設定</param>
    public void ApplyDomainSettings(AppSettings domainSettings)
    {
        ArgumentNullException.ThrowIfNull(domainSettings);

        AudioPlaybackSettings playback = domainSettings.Playback;
        EqualizerSettings equalizer = domainSettings.Equalizer;
        LibrarySettings library = domainSettings.Library;
        DeviceTransferSettings transfer = domainSettings.DeviceTransfer;
        LrcGenerationSettings lrc = domainSettings.LrcGeneration;

        LastLibraryPath = library.LastLibraryPath?.Value;
        QuickAccessFolders = library.QuickAccessFolders.ToList();
        RecentScannedFolders = library.RecentScannedFolders.ToList();
        DetectMetadataChangesOnRescan = library.DetectMetadataChangesOnRescan;

        Volume = playback.Volume.Value;
        EnableNormalize = playback.EnableNormalize;
        AutoPlayNextAlbum = playback.AutoPlayNextAlbum;
        SampleRate = playback.SampleRate;
        AudioBufferSizeMs = playback.AudioBufferSizeMs;
        AudioOutputMode = playback.AudioOutputMode;
        FollowSourceSampleRate = playback.FollowSourceSampleRate;
        DsdOutputMode = playback.DsdOutputMode;
        OutputDeviceId = playback.OutputDeviceId;
        OutputDeviceName = playback.OutputDeviceName;
        ShuffleSettings = playback.ShuffleSettings;

        LastUsedEffectPreset = equalizer.LastUsedEffectPreset;
        IsEqualizerEnabled = equalizer.IsEqualizerEnabled;
        EqualizerPreampDb = equalizer.PreampGain.Value;
        EnableEqualizerAutoGain = equalizer.EnableAutoGain;
        EnableEqualizerLimiter = equalizer.EnableLimiter;
        EnableEqualizerAutoSwitch = equalizer.EnableAutoSwitch;
        EqualizerDevicePresetMappings = new Dictionary<string, string>(equalizer.DevicePresetMappings, StringComparer.OrdinalIgnoreCase);
        EqualizerTagPresetMappings = new Dictionary<string, string>(equalizer.TagPresetMappings, StringComparer.OrdinalIgnoreCase);
        EqualizerGenrePresetMappings = new Dictionary<string, string>(equalizer.GenrePresetMappings, StringComparer.OrdinalIgnoreCase);

        ConvertMp4ToM4a = transfer.ConvertMp4ToM4a;
        ConvertFlacToMp3 = transfer.ConvertFlacToMp3;
        TransferManualLrcFiles = transfer.TransferManualLrcFiles;
        TransferTextAlignedLrcFiles = transfer.TransferTextAlignedLrcFiles;
        TransferTranscribedLrcFiles = transfer.TransferTranscribedLrcFiles;
        DeviceDefaultTransferFolders = new Dictionary<string, string>(transfer.DeviceDefaultTransferFolders, StringComparer.OrdinalIgnoreCase);

        HasAcceptedLrcCopyrightGuideline = lrc.HasAcceptedCopyrightGuideline;
        LrcDefaultOffsetSeconds = lrc.DefaultOffsetSeconds;
    }

    /// <summary>
    /// Application 層の <see cref="SystemAppSettings"/> を本 DTO の該当プロパティへ反映します（ドメイン設定項目は保持します）
    /// </summary>
    /// <param name="systemSettings">反映元のシステム運用設定</param>
    public void ApplySystemSettings(SystemAppSettings systemSettings)
    {
        ArgumentNullException.ThrowIfNull(systemSettings);

        DataDirectoryPath = systemSettings.DataDirectoryPath;
        LogLevel = systemSettings.LogLevel;
        LogDirectoryPath = systemSettings.LogDirectoryPath;
        AutoStart = systemSettings.AutoStart;
        StartMinimized = systemSettings.StartMinimized;
        McpDefaultLaunchMode = systemSettings.McpDefaultLaunchMode;
    }

    /// <summary>
    /// Domain 設定とシステム運用設定の両方からフラットな <see cref="SettingsFileDto"/> を生成します
    /// </summary>
    /// <param name="domainSettings">ドメイン設定（null 時は既定値）</param>
    /// <param name="systemSettings">システム運用設定（null 時は既定値）</param>
    /// <returns>構築された <see cref="SettingsFileDto"/></returns>
    public static SettingsFileDto FromModels(AppSettings? domainSettings = null, SystemAppSettings? systemSettings = null)
    {
        var dto = new SettingsFileDto();
        dto.ApplyDomainSettings(domainSettings ?? AppSettings.Default);
        dto.ApplySystemSettings(systemSettings ?? SystemAppSettings.Default);
        return dto;
    }
}
