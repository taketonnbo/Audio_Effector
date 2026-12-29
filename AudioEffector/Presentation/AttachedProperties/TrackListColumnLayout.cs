using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;

namespace AudioEffector.Presentation.AttachedProperties;

/// <summary>
/// 楽曲リスト系ビューで共有するレスポンシブ列表示ブレークポイント定数および純粋判定ロジック
/// </summary>
public static class TrackListColumnLayout
{
    /// <summary>標準一覧でジャンル列を非表示にする幅閾値（px）</summary>
    public const double StandardHideGenreWidth = 760.0;

    /// <summary>標準一覧・アルバム詳細でアルバム／形式列を非表示にする幅閾値（px）</summary>
    public const double HideSecondaryColumnsWidth = 600.0;

    /// <summary>プレイリスト詳細でアルバム列を非表示にする幅閾値（px）</summary>
    public const double PlaylistHideAlbumWidth = 680.0;

    /// <summary>プレイリスト詳細で形式列を非表示にする幅閾値（px）</summary>
    public const double PlaylistHideFormatWidth = 560.0;

    /// <summary>最近再生した曲でアルバム列を非表示にする幅閾値（px）</summary>
    public const double RecentHideAlbumWidth = 700.0;

    /// <summary>最近再生した曲で再生日時列を非表示にする幅閾値（px）</summary>
    public const double RecentHidePlayedAtWidth = 560.0;

    /// <summary>全一覧共通の極狭幅でアーティスト列を非表示にする幅閾値（px）</summary>
    public const double HideArtistWidth = 440.0;

    /// <summary>
    /// 指定されたプロファイルと利用可能幅から、各補助列の表示状態を算出します。
    /// </summary>
    /// <param name="profile">適用するレイアウトプロファイル</param>
    /// <param name="availableWidth">リスト領域の利用可能幅（px）。0 以下や非有限値の場合は既定の全列表示を返します。</param>
    /// <returns>各補助列の表示可否</returns>
    public static TrackListColumnVisibility ResolveColumnVisibility(TrackListLayoutProfile profile, double availableWidth)
    {
        if (!double.IsFinite(availableWidth) || availableWidth <= 0.0)
        {
            return new TrackListColumnVisibility(
                ShowArtist: true,
                ShowAlbum: true,
                ShowFormat: true,
                ShowGenre: true,
                ShowPlayedAt: true);
        }

        return profile switch
        {
            TrackListLayoutProfile.Standard => new TrackListColumnVisibility(
                ShowArtist: availableWidth >= HideArtistWidth,
                ShowAlbum: availableWidth >= HideSecondaryColumnsWidth,
                ShowFormat: availableWidth >= HideSecondaryColumnsWidth,
                ShowGenre: availableWidth >= StandardHideGenreWidth,
                ShowPlayedAt: true),

            TrackListLayoutProfile.Playlist => new TrackListColumnVisibility(
                ShowArtist: availableWidth >= HideArtistWidth,
                ShowAlbum: availableWidth >= PlaylistHideAlbumWidth,
                ShowFormat: availableWidth >= PlaylistHideFormatWidth,
                ShowGenre: false,
                ShowPlayedAt: false),

            TrackListLayoutProfile.AlbumDetail => new TrackListColumnVisibility(
                ShowArtist: availableWidth >= HideArtistWidth,
                ShowAlbum: false,
                ShowFormat: availableWidth >= HideSecondaryColumnsWidth,
                ShowGenre: false,
                ShowPlayedAt: false),

            TrackListLayoutProfile.Recent => new TrackListColumnVisibility(
                ShowArtist: availableWidth >= HideArtistWidth,
                ShowAlbum: availableWidth >= RecentHideAlbumWidth,
                ShowFormat: false,
                ShowGenre: false,
                ShowPlayedAt: availableWidth >= RecentHidePlayedAtWidth),

            _ => throw new ArgumentOutOfRangeException(nameof(profile), profile, "未対応のレイアウトプロファイルです。"),
        };
    }

    /// <summary>
    /// 表示フラグと通常時幅から <see cref="GridLength"/> を解決します。
    /// </summary>
    /// <param name="isVisible">列を表示するかどうか</param>
    /// <param name="normalWidth">表示時の列幅</param>
    /// <returns>表示時は <paramref name="normalWidth"/>、非表示時は <c>0</c></returns>
    public static GridLength ResolveGridLength(bool isVisible, GridLength normalWidth) =>
        isVisible ? normalWidth : new GridLength(0.0);

    /// <summary>
    /// 表示フラグを <see cref="Visibility"/> へ変換します。
    /// </summary>
    /// <param name="isVisible">列を表示するかどうか</param>
    /// <returns>表示時は <see cref="Visibility.Visible"/>、非表示時は <see cref="Visibility.Collapsed"/></returns>
    public static Visibility ResolveVisibility(bool isVisible) =>
        isVisible ? Visibility.Visible : Visibility.Collapsed;
}

