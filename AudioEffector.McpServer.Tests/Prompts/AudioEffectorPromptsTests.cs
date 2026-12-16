using AudioEffector.McpServer.Prompts;
using AudioEffector.McpServer.Resources;
using ModelContextProtocol.Protocol;

namespace AudioEffector.McpServer.Tests.Prompts;

[Trait("Category", "Unit")]
public sealed class AudioEffectorPromptsTests
{
    /// <summary>
    /// create_mood_playlist が指定された気分・曲数を反映し、検索・プレイリスト作成・再生へ導くユーザーメッセージを返すことを検証します。
    /// </summary>
    [Fact]
    public void CreateMoodPlaylist_気分と曲数指定時_指定内容と関連ツール手順を含むユーザーメッセージを返す()
    {
        // Arrange
        var sut = new AudioEffectorPrompts();

        // Act
        PromptMessage result = sut.CreateMoodPlaylist(mood: "夜のドライブ", trackCount: "20");

        // Assert
        Assert.Equal(Role.User, result.Role);
        TextContentBlock textBlock = Assert.IsType<TextContentBlock>(result.Content);
        Assert.Contains("夜のドライブ", textBlock.Text);
        Assert.Contains("20 曲", textBlock.Text);
        Assert.Contains("search_tracks", textBlock.Text);
        Assert.Contains("list_tags", textBlock.Text);
        Assert.Contains("create_playlist", textBlock.Text);
        Assert.Contains("launch_app", textBlock.Text);
        Assert.Contains("play_playlist", textBlock.Text);
    }

    /// <summary>
    /// create_mood_playlist で trackCount が省略・空白・範囲外・非数値の場合に既定値 15 へ安全にフォールバックすることを検証します。
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("999")]
    [InlineData("abc")]
    public void CreateMoodPlaylist_曲数が省略または不正値の場合_既定値15へフォールバックする(string? invalidTrackCount)
    {
        // Arrange
        var sut = new AudioEffectorPrompts();

        // Act
        PromptMessage result = sut.CreateMoodPlaylist(mood: "集中作業", trackCount: invalidTrackCount);

        // Assert
        Assert.Equal(Role.User, result.Role);
        TextContentBlock textBlock = Assert.IsType<TextContentBlock>(result.Content);
        Assert.Contains("集中作業", textBlock.Text);
        Assert.Contains("15 曲", textBlock.Text);
    }

    /// <summary>
    /// create_mood_playlist で mood が空白のみの場合でもクラッシュせず既定テーマへフォールバックすることを検証します。
    /// </summary>
    [Fact]
    public void CreateMoodPlaylist_気分が空白のみの場合_クラッシュせず既定テーマへフォールバックする()
    {
        // Arrange
        var sut = new AudioEffectorPrompts();

        // Act
        PromptMessage result = sut.CreateMoodPlaylist(mood: "   ", trackCount: "10");

        // Assert
        Assert.Equal(Role.User, result.Role);
        TextContentBlock textBlock = Assert.IsType<TextContentBlock>(result.Content);
        Assert.Contains("おまかせの気分", textBlock.Text);
        Assert.Contains("10 曲", textBlock.Text);
    }

    /// <summary>
    /// analyze_listening_habits が focus 指定時・省略時のそれぞれに応じた分析方針とリソース／統計ツール参照手順を返すことを検証します。
    /// </summary>
    [Fact]
    public void AnalyzeListeningHabits_観点指定時と省略時_それぞれの分析方針と統計参照手順を含むメッセージを返す()
    {
        // Arrange
        var sut = new AudioEffectorPrompts();

        // Act
        PromptMessage withFocus = sut.AnalyzeListeningHabits(focus: "隠れた名曲の発掘");
        PromptMessage withoutFocus = sut.AnalyzeListeningHabits(focus: null);

        // Assert
        Assert.Equal(Role.User, withFocus.Role);
        TextContentBlock focusText = Assert.IsType<TextContentBlock>(withFocus.Content);
        Assert.Contains("隠れた名曲の発掘", focusText.Text);
        Assert.Contains(AudioEffectorResources.URI_LIBRARY_SUMMARY, focusText.Text);
        Assert.Contains("get_library_stats", focusText.Text);
        Assert.Contains("get_top_played_tracks", focusText.Text);
        Assert.Contains("get_listening_stats", focusText.Text);

        Assert.Equal(Role.User, withoutFocus.Role);
        TextContentBlock defaultText = Assert.IsType<TextContentBlock>(withoutFocus.Content);
        Assert.Contains("全体的な聴取傾向", defaultText.Text);
        Assert.Contains(AudioEffectorResources.URI_LIBRARY_SUMMARY, defaultText.Text);
    }

    /// <summary>
    /// tune_equalizer_for_current_track が preference 指定時・省略時のそれぞれに応じた EQ 調整手順と now-playing リソース参照を返すことを検証します。
    /// </summary>
    [Fact]
    public void TuneEqualizerForCurrentTrack_好み指定時と省略時_再生状態参照とEQ調整手順を含むメッセージを返す()
    {
        // Arrange
        var sut = new AudioEffectorPrompts();

        // Act
        PromptMessage withPreference = sut.TuneEqualizerForCurrentTrack(preference: "深夜リスニング");
        PromptMessage withoutPreference = sut.TuneEqualizerForCurrentTrack(preference: null);

        // Assert
        Assert.Equal(Role.User, withPreference.Role);
        TextContentBlock prefText = Assert.IsType<TextContentBlock>(withPreference.Content);
        Assert.Contains("深夜リスニング", prefText.Text);
        Assert.Contains(AudioEffectorResources.URI_PLAYBACK_NOW_PLAYING, prefText.Text);
        Assert.Contains("list_equalizer_presets", prefText.Text);
        Assert.Contains("apply_equalizer_preset", prefText.Text);
        Assert.Contains("set_equalizer_bands", prefText.Text);

        Assert.Equal(Role.User, withoutPreference.Role);
        TextContentBlock defaultText = Assert.IsType<TextContentBlock>(withoutPreference.Content);
        Assert.Contains("バランス重視", defaultText.Text);
        Assert.Contains(AudioEffectorResources.URI_PLAYBACK_NOW_PLAYING, defaultText.Text);
    }
}
