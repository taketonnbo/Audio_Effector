using System;
using AudioEffector.Domain.Services;
using Xunit;

namespace AudioEffector.Domain.Tests.Services;

[Trait("Category", "Unit")]
public class SpectrumCalculatorTests
{
    /// <summary>
    /// 正常なFFT振幅配列とサンプリングレートを指定した場合、指定本数のバー振幅配列が生成されるかを検証します。
    /// </summary>
    [Fact]
    public void CalculateBars_正常なFFT入力_指定本数のバー振幅配列を返すこと()
    {
        // Arrange
        var sut = new SpectrumCalculator();
        var fftMagnitudes = new double[512];
        Array.Fill(fftMagnitudes, 0.05);

        // Act
        var bars = sut.CalculateBars(fftMagnitudes, sampleRate: 44100, barCount: 64);

        // Assert
        Assert.Equal(64, bars.Length);
        Assert.All(bars, val => Assert.True(val >= 0.0));
    }

    /// <summary>
    /// 入力FFT振幅がすべて0（無音）かつチルト補正なしの場合、すべてのバー振幅が0.0となるかを検証します。
    /// </summary>
    [Fact]
    public void CalculateBars_無音入力_全要素0のバー振幅を返すこと()
    {
        // Arrange
        var sut = new SpectrumCalculator();
        var fftMagnitudes = new double[512]; // 全要素0.0

        // Act
        var bars = sut.CalculateBars(fftMagnitudes, sampleRate: 44100, barCount: 32, trebleTiltDb: 0.0);

        // Assert
        Assert.Equal(32, bars.Length);
        Assert.All(bars, val => Assert.Equal(0.0, val));
    }

    /// <summary>
    /// 特定周波数（例: 1000Hz）に強い振幅ピークが存在する場合、対応する周波数帯域のバー振幅が突出して高くなるかを検証します。
    /// </summary>
    [Fact]
    public void CalculateBars_特定周波数ピーク入力_対応する帯域バーの振幅が最大となること()
    {
        // Arrange
        var sut = new SpectrumCalculator();
        int sampleRate = 44100;
        int fftLength = 1024;
        var fftMagnitudes = new double[fftLength / 2]; // 512 bins, 各ビンは約43.06Hz
        double targetFreq = 1000.0;
        int targetBin = (int)Math.Round(targetFreq / (sampleRate / (double)fftLength));
        fftMagnitudes[targetBin] = 10.0; // 1kHzに突出した振幅

        // Act
        var bars = sut.CalculateBars(fftMagnitudes, sampleRate, barCount: 64);

        // Assert
        double maxBarVal = 0.0;
        int maxBarIndex = -1;
        for (int i = 0; i < bars.Length; i++)
        {
            if (bars[i] > maxBarVal)
            {
                maxBarVal = bars[i];
                maxBarIndex = i;
            }
        }

        Assert.True(maxBarVal > 0.0);
        Assert.InRange(maxBarIndex, 25, 45); // 1kHzは64本中中音域（約35番前後）にマッピングされる
    }

    /// <summary>
    /// 低音域スケーリング係数（bassScale）を変更した際、低音域バーの出力値に比例して反映されるかを検証します。
    /// </summary>
    [Fact]
    public void CalculateBars_低音中音高音スケーリング係数_指定された重み付けが適用されること()
    {
        // Arrange
        var sut = new SpectrumCalculator();
        var fftMagnitudes = new double[512];
        Array.Fill(fftMagnitudes, 0.1);

        // Act
        var barsLowScale = sut.CalculateBars(fftMagnitudes, sampleRate: 44100, barCount: 64, bassScale: 0.5);
        var barsHighScale = sut.CalculateBars(fftMagnitudes, sampleRate: 44100, barCount: 64, bassScale: 1.0);

        // Assert
        // 低音域（先頭の数本）はbassScaleが大きい方が高くなる
        Assert.True(barsHighScale[1] > barsLowScale[1]);
    }

    /// <summary>
    /// 高音域チルト補正（trebleTiltDb）を高く設定した場合、高音域のバー振幅が増加するかを検証します。
    /// </summary>
    [Fact]
    public void CalculateBars_チルト補正_高音域でブースト補正が適用されること()
    {
        // Arrange
        var sut = new SpectrumCalculator();
        var fftMagnitudes = new double[512];
        Array.Fill(fftMagnitudes, 0.05);

        // Act
        var barsNormalTilt = sut.CalculateBars(fftMagnitudes, sampleRate: 44100, barCount: 64, trebleTiltDb: 0.0);
        var barsBoostTilt = sut.CalculateBars(fftMagnitudes, sampleRate: 44100, barCount: 64, trebleTiltDb: 12.0);

        // Assert
        // 高音域（末尾付近のバー）はチルト補正が大きい方が高くなる
        Assert.True(barsBoostTilt[60] > barsNormalTilt[60]);
    }

