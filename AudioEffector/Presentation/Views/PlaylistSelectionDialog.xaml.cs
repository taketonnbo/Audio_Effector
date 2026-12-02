using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using AudioEffector.Domain.Entities;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// トラックをプレイリストに追加する際に使用する選択ダイアログ
/// </summary>
public partial class PlaylistSelectionDialog : Window, INotifyPropertyChanged
{
    private UserPlaylist? _selectedPlaylist;

    /// <summary>
    /// プロパティ値の変更を通知するイベント
    /// </summary>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// 選択可能なプレイリスト一覧
    /// </summary>
    public ObservableCollection<UserPlaylist> Playlists { get; set; }

    /// <summary>
    /// ユーザーによって選択されたプレイリスト
    /// </summary>
    public UserPlaylist? SelectedPlaylist
    {
        get => _selectedPlaylist;
        set
        {
            if (!ReferenceEquals(_selectedPlaylist, value))
            {
                _selectedPlaylist = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CanAdd));
                OnPropertyChanged(nameof(AddButtonToolTip));
            }
        }
    }

    /// <summary>
    /// ADD ボタンが実行可能かどうか（プレイリスト選択済みの場合に true）
    /// </summary>
    public bool CanAdd => _selectedPlaylist != null;

    /// <summary>
    /// ADD ボタン無効時に理由を示すツールチップ文言
    /// </summary>
    public string? AddButtonToolTip => CanAdd ? null : "追加先のプレイリストを選択してください";

    /// <summary>
    /// 追加対象のトラック
    /// </summary>
    public Track Track { get; set; }

    /// <summary>
    /// プレイリスト一覧と追加対象トラックを指定してインスタンスを初期化します
    /// </summary>
    /// <param name="playlists">選択可能なプレイリスト一覧</param>
    /// <param name="track">追加対象のトラック</param>
    public PlaylistSelectionDialog(ObservableCollection<UserPlaylist> playlists, Track track)
    {
        InitializeComponent();
        Playlists = playlists;
        Track = track;
        DataContext = this;
    }

    private void OkButton_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedPlaylist != null)
        {
            DialogResult = true;
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
