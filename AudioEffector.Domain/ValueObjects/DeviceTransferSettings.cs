using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace AudioEffector.Domain.ValueObjects;

/// <summary>
/// 外部機器転送時の音声変換・歌詞ファイル同梱・機器別既定転送先に関する不変の設定値オブジェクト
/// </summary>
public sealed record DeviceTransferSettings
{
    private static readonly IReadOnlyDictionary<string, string> EmptyFolders =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// 既定値で構成された共有インスタンス
    /// </summary>
    public static DeviceTransferSettings Default { get; } = new();

    private readonly IReadOnlyDictionary<string, string> _deviceDefaultTransferFolders = EmptyFolders;

    /// <summary>
    /// 機器転送時に MP4 ファイルを M4A 形式へ自動変換するかどうか
    /// </summary>
    public bool ConvertMp4ToM4a { get; init; }

    /// <summary>
    /// 機器転送時に FLAC ファイルを MP3 形式へ自動変換してデータ量を削減するかどうか
    /// </summary>
    public bool ConvertFlacToMp3 { get; init; }

    /// <summary>
    /// 機器転送時に自動生成以外（手動作成・外部取得等）の .lrc 歌詞ファイルを同梱転送するかどうか
    /// </summary>
    public bool TransferManualLrcFiles { get; init; }

    /// <summary>
    /// 機器転送時にテキストファイルから自動生成した .lrc 歌詞ファイルを同梱転送するかどうか
    /// </summary>
    public bool TransferTextAlignedLrcFiles { get; init; }

    /// <summary>
    /// 機器転送時に音声から自動文字起こし生成した .lrc 歌詞ファイルを同梱転送するかどうか
    /// </summary>
    public bool TransferTranscribedLrcFiles { get; init; }

    /// <summary>
    /// 接続機器識別子ごとの既定転送先フォルダパス読み取り専用辞書
    /// </summary>
    public IReadOnlyDictionary<string, string> DeviceDefaultTransferFolders
    {
        get => _deviceDefaultTransferFolders;
        init => _deviceDefaultTransferFolders = NormalizeFolders(value);
    }

    /// <summary>
    /// MP4→M4A 自動変換設定を更新した新しい <see cref="DeviceTransferSettings"/> を返します
    /// </summary>
    /// <param name="convertMp4ToM4a">自動変換を有効にする場合は true</param>
    /// <returns>更新された <see cref="DeviceTransferSettings"/></returns>
    public DeviceTransferSettings WithConvertMp4ToM4a(bool convertMp4ToM4a) =>
        this with { ConvertMp4ToM4a = convertMp4ToM4a };

    /// <summary>
    /// FLAC→MP3 自動変換設定を更新した新しい <see cref="DeviceTransferSettings"/> を返します
    /// </summary>
    /// <param name="convertFlacToMp3">自動変換を有効にする場合は true</param>
    /// <returns>更新された <see cref="DeviceTransferSettings"/></returns>
    public DeviceTransferSettings WithConvertFlacToMp3(bool convertFlacToMp3) =>
        this with { ConvertFlacToMp3 = convertFlacToMp3 };

    /// <summary>
    /// 手動・外部取得 .lrc ファイルの同梱転送設定を更新した新しい <see cref="DeviceTransferSettings"/> を返します
    /// </summary>
    /// <param name="transfer">同梱転送を有効にする場合は true</param>
    /// <returns>更新された <see cref="DeviceTransferSettings"/></returns>
    public DeviceTransferSettings WithTransferManualLrcFiles(bool transfer) =>
        this with { TransferManualLrcFiles = transfer };

    /// <summary>
    /// テキスト強制アライメント生成 .lrc ファイルの同梱転送設定を更新した新しい <see cref="DeviceTransferSettings"/> を返します
    /// </summary>
    /// <param name="transfer">同梱転送を有効にする場合は true</param>
    /// <returns>更新された <see cref="DeviceTransferSettings"/></returns>
    public DeviceTransferSettings WithTransferTextAlignedLrcFiles(bool transfer) =>
        this with { TransferTextAlignedLrcFiles = transfer };

