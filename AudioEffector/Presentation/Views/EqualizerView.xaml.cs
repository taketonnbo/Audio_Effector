using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using AudioEffector.Domain.Entities;
using AudioEffector.Presentation.ViewModels;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// イコライザー設定画面を表示するビュー
/// </summary>
public partial class EqualizerView : UserControl
{
    private const double MIN_BAND_SLIDER_HEIGHT = 100.0;
    private const double MAX_BAND_SLIDER_HEIGHT = 240.0;
    private const double MIN_PREAMP_SLIDER_HEIGHT = 100.0;
    private const double MAX_PREAMP_SLIDER_HEIGHT = 240.0;
    private const double MIN_VOLUME_SLIDER_HEIGHT = 100.0;
    private const double MAX_VOLUME_SLIDER_HEIGHT = 250.0;
    private const double BAND_LABEL_ROW_HEIGHT = 22.0;
    private const double BAND_VALUE_ROW_HEIGHT = 20.0;
    private const double PEAK_METER_CLIP_BADGE_RESERVE = 20.0;

    /// <summary>
    /// 10バンド各縦スライダーおよび dB 目盛り／0 dB ガイド線の共通高さの依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty BandSliderHeightProperty =
        DependencyProperty.Register(
            nameof(BandSliderHeight),
            typeof(double),
            typeof(EqualizerView),
            new PropertyMetadata(230.0));

    private EqualizerViewModel? _subscribedViewModel;
    private UIElement? _attachedPresetPopupChild;

