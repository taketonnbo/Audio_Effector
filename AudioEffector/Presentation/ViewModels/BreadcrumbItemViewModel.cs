using System;
using System.Collections.Generic;
using System.Windows.Input;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// パンくずリストの 1 階層（セグメント）を表すViewModel
/// </summary>
public sealed class BreadcrumbItemViewModel : ViewModelBase
{
    private static readonly IReadOnlyList<BreadcrumbSiblingItemViewModel> EmptySiblings =
        Array.Empty<BreadcrumbSiblingItemViewModel>();

    private readonly Func<IReadOnlyList<BreadcrumbSiblingItemViewModel>>? _siblingsFactory;
    private readonly Action<BreadcrumbItemViewModel>? _onDropDownOpening;
    private IReadOnlyList<BreadcrumbSiblingItemViewModel>? _cachedSiblings;
    private bool _isDropDownOpen;

    /// <summary>
    /// パンくず要素の表示ラベルを取得します
    /// </summary>
    public string Label { get; }

    /// <summary>
    /// ホバー時に表示するツールチップ文字列を取得します
    /// </summary>
    public string ToolTipText { get; }

    /// <summary>
    /// 末尾の現在階層かどうかを取得します
    /// </summary>
    public bool IsCurrent { get; }

    /// <summary>
    /// 後続の階層区切り記号（›）を表示するかどうかを取得します
    /// </summary>
    public bool ShowSeparator => !IsCurrent;

    /// <summary>
    /// 親階層クリック時に実行する遷移コマンドを取得します
    /// </summary>
    public ICommand? NavigateCommand { get; }

    /// <summary>
    /// クリックによる階層遷移が可能かどうかを取得します
    /// </summary>
    public bool CanNavigate => NavigateCommand != null && !IsCurrent;

    /// <summary>
    /// 兄弟ドロップダウンの候補を持つかどうかを取得します
    /// </summary>
    public bool HasSiblings { get; }

    /// <summary>
    /// 兄弟ドロップダウン候補一覧を取得します（ドロップダウン展開時または EnsureSiblingsLoaded 呼び出し時に遅延生成されます）
    /// </summary>
    public IReadOnlyList<BreadcrumbSiblingItemViewModel> SiblingItems => _cachedSiblings ?? EmptySiblings;

    /// <summary>
    /// 兄弟ドロップダウンが開いているかどうかを取得または設定します
    /// </summary>
    public bool IsDropDownOpen
    {
        get => _isDropDownOpen;
        set
        {
            if (value && !HasSiblings)
            {
                return;
            }

            if (value && !_isDropDownOpen)
            {
                _onDropDownOpening?.Invoke(this);
                EnsureSiblingsLoaded();
            }

            SetProperty(ref _isDropDownOpen, value);
        }
    }

    /// <summary>
    /// 兄弟ドロップダウンの開閉を切り替えるコマンドを取得します
    /// </summary>
    public ICommand ToggleDropDownCommand { get; }

    /// <summary>
    /// 本体クリック時に実行するコマンドを取得します（現在階層かつ兄弟ありの場合はドロップダウン開閉、それ以外は階層遷移）
    /// </summary>
    public ICommand? PrimaryClickCommand => IsCurrent && HasSiblings ? ToggleDropDownCommand : NavigateCommand;

    /// <summary>
    /// 本体クリックが有効かどうかを取得します
    /// </summary>
    public bool IsInteractive => CanNavigate || (IsCurrent && HasSiblings);

