using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="PlayQueueSidePanel"/> のヘッダーおよび各行アクションボタンの UIA AutomationProperties.Name 露出を検証するテストクラス。
/// </summary>
[Trait("Category", "Integration")]
public sealed class PlayQueueSidePanelTests
{
    /// <summary>
    /// クリアボタンの AutomationProperties.Name がタブ切替（再生リスト⇔履歴）に追従し、
    /// 閉じるボタンおよびキュー／履歴行の削除ボタンにも期待する UIA 名が露出することを検証します。
    /// </summary>
    [Fact]
    public void PlayQueueSidePanel_主要操作ボタン_タブ切替に追従しAutomationPropertiesNameとUIA名が露出すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var converterResources = WpfStaTestHelper.EnsureAppConverterResources();
            var app = WpfStaTestHelper.EnsureApplication();
            var themeDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/DarkTheme.xaml");
            var commonStylesDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/CommonControlStyles.xaml");
            var iconsDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/Icons.xaml");

            app.Resources.MergedDictionaries.Add(themeDict);
            app.Resources.MergedDictionaries.Add(commonStylesDict);
            app.Resources.MergedDictionaries.Add(iconsDict);

            var sampleTrack = new Track(
                TrackId.New(),
                AudioPath.Create(@"C:\music\sample.flac"),
                "Sample Track",
                "Sample Artist",
                "Sample Album",
                TimeSpan.FromMinutes(3));

            var vm = new PlayQueueTestViewModel(sampleTrack);
            Window? hostWindow = null;

            try
            {
                var sut = new PlayQueueSidePanel
                {
                    DataContext = vm,
                    Visibility = Visibility.Visible,
                    IsHitTestVisible = true
                };

                hostWindow = new Window
                {
                    Width = 400,
                    Height = 600,
                    ShowInTaskbar = false,
                    WindowStyle = WindowStyle.None,
                    AllowsTransparency = true,
                    Opacity = 0,
                    Content = sut
                };

                // Act 1: 再生リストタブ表示
                hostWindow.Show();
                hostWindow.UpdateLayout();
                WpfStaTestHelper.FlushDispatcher();

                var clearButton = Assert.IsType<Button>(sut.FindName("ClearQueueOrHistoryButton"));
                Assert.Equal("再生キューをすべてクリア", AutomationProperties.GetName(clearButton));
                Assert.Equal("再生キューをすべてクリア", new ButtonAutomationPeer(clearButton).GetName());

                var allButtonsTab0 = new List<Button>();
                CollectVisualChildren(sut, allButtonsTab0);

                var closeButton = Assert.Single(allButtonsTab0, b => string.Equals(AutomationProperties.GetName(b), "再生キューを閉じる", StringComparison.Ordinal));
                Assert.Equal("再生キューを閉じる", new ButtonAutomationPeer(closeButton).GetName());

                var removeFromQueueButton = Assert.Single(allButtonsTab0, b => string.Equals(AutomationProperties.GetName(b), "キューから削除", StringComparison.Ordinal));
                Assert.Equal("キューから削除", new ButtonAutomationPeer(removeFromQueueButton).GetName());

                // Act 2: 履歴タブへ切替
                vm.SelectedQueueTabIndex = 1;
                hostWindow.UpdateLayout();
                WpfStaTestHelper.FlushDispatcher();

                // Assert 2: 履歴削除ボタンにも UIA 名が露出すること
                var allButtonsTab1 = new List<Button>();
                CollectVisualChildren(sut, allButtonsTab1);

                var removeFromHistoryButton = Assert.Single(allButtonsTab1, b => string.Equals(AutomationProperties.GetName(b), "履歴から削除", StringComparison.Ordinal));
                Assert.Equal("履歴から削除", new ButtonAutomationPeer(removeFromHistoryButton).GetName());
            }
            finally
            {
                hostWindow?.Close();
                app.Resources.MergedDictionaries.Remove(iconsDict);
                app.Resources.MergedDictionaries.Remove(commonStylesDict);
                app.Resources.MergedDictionaries.Remove(themeDict);
            }
        });
    }

    /// <summary>
    /// タブインデックスに応じてクリアボタンの UIA 名が「再生キューをすべてクリア」／「再生履歴をすべてクリア」へ切り替わることを検証します。
    /// </summary>
    [Theory]
    [InlineData(0, "再生キューをすべてクリア")]
    [InlineData(1, "再生履歴をすべてクリア")]
    public void ResolveClearButtonAutomationName_タブインデックス指定時_対応するUIA名を返すこと(int tabIndex, string expectedName)
    {
        // Act
        string actual = PlayQueueSidePanel.ResolveClearButtonAutomationName(tabIndex);

        // Assert
        Assert.Equal(expectedName, actual);
    }

    private static void CollectVisualChildren<T>(DependencyObject root, List<T> results)
        where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed)
            {
                results.Add(typed);
            }

            CollectVisualChildren(child, results);
        }
    }

    private sealed class PlayQueueTestViewModel : INotifyPropertyChanged
    {
        private int _selectedQueueTabIndex;

        public PlayQueueTestViewModel(Track track)
        {
            var item = new TrackItemViewModel(track);
            PlayQueue = [track];
            UserQueue = [track];
            UserQueueItems = [item];
            AlbumQueueItems = [];
            PlayHistory = [track];
            PlayHistoryItems = [item];
            NoOpCommand = new RelayCommand(_ => { });
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public int SelectedQueueTabIndex
        {
            get => _selectedQueueTabIndex;
            set
            {
                if (_selectedQueueTabIndex != value)
                {
                    _selectedQueueTabIndex = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedQueueTabIndex)));
                }
            }
        }

        public ObservableCollection<Track> PlayQueue { get; }

        public ObservableCollection<Track> UserQueue { get; }

        public ObservableCollection<TrackItemViewModel> UserQueueItems { get; }

        public ObservableCollection<TrackItemViewModel> AlbumQueueItems { get; }

        public ObservableCollection<Track> PlayHistory { get; }

        public ObservableCollection<TrackItemViewModel> PlayHistoryItems { get; }

        public bool HasUserQueue => UserQueue.Count > 0;

        public bool HasAlbumQueue => AlbumQueueItems.Count > 0;

        public int TotalPlayQueueCount => PlayQueue.Count;

        public int RemainingAlbumQueueCount => AlbumQueueItems.Count;

        public string AlbumQueueTitle => "Test Album";

        public ICommand NoOpCommand { get; }

        public ICommand ClearCurrentTabCommand => NoOpCommand;

        public ICommand ClosePlayQueuePanelCommand => NoOpCommand;

        public ICommand SelectQueueTabCommand => NoOpCommand;

        public ICommand ClearUserQueueCommand => NoOpCommand;

        public ICommand PlayFromQueueCommand => NoOpCommand;

        public ICommand PlayNextCommand => NoOpCommand;

        public ICommand RemoveFromQueueCommand => NoOpCommand;

        public ICommand ToggleFavoriteCommand => NoOpCommand;

        public ICommand ShowTrackPropertiesCommand => NoOpCommand;

        public ICommand OpenFileLocationCommand => NoOpCommand;

        public ICommand PlayFromHistoryCommand => NoOpCommand;

        public ICommand EnqueueTrackCommand => NoOpCommand;

        public ICommand RemoveFromHistoryCommand => NoOpCommand;
    }
}
