using System;
using System.Diagnostics;
using AudioEffector.Application.Common;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// アプリケーション設定から機器転送時の変換・`.lrc` 同梱オプションを安全に解決するヘルパー
/// </summary>
public static class DeviceTransferOptionsHelper
{
    /// <summary>
    /// 現在の設定から音声フォーマット変換オプションを取得します
    /// </summary>
    /// <param name="settingsService">設定サービス（任意）</param>
    /// <returns>音声フォーマット変換オプション</returns>
    public static AudioTranscodeOptions GetTranscodeOptions(ISettingsService? settingsService)
        => ResolveTransferOptions(settingsService).TranscodeOptions;

    /// <summary>
    /// 現在の設定から種別別 `.lrc` 歌詞ファイル同梱転送オプションを取得します
    /// </summary>
    /// <param name="settingsService">設定サービス（任意）</param>
    /// <returns>種別別 `.lrc` 同梱転送オプション</returns>
    public static LrcTransferOptions GetLrcTransferOptions(ISettingsService? settingsService)
        => ResolveTransferOptions(settingsService).LrcTransferOptions;

    /// <summary>
    /// 現在の設定から音声フォーマット変換オプションおよび種別別 `.lrc` 同梱転送オプションを一括取得します
    /// </summary>
    /// <param name="settingsService">設定サービス（任意）</param>
    /// <returns>変換オプションと LRC 同梱オプションのタプル</returns>
    public static (AudioTranscodeOptions TranscodeOptions, LrcTransferOptions LrcTransferOptions) ResolveTransferOptions(
        ISettingsService? settingsService)
    {
        if (settingsService == null)
        {
            return (new AudioTranscodeOptions(), new LrcTransferOptions());
        }

        try
        {
            var settings = SettingsServiceSyncBridge.LoadSettings(settingsService);
            if (settings == null)
            {
                return (new AudioTranscodeOptions(), new LrcTransferOptions());
            }

            var transcodeOptions = new AudioTranscodeOptions
            {
                ConvertMp4ToM4a = settings.DeviceTransfer.ConvertMp4ToM4a,
                ConvertFlacToMp3 = settings.DeviceTransfer.ConvertFlacToMp3
            };
            var lrcTransferOptions = LrcTransferOptions.FromSettings(settings);
            return (transcodeOptions, lrcTransferOptions);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"転送設定の読み込みに失敗したため既定値へフォールバックします: {ex.Message}");
            return (new AudioTranscodeOptions(), new LrcTransferOptions());
        }
    }
}
