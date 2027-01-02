using System;
using System.Collections.Generic;
using System.Linq;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// 左サイドバーにインデント表示するプレイリスト子項目 1 件の ViewModel
/// </summary>
public sealed class SidebarPlaylistItemViewModel : ViewModelBase
{
    private bool _isPinned;
    private bool _isSelected;
    private string _name;
    private int _trackCount;

    /// <summary>
    /// 対象のプレイリストドメインエンティティ
    /// </summary>
    public UserPlaylist Playlist { get; private set; }

    /// <summary>
    /// プレイリスト ID
    /// </summary>
    public PlaylistId Id => Playlist.Id;

    /// <summary>
    /// プレイリスト ID の文字列表現
    /// </summary>
    public string IdString => Playlist.Id.ToString();

    /// <summary>
    /// プレイリスト名
    /// </summary>
    public string Name
    {
        get => _name;
        private set
        {
            if (SetProperty(ref _name, value))
            {
                OnPropertyChanged(nameof(AutomationName));
            }
        }
    }

    /// <summary>
    /// 収録楽曲数
    /// </summary>
    public int TrackCount
    {
        get => _trackCount;
        private set
        {
            if (SetProperty(ref _trackCount, value))
            {
                OnPropertyChanged(nameof(TrackCountText));
                OnPropertyChanged(nameof(AutomationName));
            }
        }
    }

    /// <summary>
    /// 表示用の曲数文字列
    /// </summary>
    public string TrackCountText => $"{TrackCount} 曲";

    /// <summary>
    /// ピン留めされているかどうか
    /// </summary>
    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            if (SetProperty(ref _isPinned, value))
            {
                OnPropertyChanged(nameof(PinMenuHeader));
                OnPropertyChanged(nameof(AutomationName));
            }
        }
    }

    /// <summary>
    /// 現在サイドバーで選択中としてハイライトするかどうか
    /// </summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    /// <summary>
    /// コンテキストメニュー用のピン操作文言
    /// </summary>
    public string PinMenuHeader => IsPinned ? "ピン留めを解除" : "ピン留め";

    /// <summary>
    /// UI オートメーション識別名
    /// </summary>
    public string AutomationName => IsPinned
        ? $"{Name}（ピン留め、{TrackCount}曲）"
        : $"{Name}（{TrackCount}曲）";

    /// <summary>
    /// インスタンスを初期化します
    /// </summary>
    /// <param name="playlist">対象のプレイリスト</param>
    /// <param name="isPinned">ピン留め状態</param>
    /// <param name="isSelected">選択状態</param>
    public SidebarPlaylistItemViewModel(UserPlaylist playlist, bool isPinned, bool isSelected)
    {
        Playlist = playlist ?? throw new ArgumentNullException(nameof(playlist));
        _name = playlist.Name;
        _trackCount = playlist.TrackCount;
        _isPinned = isPinned;
        _isSelected = isSelected;
    }

    /// <summary>
    /// ドメインエンティティおよび表示状態との差分を同期します
    /// </summary>
    /// <param name="playlist">最新のプレイリストインスタンス</param>
    /// <param name="isPinned">ピン留め状態</param>
    /// <param name="isSelected">選択状態</param>
    public void UpdateFrom(UserPlaylist playlist, bool isPinned, bool isSelected)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        Playlist = playlist;
        Name = playlist.Name;
        TrackCount = playlist.TrackCount;
        IsPinned = isPinned;
        IsSelected = isSelected;
    }
}

/// <summary>
/// サイドバーに表示するプレイリストのハイブリッド抽出結果
/// </summary>
/// <param name="Entries">表示対象（ピン留め登録順 → 更新日時降順補完、最大件数まで）</param>
/// <param name="HiddenCount">上限超過により省略された残り件数</param>
/// <param name="ValidPinnedIds">実在するプレイリストのみへ正規化したピン留め ID 一覧</param>
/// <param name="HasRemovedPinnedIds">削除済みプレイリスト ID がピン留め一覧から除去されたかどうか</param>
public sealed record SidebarPlaylistSelectionResult(
    IReadOnlyList<SidebarPlaylistSelectionEntry> Entries,
    int HiddenCount,
    IReadOnlyList<string> ValidPinnedIds,
    bool HasRemovedPinnedIds);

