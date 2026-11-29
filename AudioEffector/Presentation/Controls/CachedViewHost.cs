using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using AudioEffector.Presentation.ViewModels;

namespace AudioEffector.Presentation.Controls;

/// <summary>
/// タブ切り替え対象の主要 View を初回表示時のみ遅延生成してキャッシュ保持し、
/// 非アクティブな View は破棄せず <see cref="Visibility.Collapsed"/> で描画・レイアウトを抑止するホストコントロールです。
/// </summary>
[ContentProperty(nameof(Entries))]
public class CachedViewHost : Grid
{
    private readonly Dictionary<string, UIElement> _viewCache = new(StringComparer.Ordinal);
    private string? _activeCacheKey;

    /// <summary>
    /// 現在アクティブ表示する <see cref="ViewType"/> を識別する依存関係プロパティ。
    /// </summary>
    public static readonly DependencyProperty CurrentViewTypeProperty =
        DependencyProperty.Register(
            nameof(CurrentViewType),
            typeof(ViewType),
            typeof(CachedViewHost),
            new FrameworkPropertyMetadata(ViewType.Albums, OnCurrentViewTypeChanged));

    /// <summary>
    /// 各 <see cref="ViewType"/> に対応する View テンプレート定義コレクションを取得します。
    /// </summary>
    public Collection<CachedViewEntry> Entries { get; } = new();

    /// <summary>
    /// 現在アクティブ表示する <see cref="ViewType"/> を取得または設定します。
    /// </summary>
    public ViewType CurrentViewType
    {
        get => (ViewType)GetValue(CurrentViewTypeProperty);
        set => SetValue(CurrentViewTypeProperty, value);
    }

    /// <summary>
    /// 現在キャッシュ保持されている View インスタンス数を取得します。
    /// </summary>
    public int CachedViewCount => _viewCache.Count;

    /// <summary>
    /// <see cref="CachedViewHost"/> クラスの新しいインスタンスを初期化します。
    /// </summary>
    public CachedViewHost()
    {
        Loaded += OnLoaded;
    }

    /// <summary>
    /// 指定された <see cref="ViewType"/> に対応するキャッシュ済み View インスタンスを取得します（未生成の場合は null）。
    /// </summary>
    /// <param name="viewType">対象の画面種別</param>
    /// <returns>キャッシュ済みの <see cref="UIElement"/>、または未生成時は null</returns>
    public UIElement? GetCachedView(ViewType viewType)
    {
        CachedViewEntry? entry = FindEntry(viewType);
        string key = entry?.ResolveCacheKey() ?? viewType.ToString();
        return _viewCache.TryGetValue(key, out UIElement? view) ? view : null;
    }

    /// <summary>
    /// キャッシュ保持しているすべての View インスタンスと子要素を解放します。
    /// </summary>
    public void ClearCache()
    {
        _viewCache.Clear();
        _activeCacheKey = null;
        Children.Clear();
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size constraint)
    {
        EnsureActiveView();
        return base.MeasureOverride(constraint);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        EnsureActiveView();
    }

    private static void OnCurrentViewTypeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is CachedViewHost host)
        {
            host.ActivateView((ViewType)e.NewValue);
        }
    }

    private void EnsureActiveView()
    {
        if (Entries.Count == 0)
        {
            return;
        }

        CachedViewEntry? entry = FindEntry(CurrentViewType);
        if (entry == null)
        {
            return;
        }

        string targetKey = entry.ResolveCacheKey();
        if (_activeCacheKey != targetKey || !_viewCache.ContainsKey(targetKey))
        {
            ActivateView(CurrentViewType);
        }
    }

    private void ActivateView(ViewType viewType)
    {
        CachedViewEntry? entry = FindEntry(viewType);
        if (entry == null)
        {
            return;
        }

        string targetKey = entry.ResolveCacheKey();

        if (!_viewCache.TryGetValue(targetKey, out UIElement? targetView))
        {
            if (entry.Template == null)
            {
                return;
            }

            if (!entry.Template.IsSealed)
            {
                entry.Template.Seal();
            }

            targetView = entry.Template.LoadContent() as UIElement;
            if (targetView == null)
            {
                return;
            }

            _viewCache[targetKey] = targetView;
            Children.Add(targetView);
        }

        foreach (KeyValuePair<string, UIElement> pair in _viewCache)
        {
            bool isTarget = string.Equals(pair.Key, targetKey, StringComparison.Ordinal);
            Visibility desiredVisibility = isTarget ? Visibility.Visible : Visibility.Collapsed;
            if (pair.Value.Visibility != desiredVisibility)
            {
                pair.Value.Visibility = desiredVisibility;
            }
        }

        _activeCacheKey = targetKey;
    }

    private CachedViewEntry? FindEntry(ViewType viewType)
    {
        for (int i = 0; i < Entries.Count; i++)
        {
            if (Entries[i].ViewType == viewType)
            {
                return Entries[i];
            }
        }

        return null;
    }
}