/// <summary>
/// 楽曲リスト系ビューごとのレスポンシブ列表示プロファイル
/// </summary>
public enum TrackListLayoutProfile
{
    /// <summary>
    /// 全曲一覧・お気に入り向け（&lt; 760px: ジャンル非表示、&lt; 600px: アルバム・形式非表示、&lt; 440px: アーティスト非表示）
    /// </summary>
    Standard = 0,

    /// <summary>
    /// プレイリスト内楽曲向け（&lt; 680px: アルバム非表示、&lt; 560px: 形式非表示、&lt; 440px: アーティスト非表示）
    /// </summary>
    Playlist = 1,

    /// <summary>
    /// アルバム詳細収録曲向け（&lt; 600px: 形式非表示、&lt; 440px: アーティスト非表示）
    /// </summary>
    AlbumDetail = 2,

    /// <summary>
    /// 最近再生した曲向け（&lt; 700px: アルバム非表示、&lt; 560px: 再生日時非表示、&lt; 440px: アーティスト非表示）
    /// </summary>
    Recent = 3,
}

/// <summary>
/// 指定プロファイルおよび利用可能幅から算出された各補助列の表示状態
/// </summary>
/// <param name="ShowArtist">アーティスト列を表示するかどうか</param>
/// <param name="ShowAlbum">アルバム列を表示するかどうか</param>
/// <param name="ShowFormat">形式列を表示するかどうか</param>
/// <param name="ShowGenre">ジャンル列を表示するかどうか</param>
/// <param name="ShowPlayedAt">再生日時列を表示するかどうか</param>
public readonly record struct TrackListColumnVisibility(
    bool ShowArtist,
    bool ShowAlbum,
    bool ShowFormat,
    bool ShowGenre,
    bool ShowPlayedAt);

/// <summary>
/// ビューの列ヘッダーおよび仮想化 <see cref="System.Windows.Controls.ListBox"/> 行テンプレートが共有する
/// レスポンシブ列幅・表示状態オブジェクトです。
/// </summary>
public sealed class TrackListColumnState : INotifyPropertyChanged
{
    private static readonly GridLength ZeroLength = new(0.0);

    private TrackListLayoutProfile _profile = TrackListLayoutProfile.Standard;
    private TrackListColumnVisibility _current = new(true, true, true, true, true);

    private GridLength _artistNormalWidth = new(1.6, GridUnitType.Star);
    private GridLength _albumNormalWidth = new(1.6, GridUnitType.Star);
    private GridLength _formatNormalWidth = new(64.0, GridUnitType.Pixel);
    private GridLength _genreNormalWidth = new(100.0, GridUnitType.Pixel);
    private GridLength _playedAtNormalWidth = new(125.0, GridUnitType.Pixel);

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// 適用するレイアウトプロファイルを取得または設定します。
    /// </summary>
    public TrackListLayoutProfile Profile
    {
        get => _profile;
        set
        {
            if (_profile == value)
            {
                return;
            }

            _profile = value;
            ApplyVisibility(TrackListColumnLayout.ResolveColumnVisibility(_profile, 0.0));
        }
    }

    /// <summary>アーティスト列の通常時幅を取得または設定します。</summary>
    public GridLength ArtistNormalWidth
    {
        get => _artistNormalWidth;
        set
        {
            if (_artistNormalWidth == value)
            {
                return;
            }

            _artistNormalWidth = value;
            OnPropertyChanged(nameof(ArtistWidth));
        }
    }

    /// <summary>アルバム列の通常時幅を取得または設定します。</summary>
    public GridLength AlbumNormalWidth
    {
        get => _albumNormalWidth;
        set
        {
            if (_albumNormalWidth == value)
            {
                return;
            }

            _albumNormalWidth = value;
            OnPropertyChanged(nameof(AlbumWidth));
        }
    }

    /// <summary>形式列の通常時幅を取得または設定します。</summary>
    public GridLength FormatNormalWidth
    {
        get => _formatNormalWidth;
        set
        {
            if (_formatNormalWidth == value)
            {
                return;
            }

            _formatNormalWidth = value;
            OnPropertyChanged(nameof(FormatWidth));
        }
    }

    /// <summary>ジャンル列の通常時幅を取得または設定します。</summary>
    public GridLength GenreNormalWidth
    {
        get => _genreNormalWidth;
        set
        {
            if (_genreNormalWidth == value)
            {
                return;
            }

            _genreNormalWidth = value;
            OnPropertyChanged(nameof(GenreWidth));
        }
    }

