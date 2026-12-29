using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// スペクトラムアナライザーのバーを表すViewModelクラス。
/// </summary>
public class SpectrumBarItem : INotifyPropertyChanged
{
    /// <summary>
    /// バーの最大表示高さ（px）。<see cref="ScaleY"/> = 1.0 に対応します。
    /// </summary>
    public const double MaxBarHeight = 80.0;

    /// <summary>
    /// 値が正のときに確保する最小表示高さ（px）。
    /// </summary>
    public const double MinVisibleHeight = 3.0;

    /// <summary>
    /// プロパティ変更通知を発行する最小変化閾値（Epsilon）。
    /// </summary>
    public const double ChangeThreshold = 0.5;

    private static readonly PropertyChangedEventArgs ValueChangedArgs = new(nameof(Value));
    private static readonly PropertyChangedEventArgs ScaleYChangedArgs = new(nameof(ScaleY));
    private static readonly PropertyChangedEventArgs PeakValueChangedArgs = new(nameof(PeakValue));

    private double _value;
    private double _scaleY;
    private double _peakValue;

    /// <summary>
    /// バーの高さ（値）。
    /// </summary>
    public double Value
    {
        get => _value;
        set
        {
            double normalizedValue = double.IsNaN(value) || value < 0.0 ? 0.0 : value;
            bool isZeroReset = normalizedValue <= 0.0 && _value > 0.0;
            if (isZeroReset || Math.Abs(_value - normalizedValue) > ChangeThreshold)
            {
                _value = normalizedValue;
                double newScaleY = CalculateScaleY(normalizedValue);
                if (Math.Abs(_scaleY - newScaleY) > 1e-6)
                {
                    _scaleY = newScaleY;
                    PropertyChanged?.Invoke(this, ScaleYChangedArgs);
                }

                PropertyChanged?.Invoke(this, ValueChangedArgs);
            }
        }
    }

    /// <summary>
    /// <see cref="System.Windows.Media.ScaleTransform.ScaleY"/> 向けの正規化スケール値（0.0〜1.0）。
    /// </summary>
    public double ScaleY => _scaleY;

    /// <summary>
    /// ピークホールドの高さ（値）。
    /// </summary>
    public double PeakValue
    {
        get => _peakValue;
        set
        {
            double normalizedValue = double.IsNaN(value) || value < 0.0 ? 0.0 : value;
            bool isZeroReset = normalizedValue <= 0.0 && _peakValue > 0.0;
            if (isZeroReset || Math.Abs(_peakValue - normalizedValue) > ChangeThreshold)
            {
                _peakValue = normalizedValue;
                PropertyChanged?.Invoke(this, PeakValueChangedArgs);
            }
        }
    }

    /// <summary>
    /// ピークホールドの滞空カウント。
    /// </summary>
    public int PeakHoldCount { get; set; }

    /// <summary>
    /// プロパティ変更イベント。
    /// </summary>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// バーの高さ値から 0.0〜1.0 の正規化スケール値を算出します。
    /// </summary>
    /// <param name="value">バーの高さ値（px 相当）</param>
    /// <returns>0.0〜1.0 にクランプされたスケール値</returns>
    public static double CalculateScaleY(double value)
    {
        if (double.IsNaN(value) || value <= 0.0)
        {
            return 0.0;
        }

        return Math.Clamp(Math.Max(value, MinVisibleHeight) / MaxBarHeight, 0.0, 1.0);
    }

    /// <summary>
    /// PropertyChangedイベントを発行します。
    /// </summary>
    /// <param name="propertyName">変更されたプロパティ名</param>
    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChangedEventArgs args = propertyName switch
        {
            nameof(Value) => ValueChangedArgs,
            nameof(ScaleY) => ScaleYChangedArgs,
            nameof(PeakValue) => PeakValueChangedArgs,
            _ => new PropertyChangedEventArgs(propertyName)
        };
        PropertyChanged?.Invoke(this, args);
    }
}
