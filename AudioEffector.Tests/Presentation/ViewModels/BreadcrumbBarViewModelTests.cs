using System;
using System.Collections.Generic;
using System.Linq;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Presentation.ViewModels;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// BreadcrumbBarViewModel の各 ViewType 追従・親階層戻り操作・兄弟ドロップダウン切替・破棄挙動を検証する単体テスト
/// </summary>
[Trait("Category", "Unit")]
public sealed class BreadcrumbBarViewModelTests
{
    /// <summary>
    /// ライブラリ配下の各基本画面へ切り替えた際に期待通りの 2 階層パンくずが生成され親クリックでアルバム一覧へ戻れることを検証します
    /// </summary>
    [Theory]
    [InlineData(ViewType.AllSongs, "すべての曲", true)]
    [InlineData(ViewType.Albums, "アルバム", false)]
    [InlineData(ViewType.Playlists, "プレイリスト", true)]
    [InlineData(ViewType.Favorites, "お気に入り", true)]
    [InlineData(ViewType.Recent, "最近再生した曲", true)]
    [InlineData(ViewType.ListeningStats, "リスニング統計", true)]
    public void Refresh_ライブラリ配下の基本ビュー切替時_正しいパンくず構成と親遷移コマンドを生成すること(
        ViewType viewType,
        string expectedLeafLabel,
        bool expectedRootCanNavigate)
    {
        // Arrange
        var context = new FakeBreadcrumbContext { CurrentViewType = viewType };
        using var sut = new BreadcrumbBarViewModel(context);

        // Act
        var labels = sut.Items.Select(i => i.Label).ToArray();

        // Assert
        Assert.Equal(new[] { "ライブラリ", expectedLeafLabel }, labels);
        Assert.False(sut.Items[0].IsCurrent);
        Assert.True(sut.Items[0].ShowSeparator);
        Assert.Equal(expectedRootCanNavigate, sut.Items[0].CanNavigate);
        Assert.True(sut.Items[1].IsCurrent);
        Assert.False(sut.Items[1].ShowSeparator);
        Assert.False(sut.Items[1].HasSiblings);

        if (expectedRootCanNavigate)
        {
            sut.Items[0].NavigateCommand!.Execute(null);
            Assert.Equal(ViewType.Albums, context.LastSwitchedViewType);
        }
    }

    /// <summary>
    /// アルバム詳細画面で親階層クリックによるアルバム一覧戻りおよび末尾兄弟ドロップダウンからの別アルバム直接切替が機能することを検証します
    /// </summary>
    [Fact]
    public void AlbumDetail_親クリックと兄弟ドロップダウン選択時_一覧戻りと別アルバム直接切替ができること()
    {
        // Arrange
        var albumA = new Album("Album Alpha", "Artist A");
        var albumB = new Album("Album Beta", "Artist B");
        var context = new FakeBreadcrumbContext
        {
            CurrentViewType = ViewType.AlbumDetail,
            CurrentAlbum = albumA,
            Albums = [albumA, albumB]
        };
        using var sut = new BreadcrumbBarViewModel(context);

        // Assert: 初期構成
        Assert.Equal(new[] { "ライブラリ", "アルバム", "Album Alpha" }, sut.Items.Select(i => i.Label).ToArray());
        Assert.True(sut.Items[1].CanNavigate);
        Assert.True(sut.Items[2].IsCurrent);
        Assert.True(sut.Items[2].HasSiblings);

        // Act 1: 親階層「アルバム」クリック
        sut.Items[1].NavigateCommand!.Execute(null);

        // Assert 1
        Assert.Equal(ViewType.Albums, context.LastSwitchedViewType);

        // Act 2: 末尾ドロップダウンを開いて別アルバムを選択
        sut.Items[2].ToggleDropDownCommand.Execute(null);
        Assert.True(sut.Items[2].IsDropDownOpen);
        var siblings = sut.Items[2].SiblingItems;
        Assert.Equal(2, siblings.Count);
        Assert.True(siblings[0].IsSelected);
        Assert.False(siblings[1].IsSelected);
        Assert.Equal("Artist B", siblings[1].SubLabel);

        siblings[1].SelectCommand.Execute(null);

        // Assert 2: 兄弟切替が実行されドロップダウンが閉じる
        Assert.Same(albumB, context.LastNavigatedAlbum);
        Assert.False(sut.Items[2].IsDropDownOpen);
    }