    /// <summary>
    /// BreadcrumbItemViewModelを初期化します
    /// </summary>
    /// <param name="label">表示ラベル</param>
    /// <param name="isCurrent">末尾の現在階層かどうか</param>
    /// <param name="navigateCommand">親階層クリック時の遷移コマンド（省略可）</param>
    /// <param name="hasSiblings">兄弟ドロップダウン候補を持つかどうか</param>
    /// <param name="siblingsFactory">兄弟候補を遅延生成するファクトリ関数（省略可）</param>
    /// <param name="onDropDownOpening">ドロップダウンを開く直前に他項目を閉じるためのコールバック（省略可）</param>
    /// <param name="toolTipText">ツールチップ文字列（省略時はラベルを使用）</param>
    public BreadcrumbItemViewModel(
        string label,
        bool isCurrent = false,
        ICommand? navigateCommand = null,
        bool hasSiblings = false,
        Func<IReadOnlyList<BreadcrumbSiblingItemViewModel>>? siblingsFactory = null,
        Action<BreadcrumbItemViewModel>? onDropDownOpening = null,
        string? toolTipText = null)
    {
        Label = string.IsNullOrWhiteSpace(label) ? "(名称未設定)" : label;
        ToolTipText = string.IsNullOrWhiteSpace(toolTipText) ? Label : toolTipText;
        IsCurrent = isCurrent;
        NavigateCommand = navigateCommand;
        HasSiblings = hasSiblings && siblingsFactory != null;
        _siblingsFactory = siblingsFactory;
        _onDropDownOpening = onDropDownOpening;
        ToggleDropDownCommand = new RelayCommand(
            _ => IsDropDownOpen = !IsDropDownOpen,
            _ => HasSiblings);
    }

    /// <summary>
    /// 兄弟候補が未生成の場合にファクトリから生成してキャッシュします
    /// </summary>
    public void EnsureSiblingsLoaded()
    {
        if (_cachedSiblings != null)
        {
            return;
        }

        _cachedSiblings = HasSiblings && _siblingsFactory != null
            ? _siblingsFactory() ?? EmptySiblings
            : EmptySiblings;
        OnPropertyChanged(nameof(SiblingItems));
    }

    /// <summary>
    /// UI オートメーション等の項目識別でクラス名ではなく表示ラベルが露出するよう <see cref="Label"/> を返します
    /// </summary>
    /// <returns>表示ラベル文字列</returns>
    public override string ToString() => Label;
}

/// <summary>
/// パンくずリストの兄弟ドロップダウン内に表示する候補アイテムのViewModel
/// </summary>
public sealed class BreadcrumbSiblingItemViewModel : ViewModelBase
{
    /// <summary>
    /// 候補の表示ラベルを取得します
    /// </summary>
    public string Label { get; }

    /// <summary>
    /// 候補の補足ラベル（アーティスト名等）を取得します
    /// </summary>
    public string SubLabel { get; }

    /// <summary>
    /// 補足ラベルが存在するかどうかを取得します
    /// </summary>
    public bool HasSubLabel => !string.IsNullOrWhiteSpace(SubLabel);

    /// <summary>
    /// 現在選択中の兄弟要素かどうかを取得します
    /// </summary>
    public bool IsSelected { get; }

    /// <summary>
    /// この兄弟要素へ直接切り替えるコマンドを取得します
    /// </summary>
    public ICommand SelectCommand { get; }

    /// <summary>
    /// BreadcrumbSiblingItemViewModelを初期化します
    /// </summary>
    /// <param name="label">表示ラベル</param>
    /// <param name="selectAction">選択時の実行アクション</param>
    /// <param name="isSelected">現在選択中かどうか</param>
    /// <param name="subLabel">補足ラベル（任意）</param>
    public BreadcrumbSiblingItemViewModel(
        string label,
        Action selectAction,
        bool isSelected = false,
        string? subLabel = null)
    {
        ArgumentNullException.ThrowIfNull(selectAction);

        Label = string.IsNullOrWhiteSpace(label) ? "(名称未設定)" : label;
        SubLabel = subLabel?.Trim() ?? string.Empty;
        IsSelected = isSelected;
        SelectCommand = new RelayCommand(_ => selectAction());
    }

    /// <summary>
    /// UI オートメーション等の項目識別でクラス名ではなく表示ラベルが露出するよう <see cref="Label"/> を返します
    /// </summary>
    /// <returns>表示ラベル文字列</returns>
    public override string ToString() => Label;
}
