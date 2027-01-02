using System;
using System.Collections.Generic;

namespace AudioEffector.Presentation.Settings;

/// <summary>
/// プレゼンテーション層（UI レイアウト・テーマ・描画・ウィンドウ・ショートカット）の設定情報を保持するモデルクラス
/// </summary>
public class UiSettings
{
    private TabBackgroundConfig _defaultTabBackground = new();
    private Dictionary<string, TabBackgroundConfig> _tabBackgrounds = new(StringComparer.OrdinalIgnoreCase);
    private List<string> _pinnedPlaylistIds = [];

    /// <summary>
    /// スペクトラムドロワー背景不透明度の最小値
    /// </summary>
    public const double MinSpectrumBackgroundOpacity = 0.0;

    /// <summary>
    /// スペクトラムドロワー背景不透明度の最大値
    /// </summary>
    public const double MaxSpectrumBackgroundOpacity = 1.0;

    /// <summary>
    /// スペクトラムドロワー背景不透明度の既定値
    /// </summary>
    public const double DefaultSpectrumBackgroundOpacity = 0.35;

    private double _spectrumBackgroundOpacity = DefaultSpectrumBackgroundOpacity;

    /// <summary>
    /// アプリケーションのUIテーマ
    /// </summary>
    public ThemeType Theme { get; set; } = ThemeType.System;

    /// <summary>
    /// アルバム一覧表示時のアルバムアートサイズ
    /// </summary>
    public AlbumArtGridSize AlbumArtSize { get; set; } = AlbumArtGridSize.Medium;

    /// <summary>
    /// 左カラム（サイドバー）の幅
    /// </summary>
    public double LeftColumnWidth { get; set; } = 300;

    /// <summary>
    /// 左サイドバーを常時展開状態（232px）で固定表示するかどうか（既定: false、後方互換プロパティ）
    /// </summary>
    public bool IsSidebarPinned { get; set; }

    /// <summary>
    /// 左サイドバーのプレイリスト子項目一覧を展開表示するかどうか（既定: false）
    /// </summary>
    public bool IsSidebarPlaylistsExpanded { get; set; }

    /// <summary>
    /// 左サイドバーへピン留めするプレイリスト ID の順序付きリスト
    /// </summary>
    public List<string> PinnedPlaylistIds
    {
        get => _pinnedPlaylistIds;
        set => _pinnedPlaylistIds = NormalizePinnedPlaylistIds(value);
    }

    /// <summary>
    /// ピン留めプレイリスト ID 一覧を正規化します（null・空文字・空白・不正形式・重複を除外し、登録順を保持）
    /// </summary>
    /// <param name="ids">正規化対象の ID シーケンス</param>
    /// <returns>正規化済みの ID リスト（GUID 文字列）</returns>
    public static List<string> NormalizePinnedPlaylistIds(IEnumerable<string>? ids)
    {
        var normalized = new List<string>();
        if (ids is null)
        {
            return normalized;
        }

        var seen = new HashSet<Guid>();
        foreach (string? rawId in ids)
        {
            if (string.IsNullOrWhiteSpace(rawId))
            {
                continue;
            }

            if (!Guid.TryParse(rawId.Trim(), out Guid parsed) || parsed == Guid.Empty)
            {
                continue;
            }

            if (seen.Add(parsed))
            {
                normalized.Add(parsed.ToString());
            }
        }

        return normalized;
    }

    /// <summary>
    /// 左サイドバーの表示・固定モード（未設定時は <see cref="IsSidebarPinned"/> から後方互換解決）
    /// </summary>
    public SidebarDisplayMode? SidebarMode { get; set; }

    /// <summary>
    /// 後方互換性（旧 <see cref="IsSidebarPinned"/> 設定のみ保存された JSON）を考慮して、
    /// 有効な左サイドバー表示モードを解決します
    /// </summary>
    /// <returns>有効な左サイドバー表示モード</returns>
    public SidebarDisplayMode GetEffectiveSidebarMode()
    {
        if (SidebarMode.HasValue && Enum.IsDefined(SidebarMode.Value))
        {
            return SidebarMode.Value;
        }

        return IsSidebarPinned ? SidebarDisplayMode.PinnedExpanded : SidebarDisplayMode.AutoExpand;
    }

    /// <summary>
    /// 左サイドバー表示モードと後方互換プロパティ <see cref="IsSidebarPinned"/> を同期して設定します
    /// </summary>
    /// <param name="mode">設定する左サイドバー表示モード</param>
    public void SetSidebarMode(SidebarDisplayMode mode)
    {
        SidebarDisplayMode normalized = Enum.IsDefined(mode)
            ? mode
            : SidebarDisplayMode.AutoExpand;
        SidebarMode = normalized;
        IsSidebarPinned = normalized == SidebarDisplayMode.PinnedExpanded;
    }

