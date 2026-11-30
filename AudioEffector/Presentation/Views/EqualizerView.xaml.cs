using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AudioEffector.Presentation.ViewModels;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// イコライザー設定画面を表示するビュー
/// </summary>
public partial class EqualizerView : UserControl
{
    private EqualizerViewModel? _subscribedViewModel;

    /// <summary>
    /// インスタンスを初期化します
    /// </summary>
    public EqualizerView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        IsVisibleChanged += OnIsVisibleChanged;
        DataContextChanged += OnDataContextChanged;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        AttachViewModel(DataContext as EqualizerViewModel);
        UpdateViewActiveState();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_subscribedViewModel != null)
        {
            _subscribedViewModel.IsViewActive = false;
        }

        DetachViewModel();
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        UpdateViewActiveState();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsLoaded)
        {
            AttachViewModel(e.NewValue as EqualizerViewModel);
            UpdateViewActiveState();
        }
        else
        {
            DetachViewModel();
        }
    }

    private void AttachViewModel(EqualizerViewModel? viewModel)
    {
        if (ReferenceEquals(_subscribedViewModel, viewModel))
        {
            return;
        }

        DetachViewModel();
        _subscribedViewModel = viewModel;
        if (_subscribedViewModel != null)
        {
            _subscribedViewModel.SpectrumUpdated += OnSpectrumUpdated;
            CurveControl.UpdateSpectrum(_subscribedViewModel.SpectrumBars);
        }
    }

    private void DetachViewModel()
    {
        if (_subscribedViewModel != null)
        {
            _subscribedViewModel.SpectrumUpdated -= OnSpectrumUpdated;
            _subscribedViewModel = null;
        }
    }

    private void UpdateViewActiveState()
    {
        if (_subscribedViewModel != null)
        {
            _subscribedViewModel.IsViewActive = IsLoaded && IsVisible;
        }
    }

    private void OnSpectrumUpdated(double[] bars)
    {
        CurveControl.UpdateSpectrum(bars);
    }

    private void OnBandSliderPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && sender is FrameworkElement { DataContext: BandViewModel band })
        {
            if (band.ResetGainCommand.CanExecute(null))
            {
                band.ResetGainCommand.Execute(null);
                e.Handled = true;
            }
        }
    }
}
