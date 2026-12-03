using System;
using System.Globalization;
using AudioEffector.Domain.Entities;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// 最近スキャンしたフォルダ履歴項目を表す表示用 ViewModel
/// </summary>
public class FolderHistoryItemViewModel : ViewModelBase
{
    private string _path;
    private DateTime _lastScannedAtUtc;
    private bool _isCurrent;
    private bool _isPinned;

    /// <summary>
    /// スキャンされたフォルダの正規化済みパスを取得します
    /// </summary>
    public string Path
    {
        get => _path;
        private set
        {
            string normalized = QuickAccessFolderEntry.NormalizeFolderPath(value);
            if (SetProperty(ref _path, normalized))
            {
                OnPropertyChanged(nameof(DisplayName));
            }
        }
    }

    /// <summary>
    /// 画面表示用のフォルダ名を取得します
    /// </summary>
    public string DisplayName => QuickAccessFolderEntry.GetFallbackFolderName(_path);

    /// <summary>
    /// 最終スキャン日時（UTC）を取得または設定します
    /// </summary>
    public DateTime LastScannedAtUtc
    {
        get => _lastScannedAtUtc;
        set
        {
            if (SetProperty(ref _lastScannedAtUtc, value))
            {
                OnPropertyChanged(nameof(FormattedLastScannedAt));
            }
        }
    }

    /// <summary>
    /// ローカル時刻へ変換した最終スキャン日時文字列を取得します
    /// </summary>
    public string FormattedLastScannedAt => _lastScannedAtUtc == default
        ? string.Empty
        : _lastScannedAtUtc.ToLocalTime().ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// 現在の指定済みフォルダと一致するかどうかを取得または設定します
    /// </summary>
    public bool IsCurrent
    {
        get => _isCurrent;
        set => SetProperty(ref _isCurrent, value);
    }

    /// <summary>
    /// クイックアクセスに登録済みかどうかを取得または設定します
    /// </summary>
    public bool IsPinned
    {
        get => _isPinned;
        set => SetProperty(ref _isPinned, value);
    }

    /// <summary>
    /// 指定されたパスと最終スキャン日時で <see cref="FolderHistoryItemViewModel"/> を初期化します
    /// </summary>
    /// <param name="path">フォルダパス</param>
    /// <param name="lastScannedAtUtc">最終スキャン日時（UTC）</param>
    /// <param name="isCurrent">現在の指定済みフォルダと一致するかどうか</param>
    /// <param name="isPinned">クイックアクセスに登録済みかどうか</param>
    public FolderHistoryItemViewModel(
        string path,
        DateTime lastScannedAtUtc,
        bool isCurrent = false,
        bool isPinned = false)
    {
        _path = QuickAccessFolderEntry.NormalizeFolderPath(path);
        _lastScannedAtUtc = lastScannedAtUtc;
        _isCurrent = isCurrent;
        _isPinned = isPinned;
    }

    /// <summary>
    /// 永続化用の <see cref="RecentScannedFolderEntry"/> へ変換します
    /// </summary>
    /// <returns>変換された <see cref="RecentScannedFolderEntry"/></returns>
    public RecentScannedFolderEntry ToEntity() => new()
    {
        Path = Path,
        LastScannedAtUtc = LastScannedAtUtc,
    };
}