    /// <summary>
    /// メインウィンドウを常に最前面（Always on Top）に表示するかどうか（既定: false）
    /// </summary>
    public bool IsAlwaysOnTop { get; set; }

    /// <summary>
    /// 中央ワークスペース上部のパンくずリストを表示するかどうか（既定: true）
    /// </summary>
    public bool IsBreadcrumbBarVisible { get; set; } = true;

    /// <summary>
    /// メインウィンドウ最下端のステータスバー（フッター）を表示するかどうか（既定: true）
    /// </summary>
    public bool IsStatusBarVisible { get; set; } = true;

    /// <summary>
    /// イコライザー画面で最後に選択していた表示タブ（"Sliders" または "Curve"）
    /// </summary>
    public string EqualizerSelectedTab { get; set; } = "Sliders";

    /// <summary>
    /// イコライザーのカーブタブ上でリアルタイムスペクトラムを重ね合わせ表示するかどうか
    /// </summary>
    public bool ShowEqualizerSpectrumOverlay { get; set; } = true;

    /// <summary>
    /// ミニプレイヤーの最前面表示の挙動
    /// </summary>
    public MiniPlayerTopmostBehavior MiniPlayerTopmostBehavior { get; set; } = MiniPlayerTopmostBehavior.None;

    /// <summary>
    /// メイン画面最小化時にコンパクトプレイヤーを表示しないかどうか
    /// </summary>
    public bool DisableMiniPlayerOnMinimize { get; set; }

    /// <summary>
    /// ミニプレイヤーのデザイン種別
    /// </summary>
    public MiniPlayerDesignStyle MiniPlayerDesignStyle { get; set; } = MiniPlayerDesignStyle.Standard;

    /// <summary>
    /// 正方形ミニプレイヤーで楽曲再生中にアルバムアートを時計回りに回転させるかどうか
    /// </summary>
    public bool MiniPlayerRotateAlbumArt { get; set; } = true;

    /// <summary>
    /// ミニプレイヤーの前回の表示位置（Y座標）
    /// </summary>
    public double? MiniPlayerTop { get; set; }

    /// <summary>
    /// ミニプレイヤーの前回の表示位置（X座標）
    /// </summary>
    public double? MiniPlayerLeft { get; set; }

    /// <summary>
    /// アプリが非アクティブまたは最小化状態でも登録済みショートカットキーを有効にするかどうか（グローバルショートカット、既定: false）
    /// </summary>
    public bool EnableGlobalShortcuts { get; set; }

    /// <summary>
    /// 再生/一時停止ショートカットキー設定
    /// </summary>
    public ShortcutKeyConfig PlayPauseShortcut { get; set; } = new();

    /// <summary>
    /// 停止ショートカットキー設定
    /// </summary>
    public ShortcutKeyConfig StopShortcut { get; set; } = new();

    /// <summary>
    /// 次へショートカットキー設定
    /// </summary>
    public ShortcutKeyConfig NextShortcut { get; set; } = new();

    /// <summary>
    /// 前へショートカットキー設定
    /// </summary>
    public ShortcutKeyConfig PreviousShortcut { get; set; } = new();

    /// <summary>
    /// ミュートショートカットキー設定
    /// </summary>
    public ShortcutKeyConfig MuteShortcut { get; set; } = new();

    /// <summary>
    /// 音量アップショートカットキー設定
    /// </summary>
    public ShortcutKeyConfig VolumeUpShortcut { get; set; } = new();

    /// <summary>
    /// 音量ダウンショートカットキー設定
    /// </summary>
    public ShortcutKeyConfig VolumeDownShortcut { get; set; } = new();

    /// <summary>
    /// サイドパネル各タブに共通適用されるデフォルトの背景設定
    /// </summary>
    public TabBackgroundConfig DefaultTabBackground
    {
        get => _defaultTabBackground;
        set => _defaultTabBackground = value ?? new TabBackgroundConfig();
    }

    /// <summary>
    /// サイドパネル各タブ（ViewType 名キー）ごとの個別背景設定辞書
    /// </summary>
    public Dictionary<string, TabBackgroundConfig> TabBackgrounds
    {
        get => _tabBackgrounds;
        set
        {
            var normalized = new Dictionary<string, TabBackgroundConfig>(StringComparer.OrdinalIgnoreCase);
            if (value != null)
            {
                foreach (var kvp in value)
                {
                    if (!string.IsNullOrWhiteSpace(kvp.Key) && kvp.Value != null)
                    {
                        normalized[kvp.Key.Trim()] = kvp.Value;
                    }
                }
            }

            _tabBackgrounds = normalized;
        }
    }

