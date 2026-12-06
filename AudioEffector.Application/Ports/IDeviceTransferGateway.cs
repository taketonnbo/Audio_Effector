using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Domain.Entities.DataTransfer;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.Ports;

/// <summary>
/// ポータブルデバイス（MTP／リムーバブルストレージ）との通信、楽曲転送、補助ファイル同梱転送、逆転送および削除コマンドを担当する外部デバイスゲートウェイポートです
/// </summary>
public interface IDeviceTransferGateway
{
    /// <summary>
    /// デバイスが接続されているかどうかを確認します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>接続されている場合は <see langword="true"/></returns>
    Task<bool> IsDeviceConnectedAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// デバイス上のすべての楽曲トラック一覧を取得します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>デバイストラック一覧</returns>
    Task<IReadOnlyList<DeviceTrack>> GetDeviceTracksAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// デバイス上のアルバムフォルダ一覧を取得します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>デバイスアルバム一覧</returns>
    Task<IReadOnlyList<DeviceAlbum>> GetDeviceAlbumsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 指定されたローカルファイルをデバイスの目的フォルダへ転送します
    /// </summary>
    /// <param name="sourceFilePath">転送元ローカルファイルパス</param>
    /// <param name="destinationFolder">転送先デバイスフォルダパス</param>
    /// <param name="progress">進捗通知（0.0〜1.0）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>転送成功時は <see langword="true"/></returns>
    Task<bool> TransferTrackAsync(
        AudioPath sourceFilePath,
        string destinationFolder,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 指定されたローカルの補助ファイル（.lrc 歌詞ファイル等）をデバイスの目的フォルダへ転送します
    /// </summary>
    /// <param name="sourceFilePath">転送元ローカルファイルパス</param>
    /// <param name="destinationFolder">転送先デバイスフォルダパス</param>
    /// <param name="destinationFileName">転送先ファイル名（省略時は転送元ファイル名を使用）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>転送成功時は <see langword="true"/></returns>
    Task<bool> TransferCompanionFileAsync(
        string sourceFilePath,
        string destinationFolder,
        string? destinationFileName = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// デバイス上の指定ファイルを PC 側の保存先パスへダウンロード（逆転送）します
    /// </summary>
    /// <param name="deviceFilePath">デバイス上の転送元ファイルパス</param>
    /// <param name="destinationFilePath">PC 側の保存先フルファイルパス</param>
    /// <param name="progress">進捗通知（0.0〜1.0）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>ダウンロード成功時は <see langword="true"/></returns>
    Task<bool> DownloadTrackFromDeviceAsync(
        string deviceFilePath,
        string destinationFilePath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// デバイス上の指定ファイルを削除します
    /// </summary>
    /// <param name="deviceFilePath">デバイス上のファイルパス</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>削除成功時は <see langword="true"/></returns>
    Task<bool> DeleteDeviceTrackAsync(string deviceFilePath, CancellationToken cancellationToken = default);
}
