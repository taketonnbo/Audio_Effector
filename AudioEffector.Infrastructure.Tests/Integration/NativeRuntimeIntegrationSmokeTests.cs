using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Audio;
using AudioEffector.Infrastructure.Library;
using MediaDevices;
using NAudio.Wave;
using Whisper.net;

namespace AudioEffector.Infrastructure.Tests.Integration;

/// <summary>
/// .NET 10 移行後におけるネイティブ連携ライブラリ（NAudio / MediaDevices / TagLibSharp + CodePagesEncodingProvider / Whisper.net）の
/// 実行時互換性およびスモーク動作を継続検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class NativeRuntimeIntegrationSmokeTests : IDisposable
{
    private readonly string _tempDirectory;

    public NativeRuntimeIntegrationSmokeTests()
    {
        _tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "AudioEffectorTests_NativeIntegration",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDirectory))
            {
                Directory.Delete(_tempDirectory, recursive: true);
            }
        }
        catch (IOException)
        {
            // 一時ファイルのクリーンアップ失敗は無視
        }
        catch (UnauthorizedAccessException)
        {
            // 一時ファイルのクリーンアップ失敗は無視
        }
    }

    /// <summary>
    /// .NET 10 環境で NAudio の WASAPI 出力デバイス列挙および既定デバイス取得が例外なく完了することを検証します。
    /// </summary>
    [Fact]
    public void WasapiOutputDeviceMonitor_NET10環境で出力デバイス列挙時_例外なく一覧取得および破棄が完了すること()
    {
        // Arrange
        using var sut = new WasapiOutputDeviceMonitor();

        // Act
        var devices = sut.GetActiveOutputDevices();
        var defaultDevice = sut.GetDefaultOutputDevice();

        // Assert
        Assert.NotNull(devices);
        foreach (var device in devices)
        {
            Assert.False(string.IsNullOrWhiteSpace(device.DeviceId));
            Assert.False(string.IsNullOrWhiteSpace(device.FriendlyName));
        }

        if (defaultDevice is not null)
        {
            Assert.False(string.IsNullOrWhiteSpace(defaultDevice.DeviceId));
            Assert.False(string.IsNullOrWhiteSpace(defaultDevice.FriendlyName));
        }
    }

    /// <summary>
    /// .NET 10 環境で EqualizerDsp が NAudio の WaveBuffer 経由で 10 バンド BiQuad フィルタ処理を例外なく実行できることを検証します。
    /// </summary>
    [Fact]
    public void EqualizerDsp_NET10環境でWaveBuffer経由のEQ処理時_例外なくBiQuadフィルタが適用されること()
    {
        // Arrange
        const int sampleRate = 44100;
        const int channels = 2;
        const int sampleCount = 2048;
        float[] frequencies = [.. EqualizerPreset.STANDARD_10_BAND_FREQUENCIES];

        var flatSource = new SineWaveSampleProvider(sampleRate, channels, frequencyHz: 1000f, amplitude: 0.25f);
        var boostedSource = new SineWaveSampleProvider(sampleRate, channels, frequencyHz: 1000f, amplitude: 0.25f);
        var flatEq = new EqualizerDsp(flatSource, frequencies);
        var sut = new EqualizerDsp(boostedSource, frequencies);
        sut.SetBandGain(5, 6.0f); // 1000Hz バンドを +6dB ブースト

        var flatWaveBuffer = new WaveBuffer(new byte[sampleCount * sizeof(float)]);
        var boostedWaveBuffer = new WaveBuffer(new byte[sampleCount * sizeof(float)]);

        // Act
        int flatRead = flatEq.Read(flatWaveBuffer.FloatBuffer, 0, sampleCount);
        int boostedRead = sut.Read(boostedWaveBuffer.FloatBuffer, 0, sampleCount);

        // Assert
        Assert.Equal(sampleCount, flatRead);
        Assert.Equal(sampleCount, boostedRead);

        float flatPeak = CalculatePeak(flatWaveBuffer.FloatBuffer, sampleCount);
        float boostedPeak = CalculatePeak(boostedWaveBuffer.FloatBuffer, sampleCount);
        Assert.True(boostedPeak > flatPeak * 1.4f, $"1kHz ブースト後のピーク振幅が期待値を下回りました。flat={flatPeak}, boosted={boostedPeak}");
    }

    /// <summary>
    /// .NET 10 環境で CodePagesEncodingProvider 登録後の Shift-JIS エンコーディングおよび TagLibSharp の日本語メタデータ抽出が文字化けなく動作することを検証します。
    /// </summary>
    [Fact]
    public async Task TagLibMetadataExtractor_NET10環境でShiftJisおよび日本語タグ処理時_文字化けなく抽出できること()
    {
        // Arrange
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Encoding shiftJis = Encoding.GetEncoding(932);
        const string japaneseTitle = "夏影・夜明けのメロディ";
        const string japaneseArtist = "音楽テスト奏者";
        const string japaneseAlbum = "日本語アルバム集";

        string wavPath = CreateMinimalPcmWavFile("shiftjis_japanese_test.wav");
        using (var tagFile = TagLib.File.Create(wavPath))
        {
            tagFile.Tag.Title = japaneseTitle;
            tagFile.Tag.Performers = [japaneseArtist];
            tagFile.Tag.Album = japaneseAlbum;
            tagFile.Tag.Genres = ["J-Pop"];
            tagFile.Save();
        }

        var sut = new TagLibMetadataExtractor();

        // Act
        byte[] sjisBytes = shiftJis.GetBytes(japaneseTitle);
        string decodedTitle = shiftJis.GetString(sjisBytes);
        var extracted = await sut.ExtractMetadataAsync(AudioPath.Create(wavPath));

        // Assert
        Assert.Equal(japaneseTitle, decodedTitle);
        Assert.NotNull(extracted);
        Assert.Equal(japaneseTitle, extracted.Title);
        Assert.Equal(japaneseArtist, extracted.Artist);
        Assert.Equal(japaneseAlbum, extracted.Album);
        Assert.Equal("J-Pop", extracted.Genre);
        Assert.Equal(44100, extracted.SampleRate);
        Assert.Equal(16, extracted.BitsPerSample);
    }

    /// <summary>
    /// .NET 10 環境で MediaDevices の MediaDevice.GetDevices() 列挙が COM/WPD ネイティブ連携エラーなく完了することを検証します。
    /// </summary>
    [Fact]
    public void MediaDevices_NET10環境でGetDevices列挙時_COMおよびネイティブ例外なく完了すること()
    {
        // Arrange
        IReadOnlyList<MediaDevice>? devices = null;

        // Act
        Exception? exception = Record.Exception(() =>
        {
            devices = MediaDevice.GetDevices().ToList();
        });

        // Assert
        Assert.Null(exception);
        Assert.NotNull(devices);
        foreach (MediaDevice device in devices)
        {
            Assert.NotNull(device);
            Assert.NotNull(device.DeviceId);
        }
    }

    /// <summary>
    /// .NET 10 環境で Whisper.net.Runtime のネイティブ DLL が配置され、WhisperFactory 初期化時に DLL ロード失敗例外が発生しないことを検証します。
    /// </summary>
    [Fact]
    public void WhisperNetRuntime_NET10環境でネイティブDLL配置およびWhisperFactory初期化試行時_ランタイムロード例外が発生しないこと()
    {
        // Arrange
        string archFolder = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.Arm64 => "win-arm64",
            Architecture.X86 => "win-x86",
            _ => "win-x64",
        };
        string nativeDllPath = Path.Combine(AppContext.BaseDirectory, "runtimes", archFolder, "whisper.dll");

        string dummyModelPath = Path.Combine(_tempDirectory, "invalid-model.bin");
        File.WriteAllBytes(dummyModelPath, [0x00, 0x01, 0x02, 0x03]);

        // Act
        string? runtimeInfo = WhisperFactory.GetRuntimeInfo();
        Exception? loadException = Record.Exception(() =>
        {
            using var sut = WhisperFactory.FromPath(dummyModelPath);
            using var processor = sut.CreateBuilder().Build();
        });

        // Assert
        Assert.True(File.Exists(nativeDllPath), $"Whisper ネイティブ DLL が見つかりません: {nativeDllPath}");
        Assert.False(string.IsNullOrWhiteSpace(runtimeInfo));
        Assert.NotNull(loadException);
        Assert.IsNotType<DllNotFoundException>(loadException);
        Assert.IsNotType<BadImageFormatException>(loadException);
        Assert.IsNotType<EntryPointNotFoundException>(loadException);
        Assert.IsNotType<TypeInitializationException>(loadException);
    }

    private string CreateMinimalPcmWavFile(string fileName)
    {
        string filePath = Path.Combine(_tempDirectory, fileName);
        var format = new WaveFormat(44100, 16, 2);
        using (var writer = new WaveFileWriter(filePath, format))
        {
            int byteCount = (int)(format.AverageBytesPerSecond * 0.1);
            byteCount -= byteCount % format.BlockAlign;
            writer.Write(new byte[byteCount], 0, byteCount);
        }

        return filePath;
    }

    private static float CalculatePeak(float[] buffer, int count)
    {
        float peak = 0f;
        for (int i = 0; i < count; i++)
        {
            float abs = MathF.Abs(buffer[i]);
            if (abs > peak)
            {
                peak = abs;
            }
        }

        return peak;
    }

    private sealed class SineWaveSampleProvider : ISampleProvider
    {
        private readonly float _frequencyHz;
        private readonly float _amplitude;
        private long _frameIndex;

        public SineWaveSampleProvider(int sampleRate, int channels, float frequencyHz, float amplitude)
        {
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
            _frequencyHz = frequencyHz;
            _amplitude = amplitude;
        }

        public WaveFormat WaveFormat { get; }

        public int Read(float[] buffer, int offset, int count)
        {
            int channels = WaveFormat.Channels;
            int sampleRate = WaveFormat.SampleRate;
            int frames = count / channels;
            int writeIndex = offset;

            for (int f = 0; f < frames; f++)
            {
                float sample = _amplitude * MathF.Sin(2f * MathF.PI * _frequencyHz * _frameIndex / sampleRate);
                _frameIndex++;

                for (int c = 0; c < channels; c++)
                {
                    buffer[writeIndex++] = sample;
                }
            }

            return frames * channels;
        }
    }
}