    /// <summary>
    /// スペクトラムアナライザ中央ペインの表示モード（Bars / MidSide / Spectrogram、既定: Bars）
    /// </summary>
    public string SpectrumDisplayMode { get; set; } = "Bars";

    /// <summary>
    /// スペクトラムアナライザのピークホールド残像キャップを表示するかどうか（既定: true）
    /// </summary>
    public bool ShowSpectrumPeakHold { get; set; } = true;

    /// <summary>
    /// スペクトラムアナライザの dB 水平グリッド線を表示するかどうか（既定: true）
    /// </summary>
    public bool ShowSpectrumDbGrid { get; set; } = true;

    /// <summary>
    /// スペクトラムドロワーのヘッダー計測表示（支配周波数・FFTスペック・LUFS/CLIP）を表示するかどうか（既定: true）
    /// </summary>
    public bool ShowSpectrumHeaderTelemetry { get; set; } = true;

    /// <summary>
    /// スペクトラムドロワー左ペイン（ゴニオメーター・位相相関・L/R Peak/RMS・クレストファクター）を表示するかどうか（既定: true）
    /// </summary>
    public bool ShowSpectrumLeftMeters { get; set; } = true;

    /// <summary>
    /// スペクトラムドロワー右ペイン（シグナルパス・リミッターGR・スペクトル重心・3帯域比率）を表示するかどうか（既定: true）
    /// </summary>
    public bool ShowSpectrumRightTelemetry { get; set; } = true;

    /// <summary>
    /// スペクトラムドロワー領域の背景画像不透明度（0.0〜1.0、既定: 0.35）
    /// </summary>
    public double SpectrumBackgroundOpacity
    {
        get => _spectrumBackgroundOpacity;
        set => _spectrumBackgroundOpacity = NormalizeSpectrumBackgroundOpacity(value);
    }

    /// <summary>
    /// スペクトラム背景不透明度を有効範囲（0.0〜1.0）へ正規化します
    /// </summary>
    /// <param name="value">正規化対象の不透明度</param>
    /// <returns>正規化済みの不透明度（NaN / Infinity は既定値 0.35）</returns>
    public static double NormalizeSpectrumBackgroundOpacity(double value)
    {
        if (!double.IsFinite(value))
        {
            return DefaultSpectrumBackgroundOpacity;
        }

        return Math.Clamp(value, MinSpectrumBackgroundOpacity, MaxSpectrumBackgroundOpacity);
    }

    /// <summary>
    /// 現在の UI 設定のディープコピーを生成します
    /// </summary>
    /// <returns>複製された <see cref="UiSettings"/> インスタンス</returns>
    public UiSettings Clone() => new()
    {
        Theme = Theme,
        AlbumArtSize = AlbumArtSize,
        LeftColumnWidth = LeftColumnWidth,
        IsSidebarPinned = IsSidebarPinned,
        SidebarMode = SidebarMode,
        IsSidebarPlaylistsExpanded = IsSidebarPlaylistsExpanded,
        PinnedPlaylistIds = NormalizePinnedPlaylistIds(PinnedPlaylistIds),
        IsAlwaysOnTop = IsAlwaysOnTop,
        IsBreadcrumbBarVisible = IsBreadcrumbBarVisible,
        IsStatusBarVisible = IsStatusBarVisible,
        EqualizerSelectedTab = string.IsNullOrWhiteSpace(EqualizerSelectedTab) ? "Sliders" : EqualizerSelectedTab,
        ShowEqualizerSpectrumOverlay = ShowEqualizerSpectrumOverlay,
        MiniPlayerTopmostBehavior = MiniPlayerTopmostBehavior,
        DisableMiniPlayerOnMinimize = DisableMiniPlayerOnMinimize,
        MiniPlayerDesignStyle = MiniPlayerDesignStyle,
        MiniPlayerRotateAlbumArt = MiniPlayerRotateAlbumArt,
        MiniPlayerTop = MiniPlayerTop,
        MiniPlayerLeft = MiniPlayerLeft,
        EnableGlobalShortcuts = EnableGlobalShortcuts,
        PlayPauseShortcut = CloneShortcut(PlayPauseShortcut),
        StopShortcut = CloneShortcut(StopShortcut),
        NextShortcut = CloneShortcut(NextShortcut),
        PreviousShortcut = CloneShortcut(PreviousShortcut),
        MuteShortcut = CloneShortcut(MuteShortcut),
        VolumeUpShortcut = CloneShortcut(VolumeUpShortcut),
        VolumeDownShortcut = CloneShortcut(VolumeDownShortcut),
        DefaultTabBackground = DefaultTabBackground?.Clone() ?? new TabBackgroundConfig(),
        TabBackgrounds = CloneTabBackgrounds(TabBackgrounds),
        SpectrumDisplayMode = string.IsNullOrWhiteSpace(SpectrumDisplayMode) ? "Bars" : SpectrumDisplayMode,
        ShowSpectrumPeakHold = ShowSpectrumPeakHold,
        ShowSpectrumDbGrid = ShowSpectrumDbGrid,
        ShowSpectrumHeaderTelemetry = ShowSpectrumHeaderTelemetry,
        ShowSpectrumLeftMeters = ShowSpectrumLeftMeters,
        ShowSpectrumRightTelemetry = ShowSpectrumRightTelemetry,
        SpectrumBackgroundOpacity = SpectrumBackgroundOpacity,
    };