    /// <summary>
    /// 10バンド各縦スライダーおよび dB 目盛り／0 dB ガイド線の共通高さを取得または設定します
    /// </summary>
    public double BandSliderHeight
    {
        get => (double)GetValue(BandSliderHeightProperty);
        set => SetValue(BandSliderHeightProperty, value);
    }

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
        UpdateVerticalLayout();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_subscribedViewModel != null)
        {
            _subscribedViewModel.IsViewActive = false;
        }

        DetachPresetPopupHandlers();
        DetachViewModel();
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        UpdateViewActiveState();
        if (IsVisible)
        {
            UpdateVerticalLayout();
        }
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

    private void OnLayoutElementSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateVerticalLayout();
    }

    private void OnBandSlidersScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (Math.Abs(e.ViewportWidthChange) > 0.5
            || Math.Abs(e.ExtentWidthChange) > 0.5
            || Math.Abs(e.ViewportHeightChange) > 0.5)
        {
            UpdateVerticalLayout();
        }
    }

    private void UpdateVerticalLayout()
    {
        double viewportHeight = RootScrollViewer.ActualHeight > 0.0
            ? RootScrollViewer.ActualHeight
            : RootScrollViewer.ViewportHeight;
        if (viewportHeight <= 0.0 || double.IsNaN(viewportHeight) || double.IsInfinity(viewportHeight))
        {
            return;
        }

        double chromeHeight = GetVerticalSpacing(RootContentBorder.Padding)
            + GetOuterHeight(TopToolbarBorder)
            + GetOuterHeight(AutoSwitchBarBorder)
            + GetOuterHeight(PresetsWrapPanel);

        double centerHeight = Math.Max(0.0, viewportHeight - chromeHeight);

        double tabHeaderHeight = GetOuterHeight(TabHeaderDockPanel);
        double horizontalScrollBarHeight = BandSlidersScrollViewer.ComputedHorizontalScrollBarVisibility == Visibility.Visible
            ? Math.Max(0.0, BandSlidersScrollViewer.ActualHeight - BandSlidersScrollViewer.ViewportHeight)
            : 0.0;

        double targetBandHeight = Math.Clamp(
            centerHeight - tabHeaderHeight - BAND_LABEL_ROW_HEIGHT - BAND_VALUE_ROW_HEIGHT - horizontalScrollBarHeight,
            MIN_BAND_SLIDER_HEIGHT,
            MAX_BAND_SLIDER_HEIGHT);

        if (Math.Abs(BandSliderHeight - targetBandHeight) >= 0.5)
        {
            BandSliderHeight = targetBandHeight;
        }

        double preampFixedHeight = GetVerticalSpacing(PreampPanelBorder.Padding)
            + GetVerticalSpacing(PreampPanelBorder.BorderThickness)
            + GetOuterHeight(PreampTitleText)
            + GetOuterHeight(PreampDbValueText)
            + PreampSliderRowGrid.Margin.Top + PreampSliderRowGrid.Margin.Bottom
            + GetOuterHeight(AutoGainCheckBox)
            + GetOuterHeight(LimiterCheckBox);
        double targetPreampHeight = Math.Clamp(
            centerHeight - preampFixedHeight,
            MIN_PREAMP_SLIDER_HEIGHT,
            MAX_PREAMP_SLIDER_HEIGHT);

        if (Math.Abs(PreampSlider.Height - targetPreampHeight) >= 0.5 || double.IsNaN(PreampSlider.Height))
        {
            PreampSlider.Height = targetPreampHeight;
        }

        double targetPeakMeterHeight = Math.Max(76.0, targetPreampHeight - PEAK_METER_CLIP_BADGE_RESERVE);
        if (Math.Abs(OutputPeakProgressBar.Height - targetPeakMeterHeight) >= 0.5 || double.IsNaN(OutputPeakProgressBar.Height))
        {
            OutputPeakProgressBar.Height = targetPeakMeterHeight;
        }

        double volumeFixedHeight = GetOuterHeight(VolumeTitleText)
            + GetOuterHeight(VolumeIncreaseButton)
            + GetOuterHeight(VolumeDecreaseButton)
            + VolumeSlider.Margin.Top + VolumeSlider.Margin.Bottom;
        double targetVolumeHeight = Math.Clamp(
            centerHeight - volumeFixedHeight,
            MIN_VOLUME_SLIDER_HEIGHT,
            MAX_VOLUME_SLIDER_HEIGHT);

        if (Math.Abs(VolumeSlider.Height - targetVolumeHeight) >= 0.5 || double.IsNaN(VolumeSlider.Height))
        {
            VolumeSlider.Height = targetVolumeHeight;
        }
    }

    private static double GetOuterHeight(FrameworkElement element)
    {
        return element.ActualHeight + element.Margin.Top + element.Margin.Bottom;
    }

    private static double GetVerticalSpacing(Thickness thickness)
    {
        return thickness.Top + thickness.Bottom;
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

    private void OnPresetComboBoxDropDownOpened(object? sender, EventArgs e)
    {
        AttachPresetPopupHandlers();
    }

    private void AttachPresetPopupHandlers()
    {
        if (PresetComboBox.Template?.FindName("PART_Popup", PresetComboBox) is not Popup popup
            || popup.Child is not UIElement popupChild)
        {
            return;
        }

        if (ReferenceEquals(_attachedPresetPopupChild, popupChild))
        {
            return;
        }

        DetachPresetPopupHandlers();
        _attachedPresetPopupChild = popupChild;
        _attachedPresetPopupChild.AddHandler(
            Mouse.PreviewMouseDownEvent,
            new MouseButtonEventHandler(OnPresetComboBoxPreviewMouseDown),
            handledEventsToo: false);
        _attachedPresetPopupChild.AddHandler(
            UIElement.PreviewKeyDownEvent,
            new KeyEventHandler(OnPresetComboBoxPreviewKeyDown),
            handledEventsToo: false);
    }

    private void DetachPresetPopupHandlers()
    {
        if (_attachedPresetPopupChild != null)
        {
            _attachedPresetPopupChild.RemoveHandler(
                Mouse.PreviewMouseDownEvent,
                new MouseButtonEventHandler(OnPresetComboBoxPreviewMouseDown));
            _attachedPresetPopupChild.RemoveHandler(
                UIElement.PreviewKeyDownEvent,
                new KeyEventHandler(OnPresetComboBoxPreviewKeyDown));
            _attachedPresetPopupChild = null;
        }
    }

    private void OnPresetComboBoxPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        OnPresetComboBoxPreviewMouseLeftButtonDown(sender, e);
    }

    private void OnPresetComboBoxPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not EqualizerViewModel vm || !vm.HasUnsavedChanges)
        {
            return;
        }

        if (e.OriginalSource is not DependencyObject source)
        {
            return;
        }

        ComboBoxItem? clickedItem = FindVisualAncestor<ComboBoxItem>(source);
        if (clickedItem?.DataContext is EqualizerPreset clickedPreset
            && EqualityComparer<EqualizerPreset?>.Default.Equals(vm.SelectedPreset, clickedPreset))
        {
            if (vm.SelectPresetCommand.CanExecute(clickedPreset))
            {
                vm.SelectPresetCommand.Execute(clickedPreset);
            }

            PresetComboBox.IsDropDownOpen = false;
            e.Handled = true;
        }
    }

    private void OnPresetComboBoxPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter
            || !PresetComboBox.IsDropDownOpen
            || DataContext is not EqualizerViewModel vm
            || !vm.HasUnsavedChanges)
        {
            return;
        }

        ComboBoxItem? highlightedItem = ResolveHighlightedPresetComboBoxItem(e.OriginalSource as DependencyObject);
        if (highlightedItem?.DataContext is EqualizerPreset highlightedPreset
            && EqualityComparer<EqualizerPreset?>.Default.Equals(vm.SelectedPreset, highlightedPreset))
        {
            if (vm.SelectPresetCommand.CanExecute(highlightedPreset))
            {
                vm.SelectPresetCommand.Execute(highlightedPreset);
            }

            PresetComboBox.IsDropDownOpen = false;
            e.Handled = true;
        }
    }

    private ComboBoxItem? ResolveHighlightedPresetComboBoxItem(DependencyObject? eventSource)
    {
        ComboBoxItem? item = FindVisualAncestor<ComboBoxItem>(eventSource)
            ?? FindVisualAncestor<ComboBoxItem>(Keyboard.FocusedElement as DependencyObject);
        if (item != null)
        {
            return item;
        }

        for (int i = 0; i < PresetComboBox.Items.Count; i++)
        {
            if (PresetComboBox.ItemContainerGenerator.ContainerFromIndex(i) is ComboBoxItem candidate
                && candidate.IsHighlighted)
            {
                return candidate;
            }
        }

        return null;
    }

    private static T? FindVisualAncestor<T>(DependencyObject? current)
        where T : DependencyObject
    {
        while (current != null)
        {
            if (current is T match)
            {
                return match;
            }

            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return null;
    }
}
