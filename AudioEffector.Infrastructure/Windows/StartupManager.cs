using System;
using System.Diagnostics;
using AudioEffector.Application.Common;
using Microsoft.Win32;

namespace AudioEffector.Infrastructure.Windows;

/// <summary>
/// WindowsのOS自動起動設定を管理するクラス
/// </summary>
public static class StartupManager
{
    private const string RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "AudioEffector";

    /// <summary>
    /// WindowsのOS起動時の自動起動状態を設定します。
    /// </summary>
    /// <param name="enable">有効にする場合は true、無効にする場合は false</param>
    public static void SetAutoStart(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);
            if (key == null) return;

            if (enable)
            {
                var exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    // 空白を含むインストールパス（Program Files 等）での誤解釈・Unquoted Path リスクを防ぐため引用符で囲んで登録
                    key.SetValue(AppName, FormatAutoStartCommand(exePath));
                }
            }
            else
            {
                // レジストリから削除（値が存在しなくても例外は発生しない）
                key.DeleteValue(AppName, false);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"自動起動の設定に失敗しました: {ex.Message}");
        }
    }
    /// <summary>
    /// レジストリの Run キーへ登録する実行ファイルコマンド文字列をダブルクォートで整形します。
    /// </summary>
    /// <param name="exePath">実行ファイルのパス。</param>
    /// <returns>両端をダブルクォートで囲んだコマンド文字列。</returns>
    internal static string FormatAutoStartCommand(string exePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(exePath);

        string trimmed = exePath.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
        {
            return trimmed;
        }

        return $"\"{trimmed}\"";
    }
}

/// <summary>
/// <see cref="IStartupManager"/> の Windows レジストリ実装
/// </summary>
public sealed class WindowsStartupManager : IStartupManager
{
    /// <inheritdoc />
    public void SetAutoStart(bool enable) => StartupManager.SetAutoStart(enable);
}
