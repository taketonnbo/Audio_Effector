using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AudioEffector.Domain.Entities;
using AudioEffector.Presentation.Collections;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.ViewModels;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// トラックをプレイリストに追加する際に使用する選択ダイアログ
/// </summary>
public partial class PlaylistSelectionDialog : Window, INotifyPropertyChanged
{
    private readonly BulkObservableCollection<PlaylistItemViewModel> _filteredPlaylists = new();
    private PlaylistItemViewModel? _selectedPlaylistItem;
    private string _searchKeyword = string.Empty;

    /// <summary>
    /// プロパティ値の変更を通知するイベント
    /// </summary>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// 選択可能な全プレイリスト一覧
    /// </summary>
    public ObservableCollection<PlaylistItemViewModel> Playlists { get; set; }

    /// <summary>
    /// 検索フィルタ適用後の表示用プレイリスト一覧
    /// </summary>
    public ObservableCollection<PlaylistItemViewModel> FilteredPlaylists => _filteredPlaylists;

    /// <summary>
    /// プレイリスト絞り込み用の検索キーワード
    /// </summary>
    public string SearchKeyword
    {
        get => _searchKeyword;
        set
        {
            var normalized = value ?? string.Empty;
            if (!string.Equals(_searchKeyword, normalized, StringComparison.Ordinal))
            {
                _searchKeyword = normalized;
                OnPropertyChanged();
                RefreshFilteredPlaylists();
            }
        }
    }

    /// <summary>
    /// ユーザーによって選択されたプレイリスト表示用 ViewModel
    /// </summary>
    public PlaylistItemViewModel? SelectedPlaylistItem
    {
        get => _selectedPlaylistItem;
        set
        {
            if (!ReferenceEquals(_selectedPlaylistItem, value))
            {
                _selectedPlaylistItem = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(SelectedPlaylist));
                OnPropertyChanged(nameof(CanAdd));
                OnPropertyChanged(nameof(AddButtonToolTip));
            }
        }
    }

    /// <summary>
    /// ユーザーによって選択されたプレイリスト
    /// </summary>
    public UserPlaylist? SelectedPlaylist
    {
        get => _selectedPlaylistItem?.Model;
        set
        {
            var matched = value != null
                ? Playlists.FirstOrDefault(p => ReferenceEquals(p.Model, value) || p.Id == value.Id)
                : null;
            SelectedPlaylistItem = matched;
        }
    }

    /// <summary>
    /// 追加ボタンが実行可能かどうか（プレイリスト選択済みの場合に true）
    /// </summary>
    public bool CanAdd => _selectedPlaylistItem != null;

    /// <summary>
    /// 追加ボタン無効時に理由を示すツールチップ文言
    /// </summary>
    public string? AddButtonToolTip => CanAdd ? null : "追加先のプレイリストを選択してください";

    /// <summary>
    /// 追加対象の代表トラック
    /// </summary>
    public Track Track { get; set; }

    /// <summary>
    /// 追加対象トラックの総数
    /// </summary>
    public int TrackCount { get; }

    /// <summary>
    /// ダイアログ上部に表示する日本語見出しテキスト
    /// </summary>
    public string HeaderText => TrackCount > 1
        ? string.Format(CultureInfo.InvariantCulture, "「{0}」ほか {1} 曲を追加するプレイリストを選択:", Track.Title, TrackCount - 1)
        : string.Format(CultureInfo.InvariantCulture, "「{0}」を追加するプレイリストを選択:", Track.Title);

    /// <summary>
    /// プレイリスト自体が 0 件かどうか
    /// </summary>
    public bool HasNoPlaylists => Playlists.Count == 0;

    /// <summary>
    /// 表示中のプレイリスト一覧が空かどうか
    /// </summary>
    public bool IsEmpty => FilteredPlaylists.Count == 0;

    /// <summary>
    /// Empty State の見出しテキスト
    /// </summary>
    public string EmptyTitle => HasNoPlaylists
        ? "プレイリストがありません"
        : "該当するプレイリストがありません";

    /// <summary>
    /// Empty State の補足テキスト
    /// </summary>
    public string EmptySubtitle => HasNoPlaylists
        ? "プレイリスト画面から新規作成してください"
        : "検索キーワードを変更またはクリアしてください";

    /// <summary>
    /// プレイリスト表示用 ViewModel 一覧と追加対象トラックを指定してインスタンスを初期化します
    /// </summary>
    /// <param name="playlists">選択可能なプレイリスト表示用 ViewModel 一覧</param>
    /// <param name="track">追加対象の代表トラック</param>
    /// <param name="trackCount">追加対象トラックの総数（単曲時は 1）</param>
    public PlaylistSelectionDialog(ObservableCollection<PlaylistItemViewModel> playlists, Track track, int trackCount = 1)
    {
        InitializeComponent();
        WindowThemeHelper.EnableTitleBarTheme(this);
        Playlists = playlists ?? new ObservableCollection<PlaylistItemViewModel>();
        Track = track ?? throw new ArgumentNullException(nameof(track));
        TrackCount = Math.Max(1, trackCount);
        RefreshFilteredPlaylists();
        DataContext = this;
    }

    /// <summary>
    /// プレイリスト一覧と追加対象トラックを指定してインスタンスを初期化します
    /// </summary>
    /// <param name="playlists">選択可能なプレイリスト一覧</param>
    /// <param name="track">追加対象の代表トラック</param>
    /// <param name="trackCount">追加対象トラックの総数（単曲時は 1）</param>
    public PlaylistSelectionDialog(ObservableCollection<UserPlaylist> playlists, Track track, int trackCount = 1)
        : this(
            new ObservableCollection<PlaylistItemViewModel>((playlists ?? []).Select(p => new PlaylistItemViewModel(p))),
            track,
            trackCount)
    {
    }

    private void RefreshFilteredPlaylists()
    {
        var query = string.IsNullOrWhiteSpace(_searchKeyword)
            ? Playlists
            : Playlists.Where(p => !string.IsNullOrEmpty(p.Name)
                && p.Name.Contains(_searchKeyword.Trim(), StringComparison.OrdinalIgnoreCase));

        var filtered = query.ToList();
        _filteredPlaylists.ReplaceAll(filtered);

        if (_selectedPlaylistItem != null && !filtered.Contains(_selectedPlaylistItem))
        {
            SelectedPlaylistItem = null;
        }

        OnPropertyChanged(nameof(HasNoPlaylists));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptySubtitle));
    }

    private void ClearSearchButton_Click(object sender, RoutedEventArgs e)
    {
        SearchKeyword = string.Empty;
    }

    private void PlaylistsListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left &&
            FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject) != null &&
            SelectedPlaylist != null)
        {
            DialogResult = true;
            e.Handled = true;
        }
    }

    private void OkButton_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedPlaylist != null)
        {
            DialogResult = true;
        }
    }

    private static T? FindAncestor<T>(DependencyObject? source)
        where T : DependencyObject
    {
        var current = source;
        while (current != null)
        {
            if (current is T target)
            {
                return target;
            }

            current = current is Visual || current is System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return null;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
