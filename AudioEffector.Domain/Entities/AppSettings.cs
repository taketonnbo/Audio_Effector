using System;
using System.Collections.Generic;

namespace AudioEffector.Domain.Entities;

/// <summary>
/// アプリケーションのドメイン・オーディオ・ライブラリ・システム設定情報を保持するモデルクラス
/// </summary>
public class AppSettings
{
    /// <summary>
    /// 最後に開いていたライブラリのパス
    /// </summary>
    public string? LastLibraryPath { get; set; }

    /// <summary>
    /// 最近スキャンしたフォルダ履歴の最大保持件数
    /// </summary>
    public const int MaxRecentScannedFolders = 10;

    private List<QuickAccessFolderEntry> _quickAccessFolders = new();
    private List<RecentScannedFolderEntry> _recentScannedFolders = new();

    /// <summary>
    /// フォルダ管理画面に登録されたクイックアクセスフォルダ一覧
    /// </summary>
    public List<QuickAccessFolderEntry> QuickAccessFolders
    {
        get => _quickAccessFolders;
        set => _quickAccessFolders = NormalizeQuickAccessFolders(value);
    }

    /// <summary>
    /// 最近スキャンしたフォルダの履歴一覧（新しい順、最大 <see cref="MaxRecentScannedFolders"/> 件）
    /// </summary>
    public List<RecentScannedFolderEntry> RecentScannedFolders
    {
        get => _recentScannedFolders;
        set => _recentScannedFolders = NormalizeRecentScannedFolders(value);
    }

    private static List<QuickAccessFolderEntry> NormalizeQuickAccessFolders(List<QuickAccessFolderEntry>? source)
    {
        var result = new List<QuickAccessFolderEntry>();
        if (source is null)
        {
            return result;
        }

        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in source)
        {
            if (entry is null)
            {
                continue;
            }

            string normalizedPath = QuickAccessFolderEntry.NormalizeFolderPath(entry.Path);
            if (string.IsNullOrEmpty(normalizedPath) || !seenPaths.Add(normalizedPath))
            {
                continue;
            }

            string trimmedName = entry.Name?.Trim() ?? string.Empty;
            result.Add(new QuickAccessFolderEntry
            {
                Name = string.IsNullOrEmpty(trimmedName)
                    ? QuickAccessFolderEntry.GetFallbackFolderName(normalizedPath)
                    : trimmedName,
                Path = normalizedPath,
            });
        }

