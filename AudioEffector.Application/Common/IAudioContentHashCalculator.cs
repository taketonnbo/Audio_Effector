using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.Common;

/// <summary>
/// 音声ファイルから高速パーシャルハッシュ（<see cref="AudioContentHash"/>）を計算するポートインターフェース
/// </summary>
public interface IAudioContentHashCalculator
{
    /// <summary>
    /// 指定された音声ファイルから音声コンテンツの高速パーシャルハッシュを計算します。
    /// ファイルが存在しない・空・読み取り不可の場合は <see langword="null"/> を返します。
    /// </summary>
    /// <param name="filePath">対象音声ファイルのパス</param>
    /// <returns>計算された <see cref="AudioContentHash"/>（計算不可時は <see langword="null"/>）</returns>
    AudioContentHash? ComputeHash(AudioPath filePath);
}
