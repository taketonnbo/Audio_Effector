using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace AudioEffector.Domain.ValueObjects;

/// <summary>
/// イコライザー DSP・プリセット・自動切替ルールに関する不変の設定値オブジェクト
/// </summary>
public sealed record EqualizerSettings
{
    /// <summary>イコライザーのプリアンプゲイン下限値（dB）</summary>
    public const float MinPreampDb = Gain.MIN_GAIN_DB;

    /// <summary>イコライザーのプリアンプゲイン上限値（dB）</summary>
    public const float MaxPreampDb = Gain.MAX_GAIN_DB;

    private static readonly IReadOnlyDictionary<string, string> EmptyMappings =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

    private static readonly IReadOnlyDictionary<string, string> EmptyTagMappings =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.Ordinal));

    /// <summary>
    /// 既定値で構成された共有インスタンス
    /// </summary>
    public static EqualizerSettings Default { get; } = new();

    private readonly Gain _preampGain = Gain.Zero;
    private readonly IReadOnlyDictionary<string, string> _devicePresetMappings = EmptyMappings;
    private readonly IReadOnlyDictionary<string, string> _tagPresetMappings = EmptyTagMappings;
    private readonly IReadOnlyDictionary<string, string> _genrePresetMappings = EmptyMappings;

    /// <summary>
    /// イコライザーが有効かどうか（false の場合はバイパス、既定: true）
    /// </summary>
    public bool IsEqualizerEnabled { get; init; } = true;

    /// <summary>
    /// 前回終了時に適用されていたエフェクトプリセットの名前
    /// </summary>
    public string? LastUsedEffectPreset { get; init; }

    /// <summary>
    /// イコライザーのプリアンプゲイン（有効範囲: -12.0〜+12.0 dB）
    /// </summary>
    public Gain PreampGain
    {
        get => _preampGain;
        init => _preampGain = NormalizePreampGain(value);
    }

    /// <summary>
    /// イコライザーの最大ブースト量に応じてプリアンプを自動減衰するかどうか（既定: true）
    /// </summary>
    public bool EnableAutoGain { get; init; } = true;

    /// <summary>
    /// イコライザー出力のソフトリミッターを有効にするかどうか（既定: true）
    /// </summary>
    public bool EnableLimiter { get; init; } = true;

    /// <summary>
    /// 出力デバイス・スマートタグ・ジャンルに応じたイコライザープリセットの自動切替を有効にするかどうか
    /// </summary>
    public bool EnableAutoSwitch { get; init; }

    /// <summary>
    /// 音声出力デバイス識別子／フレンドリ名とイコライザープリセット名の読み取り専用紐づけ辞書
    /// </summary>
    public IReadOnlyDictionary<string, string> DevicePresetMappings
    {
        get => _devicePresetMappings;
        init => _devicePresetMappings = NormalizeMappings(value);
    }

    /// <summary>
    /// スマートタグ名とイコライザープリセット名の読み取り専用紐づけ辞書（タグ名キーは大文字・小文字を区別）
    /// </summary>
    public IReadOnlyDictionary<string, string> TagPresetMappings
    {
        get => _tagPresetMappings;
        init => _tagPresetMappings = NormalizeMappings(value, StringComparer.Ordinal, EmptyTagMappings);
    }

    /// <summary>
    /// 楽曲ジャンル名とイコライザープリセット名の読み取り専用紐づけ辞書
    /// </summary>
    public IReadOnlyDictionary<string, string> GenrePresetMappings
    {
        get => _genrePresetMappings;
        init => _genrePresetMappings = NormalizeMappings(value);
    }

    /// <summary>
    /// イコライザー有効／バイパス状態を更新した新しい <see cref="EqualizerSettings"/> を返します
    /// </summary>
    /// <param name="isEnabled">有効にする場合は true</param>
    /// <returns>更新された <see cref="EqualizerSettings"/></returns>
    public EqualizerSettings WithIsEqualizerEnabled(bool isEnabled) => this with { IsEqualizerEnabled = isEnabled };

    /// <summary>
    /// 前回使用プリセット名を更新した新しい <see cref="EqualizerSettings"/> を返します
    /// </summary>
    /// <param name="presetName">プリセット名</param>
    /// <returns>更新された <see cref="EqualizerSettings"/></returns>
    public EqualizerSettings WithLastUsedEffectPreset(string? presetName) => this with { LastUsedEffectPreset = presetName };

    /// <summary>
    /// プリアンプゲインを更新した新しい <see cref="EqualizerSettings"/> を返します
    /// </summary>
    /// <param name="preampGain">新しいプリアンプゲイン</param>
    /// <returns>更新された <see cref="EqualizerSettings"/></returns>
    public EqualizerSettings WithPreampGain(Gain preampGain) => this with { PreampGain = preampGain };

    /// <summary>
    /// dB 値からプリアンプゲインを更新した新しい <see cref="EqualizerSettings"/> を返します
    /// </summary>
    /// <param name="preampDb">新しいプリアンプゲイン（dB）</param>
    /// <returns>更新された <see cref="EqualizerSettings"/></returns>
    public EqualizerSettings WithPreampDb(float preampDb) =>
        this with { PreampGain = Gain.FromDecibels(NormalizePreampDb(preampDb)) };

    /// <summary>
    /// オートゲイン有効設定を更新した新しい <see cref="EqualizerSettings"/> を返します
    /// </summary>
    /// <param name="enableAutoGain">有効にする場合は true</param>
    /// <returns>更新された <see cref="EqualizerSettings"/></returns>
    public EqualizerSettings WithEnableAutoGain(bool enableAutoGain) => this with { EnableAutoGain = enableAutoGain };

    /// <summary>
    /// ソフトリミッター有効設定を更新した新しい <see cref="EqualizerSettings"/> を返します
    /// </summary>
    /// <param name="enableLimiter">有効にする場合は true</param>
    /// <returns>更新された <see cref="EqualizerSettings"/></returns>
    public EqualizerSettings WithEnableLimiter(bool enableLimiter) => this with { EnableLimiter = enableLimiter };

    /// <summary>
    /// 自動切替有効設定を更新した新しい <see cref="EqualizerSettings"/> を返します
    /// </summary>
    /// <param name="enableAutoSwitch">有効にする場合は true</param>
    /// <returns>更新された <see cref="EqualizerSettings"/></returns>
    public EqualizerSettings WithEnableAutoSwitch(bool enableAutoSwitch) => this with { EnableAutoSwitch = enableAutoSwitch };

    /// <summary>
    /// デバイス別プリセットマッピングを更新した新しい <see cref="EqualizerSettings"/> を返します
    /// </summary>
    /// <param name="mappings">新しいマッピング一覧</param>
    /// <returns>更新された <see cref="EqualizerSettings"/></returns>
    public EqualizerSettings WithDevicePresetMappings(IEnumerable<KeyValuePair<string, string>>? mappings) =>
        this with { DevicePresetMappings = NormalizeMappings(mappings) };

    /// <summary>
    /// タグ別プリセットマッピングを更新した新しい <see cref="EqualizerSettings"/> を返します
    /// </summary>
    /// <param name="mappings">新しいマッピング一覧</param>
    /// <returns>更新された <see cref="EqualizerSettings"/></returns>
    public EqualizerSettings WithTagPresetMappings(IEnumerable<KeyValuePair<string, string>>? mappings) =>
        this with { TagPresetMappings = NormalizeMappings(mappings, StringComparer.Ordinal, EmptyTagMappings) };

    /// <summary>
    /// ジャンル別プリセットマッピングを更新した新しい <see cref="EqualizerSettings"/> を返します
    /// </summary>
    /// <param name="mappings">新しいマッピング一覧</param>
    /// <returns>更新された <see cref="EqualizerSettings"/></returns>
    public EqualizerSettings WithGenrePresetMappings(IEnumerable<KeyValuePair<string, string>>? mappings) =>
        this with { GenrePresetMappings = NormalizeMappings(mappings) };

    /// <summary>
    /// イコライザーのプリアンプゲイン値を有効範囲（-12.0〜+12.0 dB）へ正規化します
    /// </summary>
    /// <param name="value">正規化対象のプリアンプゲイン（dB）</param>
    /// <returns>正規化済みのプリアンプゲイン（NaN / Infinity は 0.0f）</returns>
    public static float NormalizePreampDb(float value)
    {
        if (!float.IsFinite(value))
        {
            return 0.0f;
        }

        float clamped = Math.Clamp(value, MinPreampDb, MaxPreampDb);
        return clamped == 0.0f ? 0.0f : clamped;
    }

    /// <summary>
    /// <see cref="Gain"/> を安全な有効範囲へ正規化します
    /// </summary>
    /// <param name="gain">正規化対象のゲイン値オブジェクト</param>
    /// <returns>正規化済みの <see cref="Gain"/></returns>
    public static Gain NormalizePreampGain(Gain gain) => Gain.FromDecibels(NormalizePreampDb(gain.Value));

    /// <summary>
    /// 全バンドゲインの最大正ブースト量に応じて、クリッピングを防止するための推奨プリアンプゲイン（dB）を算出します
    /// </summary>
    /// <param name="bandGainsDb">各バンドのゲイン値（dB）コレクション</param>
    /// <returns>自動算出されたプリアンプゲイン（-12.0dB〜0.0dB）</returns>
    public static float CalculateAutoGainPreampDb(IEnumerable<float>? bandGainsDb)
    {
        if (bandGainsDb == null)
        {
            return 0.0f;
        }

        float maxPositiveGain = 0.0f;
        foreach (float gain in bandGainsDb)
        {
            if (float.IsFinite(gain) && gain > maxPositiveGain)
            {
                maxPositiveGain = gain;
            }
        }

        return NormalizePreampDb(-maxPositiveGain);
    }

    /// <inheritdoc />
    public bool Equals(EqualizerSettings? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null)
        {
            return false;
        }

        return IsEqualizerEnabled == other.IsEqualizerEnabled
            && string.Equals(LastUsedEffectPreset, other.LastUsedEffectPreset, StringComparison.Ordinal)
            && PreampGain == other.PreampGain
            && EnableAutoGain == other.EnableAutoGain
            && EnableLimiter == other.EnableLimiter
            && EnableAutoSwitch == other.EnableAutoSwitch
            && DictionaryEquals(DevicePresetMappings, other.DevicePresetMappings)
            && DictionaryEquals(TagPresetMappings, other.TagPresetMappings)
            && DictionaryEquals(GenrePresetMappings, other.GenrePresetMappings);
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        HashCode hash = default;
        hash.Add(IsEqualizerEnabled);
        hash.Add(LastUsedEffectPreset, StringComparer.Ordinal);
        hash.Add(PreampGain);
        hash.Add(EnableAutoGain);
        hash.Add(EnableLimiter);
        hash.Add(EnableAutoSwitch);
        hash.Add(ComputeDictionaryHashCode(DevicePresetMappings, StringComparer.OrdinalIgnoreCase));
        hash.Add(ComputeDictionaryHashCode(TagPresetMappings, StringComparer.Ordinal));
        hash.Add(ComputeDictionaryHashCode(GenrePresetMappings, StringComparer.OrdinalIgnoreCase));
        return hash.ToHashCode();
    }

    private static IReadOnlyDictionary<string, string> NormalizeMappings(
        IEnumerable<KeyValuePair<string, string>>? source,
        StringComparer? keyComparer = null,
        IReadOnlyDictionary<string, string>? emptyFallback = null)
    {
        StringComparer comparer = keyComparer ?? StringComparer.OrdinalIgnoreCase;
        IReadOnlyDictionary<string, string> fallback = emptyFallback ?? EmptyMappings;
        if (source is null)
        {
            return fallback;
        }

        var normalized = new Dictionary<string, string>(comparer);
        foreach (var kvp in source)
        {
            if (!string.IsNullOrWhiteSpace(kvp.Key) && !string.IsNullOrWhiteSpace(kvp.Value))
            {
                normalized[kvp.Key.Trim()] = kvp.Value.Trim();
            }
        }

        return normalized.Count == 0
            ? fallback
            : new ReadOnlyDictionary<string, string>(normalized);
    }

    private static bool DictionaryEquals(
        IReadOnlyDictionary<string, string> left,
        IReadOnlyDictionary<string, string> right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left.Count != right.Count)
        {
            return false;
        }

        foreach (var kvp in left)
        {
            if (!right.TryGetValue(kvp.Key, out string? rightValue)
                || !string.Equals(kvp.Value, rightValue, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static int ComputeDictionaryHashCode(
        IReadOnlyDictionary<string, string> dictionary,
        StringComparer keyComparer)
    {
        int aggregate = 0;
        foreach (var kvp in dictionary)
        {
            aggregate ^= HashCode.Combine(
                keyComparer.GetHashCode(kvp.Key),
                StringComparer.Ordinal.GetHashCode(kvp.Value));
        }

        return aggregate;
    }
}
