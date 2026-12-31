using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.ReadModels;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Presentation.Services;
using Microsoft.Extensions.DependencyInjection;
using NLog;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// 右側タブ下部「タグ」パネルを担当する ViewModel。
/// 上部に対象曲（再生中またはプレイリスト右クリック選択曲）のカスタムタグ編集（単曲／アルバム全曲一括・オートコンプリート対応）、
/// 下部にタグクラウドと AND / OR 条件指定によるスマートミックス即時再生機能を提供します。
/// </summary>
public sealed class SmartTagsViewModel : ViewModelBase, IDisposable
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
    private const string SmartMixPlaylistNamePrefix = "Smart Mix: ";

    private readonly SmartTagsApplicationService _tagsService;
    private readonly IAudioService _audioService;
    private readonly IUiDispatcher _uiDispatcher;
    private readonly LibraryViewModel? _libraryViewModel;
    private readonly PlaylistViewModel? _playlistViewModel;
    private readonly IToastService? _toastService;
    private readonly IUndoRedoService? _undoRedoService;

    private readonly SmartTagsCommand _returnToPlayingTrackCommand;
    private readonly SmartTagsCommand _addTagCommand;
    private readonly SmartTagsCommand _selectSuggestionCommand;
    private readonly SmartTagsCommand _removeTagCommand;
    private readonly SmartTagsCommand _toggleTagSelectionCommand;
    private readonly SmartTagsCommand _setMatchModeCommand;
    private readonly SmartTagsCommand _clearSelectedTagsCommand;
    private readonly SmartTagsCommand _generateSmartMixCommand;
    private readonly SmartTagsCommand _saveSmartMixAsPlaylistCommand;

    private sealed class SmartTagsCommand : ICommand
    {
        private readonly Action<object?> _execute;
        private readonly Predicate<object?>? _canExecute;

        public SmartTagsCommand(Action<object?> execute, Predicate<object?>? canExecute = null)
        {
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _canExecute = canExecute;
        }

        public event EventHandler? CanExecuteChanged;

        public bool CanExecute(object? parameter) => _canExecute == null || _canExecute(parameter);

        public void Execute(object? parameter) => _execute(parameter);

        public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }

    private Track? _targetTrack;
    private Track? _currentPlayingTrack;
    private bool _isPinnedToSelectedTrack;
    private bool _isActiveView;
    private bool _isDirty = true;
    private int _isDeferredRefreshScheduled;
    private TagEditScope _editScope = TagEditScope.Track;
    private string _tagInputText = string.Empty;
    private TagMatchMode _matchMode = TagMatchMode.And;
    private int _matchedTrackCount;
    private int _targetAlbumTrackCount;
    private int _suppressTagsChangedRefreshCount;
    private bool _isSavingSmartMix;
    private bool _disposed;

    /// <summary>
    /// スマートミックス生成時の再生リスト更新を要求するイベント（対象トラック群, 開始トラック, リスト名, サブタイトル）
    /// </summary>
    public event Action<IReadOnlyList<Track>, Track?, string, string>? PlaybackRequested;

    /// <summary>
    /// 対象曲へ現在付与されているカスタムタグ一覧
    /// </summary>
    public ObservableCollection<string> TargetTrackTags { get; } = new();

    /// <summary>
    /// タグ入力欄のオートコンプリート候補一覧
    /// </summary>
    public ObservableCollection<string> AutocompleteSuggestions { get; } = new();

    /// <summary>
    /// タグクラウド一覧（使用件数降順）
    /// </summary>
    public ObservableCollection<TagCloudItemViewModel> TagCloudItems { get; } = new();

    /// <summary>
    /// スマートミックス条件として選択中のタグ一覧（選択順を維持）
    /// </summary>
    public ObservableCollection<string> SelectedTags { get; } = new();

    /// <summary>
    /// 現在タグ編集の対象となっている楽曲（再生中曲、またはプレイリスト右クリック選択曲）
    /// </summary>
    public Track? TargetTrack
    {
        get => _targetTrack;
        private set
        {
            if (SetProperty(ref _targetTrack, value))
            {
                OnPropertyChanged(nameof(HasTargetTrack));
                OnPropertyChanged(nameof(TargetTrackTitle));
                OnPropertyChanged(nameof(TargetTrackArtist));
                OnPropertyChanged(nameof(TargetTrackAlbum));
                NotifyTargetModeProperties();
            }
        }
    }

    /// <summary>
    /// 現在再生中の楽曲
    /// </summary>
    public Track? CurrentPlayingTrack
    {
        get => _currentPlayingTrack;
        private set
        {
            if (SetProperty(ref _currentPlayingTrack, value))
            {
                NotifyTargetModeProperties();
            }
        }
    }

    /// <summary>
    /// タグ編集の対象楽曲が設定されているかどうか
    /// </summary>
    public bool HasTargetTrack => _targetTrack != null;

    /// <summary>
    /// 再生中以外の楽曲（右クリック選択曲など）を表示中かどうか
    /// </summary>
    public bool IsShowingNonPlayingTrack =>
        _targetTrack != null && !IsSameTrack(_targetTrack, _currentPlayingTrack);

    /// <summary>
    /// 「再生中の曲に戻す」操作が実行可能かどうか
    /// </summary>
    public bool CanReturnToPlayingTrack =>
        _currentPlayingTrack != null && (_isPinnedToSelectedTrack || IsShowingNonPlayingTrack);

    /// <summary>
    /// 対象楽曲のタイトル表示文字列
    /// </summary>
    public string TargetTrackTitle =>
        string.IsNullOrWhiteSpace(_targetTrack?.Title) ? "楽曲が選択されていません" : _targetTrack.Title;

    /// <summary>
    /// 対象楽曲のアーティスト表示文字列
    /// </summary>
    public string TargetTrackArtist =>
        string.IsNullOrWhiteSpace(_targetTrack?.Artist) ? string.Empty : _targetTrack.Artist;

    /// <summary>
    /// 対象楽曲のアルバム表示文字列
    /// </summary>
    public string TargetTrackAlbum =>
        string.IsNullOrWhiteSpace(_targetTrack?.Album) ? string.Empty : _targetTrack.Album;

    /// <summary>
    /// 対象楽曲に 1 件以上のタグが付与されているかどうか
    /// </summary>
    public bool HasTargetTrackTags => TargetTrackTags.Count > 0;

    /// <summary>
    /// タグ追加・解除の適用スコープ（この曲 / アルバム全曲）
    /// </summary>
    public TagEditScope EditScope
    {
        get => _editScope;
        set
        {
            if (SetProperty(ref _editScope, value))
            {
                OnPropertyChanged(nameof(IsTrackScopeSelected));
                OnPropertyChanged(nameof(IsAlbumScopeSelected));
                UpdateAutocompleteSuggestions();
            }
        }
    }

    /// <summary>
    /// 「この曲」スコープが選択されているかどうか
    /// </summary>
    public bool IsTrackScopeSelected
    {
        get => _editScope == TagEditScope.Track;
        set
        {
            if (value)
            {
                EditScope = TagEditScope.Track;
            }
        }
    }

    /// <summary>
    /// 「アルバム全曲」スコープが選択されているかどうか
    /// </summary>
    public bool IsAlbumScopeSelected
    {
        get => _editScope == TagEditScope.Album;
        set
        {
            if (value)
            {
                EditScope = TagEditScope.Album;
            }
        }
    }

    /// <summary>
    /// 対象楽曲が所属するアルバムの収録曲数
    /// </summary>
    public int TargetAlbumTrackCount
    {
        get => _targetAlbumTrackCount;
        private set
        {
            if (SetProperty(ref _targetAlbumTrackCount, value))
            {
                OnPropertyChanged(nameof(AlbumScopeLabel));
            }
        }
    }

    /// <summary>
    /// アルバム全曲スコープ用ラジオボタンの表示ラベル
    /// </summary>
    public string AlbumScopeLabel =>
        _targetAlbumTrackCount > 1
            ? string.Format(CultureInfo.InvariantCulture, "アルバム全曲 ({0}曲)", _targetAlbumTrackCount)
            : "アルバム全曲";

    /// <summary>
    /// タグ入力欄の現在テキスト
    /// </summary>
    public string TagInputText
    {
        get => _tagInputText;
        set
        {
            string next = value ?? string.Empty;
            if (SetProperty(ref _tagInputText, next))
            {
                UpdateAutocompleteSuggestions();
                _addTagCommand.RaiseCanExecuteChanged();
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    /// <summary>
    /// オートコンプリート候補が 1 件以上存在するかどうか
    /// </summary>
    public bool HasAutocompleteSuggestions => AutocompleteSuggestions.Count > 0;

    /// <summary>
    /// スマートミックスの一致条件モード（AND / OR）
    /// </summary>
    public TagMatchMode MatchMode
    {
        get => _matchMode;
        set
        {
            if (SetProperty(ref _matchMode, value))
            {
                OnPropertyChanged(nameof(IsAndMatchMode));
                OnPropertyChanged(nameof(IsOrMatchMode));
                UpdateSmartMixPreview();
            }
        }
    }

    /// <summary>
    /// AND 条件が選択されているかどうか
    /// </summary>
    public bool IsAndMatchMode => _matchMode == TagMatchMode.And;

    /// <summary>
    /// OR 条件が選択されているかどうか
    /// </summary>
    public bool IsOrMatchMode => _matchMode == TagMatchMode.Or;

    /// <summary>
    /// タグクラウドに 1 件以上のタグが存在するかどうか
    /// </summary>
    public bool HasAnyTags => TagCloudItems.Count > 0;

    /// <summary>
    /// タグクラウド上で 1 件以上のタグが選択されているかどうか
    /// </summary>
    public bool HasSelectedTags => SelectedTags.Count > 0;

    /// <summary>
    /// 現在のタグ条件・AND/OR モードに一致するライブラリ楽曲数
    /// </summary>
    public int MatchedTrackCount
    {
        get => _matchedTrackCount;
        private set
        {
            if (SetProperty(ref _matchedTrackCount, value))
            {
                OnPropertyChanged(nameof(MatchedTrackCountDisplay));
                OnPropertyChanged(nameof(CanGenerateSmartMix));
                OnPropertyChanged(nameof(CanSaveSmartMixAsPlaylist));
                _generateSmartMixCommand.RaiseCanExecuteChanged();
                _saveSmartMixAsPlaylistCommand.RaiseCanExecuteChanged();
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    /// <summary>
    /// 一致曲数の表示用文字列
    /// </summary>
    public string MatchedTrackCountDisplay =>
        !HasSelectedTags
            ? "タグを選択してスマートミックスを作成"
            : string.Format(CultureInfo.InvariantCulture, "{0:N0} 曲一致", _matchedTrackCount);

    /// <summary>
    /// 選択中タグと AND/OR 条件から生成されるスマートミックス再生リスト名のプレビュー
    /// </summary>
    public string PreviewSmartMixName =>
        SmartTagsMixHelper.BuildSmartMixPlaylistName(SelectedTags, _matchMode);

    /// <summary>
    /// スマートミックス再生が実行可能かどうか（一致 1 曲以上で true）
    /// </summary>
    public bool CanGenerateSmartMix => _matchedTrackCount > 0 && SelectedTags.Count > 0;

    /// <summary>
    /// スマートミックスのプレイリスト保存処理が実行中かどうか
    /// </summary>
    public bool IsSavingSmartMix
    {
        get => _isSavingSmartMix;
        private set
        {
            if (SetProperty(ref _isSavingSmartMix, value))
            {
                OnPropertyChanged(nameof(CanSaveSmartMixAsPlaylist));
                _saveSmartMixAsPlaylistCommand.RaiseCanExecuteChanged();
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    /// <summary>
    /// スマートミックスのプレイリスト保存が実行可能かどうか（一致 1 曲以上かつ保存処理中でないとき true）
    /// </summary>
    public bool CanSaveSmartMixAsPlaylist => CanGenerateSmartMix && !_isSavingSmartMix;

    private PlaylistViewModel? Playlist => _playlistViewModel ?? _libraryViewModel?.Playlist;

    /// <summary>
    /// タグパネルが現在画面上に表示中かどうか（非表示時は更新イベントに伴う再描画を遅延します）
    /// </summary>
    public bool IsActiveView
    {
        get => _isActiveView;
        set
        {
            if (SetProperty(ref _isActiveView, value) && value && _isDirty)
            {
                _isDirty = false;
                Refresh();
            }
        }
    }

    /// <summary>
    /// 再生中の楽曲へタグ編集対象を戻すコマンド
    /// </summary>
    public ICommand ReturnToPlayingTrackCommand => _returnToPlayingTrackCommand;

    /// <summary>
    /// 対象曲（またはアルバム全曲）へカスタムタグを追加するコマンド
    /// </summary>
    public ICommand AddTagCommand => _addTagCommand;

    /// <summary>
    /// オートコンプリート候補を選択して対象曲（またはアルバム全曲）へ即追加するコマンド
    /// </summary>
    public ICommand SelectSuggestionCommand => _selectSuggestionCommand;

    /// <summary>
    /// 対象曲（またはアルバム全曲）からカスタムタグを解除するコマンド
    /// </summary>
    public ICommand RemoveTagCommand => _removeTagCommand;

    /// <summary>
    /// タグクラウド上のタグチップの選択状態をトグルするコマンド
    /// </summary>
    public ICommand ToggleTagSelectionCommand => _toggleTagSelectionCommand;

    /// <summary>
    /// AND / OR 条件モードを切り替えるコマンド
    /// </summary>
    public ICommand SetMatchModeCommand => _setMatchModeCommand;

    /// <summary>
    /// タグクラウドの選択中タグをすべて解除するコマンド
    /// </summary>
    public ICommand ClearSelectedTagsCommand => _clearSelectedTagsCommand;

    /// <summary>
    /// 条件に一致する楽曲をシャッフルしてスマートミックスを即座に再生するコマンド
    /// </summary>
    public ICommand GenerateSmartMixCommand => _generateSmartMixCommand;

    /// <summary>
    /// 条件に一致するスマートミックスを通常のユーザープレイリストとして保存するコマンド
    /// </summary>
    public ICommand SaveSmartMixAsPlaylistCommand => _saveSmartMixAsPlaylistCommand;

    /// <summary>
    /// <see cref="SmartTagsViewModel"/> を初期化します
    /// </summary>
    /// <param name="tagsService">カスタムタグ＆スマートミックスアプリケーションサービス</param>
    /// <param name="audioService">音声再生サービス</param>
    /// <param name="uiDispatcher">UI スレッドディスパッチャー</param>
    /// <param name="libraryViewModel">ライブラリ楽曲・アルバム解決に用いる ViewModel（任意）</param>
    /// <param name="toastService">トースト通知サービス（任意）</param>
    /// <param name="playlistViewModel">保存後のプレイリスト一覧最新化・重複確認に用いる ViewModel（任意）</param>
    /// <param name="undoRedoService">共通 Undo / Redo 履歴サービス（任意）</param>
    public SmartTagsViewModel(
        SmartTagsApplicationService tagsService,
        IAudioService audioService,
        IUiDispatcher uiDispatcher,
        LibraryViewModel? libraryViewModel = null,
        IToastService? toastService = null,
        PlaylistViewModel? playlistViewModel = null,
        IUndoRedoService? undoRedoService = null)
    {
        _tagsService = tagsService ?? throw new ArgumentNullException(nameof(tagsService));
        _audioService = audioService ?? throw new ArgumentNullException(nameof(audioService));
        _uiDispatcher = uiDispatcher ?? throw new ArgumentNullException(nameof(uiDispatcher));
        _libraryViewModel = libraryViewModel;
        _playlistViewModel = playlistViewModel;
        _toastService = toastService ?? App.ServiceProvider?.GetService<IToastService>();
        _undoRedoService = undoRedoService ?? App.ServiceProvider?.GetService<IUndoRedoService>();

        _returnToPlayingTrackCommand = new SmartTagsCommand(
            _ => ReturnToPlayingTrack(),
            _ => CanReturnToPlayingTrack);
        _addTagCommand = new SmartTagsCommand(
            param => AddTag(param as string),
            param => CanAddTag(param as string));
        _selectSuggestionCommand = new SmartTagsCommand(
            param => SelectSuggestion(param as string),
            param => CanAddTag(param as string));
        _removeTagCommand = new SmartTagsCommand(
            param => RemoveTag(param as string),
            param => _targetTrack != null && !string.IsNullOrWhiteSpace(param as string));
        _toggleTagSelectionCommand = new SmartTagsCommand(ToggleTagSelection);
        _setMatchModeCommand = new SmartTagsCommand(SetMatchMode);
        _clearSelectedTagsCommand = new SmartTagsCommand(
            _ => ClearSelectedTags(),
            _ => SelectedTags.Count > 0);
        _generateSmartMixCommand = new SmartTagsCommand(
            _ => GenerateSmartMix(),
            _ => CanGenerateSmartMix);
        _saveSmartMixAsPlaylistCommand = new SmartTagsCommand(
            _ => _ = SaveSmartMixAsPlaylistAsync(),
            _ => CanSaveSmartMixAsPlaylist);

        _currentPlayingTrack = _audioService.CurrentTrack;
        _targetTrack = _currentPlayingTrack;

        _audioService.TrackChanged += OnAudioTrackChanged;
        _tagsService.TagsChanged += OnTagsChanged;
        if (_libraryViewModel != null)
        {
            _libraryViewModel.LibrarySynced += OnLibrarySynced;
            _libraryViewModel.TrackRemoved += OnLibraryTrackRemoved;
            _libraryViewModel.AlbumRemoved += OnLibraryAlbumRemoved;
        }
    }

    /// <summary>
    /// タグ編集の対象楽曲を明示的に指定します（プレイリスト右クリック導線等で使用）
    /// </summary>
    /// <param name="track">対象楽曲（null 指定時は現在再生中の楽曲へ戻します）</param>
    public void SetTargetTrack(Track? track)
    {
        if (_disposed)
        {
            return;
        }

        _uiDispatcher.Invoke(() =>
        {
            if (_disposed)
            {
                return;
            }

            if (track == null)
            {
                _isPinnedToSelectedTrack = false;
                TargetTrack = _currentPlayingTrack;
            }
            else
            {
                _isPinnedToSelectedTrack = !IsSameTrack(track, _currentPlayingTrack);
                TargetTrack = track;
            }

            _isDirty = false;
            RefreshCore();
        });
    }

    /// <summary>
    /// 再生中以外の曲のピン留めを解除し、現在再生中の楽曲へ戻します
    /// </summary>
    public void ReturnToPlayingTrack()
    {
        if (_disposed || _currentPlayingTrack == null)
        {
            return;
        }

        _uiDispatcher.Invoke(() =>
        {
            if (_disposed || _currentPlayingTrack == null)
            {
                return;
            }

            _isPinnedToSelectedTrack = false;
            TargetTrack = _currentPlayingTrack;
            _isDirty = false;
            RefreshCore();
        });
    }

    /// <summary>
    /// 外部更新（MCP サーバからの IPC 通知等）を受けて永続化リポジトリの最新状態を画面へ反映します。
    /// タグパネル表示中（<see cref="IsActiveView"/> が <see langword="true"/>）は即時再描画し、
    /// 非表示時は次回表示時の遅延再描画を予約します。
    /// </summary>
    public void SyncFromRepository()
    {
        if (_disposed)
        {
            return;
        }

        _uiDispatcher.Invoke(() =>
        {
            if (_disposed)
            {
                return;
            }

            if (_isActiveView)
            {
                _isDirty = false;
                RefreshCore();
            }
            else
            {
                _isDirty = true;
            }
        });
    }

    /// <summary>
    /// 対象曲タグ・タグクラウド・一致曲数を最新状態へ再読み込みします
    /// </summary>
    public void Refresh()
    {
        if (_disposed)
        {
            return;
        }

        _uiDispatcher.Invoke(() =>
        {
            if (_disposed)
            {
                return;
            }

            _isDirty = false;
            RefreshCore();
        });
    }

    /// <summary>
    /// 対象曲（またはアルバム全曲）へタグを追加します
    /// </summary>
    /// <param name="explicitTag">明示的に追加するタグ文字列（未指定時は <see cref="TagInputText"/> を使用）</param>
    public void AddTag(string? explicitTag = null)
    {
        if (_disposed || _targetTrack == null)
        {
            return;
        }

        string candidate = explicitTag ?? _tagInputText;
        if (!TagName.TryParse(candidate, out TagName parsedTag))
        {
            return;
        }

        IReadOnlyList<Track> targetTracks = ResolveEditTargetTracks();
        if (targetTracks.Count == 0)
        {
            return;
        }

        IReadOnlyList<Track> hydrationTargets = _editScope == TagEditScope.Album && targetTracks.Count > 1
            ? targetTracks
            : [targetTracks[0]];

        // 大文字・小文字を区別して「実際に新規付与される TrackId の差分」のみ抽出する
        var changedTrackIds = new List<TrackId>();
        foreach (Track track in hydrationTargets)
        {
            IReadOnlyList<string> existingTags = _tagsService.GetTagsForTrack(track.Id);
            if (!existingTags.Contains(parsedTag.Value, StringComparer.Ordinal))
            {
                changedTrackIds.Add(track.Id);
            }
        }

        int addedCount = 0;
        if (changedTrackIds.Count > 0)
        {
            Interlocked.Increment(ref _suppressTagsChangedRefreshCount);
            try
            {
                addedCount = _tagsService.AddTagToTracks(changedTrackIds, parsedTag.Value, hydrationTargets);
            }
            finally
            {
                Interlocked.Decrement(ref _suppressTagsChangedRefreshCount);
            }
        }

        string targetTrackTitle = _targetTrack.Title;
        TagInputText = string.Empty;
        RefreshCore();

        if (addedCount == changedTrackIds.Count && addedCount > 0)
        {
            RecordTagEditOperation(changedTrackIds, hydrationTargets, parsedTag.Value, isAdd: true, targetTrackTitle);
        }
        else if (addedCount > 0)
        {
            Logger.Warn(
                "タグ「#{0}」の追加で外部更新による部分反映（予定 {1} 件 / 実際 {2} 件）が発生したため Undo 履歴への記録を見送りました。",
                parsedTag.Value,
                changedTrackIds.Count,
                addedCount);
        }
    }

    /// <summary>
    /// オートコンプリート候補を選択して対象曲（またはアルバム全曲）へ即追加します
    /// </summary>
    /// <param name="suggestion">選択された候補タグ名</param>
    public void SelectSuggestion(string? suggestion)
    {
        if (string.IsNullOrWhiteSpace(suggestion))
        {
            return;
        }

        AddTag(suggestion);
    }

    /// <summary>
    /// 対象曲（またはアルバム全曲）から指定タグを削除します
    /// </summary>
    /// <param name="tag">削除するタグ名</param>
    public void RemoveTag(string? tag)
    {
        if (_disposed || _targetTrack == null || !TagName.TryParse(tag, out TagName parsedTag))
        {
            return;
        }

        IReadOnlyList<Track> targetTracks = ResolveEditTargetTracks();
        if (targetTracks.Count == 0)
        {
            return;
        }

        IReadOnlyList<Track> hydrationTargets = _editScope == TagEditScope.Album && targetTracks.Count > 1
            ? targetTracks
            : [targetTracks[0]];

        // 大文字・小文字を区別して「実際に削除される TrackId の差分」のみ抽出する
        var changedTrackIds = new List<TrackId>();
        foreach (Track track in hydrationTargets)
        {
            IReadOnlyList<string> existingTags = _tagsService.GetTagsForTrack(track.Id);
            if (existingTags.Contains(parsedTag.Value, StringComparer.Ordinal))
            {
                changedTrackIds.Add(track.Id);
            }
        }

        int removedCount = 0;
        if (changedTrackIds.Count > 0)
        {
            Interlocked.Increment(ref _suppressTagsChangedRefreshCount);
            try
            {
                removedCount = _tagsService.RemoveTagFromTracks(changedTrackIds, parsedTag.Value, hydrationTargets);
            }
            finally
            {
                Interlocked.Decrement(ref _suppressTagsChangedRefreshCount);
            }
        }

        string targetTrackTitle = _targetTrack.Title;
        RefreshCore();

        if (removedCount == changedTrackIds.Count && removedCount > 0)
        {
            RecordTagEditOperation(changedTrackIds, hydrationTargets, parsedTag.Value, isAdd: false, targetTrackTitle);
        }
        else if (removedCount > 0)
        {
            Logger.Warn(
                "タグ「#{0}」の削除で外部更新による部分反映（予定 {1} 件 / 実際 {2} 件）が発生したため Undo 履歴への記録を見送りました。",
                parsedTag.Value,
                changedTrackIds.Count,
                removedCount);
        }
    }

    private void RecordTagEditOperation(
        List<TrackId> changedTrackIds,
        IReadOnlyList<Track> hydrationTargets,
        string normalizedTag,
        bool isAdd,
        string? targetTrackTitle)
    {
        if (_undoRedoService == null || changedTrackIds.Count == 0)
        {
            return;
        }

        TrackId[] targetIdsSnapshot = changedTrackIds.ToArray();
        Track[] hydrationSnapshot = hydrationTargets.ToArray();
        string opDesc;
        if (targetIdsSnapshot.Length > 1)
        {
            opDesc = isAdd
                ? $"アルバム {targetIdsSnapshot.Length} 曲にタグ「#{normalizedTag}」を追加"
                : $"アルバム {targetIdsSnapshot.Length} 曲からタグ「#{normalizedTag}」を削除";
        }
        else
        {
            string displayTitle = string.IsNullOrWhiteSpace(targetTrackTitle) ? "無題の楽曲" : targetTrackTitle;
            opDesc = isAdd
                ? $"「{displayTitle}」にタグ「#{normalizedTag}」を追加"
                : $"「{displayTitle}」からタグ「#{normalizedTag}」を削除";
        }

        _undoRedoService.Record(new DelegateUndoableOperation(
            opDesc,
            ct => ApplyTagEditForUndoRedoAsync(targetIdsSnapshot, hydrationSnapshot, normalizedTag, add: !isAdd, ct),
            ct => ApplyTagEditForUndoRedoAsync(targetIdsSnapshot, hydrationSnapshot, normalizedTag, add: isAdd, ct)));
    }

    private Task ApplyTagEditForUndoRedoAsync(
        IReadOnlyList<TrackId> trackIds,
        IReadOnlyList<Track> hydrationTargets,
        string normalizedTag,
        bool add,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        cancellationToken.ThrowIfCancellationRequested();

        Interlocked.Increment(ref _suppressTagsChangedRefreshCount);
        try
        {
            if (add)
            {
                _tagsService.AddTagToTracks(trackIds, normalizedTag, hydrationTargets);
            }
            else
            {
                _tagsService.RemoveTagFromTracks(trackIds, normalizedTag, hydrationTargets);
            }
        }
        finally
        {
            Interlocked.Decrement(ref _suppressTagsChangedRefreshCount);
        }

        _uiDispatcher.Invoke(() =>
        {
            if (_disposed)
            {
                return;
            }

            RefreshCore();
        });

        return Task.CompletedTask;
    }

    /// <summary>
    /// タグクラウド上の選択中タグをすべて解除します
    /// </summary>
    public void ClearSelectedTags()
    {
        if (SelectedTags.Count == 0)
        {
            return;
        }

        SelectedTags.Clear();
        foreach (TagCloudItemViewModel item in TagCloudItems)
        {
            item.IsSelected = false;
        }

        OnPropertyChanged(nameof(HasSelectedTags));
        UpdateSmartMixPreview();
        _clearSelectedTagsCommand.RaiseCanExecuteChanged();
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>
    /// 選択中タグと AND / OR 条件に一致する楽曲をシャッフルし、記号付きリスト名で即座に再生開始します
    /// </summary>
    public void GenerateSmartMix()
    {
        if (_disposed || !CanGenerateSmartMix)
        {
            return;
        }

        List<Track> candidateTracks = GetLibraryTracksSnapshot();
        IReadOnlyList<Track> shuffled = _tagsService.GenerateShuffledMix(candidateTracks, SelectedTags, _matchMode);
        if (shuffled.Count == 0)
        {
            MatchedTrackCount = 0;
            return;
        }

        string playlistName = SmartTagsMixHelper.BuildSmartMixPlaylistName(SelectedTags, _matchMode);
        string subtitle = string.Format(CultureInfo.InvariantCulture, "スマートミックス • {0} 曲", shuffled.Count);
        Track firstTrack = shuffled[0];

        var playlistTracks = new List<Track>(shuffled);
        _audioService.SetPlaylist(playlistTracks, firstTrack);
        PlaybackRequested?.Invoke(playlistTracks, firstTrack, playlistName, subtitle);
        _audioService.PlayTrack(firstTrack);
        _toastService?.ShowSuccess($"スマートミックス「{playlistName}」を再生開始しました（{playlistTracks.Count} 曲）");
    }

    /// <summary>
    /// 選択中タグと AND / OR 条件に一致する楽曲群を新規ユーザープレイリストとして保存し、
    /// 保存完了後にトースト通知およびプレイリスト一覧の最新化を行います。
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>保存処理タスク（保存成功時は作成されたプレイリスト、未保存・重複・失敗時は <see langword="null"/>）</returns>
    public async Task<UserPlaylist?> SaveSmartMixAsPlaylistAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed || !CanSaveSmartMixAsPlaylist)
        {
            return null;
        }

        string[] selectedTagsSnapshot = [];
        TagMatchMode matchModeSnapshot = TagMatchMode.And;
        List<Track> candidateTracks = [];
        string previewName = string.Empty;
        int matchedCountSnapshot = 0;

        bool started = false;
        _uiDispatcher.Invoke(() =>
        {
            if (_disposed || !CanSaveSmartMixAsPlaylist)
            {
                return;
            }

            IsSavingSmartMix = true;
            selectedTagsSnapshot = SelectedTags.ToArray();
            matchModeSnapshot = _matchMode;
            candidateTracks = GetLibraryTracksSnapshot();
            previewName = SmartTagsMixHelper.BuildSmartMixPlaylistName(selectedTagsSnapshot, matchModeSnapshot);
            matchedCountSnapshot = _matchedTrackCount;
            started = true;
        });

        if (!started)
        {
            return null;
        }

        try
        {
            string playlistName = BuildSmartMixSavedPlaylistName(previewName);
            if (string.IsNullOrEmpty(playlistName))
            {
                return null;
            }

            PlaylistViewModel? playlistVm = Playlist;
            if (playlistVm != null)
            {
                await playlistVm.EnsurePlaylistsLoadedAsync(cancellationToken);

                bool isDuplicate = false;
                _uiDispatcher.Invoke(() =>
                {
                    isDuplicate = playlistVm.UserPlaylists.Any(p =>
                        string.Equals(p.Name.Trim(), playlistName, StringComparison.OrdinalIgnoreCase));
                });

                if (isDuplicate)
                {
                    _toastService?.ShowWarning($"同じ名前のプレイリスト「{playlistName}」が既に存在します");
                    return null;
                }
            }

            int maxTracks = Math.Clamp(
                matchedCountSnapshot,
                SmartTagsApplicationService.MIN_MAX_TRACKS,
                SmartTagsApplicationService.MAX_MAX_TRACKS);
            var request = new SmartMixRequest(
                LibraryTracks: candidateTracks,
                IncludeTags: selectedTagsSnapshot,
                MatchMode: matchModeSnapshot,
                MaxTracks: maxTracks,
                SaveAsPlaylist: true,
                PlaylistName: playlistName);

            SmartMixResult result = await _tagsService.GenerateSmartMixAsync(request, cancellationToken);
            if (result.SavedPlaylist == null)
            {
                _uiDispatcher.Invoke(() =>
                {
                    if (!_disposed)
                    {
                        MatchedTrackCount = 0;
                    }
                });
                return null;
            }

            if (playlistVm != null)
            {
                await playlistVm.ReloadPlaylistsFromRepositoryAsync(cancellationToken);
            }

            string countText = result.Tracks.Count < result.TotalMatchedCount
                ? string.Format(CultureInfo.InvariantCulture, "全 {0} 曲中 {1} 曲", result.TotalMatchedCount, result.Tracks.Count)
                : string.Format(CultureInfo.InvariantCulture, "{0} 曲", result.Tracks.Count);
            _toastService?.ShowSuccess($"プレイリスト「{result.SavedPlaylist.Name}」（{countText}）を保存しました");
            return result.SavedPlaylist;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "スマートミックスのプレイリスト保存に失敗しました。previewName={PreviewName}", previewName);
            string message = UserFacingErrorMessageResolver.ResolveErrorMessage(
                ex,
                "スマートミックスのプレイリスト保存に失敗しました");
            _toastService?.ShowError(message);
            return null;
        }
        finally
        {
            _uiDispatcher.Invoke(() =>
            {
                if (!_disposed)
                {
                    IsSavingSmartMix = false;
                }
            });
        }
    }

    private static string BuildSmartMixSavedPlaylistName(string previewName)
    {
        if (string.IsNullOrWhiteSpace(previewName))
        {
            return string.Empty;
        }

        string candidate = $"{SmartMixPlaylistNamePrefix}{previewName.Trim()}";
        if (candidate.Length > PlaylistApplicationService.MAX_PLAYLIST_NAME_LENGTH)
        {
            candidate = candidate[..PlaylistApplicationService.MAX_PLAYLIST_NAME_LENGTH].TrimEnd();
        }

        return candidate;
    }

    /// <summary>
    /// 現在のライブラリ楽曲に基づくタグクラウド集計スナップショット（使用件数降順）を取得します
    /// </summary>
    /// <returns>タグ名と該当曲数の集計一覧</returns>
    public IReadOnlyList<TagSummary> GetTagCloudSnapshot()
    {
        if (_disposed)
        {
            return Array.Empty<TagSummary>();
        }

        List<Track> candidateTracks = GetLibraryTracksSnapshot();
        return _tagsService.GetTagCloud(candidateTracks);
    }

    /// <summary>
    /// 指定された単一タグのスマートミックスを即座に生成して再生開始します
    /// </summary>
    /// <param name="rawTag">対象タグ名</param>
    /// <returns>該当楽曲が見つかり再生を開始した場合は <c>true</c></returns>
    public bool PlaySmartMixForTag(string? rawTag)
    {
        if (_disposed)
        {
            return false;
        }

        string normalized = TagName.Normalize(rawTag);
        if (string.IsNullOrEmpty(normalized))
        {
            return false;
        }

        List<Track> candidateTracks = GetLibraryTracksSnapshot();
        string[] tags = [normalized];
        IReadOnlyList<Track> shuffled = _tagsService.GenerateShuffledMix(candidateTracks, tags, TagMatchMode.And);
        if (shuffled.Count == 0)
        {
            return false;
        }

        string playlistName = SmartTagsMixHelper.BuildSmartMixPlaylistName(tags, TagMatchMode.And);
        string subtitle = string.Format(CultureInfo.InvariantCulture, "スマートミックス • {0} 曲", shuffled.Count);
        Track firstTrack = shuffled[0];

        var playlistTracks = new List<Track>(shuffled);
        _audioService.SetPlaylist(playlistTracks, firstTrack);
        PlaybackRequested?.Invoke(playlistTracks, firstTrack, playlistName, subtitle);
        _audioService.PlayTrack(firstTrack);
        _toastService?.ShowSuccess($"スマートミックス「{playlistName}」を再生開始しました（{playlistTracks.Count} 曲）");
        return true;
    }

    private bool CanAddTag(string? explicitTag)
    {
        if (_targetTrack == null || string.IsNullOrWhiteSpace(_targetTrack.FilePath))
        {
            return false;
        }

        string candidate = explicitTag ?? _tagInputText;
        return !string.IsNullOrEmpty(TagName.Normalize(candidate));
    }

    private void ToggleTagSelection(object? parameter)
    {
        string? tagName = parameter switch
        {
            TagCloudItemViewModel item => item.TagName,
            string s => TagName.Normalize(s),
            _ => null,
        };

        if (string.IsNullOrEmpty(tagName))
        {
            return;
        }

        int existingIndex = FindSelectedTagIndex(tagName);
        if (existingIndex >= 0)
        {
            SelectedTags.RemoveAt(existingIndex);
        }
        else
        {
            SelectedTags.Add(tagName);
        }

        foreach (TagCloudItemViewModel item in TagCloudItems)
        {
            item.IsSelected = FindSelectedTagIndex(item.TagName) >= 0;
        }

        OnPropertyChanged(nameof(HasSelectedTags));
        UpdateSmartMixPreview();
        _clearSelectedTagsCommand.RaiseCanExecuteChanged();
        CommandManager.InvalidateRequerySuggested();
    }

    private void SetMatchMode(object? parameter)
    {
        if (parameter is TagMatchMode mode)
        {
            MatchMode = mode;
            return;
        }

        if (parameter is string modeText && Enum.TryParse(modeText, ignoreCase: true, out TagMatchMode parsed))
        {
            MatchMode = parsed;
        }
    }

    /// <summary>
    /// 現在再生中トラックを同期します（親 ViewModel 側からの再生中曲変更通知用）
    /// </summary>
    /// <param name="track">現在再生中のトラック</param>
    public void SyncCurrentPlayingTrack(Track? track)
    {
        if (_disposed)
        {
            return;
        }

        _uiDispatcher.Invoke(() =>
        {
            if (_disposed)
            {
                return;
            }

            ApplyCurrentPlayingTrack(track);
        });
    }

    private void OnTagsChanged()
    {
        if (Volatile.Read(ref _suppressTagsChangedRefreshCount) > 0)
        {
            return;
        }

        ScheduleDeferredRefresh();
    }

    private void OnLibrarySynced(LibrarySyncResult syncResult)
    {
        _ = syncResult;
        ScheduleDeferredRefresh();
    }

    private void OnLibraryTrackRemoved(Track removedTrack)
    {
        _ = removedTrack;
        ScheduleDeferredRefresh();
    }

    private void OnLibraryAlbumRemoved(Album removedAlbum)
    {
        _ = removedAlbum;
        ScheduleDeferredRefresh();
    }

    private void ScheduleDeferredRefresh()
    {
        if (_disposed || Interlocked.Exchange(ref _isDeferredRefreshScheduled, 1) != 0)
        {
            return;
        }

        _uiDispatcher.BeginInvoke(() =>
        {
            Interlocked.Exchange(ref _isDeferredRefreshScheduled, 0);
            if (_disposed)
            {
                return;
            }

            if (_isActiveView)
            {
                _isDirty = false;
                RefreshCore();
            }
            else
            {
                _isDirty = true;
            }
        });
    }

    private void OnAudioTrackChanged(Track? track)
    {
        if (_disposed)
        {
            return;
        }

        _uiDispatcher.BeginInvoke(() =>
        {
            if (_disposed)
            {
                return;
            }

            ApplyCurrentPlayingTrack(track);
        });
    }

    private void ApplyCurrentPlayingTrack(Track? track)
    {
        CurrentPlayingTrack = track;

        if (!_isPinnedToSelectedTrack || _targetTrack == null)
        {
            _isPinnedToSelectedTrack = false;
            TargetTrack = track;
        }
        else if (IsSameTrack(_targetTrack, track))
        {
            _isPinnedToSelectedTrack = false;
            NotifyTargetModeProperties();
        }

        if (_isActiveView)
        {
            _isDirty = false;
            RefreshCore();
        }
        else
        {
            _isDirty = true;
        }
    }

    private void RefreshCore()
    {
        // 1. 対象曲のタグ一覧と所属アルバム曲数を更新
        IReadOnlyList<string> targetTags;
        if (_targetTrack != null)
        {
            targetTags = _tagsService.GetTagsForTrack(_targetTrack.Id);
            _targetTrack.ReplaceTags(targetTags.Select(TagName.From));
        }
        else
        {
            targetTags = Array.Empty<string>();
        }

        TargetTrackTags.Clear();
        foreach (string tag in targetTags)
        {
            TargetTrackTags.Add(tag);
        }

        OnPropertyChanged(nameof(HasTargetTrackTags));

        Album? resolvedAlbum = _targetTrack != null ? ResolveAlbumForTrack(_targetTrack) : null;
        TargetAlbumTrackCount = resolvedAlbum?.Tracks.Count ?? (_targetTrack != null ? 1 : 0);

        // 2. タグクラウドを更新（存在しなくなった選択中タグは自動解除）
        List<Track> libraryTracks = GetLibraryTracksSnapshot();
        IReadOnlyList<TagSummary> summaries = _tagsService.GetTagCloud(
            libraryTracks.Count > 0 ? libraryTracks : null);

        var availableTagSet = new HashSet<string>(
            summaries.Select(s => s.TagName),
            StringComparer.Ordinal);

        for (int i = SelectedTags.Count - 1; i >= 0; i--)
        {
            if (!availableTagSet.Contains(SelectedTags[i]))
            {
                SelectedTags.RemoveAt(i);
            }
        }

        TagCloudItems.Clear();
        foreach (TagSummary summary in summaries)
        {
            bool isSelected = FindSelectedTagIndex(summary.TagName) >= 0;
            TagCloudItems.Add(new TagCloudItemViewModel(summary, isSelected));
        }

        OnPropertyChanged(nameof(HasAnyTags));
        OnPropertyChanged(nameof(HasSelectedTags));

        // 3. オートコンプリート候補・スマートミックス一致曲数を更新
        UpdateAutocompleteSuggestions();
        UpdateSmartMixPreview();
        NotifyTargetModeProperties();
    }

    private void UpdateAutocompleteSuggestions()
    {
        IReadOnlyList<string> suggestions = _tagsService.GetAutocompleteSuggestions(
            _tagInputText,
            excludeTags: _editScope == TagEditScope.Track ? TargetTrackTags : null);

        AutocompleteSuggestions.Clear();
        foreach (string suggestion in suggestions)
        {
            AutocompleteSuggestions.Add(suggestion);
        }

        OnPropertyChanged(nameof(HasAutocompleteSuggestions));
    }

    private void UpdateSmartMixPreview()
    {
        if (SelectedTags.Count == 0)
        {
            MatchedTrackCount = 0;
        }
        else
        {
            List<Track> libraryTracks = GetLibraryTracksSnapshot();
            IReadOnlyList<Track> matched = _tagsService.FilterTracks(libraryTracks, SelectedTags, _matchMode);
            MatchedTrackCount = matched.Count;
        }

        OnPropertyChanged(nameof(PreviewSmartMixName));
        OnPropertyChanged(nameof(MatchedTrackCountDisplay));
        OnPropertyChanged(nameof(CanGenerateSmartMix));
        OnPropertyChanged(nameof(CanSaveSmartMixAsPlaylist));
        _clearSelectedTagsCommand.RaiseCanExecuteChanged();
        _generateSmartMixCommand.RaiseCanExecuteChanged();
        _saveSmartMixAsPlaylistCommand.RaiseCanExecuteChanged();
        CommandManager.InvalidateRequerySuggested();
    }

    private IReadOnlyList<Track> ResolveEditTargetTracks()
    {
        if (_targetTrack == null || _targetTrack.Id.Value == Guid.Empty)
        {
            return Array.Empty<Track>();
        }

        if (_editScope == TagEditScope.Album)
        {
            Album? album = ResolveAlbumForTrack(_targetTrack);
            if (album != null)
            {
                var albumTracks = new List<Track>();
                var seen = new HashSet<TrackId>();
                foreach (Track track in album.Tracks)
                {
                    if (track != null && track.Id.Value != Guid.Empty && seen.Add(track.Id))
                    {
                        albumTracks.Add(track);
                    }
                }

                if (albumTracks.Count > 0)
                {
                    return albumTracks;
                }
            }
        }

        return [_targetTrack];
    }

    private List<Track> GetLibraryTracksSnapshot()
    {
        var tracks = new List<Track>();
        var seen = new HashSet<TrackId>();

        if (_libraryViewModel != null)
        {
            foreach (Track track in _libraryViewModel.Tracks)
            {
                if (track != null && track.Id.Value != Guid.Empty && seen.Add(track.Id))
                {
                    tracks.Add(track);
                }
            }

            foreach (Album album in _libraryViewModel.Albums)
            {
                foreach (Track track in album.Tracks)
                {
                    if (track != null && track.Id.Value != Guid.Empty && seen.Add(track.Id))
                    {
                        tracks.Add(track);
                    }
                }
            }
        }

        if (_targetTrack != null && _targetTrack.Id.Value != Guid.Empty && seen.Add(_targetTrack.Id))
        {
            tracks.Add(_targetTrack);
        }

        if (_currentPlayingTrack != null && _currentPlayingTrack.Id.Value != Guid.Empty && seen.Add(_currentPlayingTrack.Id))
        {
            tracks.Add(_currentPlayingTrack);
        }

        return tracks;
    }

    private Album? ResolveAlbumForTrack(Track track)
    {
        if (_libraryViewModel == null || _libraryViewModel.Albums.Count == 0)
        {
            return null;
        }

        foreach (Album album in _libraryViewModel.Albums)
        {
            if (album.Tracks.Any(t => t.Id == track.Id))
            {
                return album;
            }
        }

        if (track.AlbumId.Value != Guid.Empty)
        {
            foreach (Album album in _libraryViewModel.Albums)
            {
                if (album.Id == track.AlbumId)
                {
                    return album;
                }
            }
        }

        return null;
    }

    private int FindSelectedTagIndex(string tagName)
    {
        for (int i = 0; i < SelectedTags.Count; i++)
        {
            if (string.Equals(SelectedTags[i], tagName, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private void NotifyTargetModeProperties()
    {
        OnPropertyChanged(nameof(IsShowingNonPlayingTrack));
        OnPropertyChanged(nameof(CanReturnToPlayingTrack));
        _returnToPlayingTrackCommand.RaiseCanExecuteChanged();
        _addTagCommand.RaiseCanExecuteChanged();
        _selectSuggestionCommand.RaiseCanExecuteChanged();
        _removeTagCommand.RaiseCanExecuteChanged();
        CommandManager.InvalidateRequerySuggested();
    }

    private static bool IsSameTrack(Track? a, Track? b)
    {
        if (ReferenceEquals(a, b))
        {
            return true;
        }

        if (a == null || b == null)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(a.FilePath) && !string.IsNullOrWhiteSpace(b.FilePath))
        {
            return string.Equals(a.FilePath, b.FilePath, StringComparison.OrdinalIgnoreCase);
        }

        return a.Id == b.Id;
    }

    /// <summary>
    /// イベント購読を解除してリソースを解放します
    /// </summary>
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _audioService.TrackChanged -= OnAudioTrackChanged;
            _tagsService.TagsChanged -= OnTagsChanged;
            if (_libraryViewModel != null)
            {
                _libraryViewModel.LibrarySynced -= OnLibrarySynced;
                _libraryViewModel.TrackRemoved -= OnLibraryTrackRemoved;
                _libraryViewModel.AlbumRemoved -= OnLibraryAlbumRemoved;
            }
        }
    }
}
