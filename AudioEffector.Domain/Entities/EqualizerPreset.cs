using System;
using System.Collections.Generic;
using System.Linq;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Entities;

/// <summary>
/// イコライザーのプリセット（各周波数バンドのゲイン設定集約）を表すドメインエンティティ
/// </summary>
public class EqualizerPreset : Entity<EqualizerPresetId>
{
    /// <summary>
    /// 10バンドEQの標準中心周波数（Hz）
    /// </summary>
    public static readonly float[] STANDARD_10_BAND_FREQUENCIES = [31.25f, 62.5f, 125.0f, 250.0f, 500.0f, 1000.0f, 2000.0f, 4000.0f, 8000.0f, 16000.0f];

    private readonly List<FrequencyBand> _bands;

    /// <summary>
    /// プリセット名
    /// </summary>
    public string Name { get; private set; }

    /// <summary>
    /// 周波数バンド設定一覧（読み取り専用）
    /// </summary>
    public IReadOnlyList<FrequencyBand> Bands => _bands.AsReadOnly();

    /// <summary>
    /// ユーザー作成のカスタムプリセットかどうか
    /// </summary>
    public bool IsCustom { get; }

    /// <summary>
    /// カスタムプリセットに紐づく保存済みプリアンプゲイン（dB、-12.0〜+12.0。組み込みプリセットまたは未設定時は null）
    /// </summary>
    public float? PreampDb { get; }

    /// <summary>
    /// バンド数
    /// </summary>
    public int BandCount => _bands.Count;

    /// <summary>
    /// デフォルトコンストラクタ（Flatプリセットとして初期化）
    /// </summary>
    public EqualizerPreset()
        : this(EqualizerPresetId.New(), "Flat", STANDARD_10_BAND_FREQUENCIES.Select(f => new FrequencyBand(f, Gain.Zero)), false)
    {
    }

    /// <summary>
    /// イコライザープリセットを初期化します（IDを新規採番）
    /// </summary>
    /// <param name="name">プリセット名</param>
    /// <param name="bands">周波数バンド設定コレクション</param>
    /// <param name="isCustom">カスタムプリセットフラグ</param>
    /// <param name="preampDb">カスタムプリセットに保存するプリアンプゲイン（dB、省略時は null）</param>
    public EqualizerPreset(string name, IEnumerable<FrequencyBand> bands, bool isCustom = false, float? preampDb = null)
        : this(EqualizerPresetId.New(), name, bands, isCustom, preampDb)
    {
    }

    /// <summary>
    /// 指定されたIDでイコライザープリセットを初期化します
    /// </summary>
    /// <param name="id">プリセットID</param>
    /// <param name="name">プリセット名</param>
    /// <param name="bands">周波数バンド設定コレクション</param>
    /// <param name="isCustom">カスタムプリセットフラグ</param>
    /// <param name="preampDb">カスタムプリセットに保存するプリアンプゲイン（dB、組み込みプリセットは常に null）</param>
    public EqualizerPreset(EqualizerPresetId id, string name, IEnumerable<FrequencyBand> bands, bool isCustom = false, float? preampDb = null)
        : base(ValidateId(id))
    {
        Name = string.IsNullOrWhiteSpace(name) ? "Flat" : name.Trim();
        ArgumentNullException.ThrowIfNull(bands);

        _bands = new List<FrequencyBand>(bands);
        IsCustom = isCustom;
        PreampDb = isCustom && preampDb.HasValue
            ? EqualizerSettings.NormalizePreampDb(preampDb.Value)
            : null;

        if (_bands.Count == 0)
        {
            throw new ArgumentException("プリセットには少なくとも1つの周波数バンドが必要です", nameof(bands));
        }
    }

    /// <summary>
    /// カスタムプリセットの名称を変更します
    /// </summary>
    /// <param name="newName">新しいプリセット名</param>
    /// <exception cref="InvalidOperationException">組み込みプリセットの名称変更を試みた場合</exception>
    /// <exception cref="ArgumentException">新しいプリセット名が空または空白のみの場合</exception>
    public void Rename(string newName)
    {
        if (!IsCustom)
        {
            throw new InvalidOperationException("組み込みプリセットの名称は変更できません");
        }

        if (string.IsNullOrWhiteSpace(newName))
        {
            throw new ArgumentException("プリセット名を空にすることはできません", nameof(newName));
        }

        Name = newName.Trim();
    }

    /// <summary>
    /// 指定されたインデックスの周波数バンドのゲインを更新します
    /// </summary>
    /// <param name="bandIndex">バンドインデックス（0〜BandCount-1）</param>
    /// <param name="newGain">新しいゲイン値</param>
    public void UpdateBandGain(int bandIndex, Gain newGain)
    {
        if (bandIndex < 0 || bandIndex >= _bands.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(bandIndex), $"バンドインデックスは 0 から {_bands.Count - 1} の範囲である必要があります");
        }

        _bands[bandIndex] = _bands[bandIndex].WithGain(newGain);
    }

    /// <summary>
    /// フラット（全バンド0dB）な10バンドEQプリセットを生成します
    /// </summary>
    /// <param name="name">プリセット名（デフォルト: "Flat"）</param>
    /// <param name="id">プリセットID（省略時は新規採番）</param>
    /// <returns>生成されたEqualizerPreset</returns>
    public static EqualizerPreset CreateFlat(string name = "Flat", EqualizerPresetId? id = null)
    {
        var bands = STANDARD_10_BAND_FREQUENCIES.Select(freq => new FrequencyBand(freq, Gain.Zero));
        return new EqualizerPreset(id ?? EqualizerPresetId.New(), name, bands, isCustom: false);
    }

    /// <summary>
    /// 指定されたゲイン配列から10バンドEQプリセットを生成します
    /// </summary>
    /// <param name="name">プリセット名</param>
    /// <param name="gains">10要素のゲイン配列（dB）</param>
    /// <param name="isCustom">カスタムプリセットフラグ</param>
    /// <param name="id">プリセットID（省略時は新規採番）</param>
    /// <param name="preampDb">カスタムプリセットに保存するプリアンプゲイン（dB、省略時は null）</param>
    /// <returns>生成されたEqualizerPreset</returns>
    public static EqualizerPreset Create10Band(
        string name,
        float[] gains,
        bool isCustom = false,
        EqualizerPresetId? id = null,
        float? preampDb = null)
    {
        ArgumentNullException.ThrowIfNull(gains);
        if (gains.Length != STANDARD_10_BAND_FREQUENCIES.Length)
        {
            throw new ArgumentException($"ゲイン配列の要素数は {STANDARD_10_BAND_FREQUENCIES.Length} 個である必要があります", nameof(gains));
        }

        var bands = STANDARD_10_BAND_FREQUENCIES
            .Select((freq, i) => new FrequencyBand(freq, Gain.FromDecibels(gains[i])))
            .ToList();

        return new EqualizerPreset(id ?? EqualizerPresetId.New(), name, bands, isCustom, preampDb);
    }

    private static EqualizerPresetId ValidateId(EqualizerPresetId id)
    {
        if (id.Value == Guid.Empty)
        {
            throw new ArgumentException("EqualizerPresetIdに空のGUIDを指定することはできません", nameof(id));
        }

        return id;
    }

    /// <summary>
    /// 文字列形式に変換します
    /// </summary>
    /// <returns>プリセット名</returns>
    public override string ToString() => $"{Name} ({BandCount} bands)";
}
