using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace AudioEffector.Presentation.Controls;

/// <summary>
/// 各画面の機能・概念・注意点をモードレスポップアップで表示する共通「？」ヘルプボタンコントロール。
/// </summary>
[TemplatePart(Name = PopupPartName, Type = typeof(Popup))]
[TemplatePart(Name = CloseButtonPartName, Type = typeof(Button))]
[TemplatePart(Name = DetailLinkButtonPartName, Type = typeof(Button))]
public class HelpInfoButton : ToggleButton
{
    /// <summary>既定のツールチップおよびアクセシビリティ名。</summary>
    public const string DefaultToolTipText = "この機能の説明を表示";

    private const string PopupPartName = "PART_Popup";
    private const string CloseButtonPartName = "PART_CloseButton";
    private const string DetailLinkButtonPartName = "PART_DetailLinkButton";

    /// <summary>見出しテキストの依存関係プロパティ。</summary>
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title),
        typeof(string),
        typeof(HelpInfoButton),
        new PropertyMetadata(string.Empty, OnContentPropertyChanged));

    /// <summary>本文テキスト（複数段落・箇条書き対応）の依存関係プロパティ。</summary>
    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(
        nameof(Description),
        typeof(string),
        typeof(HelpInfoButton),
        new PropertyMetadata(string.Empty, OnContentPropertyChanged));

    /// <summary>任意補足テキストの依存関係プロパティ。</summary>
    public static readonly DependencyProperty NoteProperty = DependencyProperty.Register(
        nameof(Note),
        typeof(string),
        typeof(HelpInfoButton),
        new PropertyMetadata(string.Empty, OnContentPropertyChanged));

    /// <summary>任意詳細リンク文字列の依存関係プロパティ。</summary>
    public static readonly DependencyProperty DetailLinkTextProperty = DependencyProperty.Register(
        nameof(DetailLinkText),
        typeof(string),
        typeof(HelpInfoButton),
        new PropertyMetadata(string.Empty, OnContentPropertyChanged));

    /// <summary>任意詳細リンク URI（絶対 URI かつ http/https のみ許可）の依存関係プロパティ。</summary>
    public static readonly DependencyProperty DetailLinkUriProperty = DependencyProperty.Register(
        nameof(DetailLinkUri),
        typeof(Uri),
        typeof(HelpInfoButton),
        new PropertyMetadata(null));

    /// <summary>任意詳細リンク実行コマンドの依存関係プロパティ。</summary>
    public static readonly DependencyProperty DetailLinkCommandProperty = DependencyProperty.Register(
        nameof(DetailLinkCommand),
        typeof(ICommand),
        typeof(HelpInfoButton),
        new PropertyMetadata(null));

    /// <summary>ポップアップ表示位置の依存関係プロパティ。</summary>
    public static readonly DependencyProperty PopupPlacementProperty = DependencyProperty.Register(
        nameof(PopupPlacement),
        typeof(PlacementMode),
        typeof(HelpInfoButton),
        new PropertyMetadata(PlacementMode.Bottom));

    /// <summary>ポップアップ最大幅の依存関係プロパティ。</summary>
    public static readonly DependencyProperty PopupMaxWidthProperty = DependencyProperty.Register(
        nameof(PopupMaxWidth),
        typeof(double),
        typeof(HelpInfoButton),
        new PropertyMetadata(320.0));

    /// <summary>ヘルプアイコン描画サイズの依存関係プロパティ。</summary>
    public static readonly DependencyProperty IconSizeProperty = DependencyProperty.Register(
        nameof(IconSize),
        typeof(double),
        typeof(HelpInfoButton),
        new PropertyMetadata(15.0));

    private static readonly DependencyPropertyKey HasHelpContentPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasHelpContent),
        typeof(bool),
        typeof(HelpInfoButton),
        new PropertyMetadata(false));

    /// <summary>表示すべきヘルプコンテンツが 1 項目以上あるかを示す読み取り専用依存関係プロパティ。</summary>
    public static readonly DependencyProperty HasHelpContentProperty = HasHelpContentPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey HasTitlePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasTitle),
        typeof(bool),
        typeof(HelpInfoButton),
        new PropertyMetadata(false));

    /// <summary>見出しが設定されているかを示す読み取り専用依存関係プロパティ。</summary>
    public static readonly DependencyProperty HasTitleProperty = HasTitlePropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey HasDescriptionPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasDescription),
        typeof(bool),
        typeof(HelpInfoButton),
        new PropertyMetadata(false));

    /// <summary>本文が設定されているかを示す読み取り専用依存関係プロパティ。</summary>
    public static readonly DependencyProperty HasDescriptionProperty = HasDescriptionPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey HasNotePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasNote),
        typeof(bool),
        typeof(HelpInfoButton),
        new PropertyMetadata(false));

    /// <summary>補足テキストが設定されているかを示す読み取り専用依存関係プロパティ。</summary>
    public static readonly DependencyProperty HasNoteProperty = HasNotePropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey HasDetailLinkPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasDetailLink),
        typeof(bool),
        typeof(HelpInfoButton),
        new PropertyMetadata(false));

    /// <summary>詳細リンクラベルが設定されているかを示す読み取り専用依存関係プロパティ。</summary>
    public static readonly DependencyProperty HasDetailLinkProperty = HasDetailLinkPropertyKey.DependencyProperty;

    private Popup? _popup;
    private Button? _closeButton;
    private Button? _detailLinkButton;

    /// <summary>
    /// <see cref="HelpInfoButton"/> クラスの新しいインスタンスを初期化します。
    /// </summary>
    public HelpInfoButton()
    {
        SetResourceReference(StyleProperty, "HelpInfoButtonStyle");
        ToolTip = DefaultToolTipText;
        AutomationProperties.SetName(this, DefaultToolTipText);

        IsVisibleChanged += OnIsVisibleChanged;
        IsEnabledChanged += OnIsEnabledChanged;
        Unloaded += OnUnloaded;
    }

    /// <summary>詳細リンククリック時に発生するイベント。</summary>
    public event EventHandler? DetailLinkClicked;

    /// <summary>ポップアップ見出しテキストを取得または設定します。</summary>
    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>ポップアップ本文テキストを取得または設定します。</summary>
    public string Description
    {
        get => (string)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    /// <summary>任意の補足テキストを取得または設定します。</summary>
    public string Note
    {
        get => (string)GetValue(NoteProperty);
        set => SetValue(NoteProperty, value);
    }

    /// <summary>任意の詳細リンクラベルを取得または設定します。</summary>
    public string DetailLinkText
    {
        get => (string)GetValue(DetailLinkTextProperty);
        set => SetValue(DetailLinkTextProperty, value);
    }

    /// <summary>任意の詳細リンク URI を取得または設定します。</summary>
    public Uri? DetailLinkUri
    {
        get => (Uri?)GetValue(DetailLinkUriProperty);
        set => SetValue(DetailLinkUriProperty, value);
    }

    /// <summary>任意の詳細リンクコマンドを取得または設定します。</summary>
    public ICommand? DetailLinkCommand
    {
        get => (ICommand?)GetValue(DetailLinkCommandProperty);
        set => SetValue(DetailLinkCommandProperty, value);
    }

    /// <summary>ポップアップの表示位置を取得または設定します。</summary>
    public PlacementMode PopupPlacement
    {
        get => (PlacementMode)GetValue(PopupPlacementProperty);
        set => SetValue(PopupPlacementProperty, value);
    }

    /// <summary>ポップアップの最大幅を取得または設定します。</summary>
    public double PopupMaxWidth
    {
        get => (double)GetValue(PopupMaxWidthProperty);
        set => SetValue(PopupMaxWidthProperty, value);
    }

    /// <summary>ヘルプアイコン描画サイズを取得または設定します。</summary>
    public double IconSize
    {
        get => (double)GetValue(IconSizeProperty);
        set => SetValue(IconSizeProperty, value);
    }

    /// <summary>表示すべきヘルプコンテンツが存在するかどうかを取得します。</summary>
    public bool HasHelpContent => (bool)GetValue(HasHelpContentProperty);

    /// <summary>見出しが設定されているかどうかを取得します。</summary>
    public bool HasTitle => (bool)GetValue(HasTitleProperty);

    /// <summary>本文が設定されているかどうかを取得します。</summary>
    public bool HasDescription => (bool)GetValue(HasDescriptionProperty);

    /// <summary>補足テキストが設定されているかどうかを取得します。</summary>
    public bool HasNote => (bool)GetValue(HasNoteProperty);

    /// <summary>詳細リンクラベルが設定されているかどうかを取得します。</summary>
    public bool HasDetailLink => (bool)GetValue(HasDetailLinkProperty);

    /// <summary>
    /// ヘルプポップアップを閉じ、必要に応じて呼び出し元ボタンへフォーカスを戻します。
    /// </summary>
    /// <param name="restoreFocus">閉じた後にこのボタンへフォーカスを戻す場合は <c>true</c>。</param>
    public void ClosePopup(bool restoreFocus = false)
    {
        if (IsChecked == true)
        {
            SetCurrentValue(IsCheckedProperty, false);
        }

        if (_popup is { IsOpen: true })
        {
            _popup.IsOpen = false;
        }

        if (restoreFocus && IsVisible && IsEnabled)
        {
            Focus();
        }
    }

    /// <inheritdoc/>
    public override void OnApplyTemplate()
    {
        DetachTemplateHandlers();
        base.OnApplyTemplate();

        _popup = GetTemplateChild(PopupPartName) as Popup;
        _closeButton = GetTemplateChild(CloseButtonPartName) as Button;
        _detailLinkButton = GetTemplateChild(DetailLinkButtonPartName) as Button;

        if (_popup != null)
        {
            _popup.Closed += OnPopupClosed;
            _popup.PreviewKeyDown += OnPopupPreviewKeyDown;
        }

        if (_closeButton != null)
        {
            _closeButton.Click += OnCloseButtonClick;
        }

        if (_detailLinkButton != null)
        {
            _detailLinkButton.Click += OnDetailLinkButtonClick;
        }
    }

    /// <inheritdoc/>
    protected override void OnChecked(RoutedEventArgs e)
    {
        if (!HasHelpContent)
        {
            SetCurrentValue(IsCheckedProperty, false);
            return;
        }

        base.OnChecked(e);
    }

    /// <inheritdoc/>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && IsChecked == true)
        {
            ClosePopup(restoreFocus: true);
            e.Handled = true;
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    private static void OnContentPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is HelpInfoButton button)
        {
            button.UpdateContentFlags();
        }
    }

    private void UpdateContentFlags()
    {
        bool hasTitle = !string.IsNullOrWhiteSpace(Title);
        bool hasDescription = !string.IsNullOrWhiteSpace(Description);
        bool hasNote = !string.IsNullOrWhiteSpace(Note);
        bool hasDetailLink = !string.IsNullOrWhiteSpace(DetailLinkText);
        bool hasAny = hasTitle || hasDescription || hasNote || hasDetailLink;

        SetValue(HasTitlePropertyKey, hasTitle);
        SetValue(HasDescriptionPropertyKey, hasDescription);
        SetValue(HasNotePropertyKey, hasNote);
        SetValue(HasDetailLinkPropertyKey, hasDetailLink);
        SetValue(HasHelpContentPropertyKey, hasAny);

        if (!hasAny && IsChecked == true)
        {
            ClosePopup(restoreFocus: false);
        }
    }

    private void DetachTemplateHandlers()
    {
        if (_popup != null)
        {
            _popup.Closed -= OnPopupClosed;
            _popup.PreviewKeyDown -= OnPopupPreviewKeyDown;
        }

        if (_closeButton != null)
        {
            _closeButton.Click -= OnCloseButtonClick;
        }

        if (_detailLinkButton != null)
        {
            _detailLinkButton.Click -= OnDetailLinkButtonClick;
        }
    }

    private void OnPopupClosed(object? sender, EventArgs e)
    {
        if (IsChecked == true)
        {
            SetCurrentValue(IsCheckedProperty, false);
        }
    }

    private void OnPopupPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            ClosePopup(restoreFocus: true);
            e.Handled = true;
        }
    }

    private void OnCloseButtonClick(object sender, RoutedEventArgs e)
    {
        ClosePopup(restoreFocus: true);
        e.Handled = true;
    }

    private void OnDetailLinkButtonClick(object sender, RoutedEventArgs e)
    {
        DetailLinkClicked?.Invoke(this, EventArgs.Empty);

        if (DetailLinkCommand != null)
        {
            if (DetailLinkCommand.CanExecute(null))
            {
                DetailLinkCommand.Execute(null);
                ClosePopup(restoreFocus: true);
            }

            e.Handled = true;
            return;
        }

        if (DetailLinkUri is { IsAbsoluteUri: true } uri &&
            (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            }
            catch (Exception)
            {
                // 外部ブラウザ起動に失敗してもアプリ本体や再生を妨げない
            }

            ClosePopup(restoreFocus: true);
            e.Handled = true;
        }
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible)
        {
            ClosePopup(restoreFocus: false);
        }
    }

    private void OnIsEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsEnabled)
        {
            ClosePopup(restoreFocus: false);
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ClosePopup(restoreFocus: false);
    }
}