    /// <summary>
    /// 空のFFT振幅配列が渡された場合、指定されたbarCountの0初期化配列が安全に返されるかを検証します。
    /// </summary>
    [Fact]
    public void CalculateBars_空配列入力_空配列または0初期化配列を返すこと()
    {
        // Arrange
        var sut = new SpectrumCalculator();
        ReadOnlySpan<double> empty = ReadOnlySpan<double>.Empty;

        // Act
        var bars = sut.CalculateBars(empty, sampleRate: 44100, barCount: 32);

        // Assert
        Assert.Equal(32, bars.Length);
        Assert.All(bars, val => Assert.Equal(0.0, val));
    }

    /// <summary>
    /// サンプリングレートに0以下の無効値が指定された場合、0要素配列が返されるかを検証します。
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-44100)]
    public void CalculateBars_サンプリングレート不正_0要素配列を返すこと(int invalidSampleRate)
    {
        // Arrange
        var sut = new SpectrumCalculator();
        var fftMagnitudes = new double[512];

        // Act
        var bars = sut.CalculateBars(fftMagnitudes, invalidSampleRate, barCount: 64);

        // Assert
        Assert.Equal(64, bars.Length);
        Assert.All(bars, val => Assert.Equal(0.0, val));
    }

    /// <summary>
    /// 入力にNaNやInfinityが含まれている場合でも、例外が発生せず0.0に丸められるかを検証します。
    /// </summary>
    [Fact]
    public void CalculateBars_エッジケース値_NaNやInfinityが0に丸められること()
    {
        // Arrange
        var sut = new SpectrumCalculator();
        var fftMagnitudes = new double[512];
        fftMagnitudes[10] = double.NaN;
        fftMagnitudes[20] = double.PositiveInfinity;

        // Act
        var bars = sut.CalculateBars(fftMagnitudes, sampleRate: 44100, barCount: 64);

        // Assert
        Assert.Equal(64, bars.Length);
        Assert.All(bars, val =>
        {
            Assert.False(double.IsNaN(val));
            Assert.False(double.IsInfinity(val));
            Assert.True(val >= 0.0);
        });
    }

    /// <summary>
    /// Span出力オーバーロードが従来の配列返却版と完全に一致するバー振幅を書き込むことを検証します。
    /// </summary>
    [Fact]
    public void CalculateBars_Spanオーバーロード_配列返却版と完全に一致するバー振幅を書き込むこと()
    {
        // Arrange
        var sut = new SpectrumCalculator();
        var fftMagnitudes = new double[512];
        for (int i = 0; i < fftMagnitudes.Length; i++)
        {
            fftMagnitudes[i] = (i % 17) * 0.03 + 0.001;
        }

        var spanOutput = new double[64];

        // Act
        var arrayOutput = sut.CalculateBars(fftMagnitudes, sampleRate: 48000, barCount: 64, sensitivity: 1.65, bassScale: 0.55, midScale: 0.90, trebleScale: 2.90, trebleTiltDb: 8.5);
        sut.CalculateBars(fftMagnitudes, spanOutput, sampleRate: 48000, sensitivity: 1.65, bassScale: 0.55, midScale: 0.90, trebleScale: 2.90, trebleTiltDb: 8.5);

        // Assert
        for (int i = 0; i < 64; i++)
        {
            Assert.Equal(arrayOutput[i], spanOutput[i], precision: 12);
        }
    }

    /// <summary>
    /// バンドテーブルキャッシュ使用時、サンプリングレートやスケール係数の変更後に新しい条件で正確に再計算されることを検証します。
    /// </summary>
    [Fact]
    public void CalculateBars_バンドテーブルキャッシュ_パラメータ変更前後で正確に再計算されること()
    {
        // Arrange
        var sut = new SpectrumCalculator();
        var fresh = new SpectrumCalculator();
        var fftMagnitudes = new double[512];
        fftMagnitudes[23] = 2.5;
        fftMagnitudes[120] = 1.2;

        var first = new double[64];
        var second = new double[64];
        var expectedSecond = new double[64];

        // Act
        sut.CalculateBars(fftMagnitudes, first, sampleRate: 44100, bassScale: 0.55, midScale: 0.90, trebleScale: 2.90, trebleTiltDb: 8.5);
        sut.CalculateBars(fftMagnitudes, second, sampleRate: 192000, bassScale: 0.80, midScale: 1.10, trebleScale: 2.00, trebleTiltDb: 4.0);
        fresh.CalculateBars(fftMagnitudes, expectedSecond, sampleRate: 192000, bassScale: 0.80, midScale: 1.10, trebleScale: 2.00, trebleTiltDb: 4.0);

        // Assert
        for (int i = 0; i < 64; i++)
        {
            Assert.Equal(expectedSecond[i], second[i], precision: 12);
        }
    }

    /// <summary>
    /// Span出力オーバーロードに空入力または不正サンプリングレートを渡した場合、事前確保バッファが0クリアされることを検証します。
    /// </summary>
    [Fact]
    public void CalculateBars_Spanオーバーロード_空入力や不正サンプルレートで出力バッファが0クリアされること()
    {
        // Arrange
        var sut = new SpectrumCalculator();
        var validInput = new double[512];
        Array.Fill(validInput, 0.5);
        var output = new double[32];

        // Act & Assert: 空入力
        Array.Fill(output, 99.0);
        sut.CalculateBars(ReadOnlySpan<double>.Empty, output, sampleRate: 44100);
        Assert.All(output, val => Assert.Equal(0.0, val));

        // Act & Assert: sampleRate == 0
        Array.Fill(output, 99.0);
        sut.CalculateBars(validInput, output, sampleRate: 0);
        Assert.All(output, val => Assert.Equal(0.0, val));

        // Act & Assert: sampleRate < 0
        Array.Fill(output, 99.0);
        sut.CalculateBars(validInput, output, sampleRate: -44100);
        Assert.All(output, val => Assert.Equal(0.0, val));
    }

    /// <summary>
    /// Span出力オーバーロードにNaNやInfinityを含む入力を渡した場合、例外が発生せず0.0以上の有限値に丸められることを検証します。
    /// </summary>
    [Fact]
    public void CalculateBars_Spanオーバーロード_NaNやInfinityが0に丸められること()
    {
        // Arrange
        var sut = new SpectrumCalculator();
        var fftMagnitudes = new double[512];
        fftMagnitudes[10] = double.NaN;
        fftMagnitudes[20] = double.PositiveInfinity;
        var output = new double[64];

        // Act
        sut.CalculateBars(fftMagnitudes, output, sampleRate: 44100);

        // Assert
        Assert.All(output, val =>
        {
            Assert.False(double.IsNaN(val));
            Assert.False(double.IsInfinity(val));
            Assert.True(val >= 0.0);
        });
    }

    /// <summary>
    /// 全ビン無音（0.0）でデフォルトの高域チルト補正を有効にした場合、16kHzを含む全64バンドが0.0となることを検証します。
    /// </summary>
    [Theory]
    [InlineData(44100)]
    [InlineData(48000)]
    public void CalculateBars_全ビン無音かつデフォルトチルト補正_全64バンドが0であること(int sampleRate)
    {
        // Arrange
        var sut = new SpectrumCalculator();
        var fftMagnitudes = new double[512]; // 全要素0.0

        // Act
        var bars = sut.CalculateBars(fftMagnitudes, sampleRate, barCount: SpectrumCalculator.DEFAULT_BAR_COUNT);

        // Assert
        Assert.Equal(SpectrumCalculator.DEFAULT_BAR_COUNT, bars.Length);
        Assert.All(bars, val => Assert.Equal(0.0, val));
    }

    /// <summary>
    /// 極小ノイズ（1e-8）や閾値境界（1e-7）、およびノイズフロア（-65dB）以下の入力に対して、
    /// デフォルトの高域チルト補正が加算されず全64バンドが0.0となることを検証します。
    /// </summary>
    [Theory]
    [InlineData(1e-8)]
    [InlineData(1e-7)]
    [InlineData(1e-5)]
    [InlineData(1e-4)]
    [InlineData(5.6e-4)] // 約 -65.04 dB（フロア直下）
    public void CalculateBars_極小ノイズおよびフロア以下入力_全64バンドが0であること(double magnitude)
    {
        // Arrange
        var sut = new SpectrumCalculator();
        var fftMagnitudes = new double[512];
        Array.Fill(fftMagnitudes, magnitude);

        // Act
        var bars = sut.CalculateBars(
            fftMagnitudes,
            sampleRate: 44100,
            barCount: SpectrumCalculator.DEFAULT_BAR_COUNT,
            sensitivity: 1.65,
            bassScale: 0.55,
            midScale: 0.90,
            trebleScale: 2.90,
            trebleTiltDb: SpectrumCalculator.DEFAULT_TREBLE_TILT_DB);

        // Assert
        Assert.Equal(SpectrumCalculator.DEFAULT_BAR_COUNT, bars.Length);
        Assert.All(bars, val => Assert.Equal(0.0, val));
    }

    /// <summary>
    /// 440Hz正弦波相当の単一ピークを入力した際、440Hz帯域のみ立ち上がり、4kHz〜16kHzを含む高域帯域が0.0のままとなることを検証します。
    /// </summary>
    [Fact]
    public void CalculateBars_440Hz単一ピーク入力_440Hz帯域のみ立ち上がり高域帯域が0のままであること()
    {
        // Arrange
        var sut = new SpectrumCalculator();
        const int sampleRate = 44100;
        const int fftLength = 1024;
        double binWidth = (double)sampleRate / fftLength;
        var fftMagnitudes = new double[fftLength / 2];
        int targetBin = (int)Math.Round(440.0 / binWidth); // bin 10 (約430.7Hz)
        fftMagnitudes[targetBin] = 1.0;

        // Act
        var bars = sut.CalculateBars(
            fftMagnitudes,
            sampleRate,
            barCount: SpectrumCalculator.DEFAULT_BAR_COUNT,
            sensitivity: 1.65,
            bassScale: 0.55,
            midScale: 0.90,
            trebleScale: 2.90,
            trebleTiltDb: SpectrumCalculator.DEFAULT_TREBLE_TILT_DB);

        // Assert
        Assert.Equal(SpectrumCalculator.DEFAULT_BAR_COUNT, bars.Length);

        double minFreq = SpectrumCalculator.MIN_FREQUENCY_HZ;
        double maxFreq = Math.Min(SpectrumCalculator.MAX_FREQUENCY_HZ, sampleRate / 2.0);
        bool hasActive440HzBand = false;

        for (int i = 0; i < bars.Length; i++)
        {
            double fStart = minFreq * Math.Pow(maxFreq / minFreq, (double)i / bars.Length);
            double fEnd = minFreq * Math.Pow(maxFreq / minFreq, (double)(i + 1) / bars.Length);
            int binStart = Math.Clamp((int)Math.Floor(fStart / binWidth), 0, fftMagnitudes.Length - 1);
            int binEnd = Math.Clamp((int)Math.Ceiling(fEnd / binWidth), binStart, fftMagnitudes.Length - 1);

            if (targetBin >= binStart && targetBin <= binEnd)
            {
                Assert.True(bars[i] > 0.0, $"440Hz帯域バー[{i}] ({fStart:F1}-{fEnd:F1}Hz) が立ち上がること");
                hasActive440HzBand = true;
            }
            else
            {
                Assert.Equal(0.0, bars[i]);
            }
        }

        Assert.True(hasActive440HzBand);
    }

    /// <summary>
    /// ノイズフロア（-65dB）境界ちょうどでは0.0となり、わずかに超えた実信号ビンでは高域チルト補正とスケーリングが適用されることを検証します。
    /// </summary>
    [Fact]
    public void CalculateBars_ノイズフロア境界および直上入力_境界では0で直上ではチルト補正が適用されること()
    {
        // Arrange
        var sut = new SpectrumCalculator();
        const int sampleRate = 44100;
        const int fftLength = 1024;
        double binWidth = (double)sampleRate / fftLength;
        int highBin = (int)Math.Round(16000.0 / binWidth);

        var atFloor = new double[fftLength / 2];
        atFloor[highBin] = Math.Pow(10.0, -SpectrumCalculator.DB_FLOOR_THRESHOLD / 20.0);

        var aboveFloor = new double[fftLength / 2];
        aboveFloor[highBin] = Math.Pow(10.0, (-SpectrumCalculator.DB_FLOOR_THRESHOLD + 0.1) / 20.0);

        // Act
        var barsAtFloor = sut.CalculateBars(atFloor, sampleRate, barCount: SpectrumCalculator.DEFAULT_BAR_COUNT);
        var barsAboveFloorNoTilt = sut.CalculateBars(aboveFloor, sampleRate, barCount: SpectrumCalculator.DEFAULT_BAR_COUNT, trebleTiltDb: 0.0);
        var barsAboveFloorWithTilt = sut.CalculateBars(aboveFloor, sampleRate, barCount: SpectrumCalculator.DEFAULT_BAR_COUNT, trebleTiltDb: SpectrumCalculator.DEFAULT_TREBLE_TILT_DB);

        // Assert
        Assert.All(barsAtFloor, val => Assert.Equal(0.0, val));
        Assert.Contains(barsAboveFloorWithTilt, val => val > 0.0);
        for (int i = 0; i < SpectrumCalculator.DEFAULT_BAR_COUNT; i++)
        {
            Assert.True(barsAboveFloorWithTilt[i] >= barsAboveFloorNoTilt[i]);
        }
    }
}