        return result;
    }

    private static List<RecentScannedFolderEntry> NormalizeRecentScannedFolders(List<RecentScannedFolderEntry>? source)
    {
        var result = new List<RecentScannedFolderEntry>();
        if (source is null)
        {
            return result;
        }

        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in source)
        {
            if (entry is null)
            {
                continue;
            }

            string normalizedPath = QuickAccessFolderEntry.NormalizeFolderPath(entry.Path);
            if (string.IsNullOrEmpty(normalizedPath) || !seenPaths.Add(normalizedPath))
            {
                continue;
            }

            result.Add(new RecentScannedFolderEntry
            {
                Path = normalizedPath,
                LastScannedAtUtc = entry.LastScannedAtUtc,
            });

            if (result.Count >= MaxRecentScannedFolders)
            {
                break;
            }
        }

        return result;
    }

    /// <summary>
    /// 再スキャン時に更新日時が変更された既存ファイルのメタデータを再解析するかどうか
    /// </summary>
    public bool DetectMetadataChangesOnRescan { get; set; }

    /// <summary>
    /// マスター音量（0.0〜1.0）
    /// </summary>
    public float Volume { get; set; } = 1.0f;

    /// <summary>
    /// ノーマライズ（音量正規化）を有効にするかどうか
    /// </summary>
    public bool EnableNormalize { get; set; }

    /// <summary>
    /// アルバム再生終了後に次のアルバムへ自動移行（再生キュー追加・再生継続）するかどうか
    /// </summary>
    public bool AutoPlayNextAlbum { get; set; } = true;

    /// <summary>
    /// OS起動時に自動起動するかどうか
    /// </summary>
    public bool AutoStart { get; set; }

    /// <summary>
    /// アプリ起動時に最小化状態で開始するかどうか
    /// </summary>
    public bool StartMinimized { get; set; }

    private McpLaunchMode _mcpDefaultLaunchMode = McpLaunchMode.MiniPlayer;

    /// <summary>
    /// MCP ツール（launch_app）から起動する際の既定起動モード
    /// </summary>
    public McpLaunchMode McpDefaultLaunchMode
    {
        get => Enum.IsDefined(_mcpDefaultLaunchMode) ? _mcpDefaultLaunchMode : McpLaunchMode.MiniPlayer;
        set => _mcpDefaultLaunchMode = Enum.IsDefined(value) ? value : McpLaunchMode.MiniPlayer;
    }

    /// <summary>
    /// オーディオのサンプリングレート（Hz）
    /// </summary>
    public int SampleRate { get; set; } = 44100;

    /// <summary>
    /// オーディオ再生のバッファサイズ（ミリ秒）
    /// </summary>
    public int AudioBufferSizeMs { get; set; } = 100;

    private AudioOutputMode _audioOutputMode = AudioOutputMode.WasapiShared;

    /// <summary>
    /// オーディオ出力モード（既定: WASAPI 共有モード）
    /// </summary>
    public AudioOutputMode AudioOutputMode
    {
        get => Enum.IsDefined(_audioOutputMode) ? _audioOutputMode : AudioOutputMode.WasapiShared;
        set => _audioOutputMode = Enum.IsDefined(value) ? value : AudioOutputMode.WasapiShared;
    }

    /// <summary>
    /// 楽曲本来のサンプリングレートへ自動追従し不要なリサンプリングをバイパスするかどうか
    /// </summary>
    public bool FollowSourceSampleRate { get; set; }

    private DsdOutputMode _dsdOutputMode = DsdOutputMode.PcmConversion;

    /// <summary>
    /// DSD 音源の出力方式（既定: リアルタイム PCM 変換）
    /// </summary>
    public DsdOutputMode DsdOutputMode
    {
        get => Enum.IsDefined(_dsdOutputMode) ? _dsdOutputMode : DsdOutputMode.PcmConversion;
        set => _dsdOutputMode = Enum.IsDefined(value) ? value : DsdOutputMode.PcmConversion;
    }

    /// <summary>
    /// 前回終了時に適用されていたエフェクトプリセットの名前
    /// </summary>
    public string? LastUsedEffectPreset { get; set; }

    /// <summary>
    /// イコライザーのプリアンプゲイン下限値（dB）
    /// </summary>
    public const float MinEqualizerPreampDb = -12.0f;

    /// <summary>
    /// イコライザーのプリアンプゲイン上限値（dB）
    /// </summary>
    public const float MaxEqualizerPreampDb = 12.0f;

    private float _equalizerPreampDb;

    /// <summary>
    /// イコライザーが有効かどうか（false の場合はバイパス）
    /// </summary>
    public bool IsEqualizerEnabled { get; set; } = true;

    /// <summary>
    /// イコライザーのプリアンプゲイン（dB、有効範囲: -12.0〜+12.0）
    /// </summary>
    public float EqualizerPreampDb
    {
        get => NormalizeEqualizerPreampDb(_equalizerPreampDb);
        set => _equalizerPreampDb = NormalizeEqualizerPreampDb(value);
    }

    /// <summary>
    /// イコライザーの最大ブースト量に応じてプリアンプを自動減衰するかどうか
    /// </summary>
    public bool EnableEqualizerAutoGain { get; set; } = true;

    /// <summary>
    /// イコライザー出力のソフトリミッターを有効にするかどうか
    /// </summary>
    public bool EnableEqualizerLimiter { get; set; } = true;

    private Dictionary<string, string> _equalizerDevicePresetMappings = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _equalizerTagPresetMappings = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _equalizerGenrePresetMappings = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 出力デバイス・スマートタグ・ジャンルに応じたイコライザープリセットの自動切替を有効にするかどうか
    /// </summary>
    public bool EnableEqualizerAutoSwitch { get; set; }

    /// <summary>
    /// 音声出力デバイス識別子／フレンドリ名とイコライザープリセット名の紐づけ辞書
    /// </summary>
    public Dictionary<string, string> EqualizerDevicePresetMappings
    {
        get => _equalizerDevicePresetMappings;
        set => _equalizerDevicePresetMappings = NormalizeStringDictionary(value);
    }

    /// <summary>
    /// スマートタグ名とイコライザープリセット名の紐づけ辞書
    /// </summary>
    public Dictionary<string, string> EqualizerTagPresetMappings
    {
        get => _equalizerTagPresetMappings;
        set => _equalizerTagPresetMappings = NormalizeStringDictionary(value);
    }

    /// <summary>
    /// 楽曲ジャンル名とイコライザープリセット名の紐づけ辞書
    /// </summary>
    public Dictionary<string, string> EqualizerGenrePresetMappings
    {
        get => _equalizerGenrePresetMappings;
        set => _equalizerGenrePresetMappings = NormalizeStringDictionary(value);
    }

    private static Dictionary<string, string> NormalizeStringDictionary(Dictionary<string, string>? source)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (source != null)
        {
            foreach (var kvp in source)
            {
                if (!string.IsNullOrWhiteSpace(kvp.Key) && !string.IsNullOrWhiteSpace(kvp.Value))
                {
                    result[kvp.Key.Trim()] = kvp.Value.Trim();
                }
            }
        }

        return result;
    }

    /// <summary>
    /// イコライザーのプリアンプゲイン値を有効範囲（-12.0〜+12.0 dB）へ正規化します
    /// </summary>
    /// <param name="value">正規化対象のプリアンプゲイン（dB）</param>
    /// <returns>正規化済みのプリアンプゲイン（NaN / Infinity は 0.0f）</returns>
    public static float NormalizeEqualizerPreampDb(float value)
    {
        if (!float.IsFinite(value))
        {
            return 0.0f;
        }

        float clamped = Math.Clamp(value, MinEqualizerPreampDb, MaxEqualizerPreampDb);
        return clamped == 0.0f ? 0.0f : clamped;
    }

    private Dictionary<string, string> _deviceDefaultTransferFolders = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// ユーザープリセット・プレイリスト・お気に入り・再生履歴などのデータファイル保存先ディレクトリパス（未指定時は既定の AppData\AudioEffector）
    /// </summary>
    public string? DataDirectoryPath { get; set; }

    /// <summary>
    /// デバッグ用ログの出力レベル（Trace / Debug / Info / Warn / Error / Off、既定値は Info）
    /// </summary>
    public string LogLevel { get; set; } = "Info";

    /// <summary>
    /// デバッグ用ログファイルの保存先ディレクトリパス（未指定時は実行フォルダ配下の logs）
    /// </summary>
    public string? LogDirectoryPath { get; set; }

    /// <summary>
    /// 機器転送時にMP4ファイルをM4A形式へ自動変換するかどうか
    /// </summary>
    public bool ConvertMp4ToM4a { get; set; }

    /// <summary>
    /// 機器転送時にFLACファイルをMP3形式へ自動変換してデータ量を削減するかどうか
    /// </summary>
    public bool ConvertFlacToMp3 { get; set; }

    /// <summary>
    /// LRC 自動生成のデフォルトオフセット設定の下限値（秒）
    /// </summary>
    public const double MinLrcDefaultOffsetSeconds = -10.0;

    /// <summary>
    /// LRC 自動生成のデフォルトオフセット設定の上限値（秒）
    /// </summary>
    public const double MaxLrcDefaultOffsetSeconds = 10.0;

    private double _lrcDefaultOffsetSeconds;

    /// <summary>
    /// LRC 自動生成機能の著作権・利用ガイドラインを確認・承諾済みかどうか
    /// </summary>
    public bool HasAcceptedLrcCopyrightGuideline { get; set; }

    /// <summary>
    /// LRC 自動生成（歌詞作成）完了時に初期適用する全体オフセットのデフォルト値（秒、有効範囲: -10.0〜+10.0）
    /// </summary>
    public double LrcDefaultOffsetSeconds
    {
        get => NormalizeLrcDefaultOffsetSeconds(_lrcDefaultOffsetSeconds);
        set => _lrcDefaultOffsetSeconds = NormalizeLrcDefaultOffsetSeconds(value);
    }

    /// <summary>
    /// LRC デフォルトオフセット値を有効範囲（-10.0〜+10.0 秒、小数点第 2 位丸め）へ安全に正規化します
    /// </summary>
    /// <param name="value">正規化対象のオフセット秒数</param>
    /// <returns>正規化済みのオフセット秒数（NaN / Infinity は 0.0）</returns>
    public static double NormalizeLrcDefaultOffsetSeconds(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return 0.0;
        }

        double clamped = Math.Clamp(value, MinLrcDefaultOffsetSeconds, MaxLrcDefaultOffsetSeconds);
        double rounded = Math.Round(clamped, 2, MidpointRounding.AwayFromZero);
        return rounded == 0.0 ? 0.0 : rounded;
    }

    /// <summary>
    /// 機器転送時に自動生成以外（手動作成・外部取得等）の .lrc 歌詞ファイルを同梱転送するかどうか
    /// </summary>
    public bool TransferManualLrcFiles { get; set; }

    /// <summary>
    /// 機器転送時にテキストファイルから自動生成した .lrc 歌詞ファイルを同梱転送するかどうか
    /// </summary>
    public bool TransferTextAlignedLrcFiles { get; set; }

    /// <summary>
    /// 機器転送時に音声から自動文字起こし生成した .lrc 歌詞ファイルを同梱転送するかどうか
    /// </summary>
    public bool TransferTranscribedLrcFiles { get; set; }

    /// <summary>
    /// 接続機器識別子ごとの既定転送先フォルダパス辞書
    /// </summary>
    public Dictionary<string, string> DeviceDefaultTransferFolders
    {
        get => _deviceDefaultTransferFolders;
        set => _deviceDefaultTransferFolders = value != null
            ? new Dictionary<string, string>(value, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    private ShuffleSettings _shuffleSettings = new();

    /// <summary>
    /// シャッフル再生のカスタマイズ設定（モード、連続性・分散、再生回数バランス）
    /// </summary>
    public ShuffleSettings ShuffleSettings
    {
        get => _shuffleSettings;
        set => _shuffleSettings = value ?? new ShuffleSettings();
    }
}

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

/// <summary>
/// オーディオ出力バックエンドの動作モード
/// </summary>
public enum AudioOutputMode
{
    /// <summary>WASAPI 共有モード（標準・推奨。他アプリと共存可能）</summary>
    WasapiShared = 0,

    /// <summary>WASAPI 排他モード（ビットパーフェクト出力対応。再生中は他アプリの音声を停止）</summary>
    WasapiExclusive = 1,

    /// <summary>WaveOut 互換モード（レガシーデバイス向け）</summary>
    WaveOut = 2
}

/// <summary>
/// DSD 音源（.dsf / .dff）の出力方式
/// </summary>
public enum DsdOutputMode
{
    /// <summary>リアルタイム PCM 変換出力（標準。10バンド EQ・スペクトラム・音量調整が利用可能）</summary>
    PcmConversion = 0,

    /// <summary>DoP (DSD over PCM v1.1) ネイティブ出力（WASAPI 排他モード時のみ有効。EQ・ソフト音量を自動バイパス）</summary>
    DoP = 1
}