    /// <summary>
    /// プレイリスト内楽曲画面で親階層クリックによる一覧戻りと兄弟ドロップダウンによる別プレイリスト直接切替が機能することを検証します
    /// </summary>
    [Fact]
    public void PlaylistTracks_親クリックと兄弟ドロップダウン選択時_プレイリスト一覧戻りと直接切替ができること()
    {
        // Arrange
        var pl1 = new UserPlaylist(PlaylistId.New(), "Morning Mix");
        var pl2 = new UserPlaylist(PlaylistId.New(), "Night Chill");
        var context = new FakeBreadcrumbContext
        {
            CurrentViewType = ViewType.PlaylistTracks,
            SelectedPlaylist = pl1,
            CurrentPlaylistName = pl1.Name,
            UserPlaylists = [pl1, pl2]
        };
        using var sut = new BreadcrumbBarViewModel(context);

        // Assert: 初期構成
        Assert.Equal(new[] { "ライブラリ", "プレイリスト", "Morning Mix" }, sut.Items.Select(i => i.Label).ToArray());
        Assert.True(sut.Items[2].HasSiblings);

        // Act 1: 親「プレイリスト」クリック
        sut.Items[1].NavigateCommand!.Execute(null);
        Assert.True(context.ShowPlaylistSelectorCalled);

        // Act 2: 兄弟ドロップダウンで別プレイリストへ切替
        sut.Items[2].ToggleDropDownCommand.Execute(null);
        sut.Items[2].SiblingItems[1].SelectCommand.Execute(null);

        // Assert 2
        Assert.Same(pl2, context.LastSelectedPlaylist);
    }

    /// <summary>
    /// 2ペインプレイリスト画面（ViewType.Playlists）でプレイリスト選択中時は 3 階層パンくずと兄弟ドロップダウン切替が機能することを検証します（#736）。
    /// </summary>
    [Fact]
    public void Playlists_プレイリスト選択中時_3階層パンくずと兄弟ドロップダウン切替ができること()
    {
        // Arrange
        var pl1 = new UserPlaylist(PlaylistId.New(), "Morning Mix");
        var pl2 = new UserPlaylist(PlaylistId.New(), "Night Chill");
        var context = new FakeBreadcrumbContext
        {
            CurrentViewType = ViewType.Playlists,
            SelectedPlaylist = pl1,
            CurrentPlaylistName = pl1.Name,
            UserPlaylists = [pl1, pl2]
        };
        using var sut = new BreadcrumbBarViewModel(context);

        // Assert: 3 階層構成
        Assert.Equal(new[] { "ライブラリ", "プレイリスト", "Morning Mix" }, sut.Items.Select(i => i.Label).ToArray());
        Assert.True(sut.Items[2].HasSiblings);

        // Act: 兄弟ドロップダウンから切替
        sut.Items[2].ToggleDropDownCommand.Execute(null);
        sut.Items[2].SiblingItems[1].SelectCommand.Execute(null);

        // Assert
        Assert.Same(pl2, context.LastSelectedPlaylist);
    }

    /// <summary>
    /// アーティスト画面で未選択時は 2 階層、ドリルダウン時は 3 階層となり親クリック解除および兄弟切替が機能することを検証します
    /// </summary>
    [Fact]
    public void Artists_未選択と選択中の遷移時_ドリルダウン表示と親解除および兄弟切替ができること()
    {
        // Arrange
        var artist1 = CreateArtistGroup("Aimer");
        var artist2 = CreateArtistGroup("YOASOBI");
        var context = new FakeBreadcrumbContext
        {
            CurrentViewType = ViewType.Artists,
            Artists = [artist1, artist2]
        };
        using var sut = new BreadcrumbBarViewModel(context);

        // Assert: 未選択時は 2 階層
        Assert.Equal(new[] { "ライブラリ", "アーティスト" }, sut.Items.Select(i => i.Label).ToArray());

        // Act 1: アーティスト選択を通知
        context.SelectedArtist = artist1;
        context.NotifyStateChanged();

        // Assert 1: 3 階層＋兄弟あり
        Assert.Equal(new[] { "ライブラリ", "アーティスト", "Aimer" }, sut.Items.Select(i => i.Label).ToArray());
        Assert.True(sut.Items[2].HasSiblings);

        // Act 2: 兄弟ドロップダウンから別アーティストへ切替
        sut.Items[2].ToggleDropDownCommand.Execute(null);
        sut.Items[2].SiblingItems[1].SelectCommand.Execute(null);
        Assert.Same(artist2, context.LastSelectedArtist);

        // Act 3: 親「アーティスト」クリックで選択解除
        sut.Items[1].NavigateCommand!.Execute(null);
        Assert.Null(context.LastSelectedArtist);
        Assert.True(context.SelectArtistCalled);
    }