    /// <summary>再生日時列の通常時幅を取得または設定します。</summary>
    public GridLength PlayedAtNormalWidth
    {
        get => _playedAtNormalWidth;
        set
        {
            if (_playedAtNormalWidth == value)
            {
                return;
            }

            _playedAtNormalWidth = value;
            OnPropertyChanged(nameof(PlayedAtWidth));
        }
    }

    /// <summary>アーティスト列の現在表示可否を取得します。</summary>
    public bool ShowArtist => _current.ShowArtist;

    /// <summary>アルバム列の現在表示可否を取得します。</summary>
    public bool ShowAlbum => _current.ShowAlbum;

    /// <summary>形式列の現在表示可否を取得します。</summary>
    public bool ShowFormat => _current.ShowFormat;

    /// <summary>ジャンル列の現在表示可否を取得します。</summary>
    public bool ShowGenre => _current.ShowGenre;

    /// <summary>再生日時列の現在表示可否を取得します。</summary>
    public bool ShowPlayedAt => _current.ShowPlayedAt;

    /// <summary>アーティスト列の現在幅を取得します。</summary>
    public GridLength ArtistWidth => _current.ShowArtist ? _artistNormalWidth : ZeroLength;

    /// <summary>アルバム列の現在幅を取得します。</summary>
    public GridLength AlbumWidth => _current.ShowAlbum ? _albumNormalWidth : ZeroLength;

    /// <summary>形式列の現在幅を取得します。</summary>
    public GridLength FormatWidth => _current.ShowFormat ? _formatNormalWidth : ZeroLength;

    /// <summary>ジャンル列の現在幅を取得します。</summary>
    public GridLength GenreWidth => _current.ShowGenre ? _genreNormalWidth : ZeroLength;

    /// <summary>再生日時列の現在幅を取得します。</summary>
    public GridLength PlayedAtWidth => _current.ShowPlayedAt ? _playedAtNormalWidth : ZeroLength;

    /// <summary>アーティスト列の表示状態を取得します。</summary>
    public Visibility ArtistVisibility => TrackListColumnLayout.ResolveVisibility(_current.ShowArtist);

    /// <summary>アルバム列の表示状態を取得します。</summary>
    public Visibility AlbumVisibility => TrackListColumnLayout.ResolveVisibility(_current.ShowAlbum);

    /// <summary>形式列の表示状態を取得します。</summary>
    public Visibility FormatVisibility => TrackListColumnLayout.ResolveVisibility(_current.ShowFormat);

    /// <summary>ジャンル列の表示状態を取得します。</summary>
    public Visibility GenreVisibility => TrackListColumnLayout.ResolveVisibility(_current.ShowGenre);

    /// <summary>再生日時列の表示状態を取得します。</summary>
    public Visibility PlayedAtVisibility => TrackListColumnLayout.ResolveVisibility(_current.ShowPlayedAt);

    /// <summary>
    /// 現在のリスト利用可能幅に応じて列表示状態を更新します。状態が変化した場合のみ変更通知を発火します。
    /// </summary>
    /// <param name="availableWidth">リスト領域の利用可能幅（px）</param>
    /// <returns>表示状態が変化した場合は <c>true</c>、それ以外は <c>false</c></returns>
    public bool UpdateWidth(double availableWidth)
    {
        var next = TrackListColumnLayout.ResolveColumnVisibility(_profile, availableWidth);
        return ApplyVisibility(next);
    }

    private bool ApplyVisibility(TrackListColumnVisibility next)
    {
        if (_current == next)
        {
            return false;
        }

        var prev = _current;
        _current = next;

        if (prev.ShowArtist != next.ShowArtist)
        {
            OnPropertyChanged(nameof(ShowArtist));
            OnPropertyChanged(nameof(ArtistWidth));
            OnPropertyChanged(nameof(ArtistVisibility));
        }

        if (prev.ShowAlbum != next.ShowAlbum)
        {
            OnPropertyChanged(nameof(ShowAlbum));
            OnPropertyChanged(nameof(AlbumWidth));
            OnPropertyChanged(nameof(AlbumVisibility));
        }

        if (prev.ShowFormat != next.ShowFormat)
        {
            OnPropertyChanged(nameof(ShowFormat));
            OnPropertyChanged(nameof(FormatWidth));
            OnPropertyChanged(nameof(FormatVisibility));
        }

        if (prev.ShowGenre != next.ShowGenre)
        {
            OnPropertyChanged(nameof(ShowGenre));
            OnPropertyChanged(nameof(GenreWidth));
            OnPropertyChanged(nameof(GenreVisibility));
        }

        if (prev.ShowPlayedAt != next.ShowPlayedAt)
        {
            OnPropertyChanged(nameof(ShowPlayedAt));
            OnPropertyChanged(nameof(PlayedAtWidth));
            OnPropertyChanged(nameof(PlayedAtVisibility));
        }

        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
