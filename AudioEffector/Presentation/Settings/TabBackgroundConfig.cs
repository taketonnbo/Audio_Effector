using System;

namespace AudioEffector.Presentation.Settings;

/// <summary>
/// サイドパネル各タブのメインコンテンツ領域に表示する背景の種類を表す列挙体
/// </summary>
public enum TabBackgroundType
{
    /// <summary>背景なし（テーマの標準背景を使用）</summary>
    Default = 0,

    /// <summary>ユーザーが指定したカスタム画像ファイルを表示</summary>
    CustomImage = 1,

    /// <summary>現在再生中楽曲のアルバムアートを表示</summary>
    AlbumArt = 2
}

/// <summary>
/// サイドパネル各タブの背景表示設定を保持するプレゼンテーション層モデルクラス
/// </summary>
public class TabBackgroundConfig
{
    /// <summary>不透明度の最小値</summary>
    public const double MinOpacity = 0.0;

    /// <summary>不透明度の最大値</summary>
    public const double MaxOpacity = 1.0;

    /// <summary>不透明度の既定値</summary>
    public const double DefaultOpacity = 0.35;

    /// <summary>ぼかし半径の最小値</summary>
    public const double MinBlurRadius = 0.0;

    /// <summary>ぼかし半径の最大値</summary>
    public const double MaxBlurRadius = 50.0;

    /// <summary>ぼかし半径の既定値</summary>
    public const double DefaultBlurRadius = 12.0;

    private TabBackgroundType _backgroundType = TabBackgroundType.Default;
    private string? _imagePath;
    private double _opacity = DefaultOpacity;
    private double _blurRadius = DefaultBlurRadius;

    /// <summary>
    /// 背景の種類を取得または設定します（未定義値は <see cref="TabBackgroundType.Default"/> へフォールバック）
    /// </summary>
    public TabBackgroundType BackgroundType
    {
        get => Enum.IsDefined(_backgroundType) ? _backgroundType : TabBackgroundType.Default;
        set => _backgroundType = Enum.IsDefined(value) ? value : TabBackgroundType.Default;
    }

    /// <summary>
    /// カスタム背景画像のファイルパスを取得または設定します（空白のみの場合は null に正規化）
    /// </summary>
    public string? ImagePath
    {
        get => _imagePath;
        set => _imagePath = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    /// <summary>
    /// 背景画像の不透明度（0.0〜1.0）を取得または設定します（範囲外・非数は安全値へクランプ）
    /// </summary>
    public double Opacity
    {
        get => _opacity;
        set => _opacity = double.IsFinite(value)
            ? Math.Clamp(value, MinOpacity, MaxOpacity)
            : DefaultOpacity;
    }

    /// <summary>
    /// 背景画像のぼかし半径（0.0〜50.0）を取得または設定します（範囲外・非数は安全値へクランプ）
    /// </summary>
    public double BlurRadius
    {
        get => _blurRadius;
        set => _blurRadius = double.IsFinite(value)
            ? Math.Clamp(value, MinBlurRadius, MaxBlurRadius)
            : DefaultBlurRadius;
    }

    /// <summary>
    /// 現在の設定内容を複製した新しいインスタンスを返します
    /// </summary>
    /// <returns>複製された <see cref="TabBackgroundConfig"/> インスタンス</returns>
    public TabBackgroundConfig Clone()
    {
        return new TabBackgroundConfig
        {
            BackgroundType = BackgroundType,
            ImagePath = ImagePath,
            Opacity = Opacity,
            BlurRadius = BlurRadius
        };
    }

    /// <summary>
    /// 指定された設定と内容が等しいかどうかを判定します
    /// </summary>
    /// <param name="other">比較対象の背景設定</param>
    /// <returns>全項目が一致する場合は true</returns>
    public bool ContentEquals(TabBackgroundConfig? other)
    {
        if (other is null)
        {
            return false;
        }

        return BackgroundType == other.BackgroundType
            && string.Equals(ImagePath, other.ImagePath, StringComparison.OrdinalIgnoreCase)
            && Math.Abs(Opacity - other.Opacity) < 0.0001
            && Math.Abs(BlurRadius - other.BlurRadius) < 0.0001;
    }
}
