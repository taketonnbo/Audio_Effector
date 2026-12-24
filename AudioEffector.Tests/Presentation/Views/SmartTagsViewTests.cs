using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Diagnostics;
using AudioEffector.Tests.Presentation.Helpers;
using Moq;
using Xunit;
using Track = AudioEffector.Domain.Entities.Track;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="SmartTagsView"/> の実 WPF 描画・Dark/Light テーマ適用・XAML バインディングエラー 0 件・
/// コマンド活性の即時反映および軽量設計（Blur/DropShadow 不使用）を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class SmartTagsViewTests
{
    private sealed class DispatcherUiDispatcherStub : IUiDispatcher
    {
        private readonly System.Windows.Threading.Dispatcher _dispatcher;

        public DispatcherUiDispatcherStub(System.Windows.Threading.Dispatcher dispatcher)
        {
            _dispatcher = dispatcher;
        }

        public void Invoke(Action action)
        {
            if (_dispatcher.CheckAccess())
            {
                action();
            }
            else
            {
                _dispatcher.Invoke(action);
            }
        }

        public void BeginInvoke(Action action)
        {
            if (_dispatcher.CheckAccess())
            {
                action();
            }
            else
            {
                _dispatcher.BeginInvoke(action);
            }
        }
    }

    private sealed class InMemoryTagRepository : ITagRepository
    {
        private readonly Dictionary<TrackId, List<TagName>> _data = new();

        public System.Threading.Tasks.Task<IReadOnlyList<TagName>> GetTagsByTrackIdAsync(TrackId trackId, System.Threading.CancellationToken cancellationToken = default)
        {
            if (_data.TryGetValue(trackId, out List<TagName>? tags) && tags.Count > 0)
            {
                return System.Threading.Tasks.Task.FromResult<IReadOnlyList<TagName>>(tags.ToArray());
            }

            return System.Threading.Tasks.Task.FromResult<IReadOnlyList<TagName>>(Array.Empty<TagName>());
        }

        public System.Threading.Tasks.Task<IReadOnlyDictionary<TrackId, IReadOnlyList<TagName>>> GetAllTagAssignmentsAsync(System.Threading.CancellationToken cancellationToken = default)
        {
            var snapshot = _data.ToDictionary(
                kvp => kvp.Key,
                kvp => (IReadOnlyList<TagName>)kvp.Value.ToArray());
            return System.Threading.Tasks.Task.FromResult<IReadOnlyDictionary<TrackId, IReadOnlyList<TagName>>>(snapshot);
        }

        public System.Threading.Tasks.Task<bool> AddTagAsync(TrackId trackId, TagName tag, System.Threading.CancellationToken cancellationToken = default)
        {
            if (trackId.Value == Guid.Empty || tag.IsEmpty)
            {
                return System.Threading.Tasks.Task.FromResult(false);
            }

            TagName canonical = ResolveCanonical(tag);
            if (!_data.TryGetValue(trackId, out List<TagName>? tags))
            {
                tags = new List<TagName>();
                _data[trackId] = tags;
            }

            if (tags.Contains(canonical))
            {
                return System.Threading.Tasks.Task.FromResult(false);
            }

            tags.Add(canonical);
            return System.Threading.Tasks.Task.FromResult(true);
        }

        public System.Threading.Tasks.Task<int> AddTagToTracksAsync(IEnumerable<TrackId> trackIds, TagName tag, System.Threading.CancellationToken cancellationToken = default)
        {
            if (tag.IsEmpty)
            {
                return System.Threading.Tasks.Task.FromResult(0);
            }

            TagName canonical = ResolveCanonical(tag);
            int added = 0;
            foreach (TrackId id in trackIds.Where(x => x.Value != Guid.Empty).Distinct())
            {
                if (AddTagAsync(id, canonical, cancellationToken).GetAwaiter().GetResult())
                {
                    added++;
                }
            }

            return System.Threading.Tasks.Task.FromResult(added);
        }

        public System.Threading.Tasks.Task<bool> RemoveTagAsync(TrackId trackId, TagName tag, System.Threading.CancellationToken cancellationToken = default)
        {
            if (trackId.Value == Guid.Empty || tag.IsEmpty || !_data.TryGetValue(trackId, out List<TagName>? tags))
            {
                return System.Threading.Tasks.Task.FromResult(false);
            }

            bool removed = tags.Remove(tag);
            if (removed && tags.Count == 0)
            {
                _data.Remove(trackId);
            }

            return System.Threading.Tasks.Task.FromResult(removed);
        }

        public System.Threading.Tasks.Task<int> RemoveTagFromTracksAsync(IEnumerable<TrackId> trackIds, TagName tag, System.Threading.CancellationToken cancellationToken = default)
        {
            if (tag.IsEmpty)
            {
                return System.Threading.Tasks.Task.FromResult(0);
            }

            int removed = 0;
            foreach (TrackId id in trackIds.Where(x => x.Value != Guid.Empty).Distinct())
            {
                if (RemoveTagAsync(id, tag, cancellationToken).GetAwaiter().GetResult())
                {
                    removed++;
                }
            }

            return System.Threading.Tasks.Task.FromResult(removed);
        }

        private TagName ResolveCanonical(TagName tag)
        {
            foreach (List<TagName> tags in _data.Values)
            {
                foreach (TagName existing in tags)
                {
                    if (existing == tag)
                    {
                        return existing;
                    }
                }
            }

            return tag;
        }
    }

    private static void AttachThemeResources(ResourceDictionary target, string themeFileName)
    {
        var themeUri = new Uri($"pack://application:,,,/AudioEffector;component/Presentation/Themes/{themeFileName}", UriKind.Absolute);
        target.MergedDictionaries.Add(new ResourceDictionary { Source = themeUri });
    }

    private static Track CreateTrack(string title, string filePath)
    {
        return new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(filePath),
            title: title,
            artist: "Artist A",
            album: "Album A",
            duration: TimeSpan.FromSeconds(210),
            year: 2026,
            trackNumber: 1,
            bitrate: 1000,
            sampleRate: 48000,
            bitsPerSample: 24,
            format: "FLAC",
            genre: "Electronic",
            isFavorite: false,
            isLossless: true,
            isHiRes: true);
    }

    /// <summary>
    /// Dark / Light 両テーマ下で SmartTagsView を実 WPF ホストウィンドウへ描画した際、
    /// バインディングエラー 0 件かつタグ選択に応じて再生ボタン IsEnabled が即時遷移することを検証します。
    /// </summary>
    [Theory]
    [InlineData("DarkTheme.xaml")]
    [InlineData("LightTheme.xaml")]
    public void SmartTagsView_テーマ適用描画とタグ選択状態遷移_バインディングエラー0件かつ再生ボタン活性が即時反映されること(string themeFileName)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            Track track = CreateTrack("Midnight Song", @"C:\Music\midnight.flac");
            var audioService = new Mock<IAudioService>();
            audioService.SetupGet(a => a.CurrentTrack).Returns(track);

            var tagService = new SmartTagsApplicationService(new InMemoryTagRepository());
            tagService.AddTagToTracks([track.Id], "Chill");

            var dispatcherStub = new DispatcherUiDispatcherStub(System.Windows.Threading.Dispatcher.CurrentDispatcher);
            using var vm = new SmartTagsViewModel(tagService, audioService.Object, dispatcherStub);
            vm.IsActiveView = true;

            using var bindingListener = new BindingErrorTraceListener();
            var sut = new SmartTagsView { DataContext = vm };
            var host = new Window
            {
                Width = 420,
                Height = 460,
                Left = -20000,
                Top = -20000,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Content = sut,
            };
            AttachThemeResources(host.Resources, themeFileName);

            try
            {
                // Act: 初期描画（未選択時は再生ボタン非活性）
                host.Show();
                host.UpdateLayout();

                var generateButton = Assert.IsType<Button>(sut.FindName("GenerateSmartMixButton"));
                bool enabledBeforeSelect = generateButton.IsEnabled;

                // Act: タグを選択 -> 一致 1 曲となり即座に活性化
                vm.ToggleTagSelectionCommand.Execute("Chill");
                host.UpdateLayout();
                bool enabledAfterSelect = generateButton.IsEnabled;

                // Assert
                Assert.False(enabledBeforeSelect);
                Assert.True(enabledAfterSelect);
                Assert.Empty(bindingListener.Errors);
            }
            finally
            {
                host.Close();
            }
        });
    }

    /// <summary>
    /// SmartTagsView.xaml が軽量設計規約に従い、DropShadowEffect / BlurEffect を使用していないことを検証します。
    /// </summary>
    [Fact]
    public void SmartTagsViewXaml_軽量設計規約_DropShadowEffectおよびBlurEffectを含まないこと()
    {
        // Arrange
        string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        Assert.NotNull(repoRoot);
        string xamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "SmartTagsView.xaml");
        XDocument sut = XDocument.Load(xamlPath);

        // Act & Assert
        Assert.DoesNotContain(sut.Descendants(), el => el.Name.LocalName == "DropShadowEffect");
        Assert.DoesNotContain(sut.Descendants(), el => el.Name.LocalName == "BlurEffect");
    }

    /// <summary>
    /// AND/OR セグメントボタンが共通の SegmentToggleButtonStyle を参照し、
    /// 選択中ホバー時に背景を無条件上書きせず MultiDataTrigger でホバー視認性を制御していることを検証します。
    /// </summary>
    [Fact]
    public void SmartTagsViewXaml_ANDORセグメントボタン_選択中ホバーで視認性を損なう無条件背景上書きが存在しないこと()
    {
        // Arrange
        string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        Assert.NotNull(repoRoot);
        string xamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "SmartTagsView.xaml");
        string commonStylesPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Themes", "CommonControlStyles.xaml");
        XDocument sut = XDocument.Load(xamlPath);
        XDocument commonStyles = XDocument.Load(commonStylesPath);
        XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

        // Act
        XElement segmentStyle = System.Linq.Enumerable.Single(
            commonStyles.Descendants(),
            el => el.Name.LocalName == "Style" && string.Equals((string?)el.Attribute(xNs + "Key"), "SegmentToggleButtonStyle", StringComparison.Ordinal));
        bool hasUnconditionalHoverBackgroundInTemplate = System.Linq.Enumerable.Any(
            segmentStyle.Descendants(),
            el => el.Name.LocalName == "Trigger"
                && string.Equals((string?)el.Attribute("Property"), "IsMouseOver", StringComparison.Ordinal));
        int hoverMultiDataTriggerCount = System.Linq.Enumerable.Count(
            segmentStyle.Descendants(),
            el => el.Name.LocalName == "MultiDataTrigger"
                && el.ToString().Contains("IsMouseOver", StringComparison.Ordinal));

        XElement andButton = System.Linq.Enumerable.Single(
            sut.Descendants(),
            el => el.Name.LocalName == "Button" && string.Equals((string?)el.Attribute(xNs + "Name"), "MatchModeAndButton", StringComparison.Ordinal));
        XElement orButton = System.Linq.Enumerable.Single(
            sut.Descendants(),
            el => el.Name.LocalName == "Button" && string.Equals((string?)el.Attribute(xNs + "Name"), "MatchModeOrButton", StringComparison.Ordinal));

        // Assert
        Assert.False(hasUnconditionalHoverBackgroundInTemplate);
        Assert.Equal(2, hoverMultiDataTriggerCount);
        Assert.Equal("{DynamicResource SegmentToggleButtonStyle}", (string?)andButton.Attribute("Style"));
        Assert.Equal("{DynamicResource SegmentToggleButtonStyle}", (string?)orButton.Attribute("Style"));
        Assert.Equal("{Binding IsAndMatchMode}", (string?)andButton.Attribute("Tag"));
        Assert.Equal("{Binding IsOrMatchMode}", (string?)orButton.Attribute("Tag"));
    }

    /// <summary>
    /// Dark / Light 両テーマおよび通常幅／狭幅パネルで SmartTagsView を描画した際、
    /// 「スマートミックスを再生」と「プレイリスト保存」ボタンが横 2 列に重なりやはみ出しなく並置され、
    /// バインディングエラー 0 件かつタグ選択に応じて両ボタンの活性状態が即時遷移することを検証します。
    /// </summary>
    [Theory]
    [InlineData("DarkTheme.xaml", 420)]
    [InlineData("LightTheme.xaml", 420)]
    [InlineData("DarkTheme.xaml", 320)]
    [InlineData("LightTheme.xaml", 320)]
    public void SmartTagsView_テーマ適用および狭幅パネル描画_プレイリスト保存ボタン並置とバインディングエラー0件であること(string themeFileName, double panelWidth)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            Track track = CreateTrack("Midnight Song", @"C:\Music\midnight_save.flac");
            var audioService = new Mock<IAudioService>();
            audioService.SetupGet(a => a.CurrentTrack).Returns(track);

            var tagService = new SmartTagsApplicationService(new InMemoryTagRepository());
            tagService.AddTagToTracks([track.Id], "Chill");

            var dispatcherStub = new DispatcherUiDispatcherStub(System.Windows.Threading.Dispatcher.CurrentDispatcher);
            using var vm = new SmartTagsViewModel(tagService, audioService.Object, dispatcherStub);
            vm.IsActiveView = true;

            using var bindingListener = new BindingErrorTraceListener();
            var sut = new SmartTagsView { DataContext = vm };
            var host = new Window
            {
                Width = panelWidth,
                Height = 460,
                Left = -20000,
                Top = -20000,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Content = sut,
            };
            AttachThemeResources(host.Resources, themeFileName);

            try
            {
                // Act: 初期描画（未選択時は再生・保存の両ボタン非活性）
                host.Show();
                host.UpdateLayout();

                var generateButton = Assert.IsType<Button>(sut.FindName("GenerateSmartMixButton"));
                var saveButton = Assert.IsType<Button>(sut.FindName("SaveSmartMixAsPlaylistButton"));
                bool generateEnabledBefore = generateButton.IsEnabled;
                bool saveEnabledBefore = saveButton.IsEnabled;

                // Act: タグを選択 -> 一致 1 曲となり両方活性化
                vm.ToggleTagSelectionCommand.Execute("Chill");
                host.UpdateLayout();

                Point generatePos = generateButton.TranslatePoint(new Point(0, 0), sut);
                Point savePos = saveButton.TranslatePoint(new Point(0, 0), sut);

                // Assert
                Assert.False(generateEnabledBefore);
                Assert.False(saveEnabledBefore);
                Assert.True(generateButton.IsEnabled);
                Assert.True(saveButton.IsEnabled);
                Assert.Equal(
                    "スマートミックスをプレイリストとして保存",
                    System.Windows.Automation.AutomationProperties.GetName(saveButton));

                // 横 2 列に重なりなく並置され、パネル幅からはみ出さないこと
                Assert.True(Math.Abs(generatePos.Y - savePos.Y) < 1.0);
                Assert.True(savePos.X >= generatePos.X + generateButton.ActualWidth);
                Assert.True(generateButton.ActualWidth > 0);
                Assert.True(saveButton.ActualWidth > 0);
                Assert.True(savePos.X + saveButton.ActualWidth <= sut.ActualWidth + 1.0);
                Assert.Empty(bindingListener.Errors);
            }
            finally
            {
                host.Close();
            }
        });
    }

    private static string? FindRepositoryRoot(string startDir)
    {
        var dir = new DirectoryInfo(startDir);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AudioEffector.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        return null;
    }
}
