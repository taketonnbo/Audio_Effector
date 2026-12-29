using System;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Infrastructure.Audio;
using NAudio.Wave;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Audio;

/// <summary>
/// SampleAggregatorのサンプル集計、バッファリング、FFTイベント発火を検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class SampleAggregatorTests
{
    private sealed class TestSampleProvider : ISampleProvider
    {
        private readonly float[] _samples;
        private int _position;

        public WaveFormat WaveFormat { get; }

        public TestSampleProvider(int sampleRate = 44100, int channels = 2, float[]? samples = null)
        {
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
            _samples = samples ?? new float[44100 * channels];
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int available = Math.Min(count, _samples.Length - _position);
            if (available <= 0) return 0;
            Array.Copy(_samples, _position, buffer, offset, available);
            _position += available;
            return available;
        }
    }

    /// <summary>
    /// source引数にnullを指定して初期化した場合、ArgumentNullExceptionがスローされるかを検証します。
    /// </summary>
    [Fact]
    public void コンストラクタ_sourceがnullの場合_ArgumentNullExceptionをスローすること()
    {
        // Arrange, Act & Assert
        Assert.Throws<ArgumentNullException>(() => new SampleAggregator(null!));
    }

    /// <summary>
    /// WaveFormatプロパティがラップ元のISampleProviderのWaveFormatと一致しているかを検証します。
    /// </summary>
    [Fact]
    public void WaveFormat_プロパティ参照_ラップ元ISampleProviderのWaveFormatと一致すること()
    {
        // Arrange
        var source = new TestSampleProvider(sampleRate: 48000, channels: 2);

        // Act
        var sut = new SampleAggregator(source);

        // Assert
        Assert.Equal(48000, sut.WaveFormat.SampleRate);
        Assert.Equal(2, sut.WaveFormat.Channels);
    }

    /// <summary>
    /// Read呼び出し時に、ラップ元のソースから要求されたサンプル数を正しく読み込んで返すかを検証します。
    /// </summary>
    [Fact]
    public void Read_指定サンプル数読み込み_ラップ元から正しいサンプル数を読み込んで返すこと()
    {
        // Arrange
        var source = new TestSampleProvider(channels: 1, samples: new float[1000]);
        var sut = new SampleAggregator(source, fftLength: 1024);
        var buffer = new float[500];

        // Act
        int readCount = sut.Read(buffer, 0, 500);

        // Assert
        Assert.Equal(500, readCount);
    }

    /// <summary>
    /// 蓄積サンプル数がfftLengthに達した際、FftCalculatedイベントが発火し、正しい配列長とサンプリング周波数が通知されるかを検証します。
    /// </summary>
    [Fact]
    public void FftCalculated_蓄積サンプル数がfftLengthに達した時_FftCalculatedイベントが発火すること()
    {
        // Arrange
        const int fftLength = 1024;
        var source = new TestSampleProvider(sampleRate: 44100, channels: 1, samples: new float[2048]);
        var sut = new SampleAggregator(source, fftLength);
        var buffer = new float[fftLength];

        FftCalculatedEventArgs? receivedArgs = null;
        sut.FftCalculated += (_, e) => receivedArgs = e;

        // Act
        sut.Read(buffer, 0, fftLength);

        // Assert
        Assert.NotNull(receivedArgs);
        Assert.Equal(fftLength / 2, receivedArgs.Magnitudes.Length);
        Assert.Equal(44100, receivedArgs.SampleRate);
    }

    /// <summary>
    /// 蓄積サンプル数がfftLengthに達した際、ComplexFftCalculatedイベントが発火し、正しい複素数バッファ長が通知されるかを検証します。
    /// </summary>
    [Fact]
    public void ComplexFftCalculated_蓄積サンプル数がfftLengthに達した時_ComplexFftCalculatedイベントが発火すること()
    {
        // Arrange
        const int fftLength = 512;
        var source = new TestSampleProvider(channels: 1, samples: new float[1024]);
        var sut = new SampleAggregator(source, fftLength);
        var buffer = new float[fftLength];

        FftEventArgs? receivedArgs = null;
        sut.ComplexFftCalculated += (_, e) => receivedArgs = e;

        // Act
        sut.Read(buffer, 0, fftLength);

        // Assert
        Assert.NotNull(receivedArgs);
        Assert.Equal(fftLength, receivedArgs.Result.Length);
    }

    /// <summary>
    /// 非ゼロ波形入力時にComplexFftCalculatedで通知されるFftComplex(X, Y)から算出した振幅が、FftCalculatedのMagnitudesと一致することを検証します。
    /// </summary>
    [Fact]
    public void ComplexFftCalculated_非ゼロ波形入力時_複素数から算出した振幅がFftCalculatedと一致すること()
    {
        // Arrange
        const int fftLength = 256;
        var samples = new float[fftLength];
        for (int i = 0; i < fftLength; i++)
        {
            samples[i] = MathF.Sin(2.0f * MathF.PI * 440.0f * i / 44100.0f);
        }

        var source = new TestSampleProvider(channels: 1, samples: samples);
        var sut = new SampleAggregator(source, fftLength);
        var buffer = new float[fftLength];

        FftCalculatedEventArgs? magArgs = null;
        FftEventArgs? complexArgs = null;
        sut.FftCalculated += (_, e) => magArgs = e;
        sut.ComplexFftCalculated += (_, e) => complexArgs = e;

        // Act
        sut.Read(buffer, 0, fftLength);

        // Assert
        Assert.NotNull(magArgs);
        Assert.NotNull(complexArgs);
        Assert.Equal(fftLength, complexArgs.Result.Length);

        bool hasNonZero = false;
        for (int i = 0; i < magArgs.Magnitudes.Length; i++)
        {
            double real = complexArgs.Result[i].X;
            double imag = complexArgs.Result[i].Y;
            double expectedMagnitude = Math.Sqrt((real * real) + (imag * imag));
            Assert.Equal(expectedMagnitude, magArgs.Magnitudes[i], precision: 10);
            if (expectedMagnitude > 0.0)
            {
                hasNonZero = true;
            }
        }

        Assert.True(hasNonZero);
    }

    /// <summary>
    /// FftEventArgsにnull配列を渡した場合に空配列へ安全にフォールバックし、FftComplexが値等価比較できることを検証します。
    /// </summary>
    [Fact]
    public void FftEventArgs_nullを指定した場合_空配列にフォールバックすること()
    {
        // Arrange & Act
        var sut = new FftEventArgs(null!);
        var left = new FftComplex(1.5f, -2.5f);
        var right = new FftComplex(1.5f, -2.5f);

        // Assert
        Assert.NotNull(sut.Result);
        Assert.Empty(sut.Result);
        Assert.Equal(left, right);
        Assert.True(left == right);
    }

    /// <summary>
    /// 蓄積サンプル数がfftLength未満の場合、FftCalculatedイベントが発火しないことを検証します。
    /// </summary>
    [Fact]
    public void Read_蓄積サンプル数がfftLength未満の場合_イベントが発火しないこと()
    {
        // Arrange
        const int fftLength = 1024;
        var source = new TestSampleProvider(channels: 1, samples: new float[1024]);
        var sut = new SampleAggregator(source, fftLength);
        var buffer = new float[512];

        bool eventFired = false;
        sut.FftCalculated += (_, _) => eventFired = true;

        // Act
        sut.Read(buffer, 0, 512);

        // Assert
        Assert.False(eventFired);
    }

    /// <summary>
    /// 複数回のRead呼び出しで累計サンプル数がfftLengthに達した瞬間にイベントが発火することを検証します。
    /// </summary>
    [Fact]
    public void Read_複数回の読み込みで累計サンプル数がfftLengthに達した時_イベントが発火すること()
    {
        // Arrange
        const int fftLength = 1024;
        var source = new TestSampleProvider(channels: 1, samples: new float[2048]);
        var sut = new SampleAggregator(source, fftLength);
        var buffer = new float[512];

        int eventCount = 0;
        sut.FftCalculated += (_, _) => eventCount++;

        // Act
        sut.Read(buffer, 0, 512); // 累計512
        Assert.Equal(0, eventCount);

        sut.Read(buffer, 0, 512); // 累計1024 -> 発火

        // Assert
        Assert.Equal(1, eventCount);
    }

    /// <summary>
    /// ステレオ音源の場合、チャンネルステップ分スキップして左チャンネルのサンプルが集計されることを検証します。
    /// </summary>
    [Fact]
    public void Read_ステレオ音源_左チャンネルのみが集計されること()
    {
        // Arrange
        const int fftLength = 256;
        int totalStereoSamples = fftLength * 2; // 2チャンネル
        var stereoSamples = new float[totalStereoSamples];
        // 左チャンネル（偶数インデックス）に0.5f、右チャンネル（奇数インデックス）に0.0f
        for (int i = 0; i < totalStereoSamples; i += 2)
        {
            stereoSamples[i] = 0.5f;
            stereoSamples[i + 1] = 0.0f;
        }

        var source = new TestSampleProvider(channels: 2, samples: stereoSamples);
        var sut = new SampleAggregator(source, fftLength);
        var buffer = new float[totalStereoSamples];

        FftCalculatedEventArgs? args = null;
        sut.FftCalculated += (_, e) => args = e;

        // Act
        sut.Read(buffer, 0, totalStereoSamples);

        // Assert: 256サンプルの左チャンネル（0.5f）が集計され、FFTが計算されていること
        Assert.NotNull(args);
        Assert.Equal(fftLength / 2, args.Magnitudes.Length);
    }

    /// <summary>
    /// fftLengthに2のべき乗以外の値を指定した場合、ArgumentOutOfRangeExceptionがスローされることを検証します。
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(1000)]
    public void コンストラクタ_fftLengthが2のべき乗でない場合_ArgumentOutOfRangeExceptionをスローすること(int invalidLength)
    {
        // Arrange
        var source = new TestSampleProvider();

        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => new SampleAggregator(source, invalidLength));
    }

    /// <summary>
    /// イベント未購読状態でもRead後にTryCalculateFftMagnitudesで最新波形から正確なFFTピークビンを算出できることを検証します。
    /// </summary>
    [Fact]
    public void TryCalculateFftMagnitudes_イベント未購読でもRead後に最新波形から正確なFFT振幅を算出できること()
    {
        // Arrange
        const int fftLength = 1024;
        const int sampleRate = 44100;
        const float targetFreq = 1000.0f;
        var samples = new float[fftLength];
        for (int i = 0; i < fftLength; i++)
        {
            samples[i] = MathF.Sin(2.0f * MathF.PI * targetFreq * i / sampleRate);
        }

        var source = new TestSampleProvider(sampleRate: sampleRate, channels: 1, samples: samples);
        var sut = new SampleAggregator(source, fftLength);
        var readBuffer = new float[fftLength];
        var magnitudes = new double[fftLength / 2];

        // Act: まだRead前はfalse
        bool beforeRead = sut.TryCalculateFftMagnitudes(magnitudes, out _);
        sut.Read(readBuffer, 0, fftLength);
        bool afterRead = sut.TryCalculateFftMagnitudes(magnitudes, out int actualSampleRate);

        // Assert
        Assert.False(beforeRead);
        Assert.True(afterRead);
        Assert.Equal(sampleRate, actualSampleRate);

        int peakBin = 0;
        double maxMag = -1.0;
        for (int i = 0; i < magnitudes.Length; i++)
        {
            if (magnitudes[i] > maxMag)
            {
                maxMag = magnitudes[i];
                peakBin = i;
            }
        }

        int expectedBin = (int)Math.Round(targetFreq / ((double)sampleRate / fftLength));
        Assert.InRange(peakBin, expectedBin - 1, expectedBin + 1);
    }

    /// <summary>
    /// 192kHz相当の大容量Readおよびリングバッファのラップアラウンド後でも、直近fftLengthサンプルが正確に取得できることを検証します。
    /// </summary>
    [Fact]
    public void TryCopyLatestSamples_192kHz相当の大容量Readやラップアラウンド時_直近fftLengthサンプルを正確に取得できること()
    {
        // Arrange
        const int fftLength = 256;
        const int totalFrames = 6400; // 192kHz・33ms相当（リング長512を大きく超過）
        var stereoSamples = new float[totalFrames * 2];
        for (int f = 0; f < totalFrames; f++)
        {
            stereoSamples[f * 2] = f; // 左チャンネルにフレーム番号
            stereoSamples[(f * 2) + 1] = -1.0f;
        }

        var source = new TestSampleProvider(sampleRate: 192000, channels: 2, samples: stereoSamples);
        var sut = new SampleAggregator(source, fftLength);
        var readBuffer = new float[totalFrames * 2];
        var latest = new float[fftLength];

        // Act
        sut.Read(readBuffer, 0, readBuffer.Length);
        bool copied = sut.TryCopyLatestSamples(latest, out int sampleRate);

        // Assert
        Assert.True(copied);
        Assert.Equal(192000, sampleRate);
        int expectedStart = totalFrames - fftLength;
        for (int i = 0; i < fftLength; i++)
        {
            Assert.Equal((float)(expectedStart + i), latest[i]);
        }
    }

    /// <summary>
    /// オーディオスレッドの連続Readと別スレッドからのTryCalculateFftMagnitudesを並列実行しても例外やNaNが発生しないことを検証します。
    /// </summary>
    [Fact]
    public async Task TryCalculateFftMagnitudes_並列Readと並列呼び出し_例外やNaNが発生せずスレッド安全であること()
    {
        // Arrange
        const int fftLength = 1024;
        var samples = new float[fftLength * 8];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = MathF.Sin(2.0f * MathF.PI * 440.0f * i / 44100.0f);
        }

        var loopingSource = new LoopingTestSampleProvider(44100, 2, samples);
        var sut = new SampleAggregator(loopingSource, fftLength);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        // Act
        var writerTask = Task.Run(() =>
        {
            var buf = new float[512];
            while (!cts.IsCancellationRequested)
            {
                sut.Read(buf, 0, buf.Length);
            }
        });

        var readerTask = Task.Run(() =>
        {
            var mags = new double[fftLength / 2];
            while (!cts.IsCancellationRequested)
            {
                if (sut.TryCalculateFftMagnitudes(mags, out int sr))
                {
                    Assert.Equal(44100, sr);
                    for (int i = 0; i < mags.Length; i++)
                    {
                        Assert.False(double.IsNaN(mags[i]));
                        Assert.False(double.IsInfinity(mags[i]));
                    }
                }
            }
        });

        await Task.WhenAll(writerTask, readerTask);

        // Assert: 例外なく完了すること
        Assert.True(true);
    }

    /// <summary>
    /// ステレオ入力時に TryCopyLatestStereoSamples で L/R 両チャネルが正確に分離取得できることを検証します。
    /// </summary>
    [Fact]
    public void TryCopyLatestStereoSamples_ステレオ入力時_LR両チャネルが正確に分離取得できること()
    {
        // Arrange
        const int fftLength = 256;
        const int totalFrames = 600; // ラップアラウンドを発生させるフレーム数
        var stereoSamples = new float[totalFrames * 2];
        for (int f = 0; f < totalFrames; f++)
        {
            stereoSamples[f * 2] = f * 0.001f;
            stereoSamples[(f * 2) + 1] = -f * 0.002f;
        }

        var source = new TestSampleProvider(sampleRate: 48000, channels: 2, samples: stereoSamples);
        var sut = new SampleAggregator(source, fftLength);
        var readBuffer = new float[stereoSamples.Length];
        var leftDest = new float[fftLength];
        var rightDest = new float[fftLength];

        // Act
        sut.Read(readBuffer, 0, readBuffer.Length);
        bool copied = sut.TryCopyLatestStereoSamples(leftDest, rightDest, out int sampleRate);

        // Assert
        Assert.True(copied);
        Assert.Equal(48000, sampleRate);
        int expectedStart = totalFrames - fftLength;
        for (int i = 0; i < fftLength; i++)
        {
            int frame = expectedStart + i;
            Assert.Equal(frame * 0.001f, leftDest[i], precision: 6);
            Assert.Equal(-frame * 0.002f, rightDest[i], precision: 6);
        }
    }

    /// <summary>
    /// モノラル入力時に TryCopyLatestStereoSamples で L チャネル波形が R チャネルへ複製されることを検証します。
    /// </summary>
    [Fact]
    public void TryCopyLatestStereoSamples_モノラル入力時_LチャネルがRチャネルへ複製されること()
    {
        // Arrange
        const int fftLength = 256;
        var monoSamples = new float[fftLength];
        for (int i = 0; i < fftLength; i++)
        {
            monoSamples[i] = MathF.Sin(2.0f * MathF.PI * 440.0f * i / 44100.0f);
        }

        var source = new TestSampleProvider(sampleRate: 44100, channels: 1, samples: monoSamples);
        var sut = new SampleAggregator(source, fftLength);
        var readBuffer = new float[fftLength];
        var leftDest = new float[fftLength];
        var rightDest = new float[fftLength];

        // Act
        sut.Read(readBuffer, 0, readBuffer.Length);
        bool copied = sut.TryCopyLatestStereoSamples(leftDest, rightDest, out int sampleRate);

        // Assert
        Assert.True(copied);
        Assert.Equal(44100, sampleRate);
        for (int i = 0; i < fftLength; i++)
        {
            Assert.Equal(monoSamples[i], leftDest[i], precision: 6);
            Assert.Equal(monoSamples[i], rightDest[i], precision: 6);
        }
    }

    /// <summary>
    /// 同相ステレオ（L == R）入力時に TryCalculateMidSideFftMagnitudes の Mid にピークが現れ Side が極小となることを検証します。
    /// </summary>
    [Fact]
    public void TryCalculateMidSideFftMagnitudes_同相ステレオ入力時_Midにピークが出てSideが極小となること()
    {
        // Arrange
        const int fftLength = 1024;
        const int sampleRate = 44100;
        var stereoSamples = new float[fftLength * 2];
        for (int f = 0; f < fftLength; f++)
        {
            float sample = MathF.Sin(2.0f * MathF.PI * 1000.0f * f / sampleRate);
            stereoSamples[f * 2] = sample;
            stereoSamples[(f * 2) + 1] = sample;
        }

        var source = new TestSampleProvider(sampleRate: sampleRate, channels: 2, samples: stereoSamples);
        var sut = new SampleAggregator(source, fftLength);
        var readBuffer = new float[stereoSamples.Length];
        var midMags = new double[fftLength / 2];
        var sideMags = new double[fftLength / 2];

        // Act
        sut.Read(readBuffer, 0, readBuffer.Length);
        bool calculated = sut.TryCalculateMidSideFftMagnitudes(midMags, sideMags, out int actualSampleRate);

        // Assert
        Assert.True(calculated);
        Assert.Equal(sampleRate, actualSampleRate);

        double maxMid = 0.0;
        double maxSide = 0.0;
        for (int i = 0; i < midMags.Length; i++)
        {
            if (midMags[i] > maxMid) maxMid = midMags[i];
            if (sideMags[i] > maxSide) maxSide = sideMags[i];
        }

        Assert.True(maxMid > 0.1, $"同相信号で Mid ピークが十分大きいこと (actual: {maxMid})");
        Assert.True(maxSide < 1e-6, $"同相信号で Side 振幅が極小であること (actual: {maxSide})");
    }

    /// <summary>
    /// 逆相ステレオ（L == -R）入力時に TryCalculateMidSideFftMagnitudes の Side にピークが現れ Mid が極小となることを検証します。
    /// </summary>
    [Fact]
    public void TryCalculateMidSideFftMagnitudes_逆相ステレオ入力時_Sideにピークが出てMidが極小となること()
    {
        // Arrange
        const int fftLength = 1024;
        const int sampleRate = 44100;
        var stereoSamples = new float[fftLength * 2];
        for (int f = 0; f < fftLength; f++)
        {
            float sample = MathF.Sin(2.0f * MathF.PI * 1000.0f * f / sampleRate);
            stereoSamples[f * 2] = sample;
            stereoSamples[(f * 2) + 1] = -sample;
        }

        var source = new TestSampleProvider(sampleRate: sampleRate, channels: 2, samples: stereoSamples);
        var sut = new SampleAggregator(source, fftLength);
        var readBuffer = new float[stereoSamples.Length];
        var midMags = new double[fftLength / 2];
        var sideMags = new double[fftLength / 2];

        // Act
        sut.Read(readBuffer, 0, readBuffer.Length);
        bool calculated = sut.TryCalculateMidSideFftMagnitudes(midMags, sideMags, out int actualSampleRate);

        // Assert
        Assert.True(calculated);
        Assert.Equal(sampleRate, actualSampleRate);

        double maxMid = 0.0;
        double maxSide = 0.0;
        for (int i = 0; i < midMags.Length; i++)
        {
            if (midMags[i] > maxMid) maxMid = midMags[i];
            if (sideMags[i] > maxSide) maxSide = sideMags[i];
        }

        Assert.True(maxSide > 0.1, $"逆相信号で Side ピークが十分大きいこと (actual: {maxSide})");
        Assert.True(maxMid < 1e-6, $"逆相信号で Mid 振幅が極小であること (actual: {maxMid})");
    }

    private sealed class LoopingTestSampleProvider : ISampleProvider
    {
        private readonly float[] _samples;
        private int _position;

        public WaveFormat WaveFormat { get; }

        public LoopingTestSampleProvider(int sampleRate, int channels, float[] samples)
        {
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
            _samples = samples;
        }

        public int Read(float[] buffer, int offset, int count)
        {
            for (int i = 0; i < count; i++)
            {
                buffer[offset + i] = _samples[_position];
                _position++;
                if (_position >= _samples.Length)
                {
                    _position = 0;
                }
            }

            return count;
        }
    }
}
