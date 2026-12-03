using AudioEffector.Domain.Entities;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// フォルダ管理画面のクイックアクセス項目を表す表示用 ViewModel
/// </summary>
public class QuickAccessFolderItemViewModel : ViewModelBase
{
    private string _name;
    private string _path;
    private bool _isCurrent;

    /// <summary>
    /// クイックアクセス表示名を取得または設定します
    /// </summary>
    public string Name
    {
        get => _name;
        set
        {
            string normalized = value?.Trim() ?? string.Empty;
            if (SetProperty(ref _name, normalized))
            {
                OnPropertyChanged(nameof(DisplayName));
            }
        }
    }

    /// <summary>
    /// 登録フォルダの正規化済みパスを取得します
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
    /// 画面表示用の名称（未設定時はフォルダ末尾名へフォールバック）を取得します
    /// </summary>
    public string DisplayName => !string.IsNullOrWhiteSpace(_name)
        ? _name
        : QuickAccessFolderEntry.GetFallbackFolderName(_path);

    /// <summary>
    /// 現在の指定済みフォルダと一致するかどうかを取得または設定します
    /// </summary>
    public bool IsCurrent
    {
        get => _isCurrent;
        set => SetProperty(ref _isCurrent, value);
    }

    /// <summary>
    /// 指定された名称とパスで <see cref="QuickAccessFolderItemViewModel"/> を初期化します
    /// </summary>
    /// <param name="name">表示名</param>
    /// <param name="path">フォルダパス</param>
    /// <param name="isCurrent">現在の指定済みフォルダと一致するかどうか</param>
    public QuickAccessFolderItemViewModel(string name, string path, bool isCurrent = false)
    {
        _path = QuickAccessFolderEntry.NormalizeFolderPath(path);
        string trimmed = name?.Trim() ?? string.Empty;
        _name = string.IsNullOrEmpty(trimmed)
            ? QuickAccessFolderEntry.GetFallbackFolderName(_path)
            : trimmed;
        _isCurrent = isCurrent;
    }

    /// <summary>
    /// 永続化用の <see cref="QuickAccessFolderEntry"/> へ変換します
    /// </summary>
    /// <returns>変換された <see cref="QuickAccessFolderEntry"/></returns>
    public QuickAccessFolderEntry ToEntity() => new()
    {
        Name = DisplayName,
        Path = Path,
    };
}
