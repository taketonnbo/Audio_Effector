using System;

namespace AudioEffector.Infrastructure.Audio;

/// <summary>
/// 音声ファイルの拡張子に応じて適切な <see cref="AudioSampleStream"/>（標準リーダーまたは DSD リーダー）を生成するファクトリ
/// </summary>
public static class AudioStreamReaderFactory
{
    /// <summary>
    /// 指定されたファイルパスに対応する音声ストリームリーダーを生成します
    /// </summary>
    /// <param name="filePath">音声ファイルパス</param>
    /// <returns>生成された <see cref="AudioSampleStream"/></returns>
    public static AudioSampleStream Create(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("音声ファイルパスが指定されていません。", nameof(filePath));
        }

        if (DsdFormatParser.IsDsdExtension(filePath))
        {
            return new DsdAudioFileReader(filePath);
        }

        return new StandardAudioStreamReader(filePath);
    }
}