    private static Dictionary<string, TabBackgroundConfig> CloneTabBackgrounds(Dictionary<string, TabBackgroundConfig>? source)
    {
        var cloned = new Dictionary<string, TabBackgroundConfig>(StringComparer.OrdinalIgnoreCase);
        if (source is not null)
        {
            foreach (var kvp in source)
            {
                if (!string.IsNullOrWhiteSpace(kvp.Key) && kvp.Value is not null)
                {
                    cloned[kvp.Key.Trim()] = kvp.Value.Clone();
                }
            }
        }

        return cloned;
    }

    private static ShortcutKeyConfig CloneShortcut(ShortcutKeyConfig? source) => source is null
        ? new ShortcutKeyConfig()
        : new ShortcutKeyConfig
        {
            Key = source.Key,
            Modifiers = source.Modifiers,
        };
}

/// <summary>
/// UIテーマの種類を表す列挙体
/// </summary>
public enum ThemeType
{
    /// <summary>ダークテーマ</summary>
    Dark,

    /// <summary>ライトテーマ</summary>
    Light,

    /// <summary>システム同期テーマ</summary>
    System
}

/// <summary>
/// アルバム一覧（グリッド表示）におけるアルバムアートの表示サイズ
/// </summary>
public enum AlbumArtGridSize
{
    /// <summary>小サイズ (アート: 100px, カード幅: 110px)</summary>
    Small,

    /// <summary>中サイズ [標準] (アート: 130px, カード幅: 140px)</summary>
    Medium,

    /// <summary>大サイズ (アート: 170px, カード幅: 180px)</summary>
    Large,

    /// <summary>特大サイズ (アート: 210px, カード幅: 220px)</summary>
    ExtraLarge
}

/// <summary>
/// ミニプレイヤーの最前面表示の挙動
/// </summary>
public enum MiniPlayerTopmostBehavior
{
    /// <summary>常に最前面に表示する</summary>
    AlwaysOnTop,

    /// <summary>表示された時のみ最前面とし、他選択で解除</summary>
    OnDisplayOnly,

    /// <summary>最前面に表示しない（通常のウィンドウ）</summary>
    None
}

/// <summary>
/// ミニプレイヤーのデザイン種別
/// </summary>
public enum MiniPlayerDesignStyle
{
    /// <summary>従来の横長長方形デザイン</summary>
    Standard,

    /// <summary>アルバムアートを前面に表示する正方形デザイン</summary>
    SquareAlbumArt
}

/// <summary>
/// ショートカットキーの修飾キーフラグ（WPF ModifierKeys とビット値互換）
/// </summary>
[Flags]
public enum ShortcutModifiers
{
    /// <summary>修飾キーなし</summary>
    None = 0,

    /// <summary>Alt キー</summary>
    Alt = 1,

    /// <summary>Ctrl キー</summary>
    Control = 2,

    /// <summary>Shift キー</summary>
    Shift = 4,

    /// <summary>Windows キー</summary>
    Windows = 8
}

/// <summary>
/// キーボードショートカットの設定を保持するプレゼンテーション層モデル
/// </summary>
public class ShortcutKeyConfig
{
    /// <summary>未割り当てを表すキーコード定数</summary>
    public const int NoneKey = 0;

    /// <summary>対象キーコード（WPF の Key 列挙体の整数値と 1:1 互換、0 は未割り当て）</summary>
    public int Key { get; set; } = NoneKey;

    /// <summary>修飾キーフラグ</summary>
    public ShortcutModifiers Modifiers { get; set; } = ShortcutModifiers.None;
}

/// <summary>
/// 左サイドバーの表示・固定モード
/// </summary>
public enum SidebarDisplayMode
{
    /// <summary>自動展開（通常 50px、マウスホバーで 232px へ一時展開）</summary>
    AutoExpand = 0,

    /// <summary>常時展開固定（常に 232px、本文左余白も 232px へ連動）</summary>
    PinnedExpanded = 1,

    /// <summary>常時閉・折りたたみ固定（常に 50px、マウスホバーしても展開しない）</summary>
    PinnedCollapsed = 2
}
