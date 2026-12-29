using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.Common;

/// <summary>
/// アルバムアート原寸画像を非同期読み込み・キャッシュ提供するポートインターフェース
/// </summary>
public interface IAlbumArtLoader
{
    /// <summary>
    /// 指定された音声ファイルからアルバムアート画像のバイト配列を非同期で取得します
    /// </summary>
    /// <param name="filePath">音声ファイルパス</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>画像のバイト配列（存在しない場合は <see langword="null"/>）</returns>
    Task<byte[]?> GetAlbumArtBytesAsync(AudioPath filePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// 指定された音声ファイルのアルバムアート画像をストリームとして非同期で取得します
    /// </summary>
    /// <param name="filePath">音声ファイルパス</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>画像のストリーム（存在しない場合は <see langword="null"/>）</returns>
    Task<Stream?> GetAlbumArtStreamAsync(AudioPath filePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// メモリキャッシュをクリアします
    /// </summary>
    void ClearCache();
}