    /// <summary>
    /// 音声文字起こし生成 .lrc ファイルの同梱転送設定を更新した新しい <see cref="DeviceTransferSettings"/> を返します
    /// </summary>
    /// <param name="transfer">同梱転送を有効にする場合は true</param>
    /// <returns>更新された <see cref="DeviceTransferSettings"/></returns>
    public DeviceTransferSettings WithTransferTranscribedLrcFiles(bool transfer) =>
        this with { TransferTranscribedLrcFiles = transfer };

    /// <summary>
    /// 機器別既定転送先フォルダ辞書を更新した新しい <see cref="DeviceTransferSettings"/> を返します
    /// </summary>
    /// <param name="folders">新しい機器別既定転送先フォルダ一覧</param>
    /// <returns>更新された <see cref="DeviceTransferSettings"/></returns>
    public DeviceTransferSettings WithDeviceDefaultTransferFolders(IEnumerable<KeyValuePair<string, string>>? folders) =>
        this with { DeviceDefaultTransferFolders = NormalizeFolders(folders) };

    /// <summary>
    /// 指定された機器識別子の既定転送先フォルダを追加・更新または削除（null/空白指定時）した新しい <see cref="DeviceTransferSettings"/> を返します
    /// </summary>
    /// <param name="deviceKey">接続機器識別子</param>
    /// <param name="folderPath">既定転送先フォルダパス（null または空白時は削除）</param>
    /// <returns>更新された <see cref="DeviceTransferSettings"/></returns>
    public DeviceTransferSettings WithDeviceDefaultTransferFolder(string deviceKey, string? folderPath)
    {
        if (string.IsNullOrWhiteSpace(deviceKey))
        {
            return this;
        }

        var updated = new Dictionary<string, string>(_deviceDefaultTransferFolders, StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            updated.Remove(deviceKey);
        }
        else
        {
            updated[deviceKey] = folderPath;
        }

        return this with { DeviceDefaultTransferFolders = NormalizeFolders(updated) };
    }

    /// <inheritdoc />
    public bool Equals(DeviceTransferSettings? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null)
        {
            return false;
        }

        return ConvertMp4ToM4a == other.ConvertMp4ToM4a
            && ConvertFlacToMp3 == other.ConvertFlacToMp3
            && TransferManualLrcFiles == other.TransferManualLrcFiles
            && TransferTextAlignedLrcFiles == other.TransferTextAlignedLrcFiles
            && TransferTranscribedLrcFiles == other.TransferTranscribedLrcFiles
            && DictionaryEquals(DeviceDefaultTransferFolders, other.DeviceDefaultTransferFolders);
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        HashCode hash = default;
        hash.Add(ConvertMp4ToM4a);
        hash.Add(ConvertFlacToMp3);
        hash.Add(TransferManualLrcFiles);
        hash.Add(TransferTextAlignedLrcFiles);
        hash.Add(TransferTranscribedLrcFiles);

        int mapHash = 0;
        foreach (var kvp in DeviceDefaultTransferFolders)
        {
            mapHash ^= HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(kvp.Key),
                StringComparer.Ordinal.GetHashCode(kvp.Value));
        }

        hash.Add(mapHash);
        return hash.ToHashCode();
    }

    private static IReadOnlyDictionary<string, string> NormalizeFolders(IEnumerable<KeyValuePair<string, string>>? source)
    {
        if (source is null)
        {
            return EmptyFolders;
        }

        var normalized = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in source)
        {
            if (!string.IsNullOrWhiteSpace(kvp.Key) && kvp.Value is not null)
            {
                normalized[kvp.Key] = kvp.Value;
            }
        }

        return normalized.Count == 0
            ? EmptyFolders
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
}
