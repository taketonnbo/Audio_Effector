using System.Collections.Generic;
using System.Windows;
using AudioEffector.Presentation.AttachedProperties;
using Xunit;

namespace AudioEffector.Tests.Presentation.AttachedProperties;

/// <summary>
/// <see cref="TrackListColumnLayout"/> および <see cref="TrackListColumnState"/> の
/// ブレークポイント判定・境界値・変更通知抑止・可逆性を検証する単体テストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class TrackListColumnLayoutTests
{
    /// <summary>
    /// Standard プロファイル（全曲一覧・お気に入り）で幅閾値に応じた段階的非表示が正しく判定されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(0.0, true, true, true, true)]
    [InlineData(-100.0, true, true, true, true)]
    [InlineData(double.NaN, true, true, true, true)]
    [InlineData(double.PositiveInfinity, true, true, true, true)]
    [InlineData(760.0, true, true, true, true)]
    [InlineData(759.9, true, true, true, false)]
    [InlineData(600.0, true, true, true, false)]
    [InlineData(599.9, true, false, false, false)]
    [InlineData(440.0, true, false, false, false)]
    [InlineData(439.9, false, false, false, false)]
    public void ResolveColumnVisibility_Standard_各境界値で期待通りの表示状態を返すこと(
        double width,
        bool expectedArtist,
        bool expectedAlbum,
        bool expectedFormat,
        bool expectedGenre)
    {
        // Act
        var actual = TrackListColumnLayout.ResolveColumnVisibility(TrackListLayoutProfile.Standard, width);

        // Assert
        Assert.Equal(expectedArtist, actual.ShowArtist);
        Assert.Equal(expectedAlbum, actual.ShowAlbum);
        Assert.Equal(expectedFormat, actual.ShowFormat);
        Assert.Equal(expectedGenre, actual.ShowGenre);
    }

    /// <summary>
    /// Playlist プロファイルで幅閾値に応じた段階的非表示が正しく判定されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(680.0, true, true, true)]
    [InlineData(679.9, true, false, true)]
    [InlineData(560.0, true, false, true)]
    [InlineData(559.9, true, false, false)]
    [InlineData(440.0, true, false, false)]
    [InlineData(439.9, false, false, false)]
    public void ResolveColumnVisibility_Playlist_各境界値で期待通りの表示状態を返すこと(
        double width,
        bool expectedArtist,
        bool expectedAlbum,
        bool expectedFormat)
    {
        // Act
        var actual = TrackListColumnLayout.ResolveColumnVisibility(TrackListLayoutProfile.Playlist, width);

        // Assert
        Assert.Equal(expectedArtist, actual.ShowArtist);
        Assert.Equal(expectedAlbum, actual.ShowAlbum);
        Assert.Equal(expectedFormat, actual.ShowFormat);
        Assert.False(actual.ShowGenre);
        Assert.False(actual.ShowPlayedAt);
    }

    /// <summary>
    /// AlbumDetail プロファイルで幅閾値に応じた段階的非表示が正しく判定されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(600.0, true, true)]
    [InlineData(599.9, true, false)]
    [InlineData(440.0, true, false)]
    [InlineData(439.9, false, false)]
    public void ResolveColumnVisibility_AlbumDetail_各境界値で期待通りの表示状態を返すこと(
        double width,
        bool expectedArtist,
        bool expectedFormat)
    {
        // Act
        var actual = TrackListColumnLayout.ResolveColumnVisibility(TrackListLayoutProfile.AlbumDetail, width);

        // Assert
        Assert.Equal(expectedArtist, actual.ShowArtist);
        Assert.Equal(expectedFormat, actual.ShowFormat);
        Assert.False(actual.ShowAlbum);
        Assert.False(actual.ShowGenre);
        Assert.False(actual.ShowPlayedAt);
    }

    /// <summary>
    /// Recent プロファイルで幅閾値に応じた段階的非表示が正しく判定されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(700.0, true, true, true)]
    [InlineData(699.9, true, false, true)]
    [InlineData(560.0, true, false, true)]
    [InlineData(559.9, true, false, false)]
    [InlineData(440.0, true, false, false)]
    [InlineData(439.9, false, false, false)]
    public void ResolveColumnVisibility_Recent_各境界値で期待通りの表示状態を返すこと(
        double width,
        bool expectedArtist,
        bool expectedAlbum,
        bool expectedPlayedAt)
    {
        // Act
        var actual = TrackListColumnLayout.ResolveColumnVisibility(TrackListLayoutProfile.Recent, width);

        // Assert
        Assert.Equal(expectedArtist, actual.ShowArtist);
        Assert.Equal(expectedAlbum, actual.ShowAlbum);
        Assert.Equal(expectedPlayedAt, actual.ShowPlayedAt);
        Assert.False(actual.ShowFormat);
        Assert.False(actual.ShowGenre);
    }

    /// <summary>
    /// <see cref="TrackListColumnState.UpdateWidth"/> が状態変化時のみ変更通知を発火し、
    /// 通常幅へ戻した際に元の列幅へ可逆復帰することを検証します。
    /// </summary>
    [Fact]
    public void TrackListColumnState_UpdateWidth_変化時のみ通知し通常幅へ可逆復帰すること()
    {
        // Arrange
        var sut = new TrackListColumnState
        {
            Profile = TrackListLayoutProfile.Standard,
            ArtistNormalWidth = new GridLength(1.6, GridUnitType.Star),
            AlbumNormalWidth = new GridLength(1.6, GridUnitType.Star),
            FormatNormalWidth = new GridLength(64.0, GridUnitType.Pixel),
            GenreNormalWidth = new GridLength(100.0, GridUnitType.Pixel),
        };
        var changedProps = new List<string?>();
        sut.PropertyChanged += (_, e) => changedProps.Add(e.PropertyName);

        // Act & Assert 1: 十分な幅では変化なし
        Assert.False(sut.UpdateWidth(900.0));
        Assert.Empty(changedProps);

        // Act & Assert 2: < 760px でジャンルのみ非表示
        Assert.True(sut.UpdateWidth(700.0));
        Assert.Equal(Visibility.Collapsed, sut.GenreVisibility);
        Assert.Equal(0.0, sut.GenreWidth.Value);
        Assert.Equal(Visibility.Visible, sut.AlbumVisibility);
        Assert.Equal(Visibility.Visible, sut.FormatVisibility);
        Assert.Contains(nameof(TrackListColumnState.GenreWidth), changedProps);
        Assert.Contains(nameof(TrackListColumnState.GenreVisibility), changedProps);
        changedProps.Clear();

        // Act & Assert 3: 同じ区分内の幅変更では通知しない
        Assert.False(sut.UpdateWidth(650.0));
        Assert.Empty(changedProps);

        // Act & Assert 4: < 600px でアルバム・形式も非表示
        Assert.True(sut.UpdateWidth(550.0));
        Assert.Equal(Visibility.Collapsed, sut.AlbumVisibility);
        Assert.Equal(Visibility.Collapsed, sut.FormatVisibility);
        Assert.Equal(Visibility.Visible, sut.ArtistVisibility);
        Assert.Equal(0.0, sut.AlbumWidth.Value);
        Assert.Equal(0.0, sut.FormatWidth.Value);

        // Act & Assert 5: 通常幅へ戻すと完全に復元
        Assert.True(sut.UpdateWidth(900.0));
        Assert.Equal(Visibility.Visible, sut.ArtistVisibility);
        Assert.Equal(Visibility.Visible, sut.AlbumVisibility);
        Assert.Equal(Visibility.Visible, sut.FormatVisibility);
        Assert.Equal(Visibility.Visible, sut.GenreVisibility);
        Assert.Equal(new GridLength(1.6, GridUnitType.Star), sut.AlbumWidth);
        Assert.Equal(new GridLength(64.0, GridUnitType.Pixel), sut.FormatWidth);
        Assert.Equal(new GridLength(100.0, GridUnitType.Pixel), sut.GenreWidth);
    }

    /// <summary>
    /// <see cref="TrackListColumnLayout.ResolveGridLength"/> が表示フラグに応じた幅を返すことを検証します。
    /// </summary>
    [Fact]
    public void ResolveGridLength_表示状態に応じて元の幅または0を返すこと()
    {
        // Arrange
        var normal = new GridLength(2.0, GridUnitType.Star);

        // Act & Assert
        Assert.Equal(normal, TrackListColumnLayout.ResolveGridLength(true, normal));
        Assert.Equal(new GridLength(0.0), TrackListColumnLayout.ResolveGridLength(false, normal));
    }
}
