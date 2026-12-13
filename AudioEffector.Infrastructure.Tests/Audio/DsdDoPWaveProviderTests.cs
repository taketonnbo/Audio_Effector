using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Infrastructure.Audio;
using NAudio.Wave;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Audio;

/// <summary>
/// DoP v1.1 パケット生成（DsdDoPWaveProvider）、WASAPI 排他／共有／WaveOut フォールバック（AudioOutputFactory）、
/// およびソースサンプルレート自動追従・DoP 判定（AudioService）を検証するテストクラス
/// </summary>
public sealed class DsdDoPWaveProviderTests : IDisposable
{
    private readonly string _tempDirectory;

    public DsdDoPWaveProviderTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "AudioEffectorTests_DoP", Guid.NewGuid().ToString("N"));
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
        catch
        {
            // クリーンアップエラーは無視
        }
    }

    /// <summary>
    /// DSD64 / DSD128 / DSD256 の各サンプリングレートに対して正しい DoP v1.1 24bit PCM サンプルレートが算出されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(2_822_400, 176_400)]
    [InlineData(5_644_800, 352_800)]
    [InlineData(11_289_600, 705_600)]
    [InlineData(3_072_000, 192_000)]
    [InlineData(6_144_000, 384_000)]
    [InlineData(44_100, 0)]
    [InlineData(0, 0)]
    public void CalculateDoPPcmSampleRate_各種DSDレート_正しいDoP用PCMサンプルレートを返すこと(
        int dsdSampleRate,
        int expectedPcmRate)
    {
        // Arrange & Act
        int actual = DsdDoPWaveProvider.CalculateDoPPcmSampleRate(dsdSampleRate);

        // Assert
        Assert.Equal(expectedPcmRate, actual);
    }

    /// <summary>
    /// 合成 DSF（LSB-first）および DFF（MSB-first）から DoP v1.1 の 24bit PCM フレームと 0x05/0xFA 交互マーカーが正しく生成されることを検証します。
    /// </summary>
    [Fact]
    public void DsdDoPWaveProvider_DSFファイル_交互マーカー0x05と0xFAおよびLSB反転24bitフレームを正しく生成すること()
    {
        // Arrange: ch0 に [0x80, 0x01]、ch1 に [0x80, 0x01]（LSB-first のため反転後 [0x01, 0x80]）
        string dsfPath = CreateSyntheticDsfFile(
            "dop_dsd64.dsf",
            sampleRate: 2_822_400,
            channels: 2,
            blockSizePerChannel: 4,
            blocksCount: 2,
            isLsbFirst: true,
            perChannelPattern: [0x80, 0x01, 0xC0, 0x03]);

        bool endOfStreamRaised = false;
        using var sut = new DsdDoPWaveProvider(dsfPath);
        sut.EndOfStream += () => endOfStreamRaised = true;

        // Assert: WaveFormat = 176.4kHz / 24bit / 2ch
        Assert.Equal(176_400, sut.WaveFormat.SampleRate);
        Assert.Equal(24, sut.WaveFormat.BitsPerSample);
        Assert.Equal(2, sut.WaveFormat.Channels);
        Assert.Equal(WaveFormatEncoding.Pcm, sut.WaveFormat.Encoding);

        // Act: 2 フレーム（2ch × 3byte × 2frame = 12 bytes）読み出し
        byte[] buffer = new byte[12];
        int read = sut.Read(buffer, 0, buffer.Length);

        // Assert:
        // Frame 0 (marker = 0x05): b0 = rev(0x80) = 0x01, b1 = rev(0x01) = 0x80 -> [b1=0x80, b0=0x01, 0x05]
        Assert.Equal(12, read);
        Assert.Equal(0x80, buffer[0]);
        Assert.Equal(0x01, buffer[1]);
        Assert.Equal(0x05, buffer[2]);
        Assert.Equal(0x80, buffer[3]);
        Assert.Equal(0x01, buffer[4]);
        Assert.Equal(0x05, buffer[5]);

        // Frame 1 (marker = 0xFA): b0 = rev(0xC0) = 0x03, b1 = rev(0x03) = 0xC0 -> [b1=0xC0, b0=0x03, 0xFA]
        Assert.Equal(0xC0, buffer[6]);
        Assert.Equal(0x03, buffer[7]);
        Assert.Equal(0xFA, buffer[8]);
        Assert.Equal(0xC0, buffer[9]);
        Assert.Equal(0x03, buffer[10]);
        Assert.Equal(0xFA, buffer[11]);

        // 末尾まで読み切ると EndOfStream が発火し EOF=0 になること
        byte[] drain = new byte[64];
        while (sut.Read(drain, 0, drain.Length) > 0)
        {
        }

        Assert.True(endOfStreamRaised);

        // シーク後にフレーム番号に応じたマーカーが整合すること（奇数フレームへシーク → 0xFA）
        sut.Position = 6; // Frame 1
        byte[] seekBuf = new byte[6];
        int afterSeek = sut.Read(seekBuf, 0, seekBuf.Length);
        Assert.Equal(6, afterSeek);
        Assert.Equal(0xFA, seekBuf[2]);
    }

    /// <summary>
    /// AudioOutputFactory が WASAPI 排他モード成功時は WasapiExclusiveEventSync を返し、
    /// 排他モード初期化失敗時は WASAPI 共有モードへ安全にフォールバックすることを検証します。
    /// </summary>
    [Fact]
    public void AudioOutputFactory_WASAPI排他モード_成功および失敗時の共有モードフォールバックが正しく動作すること()
    {
        // Arrange: 排他成功ケース
        using var fakeExclusive = new FakeWavePlayer();
        using var fakeShared = new FakeWavePlayer();
        using var fakeWaveOut = new FakeWavePlayer();
        var successFactory = new AudioOutputFactory(
            wasapiSharedCreator: _ => fakeShared,
            wasapiExclusiveCreator: _ => fakeExclusive,
            waveOutCreator: _ => fakeWaveOut);
        var provider = new SilenceProvider(WaveFormat.CreateIeeeFloatWaveFormat(96000, 2)).ToSampleProvider();

        // Act
        var exclusiveResult = successFactory.CreateAndInitOutputDevice(provider, 100, AudioOutputMode.WasapiExclusive);

        // Assert
        Assert.Equal(AudioOutputBackend.WasapiExclusiveEventSync, exclusiveResult.Backend);
        Assert.False(exclusiveResult.IsFallback);
        var wrappedExclusive = Assert.IsType<WasapiExclusiveWavePlayer>(exclusiveResult.OutputDevice);
        Assert.Same(fakeExclusive, wrappedExclusive.InnerPlayer);
        wrappedExclusive.Dispose();

        // Arrange: 排他初期化失敗 → 共有モードへフォールバック
        using var fallbackShared = new FakeWavePlayer();
        using var fallbackWaveOut = new FakeWavePlayer();
        var fallbackFactory = new AudioOutputFactory(
            wasapiSharedCreator: _ => fallbackShared,
            wasapiExclusiveCreator: _ => throw new InvalidOperationException("デバイス占有中"),
            waveOutCreator: _ => fallbackWaveOut);

        // Act
        var fallbackResult = fallbackFactory.CreateAndInitOutputDevice(provider, 100, AudioOutputMode.WasapiExclusive);

        // Assert
        Assert.Equal(AudioOutputBackend.WasapiSharedEventSync, fallbackResult.Backend);
        Assert.True(fallbackResult.IsFallback);
        Assert.Contains("WASAPI 排他モード初期化失敗", fallbackResult.FallbackReason);
        Assert.Same(fallbackShared, fallbackResult.OutputDevice);

        // Arrange & Act: WaveOut 明示選択
        using var explicitWaveOut = new FakeWavePlayer();
        var waveOutFactory = new AudioOutputFactory(
            wasapiSharedCreator: _ => fakeShared,
            wasapiExclusiveCreator: _ => fakeExclusive,
            waveOutCreator: _ => explicitWaveOut);
        var waveOutResult = waveOutFactory.CreateAndInitOutputDevice(provider, 100, AudioOutputMode.WaveOut);

        // Assert
        Assert.Equal(AudioOutputBackend.WaveOutEvent, waveOutResult.Backend);
        Assert.False(waveOutResult.IsFallback);
        Assert.Same(explicitWaveOut, waveOutResult.OutputDevice);
    }

    /// <summary>
    /// AudioService.ResolveEffectiveSampleRate と ShouldAttemptDoP が設定に応じてリサンプリングバイパスおよび DoP 試行可否を正しく判定することを検証します。
    /// </summary>
    [Theory]
    [InlineData(96000, 44100, true, 96000)]
    [InlineData(192000, 44100, true, 192000)]
    [InlineData(88200, 48000, false, 48000)]
    [InlineData(44100, 44100, false, 44100)]
    public void AudioService_ResolveEffectiveSampleRate_自動追従設定に応じてリサンプリングバイパスを判定すること(
        int sourceRate,
        int configuredRate,
        bool followSource,
        int expectedRate)
    {
        // Arrange & Act
        int actual = AudioService.ResolveEffectiveSampleRate(sourceRate, configuredRate, followSource);

        // Assert
        Assert.Equal(expectedRate, actual);
    }

    /// <summary>
    /// DoP 出力は WASAPI 排他モードかつ DoP 選択かつ DSD ファイルの場合のみ試行されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(@"C:\Music\track.dsf", AudioOutputMode.WasapiExclusive, DsdOutputMode.DoP, true)]
    [InlineData(@"C:\Music\track.dff", AudioOutputMode.WasapiExclusive, DsdOutputMode.DoP, true)]
    [InlineData(@"C:\Music\track.dsf", AudioOutputMode.WasapiShared, DsdOutputMode.DoP, false)]
    [InlineData(@"C:\Music\track.dsf", AudioOutputMode.WasapiExclusive, DsdOutputMode.PcmConversion, false)]
    [InlineData(@"C:\Music\track.flac", AudioOutputMode.WasapiExclusive, DsdOutputMode.DoP, false)]
    public void AudioService_ShouldAttemptDoP_条件に応じたDoP試行可否を返すこと(
        string filePath,
        AudioOutputMode outputMode,
        DsdOutputMode dsdMode,
        bool expected)
    {
        // Arrange & Act
        bool actual = AudioService.ShouldAttemptDoP(filePath, outputMode, dsdMode);

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// DSDIFF (.dff・MSB-first) ファイルからビット反転なしで正しい DoP v1.1 24bit フレームが生成され、
    /// Dispose 後の Read / Position 設定が ObjectDisposedException を送出することを検証します。
    /// </summary>
    [Fact]
    public void DsdDoPWaveProvider_DFFファイル_MSB順24bitフレーム生成とDispose後の例外送出が正しいこと()
    {
        // Arrange: ch0=[0x12, 0x34], ch1=[0x56, 0x78] (MSB-first バイトインターリーブ)
        string dffPath = CreateSyntheticDffFile(
            "dop_dsd128.dff",
            sampleRate: 5_644_800,
            channels: 2,
            interleavedAudioBytes: [0x12, 0x56, 0x34, 0x78, 0xAA, 0xBB, 0xCC, 0xDD]);

        var sut = new DsdDoPWaveProvider(dffPath);
        try
        {
            Assert.Equal(352_800, sut.WaveFormat.SampleRate);
            Assert.Equal(24, sut.WaveFormat.BitsPerSample);

            byte[] buffer = new byte[12];
            int read = sut.Read(buffer, 0, buffer.Length);

            // Frame 0 (marker=0x05): ch0=[0x34, 0x12, 0x05], ch1=[0x78, 0x56, 0x05]
            Assert.Equal(12, read);
            Assert.Equal(0x34, buffer[0]);
            Assert.Equal(0x12, buffer[1]);
            Assert.Equal(0x05, buffer[2]);
            Assert.Equal(0x78, buffer[3]);
            Assert.Equal(0x56, buffer[4]);
            Assert.Equal(0x05, buffer[5]);

            // Frame 1 (marker=0xFA): ch0=[0xCC, 0xAA, 0xFA], ch1=[0xDD, 0xBB, 0xFA]
            Assert.Equal(0xCC, buffer[6]);
            Assert.Equal(0xAA, buffer[7]);
            Assert.Equal(0xFA, buffer[8]);
            Assert.Equal(0xDD, buffer[9]);
            Assert.Equal(0xBB, buffer[10]);
            Assert.Equal(0xFA, buffer[11]);
        }
        finally
        {
            sut.Dispose();
        }

        // Assert: Dispose 後は ObjectDisposedException
        Assert.Throws<ObjectDisposedException>(() => sut.Read(new byte[12], 0, 12));
        Assert.Throws<ObjectDisposedException>(() => sut.Position = 0);
    }

    /// <summary>
    /// AudioOutputFactory で allowFallback=false 指定時に排他モード失敗で共有モードへ落ちず即例外送出すること、
    /// および AudioService が DoP 失敗時にリアルタイム PCM 変換へ自動フォールバックして再生開始できることを検証します。
    /// </summary>
    [Fact]
    public async System.Threading.Tasks.Task AudioService_DoP排他初期化失敗時_共有モードのPCM変換へ自動フォールバックして再生できること()
    {
        // Arrange
        int sharedCreateCount = 0;
        using var sharedPlayer = new FakeWavePlayer();
        using var waveOutPlayer = new FakeWavePlayer();
        var factory = new AudioOutputFactory(
            wasapiSharedCreator: _ =>
            {
                sharedCreateCount++;
                return sharedPlayer;
            },
            wasapiExclusiveCreator: _ => throw new InvalidOperationException("DoP 排他非対応"),
            waveOutCreator: _ => waveOutPlayer);

        // allowFallback=false の単体検証（共有クリエイタが呼ばれないこと）
        var dummyWave = new SilenceProvider(new WaveFormat(176_400, 24, 2));
        Assert.Throws<InvalidOperationException>(() =>
            factory.CreateAndInitWaveProviderOutputDevice(dummyWave, 100, AudioOutputMode.WasapiExclusive, allowFallback: false));
        Assert.Equal(0, sharedCreateCount);

        // AudioService 結合検証: DoP 排他失敗 → PCM 変換フォールバックで再生開始
        string dsfPath = CreateSyntheticDsfFile(
            "fallback_dop.dsf",
            sampleRate: 2_822_400,
            channels: 2,
            blockSizePerChannel: 64,
            blocksCount: 4,
            isLsbFirst: true,
            perChannelPattern: [0x69, 0x69, 0x69, 0x69]);

        using var audioService = new AudioService(outputFactory: factory);
        audioService.UpdateAudioOutputSettings(AudioOutputMode.WasapiExclusive, followSourceSampleRate: true, DsdOutputMode.DoP);
        var track = new Track { FilePath = dsfPath, Title = "DoP Fallback Track" };

        // Act
        bool started = await audioService.PlayTrackAsync(track);

        // Assert
        Assert.True(started);
        Assert.False(audioService.IsDoPActive);
        Assert.Contains("PCM 変換へフォールバック", audioService.ActiveOutputStatusText);
        Assert.Equal(1, sharedCreateCount);
    }

    private string CreateSyntheticDffFile(
        string fileName,
        int sampleRate,
        int channels,
        byte[] interleavedAudioBytes)
    {
        string path = Path.Combine(_tempDirectory, fileName);

        using var propPayload = new MemoryStream();
        propPayload.Write("SND "u8);
        WriteBeChunk(propPayload, "FS  ", buf =>
        {
            byte[] fs = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(fs, (uint)sampleRate);
            buf.Write(fs);
        });
        WriteBeChunk(propPayload, "CHNL", buf =>
        {
            byte[] ch = new byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(ch, (ushort)channels);
            buf.Write(ch);
            buf.Write("SLFT"u8);
            buf.Write("SRGT"u8);
        });
        WriteBeChunk(propPayload, "CMPR", buf =>
        {
            buf.Write("DSD "u8);
            buf.WriteByte(0);
        });

        using var body = new MemoryStream();
        body.Write("DSD "u8);
        WriteBeChunk(body, "PROP", s => s.Write(propPayload.ToArray()));
        WriteBeChunk(body, "DSD ", s => s.Write(interleavedAudioBytes));

        byte[] bodyBytes = body.ToArray();
        using var fileStream = new MemoryStream();
        fileStream.Write("FRM8"u8);
        byte[] sizeBuf = new byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(sizeBuf, (ulong)bodyBytes.Length);
        fileStream.Write(sizeBuf);
        fileStream.Write(bodyBytes);
        File.WriteAllBytes(path, fileStream.ToArray());
        return path;
    }

    private static void WriteBeChunk(Stream stream, string chunkId, Action<MemoryStream> writePayload)
    {
        using var payload = new MemoryStream();
        writePayload(payload);
        byte[] bytes = payload.ToArray();
        stream.Write(Encoding.ASCII.GetBytes(chunkId));
        byte[] sizeBuf = new byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(sizeBuf, (ulong)bytes.Length);
        stream.Write(sizeBuf);
        stream.Write(bytes);
        if (bytes.Length % 2 == 1)
        {
            stream.WriteByte(0);
        }
    }

    private string CreateSyntheticDsfFile(
        string fileName,
        int sampleRate,
        int channels,
        int blockSizePerChannel,
        int blocksCount,
        bool isLsbFirst,
        byte[] perChannelPattern)
    {
        string path = Path.Combine(_tempDirectory, fileName);
        long audioDataBytes = (long)blockSizePerChannel * channels * blocksCount;
        ulong sampleCountPerChannel = (ulong)blockSizePerChannel * (ulong)blocksCount * 8UL;
        ulong dataChunkSize = 12UL + (ulong)audioDataBytes;
        ulong totalFileSize = 28UL + 52UL + dataChunkSize;

        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);

        bw.Write("DSD "u8.ToArray());
        bw.Write(28UL);
        bw.Write(totalFileSize);
        bw.Write(0UL);

        bw.Write("fmt "u8.ToArray());
        bw.Write(52UL);
        bw.Write(1U);
        bw.Write(0U);
        bw.Write(channels == 1 ? 1U : 2U);
        bw.Write((uint)channels);
        bw.Write((uint)sampleRate);
        bw.Write(isLsbFirst ? 1U : 8U);
        bw.Write(sampleCountPerChannel);
        bw.Write((uint)blockSizePerChannel);
        bw.Write(0U);

        bw.Write("data"u8.ToArray());
        bw.Write(dataChunkSize);
        for (int b = 0; b < blocksCount; b++)
        {
            for (int ch = 0; ch < channels; ch++)
            {
                for (int i = 0; i < blockSizePerChannel; i++)
                {
                    bw.Write(perChannelPattern[i % perChannelPattern.Length]);
                }
            }
        }

        bw.Flush();
        File.WriteAllBytes(path, ms.ToArray());
        return path;
    }

    private sealed class FakeWavePlayer : IWavePlayer
    {
        public float Volume { get; set; } = 1.0f;
        public NAudio.Wave.PlaybackState PlaybackState { get; private set; } = NAudio.Wave.PlaybackState.Stopped;
        public WaveFormat OutputWaveFormat => WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
        public event EventHandler<StoppedEventArgs>? PlaybackStopped;

        public void Init(IWaveProvider waveProvider)
        {
        }

        public void Play()
        {
            PlaybackState = NAudio.Wave.PlaybackState.Playing;
        }

        public void Stop()
        {
            PlaybackState = NAudio.Wave.PlaybackState.Stopped;
            PlaybackStopped?.Invoke(this, new StoppedEventArgs());
        }

        public void Pause()
        {
            PlaybackState = NAudio.Wave.PlaybackState.Paused;
        }

        public void Dispose()
        {
        }
    }
}
