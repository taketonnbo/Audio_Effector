using System;
using System.Windows.Input;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// イコライザーの各バンド（周波数帯域）を表すViewModelクラス。
/// </summary>
public class BandViewModel : ViewModelBase
{
    private float _gain;

    /// <summary>
    /// BandViewModel の新しいインスタンスを初期化します。
    /// </summary>
    public BandViewModel()
    {
        ResetGainCommand = new RelayCommand(_ => Gain = 0.0f);
    }

    /// <summary>
    /// バンドの周波数（Hz）。
    /// </summary>
    public float Frequency { get; set; }

    /// <summary>
    /// バンドのインデックス。
    /// </summary>
    public int Index { get; set; }

    /// <summary>
    /// ゲイン値が変更された際に呼び出されるコールバック。
    /// </summary>
    public Action<int, float>? OnGainChanged { get; set; }

    /// <summary>
    /// ゲインを 0dB へリセットするコマンド。
    /// </summary>
    public ICommand ResetGainCommand { get; }

    /// <summary>
    /// 現在のゲイン値（dB）。
    /// </summary>
    public float Gain
    {
        get => _gain;
        set
        {
            if (Math.Abs(_gain - value) > 0.01f)
            {
                _gain = value;
                OnPropertyChanged(nameof(GainText));
                OnPropertyChanged();
                OnGainChanged?.Invoke(Index, _gain);
            }
        }
    }

    /// <summary>
    /// UI表示用の現在ゲイン文字列（例: +3.5, -2.0, 0.0）。
    /// </summary>
    public string GainText => $"{_gain:+0.0;-0.0;0.0}";

    /// <summary>
    /// UI表示用のラベル（例: 1k, 500）。
    /// </summary>
    public string Label => Frequency >= 1000 ? $"{Frequency / 1000:0.#}k" : $"{Frequency}";

    /// <summary>
    /// UI Automation 識別用のバンドスライダー名（例: 62.5Hz バンドゲイン、1kHz バンドゲイン）
    /// </summary>
    public string AutomationName => $"{Label}Hz バンドゲイン";
}
