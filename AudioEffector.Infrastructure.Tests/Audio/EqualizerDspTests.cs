using System;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Infrastructure.Audio;
using NAudio.Wave;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Audio;

/// <summary>
/// EqualizerDspの10バンドBiQuadイコライザー処理およびゲイン制御を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class EqualizerDspTests
{
    private static readonly float[] DefaultFrequencies = [31.25f, 62.5f, 125f, 250f, 500f, 1000f, 2000f, 4000f, 8000f, 16000f];

    private sealed class TestSampleProvider : ISampleProvider
    {
        private readonly float[] _samples;
        private int _position;

        public WaveFormat WaveFormat { get; }

        public TestSampleProvider(int sampleRate = 44100, int channels = 1, float[]? samples = null)
        {
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
            _samples = samples ?? new float[44100];
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int available = Math.Min(count, _samples.Length - _position);
            if (available <= 0) return 0;
            for (int i = 0; i < available; i++)
            {
                buffer[offset + i] = _samples[_position + i];
            }

            _position += available;
            return available;
        }
    }

    /// <summary>
    /// sourceまたはfrequenciesにnullを指定して初期化した場合、ArgumentNullExceptionがスローされるかを検証します。
    /// </summary>
    [Fact]
    public void コンストラクタ_sourceまたはfrequenciesがnullの場合_ArgumentNullExceptionをスローすること()
    {
        // Arrange
        var source = new TestSampleProvider();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new EqualizerDsp(null!, DefaultFrequencies));
        Assert.Throws<ArgumentNullException>(() => new EqualizerDsp(source, null!));
    }

    /// <summary>
    /// WaveFormatプロパティがラップ元のWaveFormatと一致しているかを検証します。
    /// </summary>
    [Fact]
    public void WaveFormat_プロパティ参照_ラップ元ISampleProviderのWaveFormatと一致すること()
    {
        // Arrange
        var source = new TestSampleProvider(sampleRate: 48000, channels: 2);

        // Act
        var sut = new EqualizerDsp(source, DefaultFrequencies);

        // Assert
        Assert.Equal(48000, sut.WaveFormat.SampleRate);
        Assert.Equal(2, sut.WaveFormat.Channels);
    }

    /// <summary>
    /// SetBandGainおよびUpdateGainで特定バンドのゲインを変更した際、例外なく設定され処理が継続できるかを検証します。
    /// </summary>
    [Fact]
    public void SetBandGainおよびUpdateGain_特定バンドのゲイン設定_フィルタが更新されること()
    {
        // Arrange
        var source = new TestSampleProvider();
        var sut = new EqualizerDsp(source, DefaultFrequencies);

        // Act
        sut.SetBandGain(0, 6.0f);
        sut.UpdateGain(1, -3.0f);

        var buffer = new float[100];
        int read = sut.Read(buffer, 0, 100);

        // Assert
        Assert.Equal(100, read);
    }

    /// <summary>
    /// 範囲外（負値またはバンド数以上）のインデックスを指定した場合、例外をスローせず安全に無視されるかを検証します。
    /// </summary>
    [Fact]
    public void SetBandGain_範囲外インデックス指定_例外をスローせず無視されること()
    {
        // Arrange
        var source = new TestSampleProvider();
        var sut = new EqualizerDsp(source, DefaultFrequencies);

        // Act
        var exNegative = Record.Exception(() => sut.SetBandGain(-1, 5.0f));
        var exOverflow = Record.Exception(() => sut.SetBandGain(100, 5.0f));

        // Assert
        Assert.Null(exNegative);
        Assert.Null(exOverflow);
    }

    /// <summary>
    /// SetAllGainsで全バンドのゲインを一括設定した際、例外なく反映されるかを検証します。
    /// </summary>
    [Fact]
    public void SetAllGains_全バンドゲイン一括設定_指定配列の値が反映されること()
    {
        // Arrange
        var source = new TestSampleProvider();
        var sut = new EqualizerDsp(source, DefaultFrequencies);
        float[] gains = [1f, 2f, 3f, 4f, 5f, 6f, 7f, 8f, 9f, 10f];

        // Act
        sut.SetAllGains(gains);
        var buffer = new float[100];
        int read = sut.Read(buffer, 0, 100);

        // Assert
        Assert.Equal(100, read);
    }

    /// <summary>
    /// 全バンドが0dB（フラット）の場合、入力サンプルの振幅がほぼ変化せず出力されるかを検証します。
    /// </summary>
    [Fact]
    public void Read_フラット設定_入力サンプルがほぼ変化せず出力されること()
    {
        // Arrange: 1kHzのサイン波入力
        const int sampleRate = 44100;
        const int length = 1000;
        var inputSamples = new float[length];
        for (int i = 0; i < length; i++)
        {
            inputSamples[i] = (float)Math.Sin(2.0 * Math.PI * 1000.0 * i / sampleRate);
        }

        var source = new TestSampleProvider(sampleRate: sampleRate, channels: 1, samples: inputSamples);
        var sut = new EqualizerDsp(source, DefaultFrequencies);
        var buffer = new float[length];

        // Act
        sut.Read(buffer, 0, length);

        // Assert: BiQuadフィルターの過渡応答後の後半サンプルで差分がごく微小（0.05以内）であること
        for (int i = 500; i < length; i++)
        {
            Assert.InRange(Math.Abs(buffer[i] - inputSamples[i]), 0.0f, 0.05f);
        }
    }

    /// <summary>
    /// 特定バンドをブーストした場合、該当周波数の振幅が増加して出力されるかを検証します。
    /// </summary>
    [Fact]
    public void Read_特定バンドブースト_該当周波数の振幅が増加すること()
    {
        // Arrange: 1kHzのサイン波入力（振幅0.2f）
        const int sampleRate = 44100;
        const int length = 2000;
        var inputSamples = new float[length];
        for (int i = 0; i < length; i++)
        {
            inputSamples[i] = 0.2f * (float)Math.Sin(2.0 * Math.PI * 1000.0 * i / sampleRate);
        }

        var source = new TestSampleProvider(sampleRate: sampleRate, channels: 1, samples: inputSamples);
        var sut = new EqualizerDsp(source, DefaultFrequencies);

        // 1000Hz（インデックス5）を+12dBブースト
        sut.SetBandGain(5, 12.0f);
        var buffer = new float[length];

        // Act
        sut.Read(buffer, 0, length);

        // Assert: 安定後のピーク振幅が元の0.2fより明確に大きくなっていること
        float maxOutput = 0f;
        for (int i = 1000; i < length; i++)
        {
            maxOutput = Math.Max(maxOutput, Math.Abs(buffer[i]));
        }

        Assert.True(maxOutput > 0.35f, $"Max output amplitude {maxOutput} should be greater than 0.35f for +12dB boost.");
    }

    /// <summary>
    /// 全バンドが0dB（フラット）の場合、EqualizerDspがフィルタ処理を完全にバイパスし入力サンプルとビット単位で完全一致することを検証します。
    /// </summary>
    [Fact]
    public void Read_全バンド0dBフラット時_バイパスにより入力サンプルとビット完全一致すること()
    {
        // Arrange
        const int sampleRate = 192000;
        const int length = 2048;
        var inputSamples = new float[length];
        for (int i = 0; i < length; i++)
        {
            inputSamples[i] = MathF.Sin(2.0f * MathF.PI * 1000.0f * i / sampleRate) * 0.75f;
        }

        var source = new TestSampleProvider(sampleRate: sampleRate, channels: 2, samples: inputSamples);
        var sut = new EqualizerDsp(source, DefaultFrequencies);
        var buffer = new float[length];

        // Act
        int read = sut.Read(buffer, 0, length);

        // Assert
        Assert.Equal(length, read);
        Assert.True(sut.IsBypassed);
        for (int i = 0; i < length; i++)
        {
            Assert.Equal(BitConverter.SingleToInt32Bits(inputSamples[i]), BitConverter.SingleToInt32Bits(buffer[i]));
        }
    }

    /// <summary>
    /// 一部バンドをブーストした後に0dBへ戻した場合、再びバイパス状態へ復帰し入力と出力が完全一致することを検証します。
    /// </summary>
    [Fact]
    public void Read_ブースト後に0dBへ復帰した場合_再びバイパス状態になり入出力が完全一致すること()
    {
        // Arrange
        const int length = 1024;
        var samples = new float[length * 2];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = 0.25f * MathF.Sin(2.0f * MathF.PI * 1000.0f * i / 44100.0f);
        }

        var source = new TestSampleProvider(sampleRate: 44100, channels: 1, samples: samples);
        var sut = new EqualizerDsp(source, DefaultFrequencies);
        var firstBuf = new float[length];
        var secondBuf = new float[length];

        // Act 1: 1kHzのみ+6dB有効化
        sut.SetBandGain(5, 6.0f);
        sut.Read(firstBuf, 0, length);
        bool bypassedWhileActive = sut.IsBypassed;

        // Act 2: 0dBへ戻して再読み込み
        sut.SetBandGain(5, 0.0f);
        sut.Read(secondBuf, 0, length);
        bool bypassedAfterReset = sut.IsBypassed;

        // Assert
        Assert.False(bypassedWhileActive);
        Assert.True(bypassedAfterReset);
        for (int i = 0; i < length; i++)
        {
            Assert.Equal(BitConverter.SingleToInt32Bits(samples[length + i]), BitConverter.SingleToInt32Bits(secondBuf[i]));
        }
    }

    /// <summary>
    /// NaNやInfinityのゲイン値が指定されても安全に無視され、出力波形が破綻しないことを検証します。
    /// </summary>
    [Fact]
    public void SetBandGain_NaNやInfinity指定時_安全に無視されフィルタが破綻しないこと()
    {
        // Arrange
        var inputSamples = new float[512];
        Array.Fill(inputSamples, 0.5f);
        var source = new TestSampleProvider(sampleRate: 44100, channels: 1, samples: inputSamples);
        var sut = new EqualizerDsp(source, DefaultFrequencies);
        var buffer = new float[512];

        // Act
        sut.SetBandGain(0, float.NaN);
        sut.SetBandGain(1, float.PositiveInfinity);
        sut.SetAllGains([float.NaN, float.NegativeInfinity, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f]);
        sut.Read(buffer, 0, buffer.Length);

        // Assert
        Assert.True(sut.IsBypassed);
        Assert.All(buffer, sample => Assert.Equal(0.5f, sample));
    }

    /// <summary>
    /// マルチスレッドからSetBandGain・SetAllGainsとReadを同時連続実行してもデータ競合・例外・NaNが発生しないことを検証します。
    /// </summary>
    [Fact]
    public async Task Read_マルチスレッドからの連続ゲイン更新並行実行_例外やNaNが発生せずスレッド安全であること()
    {
        // Arrange
        var loopingSource = new LoopingSineSampleProvider(44100, 2);
        var sut = new EqualizerDsp(loopingSource, DefaultFrequencies);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));

        // Act
        var audioTask = Task.Run(() =>
        {
            var buf = new float[512];
            while (!cts.IsCancellationRequested)
            {
                int read = sut.Read(buf, 0, buf.Length);
                for (int i = 0; i < read; i++)
                {
                    Assert.True(float.IsFinite(buf[i]), $"Non-finite sample detected: {buf[i]}");
                }
            }
        });

        var uiSliderTask = Task.Run(() =>
        {
            int step = 0;
            while (!cts.IsCancellationRequested)
            {
                float gain = (step % 2 == 0) ? 0f : ((step % 12) - 6f);
                sut.SetBandGain(step % 10, gain);
                step++;
            }
        });

        var presetTask = Task.Run(() =>
        {
            float[] flat = new float[10];
            float[] boosted = [3f, 2f, 0f, -1f, 0f, 4f, 0f, 2f, 3f, 1f];
            int step = 0;
            while (!cts.IsCancellationRequested)
            {
                sut.SetAllGains((step++ % 2 == 0) ? flat : boosted);
            }
        });

        await Task.WhenAll(audioTask, uiSliderTask, presetTask);

        // Assert
        Assert.True(true);
    }

    /// <summary>
    /// IsEnabled を false（バイパス）にした場合、バンドゲイン・プリアンプ・リミッターが設定されていても入力サンプルとビット完全一致で通過することを検証します。
    /// </summary>
    [Fact]
    public void Read_IsEnabledがfalseのバイパス時_ゲインやプリアンプ設定中でも入力サンプルとビット完全一致すること()
    {
        // Arrange
        const int length = 512;
        var inputSamples = new float[length];
        for (int i = 0; i < length; i++)
        {
            inputSamples[i] = 0.6f * MathF.Sin(2.0f * MathF.PI * 1000.0f * i / 44100.0f);
        }

        var source = new TestSampleProvider(sampleRate: 44100, channels: 1, samples: inputSamples);
        var sut = new EqualizerDsp(source, DefaultFrequencies);
        sut.SetBandGain(5, 10.0f);
        sut.SetPreampGain(6.0f);
        sut.IsLimiterEnabled = true;
        sut.IsEnabled = false;
        var buffer = new float[length];

        // Act
        int read = sut.Read(buffer, 0, length);

        // Assert
        Assert.Equal(length, read);
        Assert.True(sut.IsBypassed);
        for (int i = 0; i < length; i++)
        {
            Assert.Equal(BitConverter.SingleToInt32Bits(inputSamples[i]), BitConverter.SingleToInt32Bits(buffer[i]));
        }
    }

    /// <summary>
    /// SetPreampGain でプリアンプゲインを設定した場合、リニア換算（10^(dB/20)）で振幅が減衰または増幅されることを検証します。
    /// </summary>
    [Fact]
    public void Read_プリアンプゲイン適用時_リニア倍率で振幅が正確に変化すること()
    {
        // Arrange
        const int length = 256;
        var inputSamples = new float[length];
        Array.Fill(inputSamples, 0.5f);

        var source = new TestSampleProvider(sampleRate: 44100, channels: 1, samples: inputSamples);
        var sut = new EqualizerDsp(source, DefaultFrequencies);
        sut.SetPreampGain(-6.0f);
        var buffer = new float[length];

        // Act
        sut.Read(buffer, 0, length);

        // Assert
        float expected = 0.5f * MathF.Pow(10.0f, -6.0f / 20.0f);
        Assert.InRange(buffer[0], expected - 0.001f, expected + 0.001f);
        Assert.Equal(-6.0f, sut.PreampDb);
    }

    /// <summary>
    /// ソフトリミッター有効時に 1.0 を超過する大振幅信号が [-1.0, 1.0] の範囲内へ滑らかに制限されることを検証します。
    /// </summary>
    [Fact]
    public void Read_ソフトリミッター有効時_閾値超過振幅が1未満に制限され通常振幅は保持されること()
    {
        // Arrange
        var inputSamples = new float[] { 0.5f, -0.5f, 1.5f, -2.5f };
        var source = new TestSampleProvider(sampleRate: 44100, channels: 1, samples: inputSamples);
        var sut = new EqualizerDsp(source, DefaultFrequencies);
        sut.IsLimiterEnabled = true;
        var buffer = new float[inputSamples.Length];

        // Act
        sut.Read(buffer, 0, buffer.Length);

        // Assert
        Assert.Equal(0.5f, buffer[0], 5);
        Assert.Equal(-0.5f, buffer[1], 5);
        Assert.InRange(buffer[2], EqualizerDsp.LIMITER_THRESHOLD, 1.0f);
        Assert.InRange(buffer[3], -1.0f, -EqualizerDsp.LIMITER_THRESHOLD);
    }

    /// <summary>
    /// 出力ピーク計測（LastPeakLevel / ConsumePeakLevel）が最大絶対振幅を正確に保持し、ConsumePeakLevel 呼び出しでリセットされることを検証します。
    /// </summary>
    [Fact]
    public void ConsumePeakLevel_Read実行後_最大絶対振幅を返し呼び出し後にリセットされること()
    {
        // Arrange
        var inputSamples = new float[] { 0.1f, -0.82f, 0.4f, 0.25f };
        var source = new TestSampleProvider(sampleRate: 44100, channels: 1, samples: inputSamples);
        var sut = new EqualizerDsp(source, DefaultFrequencies);
        var buffer = new float[inputSamples.Length];

        // Act
        sut.Read(buffer, 0, buffer.Length);
        float firstPeak = sut.ConsumePeakLevel();
        float secondPeak = sut.ConsumePeakLevel();

        // Assert
        Assert.Equal(0.82f, sut.LastPeakLevel, 4);
        Assert.Equal(0.82f, firstPeak, 4);
        Assert.Equal(0.0f, secondPeak, 4);
    }

    /// <summary>
    /// ソフトリミッター有効時に閾値超過サンプルで負のゲインリダクション（dB）が計測され、閾値以下では 0.0f となることを検証します。
    /// </summary>
    [Fact]
    public void ConsumeLimiterGainReductionDb_ソフトリミッター作動時_負のdB値が計測され取得後にリセットされること()
    {
        // Arrange: 1ブロック目は閾値超過（1.5f）、2ブロック目は閾値以下（0.5f）
        var inputSamples = new float[] { 0.5f, 1.5f, -1.2f, 0.4f, 0.3f, 0.5f, -0.4f, 0.2f };
        var source = new TestSampleProvider(sampleRate: 44100, channels: 1, samples: inputSamples);
        var sut = new EqualizerDsp(source, DefaultFrequencies)
        {
            IsLimiterEnabled = true
        };
        var buffer = new float[4];

        // Act
        sut.Read(buffer, 0, 4);
        float lastGrActive = sut.LastLimiterGainReductionDb;
        float consumedGr = sut.ConsumeLimiterGainReductionDb();
        float secondConsume = sut.ConsumeLimiterGainReductionDb();

        sut.Read(buffer, 0, 4);
        float lastGrBelowThreshold = sut.LastLimiterGainReductionDb;

        // Assert
        Assert.True(lastGrActive < 0.0f, $"閾値超過時に負の GR(dB) が計測されること (actual: {lastGrActive})");
        Assert.Equal(lastGrActive, consumedGr, 4);
        Assert.Equal(0.0f, secondConsume, 4);
        Assert.Equal(0.0f, lastGrBelowThreshold, 4);
    }

    /// <summary>
    /// 絶対振幅が 1.0f（0 dBFS）を超過するサンプル通過時に ClipCount が加算され、ResetClipCount で 0 に戻ることを検証します。
    /// </summary>
    [Fact]
    public void ClipCount_0dBFS超過サンプル通過時_カウントが加算されResetClipCountで0に戻ること()
    {
        // Arrange: バイパス経路で 2 サンプルが > 1.0f
        var inputSamples = new float[] { 0.8f, 1.05f, -1.2f, 1.0f, -0.9f };
        var source = new TestSampleProvider(sampleRate: 44100, channels: 1, samples: inputSamples);
        var sut = new EqualizerDsp(source, DefaultFrequencies);
        var buffer = new float[inputSamples.Length];

        // Act
        sut.Read(buffer, 0, buffer.Length);
        long countAfterBypass = sut.ClipCount;
        sut.ResetClipCount();
        long countAfterReset = sut.ClipCount;

        // Assert
        Assert.Equal(2L, countAfterBypass);
        Assert.Equal(0L, countAfterReset);
    }

    /// <summary>
    /// アクティブ経路でプリアンプ増幅により 0 dBFS を超過した際に ClipCount が加算され、ソフトリミッター有効時はクリップが抑止されることを検証します。
    /// </summary>
    [Fact]
    public void ClipCount_アクティブ経路でプリアンプ超過時に加算されソフトリミッター有効時は抑止されること()
    {
        // Arrange: 0.7f に +6dB（約2倍 -> 1.4f）を適用
        var inputSamples = new float[] { 0.7f, -0.7f, 0.2f, -0.2f };
        var sourceWithoutLimiter = new TestSampleProvider(sampleRate: 44100, channels: 1, samples: inputSamples);
        var sutWithoutLimiter = new EqualizerDsp(sourceWithoutLimiter, DefaultFrequencies);
        sutWithoutLimiter.SetPreampGain(6.0f);

        var sourceWithLimiter = new TestSampleProvider(sampleRate: 44100, channels: 1, samples: inputSamples);
        var sutWithLimiter = new EqualizerDsp(sourceWithLimiter, DefaultFrequencies)
        {
            IsLimiterEnabled = true
        };
        sutWithLimiter.SetPreampGain(6.0f);

        var bufferA = new float[inputSamples.Length];
        var bufferB = new float[inputSamples.Length];

        // Act
        sutWithoutLimiter.Read(bufferA, 0, bufferA.Length);
        sutWithLimiter.Read(bufferB, 0, bufferB.Length);

        // Assert
        Assert.Equal(2L, sutWithoutLimiter.ClipCount);
        Assert.Equal(0L, sutWithLimiter.ClipCount);
        Assert.True(sutWithLimiter.LastLimiterGainReductionDb < 0.0f);
    }

    /// <summary>
    /// NAudio の WaveBuffer.FloatBuffer（byte[] エイリアス配列）を渡しても例外なく GR・クリップ計測が動作することを検証します。
    /// </summary>
    [Fact]
    public void Read_WaveBufferのFloatBufferを渡した場合_例外なくGRとクリップ計測が動作すること()
    {
        // Arrange
        var inputSamples = new float[] { 0.5f, 1.4f, -1.3f, 0.2f };
        var source = new TestSampleProvider(sampleRate: 44100, channels: 1, samples: inputSamples);
        var sut = new EqualizerDsp(source, DefaultFrequencies)
        {
            IsLimiterEnabled = true
        };
        var waveBuffer = new WaveBuffer(new byte[inputSamples.Length * sizeof(float)]);

        // Act
        int read = sut.Read(waveBuffer.FloatBuffer, 0, inputSamples.Length);

        // Assert
        Assert.Equal(inputSamples.Length, read);
        Assert.True(sut.LastLimiterGainReductionDb < 0.0f);
        Assert.Equal(0L, sut.ClipCount);
    }

    private sealed class LoopingSineSampleProvider : ISampleProvider
    {
        private int _frame;

        public WaveFormat WaveFormat { get; }

        public LoopingSineSampleProvider(int sampleRate, int channels)
        {
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int channels = WaveFormat.Channels;
            int sampleRate = WaveFormat.SampleRate;
            for (int n = 0; n + channels <= count; n += channels)
            {
                float sample = 0.2f * MathF.Sin(2.0f * MathF.PI * 440.0f * _frame / sampleRate);
                for (int ch = 0; ch < channels; ch++)
                {
                    buffer[offset + n + ch] = sample;
                }

                _frame = (_frame + 1) % sampleRate;
            }

            return count;
        }
    }
}
