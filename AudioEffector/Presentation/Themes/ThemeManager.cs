using System;
using System.Linq;
using System.Threading;
using System.Windows;
using AudioEffector.Presentation.Settings;
using Microsoft.Win32;

namespace AudioEffector.Presentation.Themes;

/// <summary>
/// アプリケーションのUIテーマ（Dark / Light / System連動）の切り替えを管理するクラス
/// </summary>
public class ThemeManager
{
    private const string RegistryKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string RegistryValueName = "AppsUseLightTheme";

    private static int _currentEffectiveTheme = -1;

    /// <summary>
    /// 実効テーマ（<see cref="ThemeType.Dark"/> または <see cref="ThemeType.Light"/>）が適用・変更された際に発生します
    /// </summary>
    public static event EventHandler<ThemeType>? ThemeChanged;

    /// <summary>
    /// 指定されたテーマ設定（System 連動を含む）を実効テーマ（Dark または Light）へ解決します
    /// </summary>
    /// <param name="theme">設定されたテーマ種別</param>
    /// <returns>実際に適用されるテーマ（<see cref="ThemeType.Dark"/> または <see cref="ThemeType.Light"/>）</returns>
    public static ThemeType ResolveEffectiveTheme(ThemeType theme)
    {
        return theme == ThemeType.System ? GetSystemTheme() : theme;
    }

    /// <summary>
    /// 現在アプリケーションへ適用されている実効テーマ（Dark または Light）を取得します
    /// </summary>
    /// <returns>現在の実効テーマ（未適用時はリソース辞書または OS テーマ設定から判定）</returns>
    public static ThemeType GetCurrentEffectiveTheme()
    {
        int cachedTheme = Volatile.Read(ref _currentEffectiveTheme);
        if (cachedTheme >= 0)
        {
            return (ThemeType)cachedTheme;
        }

        System.Windows.Application? app = System.Windows.Application.Current;
        if (app?.Dispatcher?.CheckAccess() == true)
        {
            var mergedDictionaries = app.Resources?.MergedDictionaries;
            if (mergedDictionaries != null)
            {
                foreach (ResourceDictionary dictionary in mergedDictionaries)
                {
                    string? source = dictionary.Source?.OriginalString;
                    if (source == null)
                    {
                        continue;
                    }

                    if (source.EndsWith("LightTheme.xaml", StringComparison.Ordinal))
                    {
                        return ThemeType.Light;
                    }

                    if (source.EndsWith("DarkTheme.xaml", StringComparison.Ordinal))
                    {
                        return ThemeType.Dark;
                    }
                }
            }
        }

        return ResolveEffectiveTheme(ThemeType.System);
    }

    /// <summary>
    /// 指定されたテーマをアプリケーションリソースに適用します
    /// </summary>
    /// <param name="theme">適用するテーマの種類</param>
    public static void ApplyTheme(ThemeType theme)
    {
        ThemeType themeToApply = ResolveEffectiveTheme(theme);

        string themeFileName = themeToApply == ThemeType.Light ? "LightTheme.xaml" : "DarkTheme.xaml";
        Uri themeUri = new Uri($"pack://application:,,,/AudioEffector;component/Presentation/Themes/{themeFileName}");

        var existingThemeDict = System.Windows.Application.Current.Resources.MergedDictionaries
            .FirstOrDefault(d => d.Source != null && (d.Source.OriginalString.EndsWith("DarkTheme.xaml", StringComparison.Ordinal) || d.Source.OriginalString.EndsWith("LightTheme.xaml", StringComparison.Ordinal)));

        if (existingThemeDict != null)
        {
            System.Windows.Application.Current.Resources.MergedDictionaries.Remove(existingThemeDict);
        }

        ResourceDictionary newThemeDict = new ResourceDictionary { Source = themeUri };
        System.Windows.Application.Current.Resources.MergedDictionaries.Add(newThemeDict);

        Volatile.Write(ref _currentEffectiveTheme, (int)themeToApply);
        ThemeChanged?.Invoke(null, themeToApply);
    }

    private static ThemeType GetSystemTheme()
    {
        try
        {
            using (RegistryKey? key = Registry.CurrentUser.OpenSubKey(RegistryKeyPath))
            {
                if (key != null)
                {
                    object? registryValueObject = key.GetValue(RegistryValueName);
                    if (registryValueObject != null)
                    {
                        int registryValue = (int)registryValueObject;
                        return registryValue > 0 ? ThemeType.Light : ThemeType.Dark;
                    }
                }
            }
        }
        catch
        {
            // Fallback to dark theme on error
        }

        return ThemeType.Dark;
    }
}
