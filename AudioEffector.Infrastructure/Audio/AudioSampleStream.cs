using System;
using NAudio.Wave;

namespace AudioEffector.Infrastructure.Audio;

/// <summary>
/// 再生・ノーマライズ・LRC デコード等で共通利用する音声ストリームリーダーの抽象基底クラス（WaveStream + ISampleProvider）
/// </summary>
public abstract class AudioSampleStream : WaveStream, ISampleProvider
{
    /// <inheritdoc />
    public abstract int Read(float[] buffer, int offset, int count);
}

/// <summary>
/// 標準的な PCM / 圧縮音源（MP3, FLAC, WAV, AIFF, M4A 等）を NAudio の <see cref="AudioFileReader"/> 経由で読み込むラッパー
/// </summary>
internal sealed class StandardAudioStreamReader : AudioSampleStream
{
    private readonly AudioFileReader _inner;
    private bool _disposed;

    /// <summary>
    /// 指定されたファイルパスの音声リーダーを初期化します
    /// </summary>
    /// <param name="filePath">音声ファイルパス</param>
    public StandardAudioStreamReader(string filePath)
    {
        _inner = new AudioFileReader(filePath);
    }

    /// <inheritdoc />
    public override WaveFormat WaveFormat => _inner.WaveFormat;

    /// <inheritdoc />
    public override long Length => _inner.Length;

    /// <inheritdoc />
    public override long Position
    {
        get => _inner.Position;
        set => _inner.Position = value;
    }

    /// <inheritdoc />
    public override TimeSpan TotalTime => _inner.TotalTime;

    /// <inheritdoc />
    public override int Read(byte[] buffer, int offset, int count)
    {
        return _inner.Read(buffer, offset, count);
    }

    /// <inheritdoc />
    public override int Read(float[] buffer, int offset, int count)
    {
        return _inner.Read(buffer, offset, count);
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            if (disposing)
            {
                _inner.Dispose();
            }

            _disposed = true;
        }

        base.Dispose(disposing);
    }
}