    /// <summary>
    /// フォルダ画面で多階層パスが各セグメントに分解され親フォルダクリックで対応パスへ直接移動できることを検証します
    /// </summary>
    [Fact]
    public void Folders_多階層パス設定時_各階層セグメントが生成され親クリックで直接移動できること()
    {
        // Arrange
        var context = new FakeBreadcrumbContext
        {
            CurrentViewType = ViewType.Folders,
            CurrentFolderPath = @"C:\Users\Music\Anime\OST"
        };
        using var sut = new BreadcrumbBarViewModel(context);

        // Assert
        Assert.Equal(new[] { "フォルダ", @"C:\", "Users", "Music", "Anime", "OST" }, sut.Items.Select(i => i.Label).ToArray());
        Assert.False(sut.Items[0].CanNavigate);
        Assert.True(sut.Items[1].CanNavigate);
        Assert.True(sut.Items[3].CanNavigate);
        Assert.True(sut.Items[5].IsCurrent);
        Assert.False(sut.Items[5].CanNavigate);

        // Act: 「Music」クリック
        sut.Items[3].NavigateCommand!.Execute(null);

        // Assert
        Assert.Equal(@"C:\Users\Music", context.LastNavigatedFolderPath);
    }

    /// <summary>
    /// フォルダ画面でパス未設定時にルート 1 階層のみ表示されることを検証します
    /// </summary>
    [Fact]
    public void Folders_パス未設定時_ルート単一階層が表示されること()
    {
        // Arrange
        var context = new FakeBreadcrumbContext
        {
            CurrentViewType = ViewType.Folders,
            CurrentFolderPath = string.Empty
        };
        using var sut = new BreadcrumbBarViewModel(context);

        // Act & Assert
        Assert.Single(sut.Items);
        Assert.Equal("フォルダ", sut.Items[0].Label);
        Assert.True(sut.Items[0].IsCurrent);
    }

    /// <summary>
    /// 機器転送画面で MTP デバイスの多階層パス分解・親フォルダ移動・デバイスルート戻り・複数デバイス切替が機能することを検証します
    /// </summary>
    [Fact]
    public void DeviceSync_MTP多階層と複数デバイス接続時_親フォルダ移動とデバイス切替ができること()
    {
        // Arrange
        var walkman = new MainViewModel.DeviceViewModel
        {
            Name = "WALKMAN NW-A306",
            DeviceKey = "mtp-walkman",
            Type = MainViewModel.DeviceType.MTP,
            RootPath = @"\"
        };
        var usbDrive = new MainViewModel.DeviceViewModel
        {
            Name = "USB Audio (E:\\)",
            DeviceKey = "usb-e",
            Type = MainViewModel.DeviceType.FileSystem,
            RootPath = @"E:\"
        };
        var context = new FakeBreadcrumbContext
        {
            CurrentViewType = ViewType.DeviceSync,
            SelectedDevice = walkman,
            ConnectedDevices = [walkman, usbDrive],
            CurrentDevicePath = @"\Internal shared storage\Music\HiRes"
        };
        using var sut = new BreadcrumbBarViewModel(context);

        // Assert
        Assert.Equal(
            new[] { "機器転送", "WALKMAN NW-A306", "Internal shared storage", "Music", "HiRes" },
            sut.Items.Select(i => i.Label).ToArray());
        Assert.True(sut.Items[1].CanNavigate);
        Assert.True(sut.Items[1].HasSiblings);

        // Act 1: 親フォルダ「Music」クリック
        sut.Items[3].NavigateCommand!.Execute(null);
        Assert.Equal(@"\Internal shared storage\Music", context.LastNavigatedDevicePath);

        // Act 2: デバイス名クリックでデバイスルートへ戻る
        sut.Items[1].NavigateCommand!.Execute(null);
        Assert.Equal(@"\", context.LastNavigatedDevicePath);

        // Act 3: デバイス兄弟ドロップダウンから USB デバイスへ切替
        sut.Items[1].ToggleDropDownCommand.Execute(null);
        sut.Items[1].SiblingItems[1].SelectCommand.Execute(null);
        Assert.Same(usbDrive, context.LastSelectedDevice);
    }

    /// <summary>
    /// イコライザー画面で選択中プリセットが表示され兄弟ドロップダウンから別プリセットへ直接切り替えられることを検証します
    /// </summary>
    [Fact]
    public void Equalizer_プリセット表示と兄弟ドロップダウン選択時_プリセット直接切替ができること()
    {
        // Arrange
        var flat = EqualizerPreset.CreateFlat("Flat");
        var bass = EqualizerPreset.CreateFlat("Bass Boost");
        var context = new FakeBreadcrumbContext
        {
            CurrentViewType = ViewType.Equalizer,
            SelectedEqualizerPreset = flat,
            EqualizerPresets = [flat, bass]
        };
        using var sut = new BreadcrumbBarViewModel(context);

        // Assert
        Assert.Equal(new[] { "ツール", "イコライザー", "Flat" }, sut.Items.Select(i => i.Label).ToArray());
        Assert.True(sut.Items[2].HasSiblings);

        // Act
        sut.Items[2].ToggleDropDownCommand.Execute(null);
        sut.Items[2].SiblingItems[1].SelectCommand.Execute(null);

        // Assert
        Assert.Same(bass, context.LastSelectedEqualizerPreset);
    }

    /// <summary>
    /// イコライザー画面で未保存編集状態（IsEqualizerUnsavedCustom）になった場合、パンくず末尾が「カスタム」になることを検証します（#1202）
    /// </summary>
    [Fact]
    public void Equalizer_未保存編集状態の場合_パンくず末尾がカスタムになること()
    {
        // Arrange
        var custom = EqualizerPreset.Create10Band("ST_Custom_EQ", [0, 0, 0, 0, 0, 0, 0, 0, 0, 0], isCustom: true);
        var context = new FakeBreadcrumbContext
        {
            CurrentViewType = ViewType.Equalizer,
            SelectedEqualizerPreset = custom,
            IsEqualizerCustom = true,
            IsEqualizerUnsavedCustom = true,
            EqualizerPresets = [custom]
        };
        using var sut = new BreadcrumbBarViewModel(context);

        // Assert
        Assert.Equal(new[] { "ツール", "イコライザー", "カスタム" }, sut.Items.Select(i => i.Label).ToArray());

        // 未保存編集状態のドロップダウンでは元プリセットが選択ハイライトにならず、再選択できること
        sut.Items[^1].IsDropDownOpen = true;
        var unsavedSibling = Assert.Single(sut.Items[^1].SiblingItems);
        Assert.False(unsavedSibling.IsSelected);
        unsavedSibling.SelectCommand.Execute(null);
        Assert.Same(custom, context.LastSelectedEqualizerPreset);

        // Act: 未保存編集が解消（保存済み状態へ復帰）
        context.IsEqualizerUnsavedCustom = false;
        context.NotifyStateChanged();

        // Assert
        Assert.Equal(new[] { "ツール", "イコライザー", "ST_Custom_EQ" }, sut.Items.Select(i => i.Label).ToArray());
        sut.Items[^1].IsDropDownOpen = true;
        Assert.True(Assert.Single(sut.Items[^1].SiblingItems).IsSelected);
    }

    /// <summary>
    /// 表示フラグの変更通知に連動して IsVisible が切り替わることを検証します
    /// </summary>
    [Fact]
    public void IsVisible_コンテキストの表示切替通知時_追従して更新されること()
    {
        // Arrange
        var context = new FakeBreadcrumbContext { IsBreadcrumbVisible = true };
        using var sut = new BreadcrumbBarViewModel(context);
        Assert.True(sut.IsVisible);

        // Act
        context.IsBreadcrumbVisible = false;
        context.NotifyStateChanged();

        // Assert
        Assert.False(sut.IsVisible);
    }

    /// <summary>
    /// Dispose 呼び出し後は状態変化イベントに反応せずメモリリークを防止できることを検証します
    /// </summary>
    [Fact]
    public void Dispose_破棄後にコンテキスト状態変化通知時_パンくずが更新されないこと()
    {
        // Arrange
        var context = new FakeBreadcrumbContext { CurrentViewType = ViewType.Albums };
        var sut = new BreadcrumbBarViewModel(context);
        Assert.Equal(new[] { "ライブラリ", "アルバム" }, sut.Items.Select(i => i.Label).ToArray());

        // Act
        sut.Dispose();
        context.CurrentViewType = ViewType.AllSongs;
        context.NotifyStateChanged();

        // Assert
        Assert.Equal(new[] { "ライブラリ", "アルバム" }, sut.Items.Select(i => i.Label).ToArray());
    }

    /// <summary>
    /// SiblingItems の getter 参照のみでは遅延ファクトリが実行されず、ドロップダウン展開時（または EnsureSiblingsLoaded 時）に初回のみ生成・通知されることを検証します
    /// </summary>
    [Fact]
    public void BreadcrumbItemViewModel_SiblingItems参照のみでは遅延ファクトリが実行されず_ドロップダウン展開時に初回のみ生成通知されること()
    {
        // Arrange
        int factoryCallCount = 0;
        var notifiedProperties = new List<string?>();
        int siblingCountAtDropDownOpenNotification = -1;
        var sut = new BreadcrumbItemViewModel(
            label: "Album Alpha",
            isCurrent: true,
            hasSiblings: true,
            siblingsFactory: () =>
            {
                factoryCallCount++;
                return [new BreadcrumbSiblingItemViewModel("Album Alpha", () => { }, isSelected: true)];
            });
        sut.PropertyChanged += (_, e) =>
        {
            notifiedProperties.Add(e.PropertyName);
            if (e.PropertyName == nameof(BreadcrumbItemViewModel.IsDropDownOpen) && sut.IsDropDownOpen && siblingCountAtDropDownOpenNotification < 0)
            {
                siblingCountAtDropDownOpenNotification = sut.SiblingItems.Count;
            }
        };

        // Act 1: 展開前に SiblingItems を参照（WPF バインディング評価相当）
        var beforeOpen = sut.SiblingItems;

        // Assert 1: ファクトリ未実行・空一覧返却
        Assert.Equal(0, factoryCallCount);
        Assert.Empty(beforeOpen);

        // Act 2: ドロップダウン展開で遅延生成発火
        sut.IsDropDownOpen = true;
        var afterFirstOpen = sut.SiblingItems;

        // Act 3: 閉じて再展開してもキャッシュを再利用
        sut.IsDropDownOpen = false;
        sut.IsDropDownOpen = true;
        var afterSecondOpen = sut.SiblingItems;

        // Assert 2: IsDropDownOpen 通知時点で既に SiblingItems がロード済みであり、ファクトリは初回 1 回のみ実行されること
        Assert.Equal(1, siblingCountAtDropDownOpenNotification);
        Assert.Equal(1, factoryCallCount);
        Assert.Single(afterFirstOpen);
        Assert.Same(afterFirstOpen, afterSecondOpen);
        Assert.Contains(nameof(BreadcrumbItemViewModel.SiblingItems), notifiedProperties);
    }

    /// <summary>
    /// BreadcrumbItemViewModel.ToString がクラス名ではなく表示ラベル（空／空白入力時はフォールバック）を返すことを検証します
    /// </summary>
    [Theory]
    [InlineData("ライブラリ", "ライブラリ")]
    [InlineData("すべての曲", "すべての曲")]
    [InlineData("   ", "(名称未設定)")]
    [InlineData("", "(名称未設定)")]
    public void BreadcrumbItemViewModel_ToString_表示ラベルを返すこと(string label, string expected)
    {
        // Arrange
        var sut = new BreadcrumbItemViewModel(label);

        // Act
        var actual = sut.ToString();

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// BreadcrumbSiblingItemViewModel.ToString がクラス名ではなく表示ラベル（空／空白入力時はフォールバック）を返すことを検証します
    /// </summary>
    [Theory]
    [InlineData("Album Alpha", "Album Alpha")]
    [InlineData("   ", "(名称未設定)")]
    [InlineData("", "(名称未設定)")]
    public void BreadcrumbSiblingItemViewModel_ToString_表示ラベルを返すこと(string label, string expected)
    {
        // Arrange
        var sut = new BreadcrumbSiblingItemViewModel(label, () => { });

        // Act
        var actual = sut.ToString();

        // Assert
        Assert.Equal(expected, actual);
    }

    private static ArtistGroup CreateArtistGroup(string artistName)
    {
        var track = new Track { Title = "Track 1", Artist = artistName, Album = "Album 1" };
        var album = new Album("Album 1", artistName);
        album.AddTrack(track);
        return new ArtistGroup(artistName, [new AlbumItemViewModel(album)], [new TrackItemViewModel(track)]);
    }

    private sealed class FakeBreadcrumbContext : IBreadcrumbContext
    {
        public ViewType CurrentViewType { get; set; } = ViewType.Albums;
        public bool IsBreadcrumbVisible { get; set; } = true;
        public Album? CurrentAlbum { get; set; }
        public IReadOnlyList<Album> Albums { get; set; } = Array.Empty<Album>();
        public UserPlaylist? SelectedPlaylist { get; set; }
        public string CurrentPlaylistName { get; set; } = string.Empty;
        public IReadOnlyList<UserPlaylist> UserPlaylists { get; set; } = Array.Empty<UserPlaylist>();
        public ArtistGroup? SelectedArtist { get; set; }
        public IReadOnlyList<ArtistGroup> Artists { get; set; } = Array.Empty<ArtistGroup>();
        public string CurrentFolderPath { get; set; } = string.Empty;
        public MainViewModel.DeviceViewModel? SelectedDevice { get; set; }
        public IReadOnlyList<MainViewModel.DeviceViewModel> ConnectedDevices { get; set; } = Array.Empty<MainViewModel.DeviceViewModel>();
        public string CurrentDevicePath { get; set; } = string.Empty;
        public EqualizerPreset? SelectedEqualizerPreset { get; set; }
        public bool IsEqualizerCustom { get; set; }
        public bool IsEqualizerUnsavedCustom { get; set; }
        public IReadOnlyList<EqualizerPreset> EqualizerPresets { get; set; } = Array.Empty<EqualizerPreset>();

        public ViewType? LastSwitchedViewType { get; private set; }
        public Album? LastNavigatedAlbum { get; private set; }
        public UserPlaylist? LastSelectedPlaylist { get; private set; }
        public bool ShowPlaylistSelectorCalled { get; private set; }
        public ArtistGroup? LastSelectedArtist { get; private set; }
        public bool SelectArtistCalled { get; private set; }
        public string? LastNavigatedFolderPath { get; private set; }
        public MainViewModel.DeviceViewModel? LastSelectedDevice { get; private set; }
        public string? LastNavigatedDevicePath { get; private set; }
        public EqualizerPreset? LastSelectedEqualizerPreset { get; private set; }

        public event EventHandler? StateChanged;

        public void NotifyStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);

        public void SwitchView(ViewType viewType) => LastSwitchedViewType = viewType;

        public void NavigateToAlbumDetail(Album album) => LastNavigatedAlbum = album;

        public void SelectPlaylist(UserPlaylist playlist) => LastSelectedPlaylist = playlist;

        public void ShowPlaylistSelector() => ShowPlaylistSelectorCalled = true;

        public void SelectArtist(ArtistGroup? artist)
        {
            SelectArtistCalled = true;
            LastSelectedArtist = artist;
        }

        public void NavigateFolderPath(string path) => LastNavigatedFolderPath = path;

        public void SelectDevice(MainViewModel.DeviceViewModel device) => LastSelectedDevice = device;

        public void NavigateDevicePath(string path) => LastNavigatedDevicePath = path;

        public void SelectEqualizerPreset(EqualizerPreset preset) => LastSelectedEqualizerPreset = preset;
    }
}
