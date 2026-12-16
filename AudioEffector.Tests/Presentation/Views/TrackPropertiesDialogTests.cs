using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Diagnostics;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;
using Track = AudioEffector.Domain.Entities.Track;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="TrackPropertiesDialog"/> のメタデータ・音質詳細・ファイルサイズ表示フォーマット、
/// 未設定項目フォールバック、パスコピー・ファイルの場所を開く動作、およびダーク／ライト両テーマ描画整合を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class TrackPropertiesDialogTests
{
    /// <summary>
    /// ハイレゾ FLAC 楽曲の全メタデータ・音質詳細・ファイルサイズ・ファイルパスおよび Hi-Res バッジが
    /// 正しく表示され、バインディングエラーが発生しないことを検証します。
    /// </summary>
    [Fact]
    public void 表示内容_ハイレゾFLAC楽曲指定時_全メタデータと音質詳細とバッジが正しく表示されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var track = new Track
            {
                Title = "Instant Crush",
                Artist = "Daft Punk feat. Julian Casablancas",
                Album = "Random Access Memories",
                Genre = "Electronic",
                Year = 2013,
                TrackNumber = 5,
                Duration = TimeSpan.FromSeconds(337),
                Format = "FLAC",
                SampleRate = 96000,
                BitsPerSample = 24,
                Bitrate = 2850,
                IsLossless = true,
                IsHiRes = true,
                FilePath = @"C:\Music\Daft Punk\05 Instant Crush.flac"
            };

            var sut = new TrackPropertiesDialog(
                track,
                toastService: null,
                fileExistsChecker: _ => true,
                fileSizeResolver: _ => 52_428_800,
                clipboardWriter: null,
                fileLocationOpener: null);

            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);

            // Act
            rootContent.Measure(new Size(540, 800));
            rootContent.Arrange(new Rect(0, 0, 540, 800));
            rootContent.UpdateLayout();

            var headerTitle = Assert.IsType<TextBlock>(sut.FindName("HeaderTitleTextBlock"));
            var headerArtist = Assert.IsType<TextBlock>(sut.FindName("HeaderArtistTextBlock"));
            var qualityBadgeBorder = Assert.IsType<Border>(sut.FindName("QualityBadgeBorder"));
            var qualityBadgeText = Assert.IsType<TextBlock>(sut.FindName("QualityBadgeTextBlock"));
            var titleValue = Assert.IsType<TextBlock>(sut.FindName("TitleValueTextBlock"));
            var artistValue = Assert.IsType<TextBlock>(sut.FindName("ArtistValueTextBlock"));
            var albumValue = Assert.IsType<TextBlock>(sut.FindName("AlbumValueTextBlock"));
            var genreValue = Assert.IsType<TextBlock>(sut.FindName("GenreValueTextBlock"));
            var yearValue = Assert.IsType<TextBlock>(sut.FindName("YearValueTextBlock"));
            var trackNumberValue = Assert.IsType<TextBlock>(sut.FindName("TrackNumberValueTextBlock"));
            var durationValue = Assert.IsType<TextBlock>(sut.FindName("DurationValueTextBlock"));
            var formatValue = Assert.IsType<TextBlock>(sut.FindName("FormatValueTextBlock"));
            var qualityLabelValue = Assert.IsType<TextBlock>(sut.FindName("QualityLabelValueTextBlock"));
            var sampleRateValue = Assert.IsType<TextBlock>(sut.FindName("SampleRateValueTextBlock"));
            var bitsPerSampleValue = Assert.IsType<TextBlock>(sut.FindName("BitsPerSampleValueTextBlock"));
            var bitrateValue = Assert.IsType<TextBlock>(sut.FindName("BitrateValueTextBlock"));
            var fileSizeValue = Assert.IsType<TextBlock>(sut.FindName("FileSizeValueTextBlock"));
            var filePathBox = Assert.IsType<TextBox>(sut.FindName("FilePathTextBox"));
            var copyButton = Assert.IsType<Button>(sut.FindName("CopyPathButton"));
            var openButton = Assert.IsType<Button>(sut.FindName("OpenLocationButton"));

            // Assert
            Assert.Equal("楽曲のプロパティ", sut.Title);
            Assert.Equal("Instant Crush", headerTitle.Text);
            Assert.Equal("Daft Punk feat. Julian Casablancas", headerArtist.Text);
            Assert.Equal(Visibility.Visible, qualityBadgeBorder.Visibility);
            Assert.Equal("Hi-Res", qualityBadgeText.Text);
            Assert.Equal("Instant Crush", titleValue.Text);
            Assert.Equal("Daft Punk feat. Julian Casablancas", artistValue.Text);
            Assert.Equal("Random Access Memories", albumValue.Text);
            Assert.Equal("Electronic", genreValue.Text);
            Assert.Equal("2013", yearValue.Text);
            Assert.Equal("5", trackNumberValue.Text);
            Assert.Equal("05:37", durationValue.Text);
            Assert.Equal("FLAC", formatValue.Text);
            Assert.Equal("Hi-Res", qualityLabelValue.Text);
            Assert.Equal("96.0 kHz (96,000 Hz)", sampleRateValue.Text);
            Assert.Equal("24 bit", bitsPerSampleValue.Text);
            Assert.Equal("2,850 kbps", bitrateValue.Text);
            Assert.Equal("50.00 MB (52,428,800 B)", fileSizeValue.Text);
            Assert.Equal(@"C:\Music\Daft Punk\05 Instant Crush.flac", filePathBox.Text);
            Assert.True(filePathBox.IsReadOnly);
            Assert.True(copyButton.IsEnabled);
            Assert.True(openButton.IsEnabled);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// DSD 音源および Lossless 音源でサンプルレート（MHz）と音質バッジが適切に表示されることを検証します。
    /// </summary>
    [Fact]
    public void 表示内容_DSDおよびLossless音源指定時_MHz表記とバッジが適切に表示されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var dsdTrack = new Track
            {
                Title = "DSD Sample",
                Artist = "Audiophile",
                Format = "DSF",
                SampleRate = 2_822_400,
                BitsPerSample = 1,
                Bitrate = 5645,
                IsLossless = true,
                IsHiRes = true,
                Duration = new TimeSpan(1, 2, 3),
                FilePath = @"C:\Music\dsd.dsf"
            };
            var losslessTrack = new Track
            {
                Title = "CD Rip",
                Artist = "Band",
                Format = "FLAC",
                SampleRate = 44100,
                BitsPerSample = 16,
                IsLossless = true,
                IsHiRes = false,
                FilePath = @"C:\Music\cd.flac"
            };

            // Act
            var sutDsd = new TrackPropertiesDialog(dsdTrack, null, _ => false, _ => null, null, null);
            var sutLossless = new TrackPropertiesDialog(losslessTrack, null, _ => false, _ => null, null, null);

            var dsdSampleRate = Assert.IsType<TextBlock>(sutDsd.FindName("SampleRateValueTextBlock"));
            var dsdDuration = Assert.IsType<TextBlock>(sutDsd.FindName("DurationValueTextBlock"));
            var losslessBadgeBorder = Assert.IsType<Border>(sutLossless.FindName("QualityBadgeBorder"));
            var losslessBadgeText = Assert.IsType<TextBlock>(sutLossless.FindName("QualityBadgeTextBlock"));

            // Assert
            Assert.Equal("2.82 MHz (2,822,400 Hz)", dsdSampleRate.Text);
            Assert.Equal("1:02:03", dsdDuration.Text);
            Assert.Equal(Visibility.Visible, losslessBadgeBorder.Visibility);
            Assert.Equal("Lossless", losslessBadgeText.Text);
        });
    }

    /// <summary>
    /// 未設定項目が多い楽曲およびファイルパス未設定時でも例外なくフォールバック表記が表示され、
    /// パスコピー・ファイルの場所を開くボタンが非活性になることを検証します。
    /// </summary>
    [Fact]
    public void 表示内容_未設定項目およびパス空時_フォールバック表記とボタン非活性になること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var track = new Track
            {
                Title = "",
                Artist = "   ",
                Album = "",
                Genre = "",
                Year = 0,
                TrackNumber = 0,
                Duration = TimeSpan.Zero,
                Format = "",
                SampleRate = 0,
                BitsPerSample = 0,
                Bitrate = 0,
                IsLossless = false,
                IsHiRes = false,
                FilePath = "",
                FileSizeBytes = null
            };

            // Act
            var sut = new TrackPropertiesDialog(track, null, _ => false, _ => null, null, null);

            var qualityBadgeBorder = Assert.IsType<Border>(sut.FindName("QualityBadgeBorder"));
            var titleValue = Assert.IsType<TextBlock>(sut.FindName("TitleValueTextBlock"));
            var artistValue = Assert.IsType<TextBlock>(sut.FindName("ArtistValueTextBlock"));
            var albumValue = Assert.IsType<TextBlock>(sut.FindName("AlbumValueTextBlock"));
            var genreValue = Assert.IsType<TextBlock>(sut.FindName("GenreValueTextBlock"));
            var yearValue = Assert.IsType<TextBlock>(sut.FindName("YearValueTextBlock"));
            var trackNumberValue = Assert.IsType<TextBlock>(sut.FindName("TrackNumberValueTextBlock"));
            var durationValue = Assert.IsType<TextBlock>(sut.FindName("DurationValueTextBlock"));
            var formatValue = Assert.IsType<TextBlock>(sut.FindName("FormatValueTextBlock"));
            var qualityLabelValue = Assert.IsType<TextBlock>(sut.FindName("QualityLabelValueTextBlock"));
            var sampleRateValue = Assert.IsType<TextBlock>(sut.FindName("SampleRateValueTextBlock"));
            var bitsPerSampleValue = Assert.IsType<TextBlock>(sut.FindName("BitsPerSampleValueTextBlock"));
            var bitrateValue = Assert.IsType<TextBlock>(sut.FindName("BitrateValueTextBlock"));
            var fileSizeValue = Assert.IsType<TextBlock>(sut.FindName("FileSizeValueTextBlock"));
            var filePathBox = Assert.IsType<TextBox>(sut.FindName("FilePathTextBox"));
            var copyButton = Assert.IsType<Button>(sut.FindName("CopyPathButton"));
            var openButton = Assert.IsType<Button>(sut.FindName("OpenLocationButton"));

            // Assert
            Assert.Equal(Visibility.Collapsed, qualityBadgeBorder.Visibility);
            Assert.Equal("-", titleValue.Text);
            Assert.Equal("-", artistValue.Text);
            Assert.Equal("-", albumValue.Text);
            Assert.Equal("-", genreValue.Text);
            Assert.Equal("-", yearValue.Text);
            Assert.Equal("-", trackNumberValue.Text);
            Assert.Equal("-", durationValue.Text);
            Assert.Equal("-", formatValue.Text);
            Assert.Equal("標準", qualityLabelValue.Text);
            Assert.Equal("-", sampleRateValue.Text);
            Assert.Equal("-", bitsPerSampleValue.Text);
            Assert.Equal("-", bitrateValue.Text);
            Assert.Equal("-", fileSizeValue.Text);
            Assert.Equal("-", filePathBox.Text);
            Assert.False(copyButton.IsEnabled);
            Assert.False(openButton.IsEnabled);
        });
    }

    /// <summary>
    /// 実ファイルがディスク上に存在しない場合でも Track.FileSizeBytes が記録されていれば
    /// ファイルサイズ表示へフォールバックされることを検証します。
    /// </summary>
    [Fact]
    public void ファイルサイズ表示_実ファイル不在でFileSizeBytes記録済み時_キャッシュサイズを表示すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var track = new Track
            {
                Title = "Offline Track",
                FilePath = @"Z:\Missing\offline.mp3",
                FileSizeBytes = 3_670_016
            };

            // Act
            var sut = new TrackPropertiesDialog(track, null, _ => false, _ => null, null, null);
            var fileSizeValue = Assert.IsType<TextBlock>(sut.FindName("FileSizeValueTextBlock"));
            var openButton = Assert.IsType<Button>(sut.FindName("OpenLocationButton"));
            var copyButton = Assert.IsType<Button>(sut.FindName("CopyPathButton"));

            // Assert
            Assert.Equal("3.50 MB (3,670,016 B)", fileSizeValue.Text);
            Assert.True(copyButton.IsEnabled);
            Assert.False(openButton.IsEnabled);
        });
    }

    /// <summary>
    /// FormatFileSize がバイト数に応じて B / KB / MB / GB および未設定フォールバックへ正しく変換されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(null, "-")]
    [InlineData(-1L, "-")]
    [InlineData(0L, "0 B")]
    [InlineData(512L, "512 B")]
    [InlineData(1536L, "1.5 KB (1,536 B)")]
    [InlineData(5_242_880L, "5.00 MB (5,242,880 B)")]
    [InlineData(2_147_483_648L, "2.00 GB (2,147,483,648 B)")]
    public void FormatFileSize_各バイト数境界値_読みやすい単位表記を返すこと(long? bytes, string expected)
    {
        // Arrange / Act
        string actual = TrackPropertiesDialog.FormatFileSize(bytes);

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// 「パスをコピー」ボタン押下時、クリップボードへファイルパスが書き込まれ、
    /// インラインフィードバック表示と IToastService.ShowSuccess 呼び出しが行われることを検証します。
    /// </summary>
    [Fact]
    public void パスをコピー_成功時_クリップボード書込とインラインおよびトースト通知が行われること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var toastService = new FakeToastService();
            string? copiedText = null;
            var track = new Track
            {
                Title = "Sample",
                FilePath = @"C:\Music\sample.flac"
            };
            var sut = new TrackPropertiesDialog(
                track,
                toastService,
                fileExistsChecker: _ => true,
                fileSizeResolver: _ => 1024,
                clipboardWriter: text =>
                {
                    copiedText = text;
                    return true;
                },
                fileLocationOpener: null);

            var copyButton = Assert.IsType<Button>(sut.FindName("CopyPathButton"));
            var feedbackText = Assert.IsType<TextBlock>(sut.FindName("ActionFeedbackTextBlock"));

            // Act
            copyButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

            // Assert
            Assert.Equal(@"C:\Music\sample.flac", copiedText);
            Assert.Equal(Visibility.Visible, feedbackText.Visibility);
            Assert.Contains("コピーしました", feedbackText.Text);
            var toastCall = Assert.Single(toastService.Calls);
            Assert.Equal(ToastType.Success, toastCall.Type);
            Assert.Contains("クリップボードにコピーしました", toastCall.Message);
        });
    }

    /// <summary>
    /// 「パスをコピー」ボタン押下時にクリップボード書き込みが失敗した場合、
    /// 例外を送出せずエラーフィードバックと IToastService.ShowError が行われることを検証します。
    /// </summary>
    [Fact]
    public void パスをコピー_失敗時_例外を送出せずエラーフィードバックとエラートーストを発行すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var toastService = new FakeToastService();
            var track = new Track { Title = "Sample", FilePath = @"C:\Music\sample.flac" };
            var sut = new TrackPropertiesDialog(
                track,
                toastService,
                fileExistsChecker: _ => true,
                fileSizeResolver: _ => 1024,
                clipboardWriter: _ => false,
                fileLocationOpener: null);

            var copyButton = Assert.IsType<Button>(sut.FindName("CopyPathButton"));
            var feedbackText = Assert.IsType<TextBlock>(sut.FindName("ActionFeedbackTextBlock"));

            // Act
            copyButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

            // Assert
            Assert.Equal(Visibility.Visible, feedbackText.Visibility);
            Assert.Contains("失敗しました", feedbackText.Text);
            var toastCall = Assert.Single(toastService.Calls);
            Assert.Equal(ToastType.Error, toastCall.Type);
        });
    }

    /// <summary>
    /// 「ファイルの場所を開く」ボタン押下時、対象ファイルが存在する場合はオープン処理が呼ばれ、
    /// 実行時にファイルが消失していた場合は安全に非活性化および警告通知されることを検証します。
    /// </summary>
    [Fact]
    public void ファイルの場所を開く_ファイル存在時と実行時消失時_適切に起動または安全通知されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var toastService = new FakeToastService();
            bool exists = true;
            string? openedPath = null;
            var track = new Track { Title = "Sample", FilePath = @"C:\Music\sample.flac" };
            var sut = new TrackPropertiesDialog(
                track,
                toastService,
                fileExistsChecker: _ => exists,
                fileSizeResolver: _ => 1024,
                clipboardWriter: null,
                fileLocationOpener: path =>
                {
                    openedPath = path;
                    return true;
                });

            var openButton = Assert.IsType<Button>(sut.FindName("OpenLocationButton"));
            var feedbackText = Assert.IsType<TextBlock>(sut.FindName("ActionFeedbackTextBlock"));

            // Act 1: ファイル存在時
            openButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

            // Assert 1
            Assert.Equal(@"C:\Music\sample.flac", openedPath);
            Assert.Empty(toastService.Calls);

            // Act 2: ダイアログ表示中にファイルが消失した状態で再クリック
            exists = false;
            openButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

            // Assert 2
            Assert.False(openButton.IsEnabled);
            Assert.Equal(Visibility.Visible, feedbackText.Visibility);
            Assert.Contains("見つかりません", feedbackText.Text);
            var toastCall = Assert.Single(toastService.Calls);
            Assert.Equal(ToastType.Warning, toastCall.Type);
        });
    }

    /// <summary>
    /// 「閉じる」ボタンが既定・キャンセル（Esc）ボタンとして構成されており、クリックで例外なく閉じられることを検証します。
    /// </summary>
    [Fact]
    public void 閉じるボタン_既定およびEscキャンセル設定済みでクリック可能であること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var track = new Track { Title = "Close Test", FilePath = @"C:\Music\close.mp3" };
            var sut = new TrackPropertiesDialog(track, null, _ => false, _ => null, null, null);
            var closeButton = Assert.IsType<Button>(sut.FindName("CloseButton"));

            // Act
            closeButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

            // Assert
            Assert.Equal("閉じる", closeButton.Content);
            Assert.True(closeButton.IsDefault);
            Assert.True(closeButton.IsCancel);
        });
    }

    /// <summary>
    /// ダーク・ライト両テーマのリソース辞書適用状態でレイアウト計測してもバインディングエラーが発生せず、
    /// ウィンドウ背景およびボタンへテーマブラシが正しく適用されることを検証します。
    /// </summary>
    [Theory]
    [InlineData("Presentation/Themes/DarkTheme.xaml")]
    [InlineData("Presentation/Themes/LightTheme.xaml")]
    public void テーマ適用_ダークおよびライトテーマ描画時_バインディングエラー0件でテーマブラシが適用されること(string themePath)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var themeDict = WpfStaTestHelper.CreateThemeDictionary(themePath);
            var track = new Track
            {
                Title = "Theme Test Track",
                Artist = "Theme Artist",
                Album = "Theme Album",
                Genre = "Jazz",
                Year = 2024,
                TrackNumber = 1,
                Duration = TimeSpan.FromMinutes(4),
                Format = "FLAC",
                SampleRate = 48000,
                BitsPerSample = 24,
                Bitrate = 1800,
                IsLossless = true,
                IsHiRes = true,
                FilePath = @"C:\Music\theme.flac"
            };

            var sut = new TrackPropertiesDialog(track, null, _ => true, _ => 10_485_760, null, null);
            sut.Resources.MergedDictionaries.Add(themeDict);
            sut.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/CommonControlStyles.xaml"));
            var rootContent = Assert.IsAssignableFrom<FrameworkElement>(sut.Content);

            // Act
            rootContent.Measure(new Size(540, 800));
            rootContent.Arrange(new Rect(0, 0, 540, 800));
            rootContent.UpdateLayout();

            var closeButton = Assert.IsType<Button>(sut.FindName("CloseButton"));
            var copyButton = Assert.IsType<Button>(sut.FindName("CopyPathButton"));
            var filePathBox = Assert.IsType<TextBox>(sut.FindName("FilePathTextBox"));

            // Assert
            Assert.Same(themeDict["WindowBackgroundBrush"], sut.Background);
            Assert.Same(themeDict["NeonCyanBrush"], closeButton.Background);
            Assert.Same(themeDict["InverseTextForegroundBrush"], closeButton.Foreground);
            Assert.Same(themeDict["ControlBackgroundBrush"], copyButton.Background);
            Assert.Same(themeDict["TextForegroundBrush"], copyButton.Foreground);
            Assert.Same(themeDict["ControlBackgroundBrush"], filePathBox.Background);
            Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// オフライン楽曲（IsAvailable=false）が直接渡された場合でも、ファイルの場所を開くボタンが無効化され、
    /// クリックしてもファイル場所起動デリゲートが呼び出されないことを検証します（CN-LIB-INV-004）。
    /// </summary>
    [Fact]
    public void オフライン楽曲指定時_ファイル場所を開くボタンが無効化されクリックしても起動しないこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            int openCallCount = 0;
            var offlineTrack = new Track(
                id: AudioEffector.Domain.ValueObjects.TrackId.New(),
                filePath: AudioEffector.Domain.ValueObjects.AudioPath.Create(@"C:\Music\offline.flac"),
                title: "Offline Track",
                artist: "Artist",
                album: "Album",
                duration: TimeSpan.FromMinutes(3),
                isAvailable: false);

            var sut = new TrackPropertiesDialog(
                offlineTrack,
                toastService: null,
                fileExistsChecker: _ => true,
                fileSizeResolver: _ => 1024,
                clipboardWriter: null,
                fileLocationOpener: _ =>
                {
                    openCallCount++;
                    return true;
                });

            var openButton = Assert.IsType<Button>(sut.FindName("OpenLocationButton"));

            // Act
            openButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

            // Assert
            Assert.False(openButton.IsEnabled);
            Assert.Equal("オフライン楽曲のため場所を開けません", openButton.ToolTip);
            Assert.Equal(0, openCallCount);
        });
    }
}