/// <summary>
/// ハイブリッド抽出結果の各要素
/// </summary>
/// <param name="Playlist">対象プレイリスト</param>
/// <param name="IsPinned">ピン留め由来かどうか</param>
public sealed record SidebarPlaylistSelectionEntry(UserPlaylist Playlist, bool IsPinned);

/// <summary>
/// 左サイドバーのプレイリスト子項目をハイブリッド方式（ピン留め優先 → 更新日時降順補完）で抽出する純粋ロジック
/// </summary>
public static class SidebarPlaylistSelector
{
    /// <summary>
    /// 左サイドバーへ表示するプレイリストの既定最大件数
    /// </summary>
    public const int DefaultMaxCount = 5;

    /// <summary>
    /// ピン留め ID を登録順で先頭に固定し、残りを最終更新日時（<see cref="UserPlaylist.UpdatedAt"/>）降順で最大件数まで補完します
    /// </summary>
    /// <param name="allPlaylists">全プレイリスト一覧</param>
    /// <param name="pinnedIds">保存済みピン留め ID 一覧</param>
    /// <param name="maxCount">最大表示件数</param>
    /// <returns>抽出結果およびクリーンアップ後のピン留め ID 一覧</returns>
    public static SidebarPlaylistSelectionResult Select(
        IReadOnlyCollection<UserPlaylist>? allPlaylists,
        IEnumerable<string>? pinnedIds,
        int maxCount = DefaultMaxCount)
    {
        int limit = Math.Max(0, maxCount);
        if (allPlaylists is null || allPlaylists.Count == 0)
        {
            var normalizedInput = Settings.UiSettings.NormalizePinnedPlaylistIds(pinnedIds);
            return new SidebarPlaylistSelectionResult(
                Array.Empty<SidebarPlaylistSelectionEntry>(),
                0,
                Array.Empty<string>(),
                normalizedInput.Count > 0);
        }

        var playlistsById = new Dictionary<PlaylistId, UserPlaylist>(allPlaylists.Count);
        foreach (var playlist in allPlaylists)
        {
            if (playlist != null)
            {
                playlistsById[playlist.Id] = playlist;
            }
        }

        var normalizedPinned = Settings.UiSettings.NormalizePinnedPlaylistIds(pinnedIds);
        var validPinnedIds = new List<string>(normalizedPinned.Count);
        var pinnedSet = new HashSet<PlaylistId>();
        var selected = new List<SidebarPlaylistSelectionEntry>(Math.Min(limit, playlistsById.Count));
        bool hasRemoved = false;

        foreach (string idText in normalizedPinned)
        {
            if (!Guid.TryParse(idText, out Guid guid) || guid == Guid.Empty)
            {
                hasRemoved = true;
                continue;
            }

            var playlistId = new PlaylistId(guid);
            if (!playlistsById.TryGetValue(playlistId, out var playlist))
            {
                hasRemoved = true;
                continue;
            }

            string canonicalId = playlistId.ToString();
            validPinnedIds.Add(canonicalId);
            pinnedSet.Add(playlistId);
            if (selected.Count < limit)
            {
                selected.Add(new SidebarPlaylistSelectionEntry(playlist, IsPinned: true));
            }
        }

        if (selected.Count < limit)
        {
            var remaining = playlistsById.Values
                .Where(p => !pinnedSet.Contains(p.Id))
                .OrderByDescending(p => p.UpdatedAt)
                .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Take(limit - selected.Count);

            foreach (var playlist in remaining)
            {
                selected.Add(new SidebarPlaylistSelectionEntry(playlist, IsPinned: false));
            }
        }

        int hiddenCount = Math.Max(0, playlistsById.Count - selected.Count);
        return new SidebarPlaylistSelectionResult(selected, hiddenCount, validPinnedIds, hasRemoved);
    }
}
