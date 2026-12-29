namespace AudioEffector.Application.Common;

/// <summary>
/// 縮小済みアルバムアートワークサムネイル（エンコード済みバイト列）をローカルディスクへキャッシュするための抽象インターフェース
/// </summary>
public interface IAlbumArtDiskCache
{
    /// <summary>
    /// 指定された音声ファイルとデコード幅に対応するキャッシュ済みサムネイルバイト列を取得します。
    /// キャッシュが存在しない場合、対象音声ファイルが存在しない場合、または破損している場合は <c>null</c> を返します。
    /// </summary>
    /// <param name="audioFilePath">元の音声ファイルパス</param>
    /// <param name="decodePixelWidth">サムネイルのデコード幅（ピクセル）</param>
    /// <returns>キャッシュ済み画像のバイト列（ミス時は <c>null</c>）</returns>
    byte[]? TryGetThumbnailBytes(string audioFilePath, int decodePixelWidth);

    /// <summary>
    /// エンコード済みの縮小サムネイルバイト列をローカルディスクキャッシュへ原子的に保存します。
    /// </summary>
    /// <param name="audioFilePath">元の音声ファイルパス</param>
    /// <param name="decodePixelWidth">サムネイルのデコード幅（ピクセル）</param>
    /// <param name="imageBytes">エンコード済み画像バイト列</param>
    void SaveThumbnailBytes(string audioFilePath, int decodePixelWidth, byte[] imageBytes);

    /// <summary>
    /// 指定された音声ファイルとデコード幅に対応するキャッシュファイルを安全に削除します（破損キャッシュのフォールバック用）。
    /// </summary>
    /// <param name="audioFilePath">元の音声ファイルパス</param>
    /// <param name="decodePixelWidth">サムネイルのデコード幅（ピクセル）</param>
    void DeleteThumbnail(string audioFilePath, int decodePixelWidth);

    /// <summary>
    /// ディスクキャッシュのファイル件数および合計容量が上限を超過している場合、古いファイルから順に LRU クレンジングを実行します。
    /// </summary>
    void CleanupIfNeeded();

    /// <summary>
    /// ディスクキャッシュ内の全サムネイルファイルを削除します。
    /// </summary>
    void Clear();
}
