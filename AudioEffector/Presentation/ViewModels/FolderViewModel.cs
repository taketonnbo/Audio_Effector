using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// フォルダー選択、クイックアクセス登録・命名、最近スキャンしたフォルダ履歴、
/// および指定済みフォルダの差分再スキャン・ライブラリ同期を管理するViewModel
/// </summary>
public class FolderViewModel : ViewModelBase, IDisposable
{
    private const string UNSET_FOLDER_DISPLAY_TEXT = "未設定（フォルダが選択されていません）";

    private readonly ISettingsService _settingsService;
    private readonly LibraryViewModel? _libraryViewModel;
    private readonly Action<string>? _loadLibraryCallback;
    private readonly Func<string?, string?> _selectFolderDialog;
    private readonly Func<string, string, string?> _promptNameDialog;
    private readonly IDialogService _dialogService;
    private readonly IToastService? _toastService;
    private readonly IFileSystemService _fileSystemService;

    private string _currentFolderPath = string.Empty;
    private string? _lastInitiatedScanPath;
    private bool _isScanning;
    private double _scanProgress;
    private string _scanStatusText = string.Empty;
    private bool _disposed;

    /// <summary>
    /// 現在アプリに登録されているスキャン対象フォルダパスを取得または設定します
    /// </summary>
    public string CurrentFolderPath
    {
        get => _currentFolderPath;
        set
        {
            string normalized = QuickAccessFolderEntry.NormalizeFolderPath(value);
            if (SetProperty(ref _currentFolderPath, normalized))
            {
                OnPropertyChanged(nameof(HasCurrentFolderPath));
                OnPropertyChanged(nameof(DisplayFolderPath));
                UpdateFolderItemStates();
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    /// <summary>
    /// スキャン対象フォルダが設定されているかどうかを取得します
    /// </summary>
    public bool HasCurrentFolderPath => !string.IsNullOrWhiteSpace(_currentFolderPath);

    /// <summary>
    /// 画面表示用のフォルダパス文字列（未設定時は案内文言）を取得します
    /// </summary>
    public string DisplayFolderPath => HasCurrentFolderPath ? _currentFolderPath : UNSET_FOLDER_DISPLAY_TEXT;

    /// <summary>
    /// 現在の指定済みフォルダがクイックアクセスに登録済みかどうかを取得します
    /// </summary>
    public bool IsCurrentFolderPinned =>
        HasCurrentFolderPath && QuickAccessFolders.Any(item => ArePathsEqual(item.Path, _currentFolderPath));

    /// <summary>
    /// 登録済みのクイックアクセスフォルダ一覧を取得します
    /// </summary>
    public ObservableCollection<QuickAccessFolderItemViewModel> QuickAccessFolders { get; } = new();

    /// <summary>
    /// クイックアクセスフォルダが1件以上登録されているかどうかを取得します
    /// </summary>
    public bool HasQuickAccessFolders => QuickAccessFolders.Count > 0;

    /// <summary>
    /// 最近スキャンしたフォルダ履歴一覧（新しい順）を取得します
    /// </summary>
    public ObservableCollection<FolderHistoryItemViewModel> RecentScannedFolders { get; } = new();

    /// <summary>
    /// 最近スキャンしたフォルダ履歴が1件以上存在するかどうかを取得します
    /// </summary>
    public bool HasRecentScannedFolders => RecentScannedFolders.Count > 0;

    /// <summary>
    /// 現在スキャン処理を実行中かどうかを取得します
    /// </summary>
    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (SetProperty(ref _isScanning, value))
            {
                OnPropertyChanged(nameof(IsIndeterminateProgress));
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    /// <summary>
    /// スキャン進捗率（0.0〜1.0）を取得します
    /// </summary>
    public double ScanProgress
    {
        get => _scanProgress;
        private set
        {
            double clamped = Math.Clamp(value, 0.0, 1.0);
            if (SetProperty(ref _scanProgress, clamped))
            {
                OnPropertyChanged(nameof(ScanProgressPercent));
                OnPropertyChanged(nameof(IsIndeterminateProgress));
            }
        }
    }

    /// <summary>
    /// スキャン進捗のパーセント値（0〜100）を取得します
    /// </summary>
    public int ScanProgressPercent => (int)Math.Round(_scanProgress * 100.0);

    /// <summary>
    /// プログレスバーを不確定（Indeterminate）アニメーション表示にするかどうかを取得します
    /// </summary>
    public bool IsIndeterminateProgress => _isScanning && _scanProgress <= 0.0;

    /// <summary>
    /// スキャン状態または同期結果を表すステータステキストを取得します
    /// </summary>
    public string ScanStatusText
    {
        get => _scanStatusText;
        private set => SetProperty(ref _scanStatusText, value ?? string.Empty);
    }

    /// <summary>
    /// フォルダ選択のみを行うコマンド（SELECT FOLDER）を取得します
    /// </summary>
    public ICommand SelectFolderCommand { get; }

    /// <summary>
    /// フォルダ選択コマンド（既存バインディング互換エイリアス）を取得します
    /// </summary>
    public ICommand OpenFolderCommand { get; }

    /// <summary>
    /// フォルダ選択ダイアログを開き、新たに指定したフォルダをスキャン・登録するコマンドを取得します
    /// </summary>
    public ICommand ScanNewFolderCommand { get; }

    /// <summary>
    /// 現在指定済みのフォルダを再スキャンし、ライブラリを最新状態へ同期するコマンドを取得します
    /// </summary>
    public ICommand RescanCurrentFolderCommand { get; }

    /// <summary>
    /// フォルダ選択ダイアログと名称入力ダイアログから新しいクイックアクセスフォルダを登録するコマンドを取得します
    /// </summary>
    public ICommand AddQuickAccessFolderCommand { get; }

    /// <summary>
    /// 現在の指定済みフォルダをクイックアクセスへ登録するコマンドを取得します
    /// </summary>
    public ICommand PinCurrentFolderToQuickAccessCommand { get; }

    /// <summary>
    /// 最近スキャンしたフォルダ履歴項目をクイックアクセスへ登録するコマンドを取得します
    /// </summary>
    public ICommand PinRecentFolderToQuickAccessCommand { get; }

    /// <summary>
    /// 登録済みクイックアクセスフォルダの表示名を変更するコマンドを取得します
    /// </summary>
    public ICommand RenameQuickAccessFolderCommand { get; }

    /// <summary>
    /// 登録済みクイックアクセスフォルダを削除するコマンドを取得します
    /// </summary>
    public ICommand RemoveQuickAccessFolderCommand { get; }

    /// <summary>
    /// 指定したクイックアクセスフォルダへ切り替えてスキャンを実行するコマンドを取得します
    /// </summary>
    public ICommand ScanQuickAccessFolderCommand { get; }

    /// <summary>
    /// 最近スキャンしたフォルダ履歴項目へ切り替えて再スキャンを実行するコマンドを取得します
    /// </summary>
    public ICommand ScanRecentFolderCommand { get; }

    /// <summary>
    /// 最近スキャンしたフォルダ履歴から個別項目を削除するコマンドを取得します
    /// </summary>
    public ICommand RemoveRecentFolderCommand { get; }

    /// <summary>
    /// 最近スキャンしたフォルダ履歴を全件クリアするコマンドを取得します
    /// </summary>
    public ICommand ClearRecentFoldersCommand { get; }

    /// <summary>
    /// LibraryViewModelと連携してFolderViewModelを初期化します
    /// </summary>
    /// <param name="settingsService">設定サービス</param>
    /// <param name="libraryViewModel">ライブラリViewModel</param>
    /// <param name="selectFolderDialog">フォルダ選択ダイアログ関数（テスト用差し替え可、省略時はOpenFolderDialogを使用）</param>
    /// <param name="promptNameDialog">クイックアクセス名称入力ダイアログ関数（テスト用差し替え可、省略時はInputBoxを使用）</param>
    /// <param name="dialogService">確認ダイアログサービス（省略時はDIまたは既定実装を使用）</param>
    /// <param name="toastService">トースト通知サービス（省略可）</param>
    /// <param name="fileSystemService">ファイルシステム操作サービス（省略可）</param>
    public FolderViewModel(
        ISettingsService settingsService,
        LibraryViewModel libraryViewModel,
        Func<string?, string?>? selectFolderDialog = null,
        Func<string, string, string?>? promptNameDialog = null,
        IDialogService? dialogService = null,
        IToastService? toastService = null,
        IFileSystemService? fileSystemService = null)
        : this(
            settingsService,
            libraryViewModel ?? throw new ArgumentNullException(nameof(libraryViewModel)),
            loadLibraryCallback: null,
            selectFolderDialog,
            promptNameDialog,
            dialogService,
            toastService,
            fileSystemService)
    {
    }

    /// <summary>
    /// コールバックデリゲートを指定してFolderViewModelを初期化します
    /// </summary>
    /// <param name="settingsService">設定サービス</param>
    /// <param name="loadLibraryCallback">フォルダスキャンを実行するコールバック</param>
    /// <param name="selectFolderDialog">フォルダ選択ダイアログ関数（テスト用差し替え可、省略時はOpenFolderDialogを使用）</param>
    /// <param name="promptNameDialog">クイックアクセス名称入力ダイアログ関数（テスト用差し替え可、省略時はInputBoxを使用）</param>
    /// <param name="dialogService">確認ダイアログサービス（省略時はDIまたは既定実装を使用）</param>
    /// <param name="toastService">トースト通知サービス（省略可）</param>
    /// <param name="fileSystemService">ファイルシステム操作サービス（省略可）</param>
    public FolderViewModel(
        ISettingsService settingsService,
        Action<string> loadLibraryCallback,
        Func<string?, string?>? selectFolderDialog = null,
        Func<string, string, string?>? promptNameDialog = null,
        IDialogService? dialogService = null,
        IToastService? toastService = null,
        IFileSystemService? fileSystemService = null)
        : this(
            settingsService,
            libraryViewModel: null,
            loadLibraryCallback ?? throw new ArgumentNullException(nameof(loadLibraryCallback)),
            selectFolderDialog,
            promptNameDialog,
            dialogService,
            toastService,
            fileSystemService)
    {
    }

    private FolderViewModel(
        ISettingsService settingsService,
        LibraryViewModel? libraryViewModel,
        Action<string>? loadLibraryCallback,
        Func<string?, string?>? selectFolderDialog,
        Func<string, string, string?>? promptNameDialog,
        IDialogService? dialogService,
        IToastService? toastService,
        IFileSystemService? fileSystemService)
    {
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _libraryViewModel = libraryViewModel;
        _loadLibraryCallback = loadLibraryCallback;
        _selectFolderDialog = selectFolderDialog ?? ShowOpenFolderDialog;
        _promptNameDialog = promptNameDialog ?? ShowInputNameDialog;
        _dialogService = dialogService
            ?? App.ServiceProvider?.GetService<IDialogService>()
            ?? new DialogService();
        _toastService = toastService ?? App.ServiceProvider?.GetService<IToastService>();
        _fileSystemService = fileSystemService
            ?? App.ServiceProvider?.GetService<IFileSystemService>()
            ?? DefaultFileSystemService.Instance;

        var initialSettings = SettingsSyncRunner.LoadSettings(_settingsService);
        _currentFolderPath = QuickAccessFolderEntry.NormalizeFolderPath(initialSettings?.Library.LastLibraryPath?.Value);
        LoadFolderCollections(initialSettings);

        if (_libraryViewModel != null)
        {
            _isScanning = _libraryViewModel.IsLoading;
            _scanProgress = _libraryViewModel.ScanProgress;
            _libraryViewModel.PropertyChanged += OnLibraryViewModelPropertyChanged;
            _libraryViewModel.LibrarySynced += OnLibrarySynced;
        }

        SelectFolderCommand = new RelayCommand(_ => SelectFolderOnly(), _ => !IsScanning);
        OpenFolderCommand = SelectFolderCommand;
        ScanNewFolderCommand = new RelayCommand(_ => ScanNewFolder(), _ => !IsScanning);
        RescanCurrentFolderCommand = new RelayCommand(_ => RescanCurrentFolder(), _ => HasCurrentFolderPath && !IsScanning);

        AddQuickAccessFolderCommand = new RelayCommand(_ => AddQuickAccessFolder(), _ => !IsScanning);
        PinCurrentFolderToQuickAccessCommand = new RelayCommand(_ => PinCurrentFolderToQuickAccess(), _ => HasCurrentFolderPath && !IsScanning);
        PinRecentFolderToQuickAccessCommand = new RelayCommand(
            param => PinRecentFolderToQuickAccess(param as FolderHistoryItemViewModel),
            param => !IsScanning && param is FolderHistoryItemViewModel);
        RenameQuickAccessFolderCommand = new RelayCommand(
            param => RenameQuickAccessFolder(param as QuickAccessFolderItemViewModel),
            param => param is QuickAccessFolderItemViewModel);
        RemoveQuickAccessFolderCommand = new RelayCommand(
            param => RemoveQuickAccessFolder(param as QuickAccessFolderItemViewModel),
            param => param is QuickAccessFolderItemViewModel);
        ScanQuickAccessFolderCommand = new RelayCommand(
            param => ScanQuickAccessFolder(param as QuickAccessFolderItemViewModel),
            param => !IsScanning && param is QuickAccessFolderItemViewModel);

        ScanRecentFolderCommand = new RelayCommand(
            param => ScanRecentFolder(param as FolderHistoryItemViewModel),
            param => !IsScanning && param is FolderHistoryItemViewModel);
        RemoveRecentFolderCommand = new RelayCommand(
            param => RemoveRecentFolder(param as FolderHistoryItemViewModel),
            param => param is FolderHistoryItemViewModel);
        ClearRecentFoldersCommand = new RelayCommand(_ => ClearRecentFolders(), _ => HasRecentScannedFolders);
    }

    /// <summary>
    /// フォルダ選択ダイアログを開き、選択されたパスを設定へ保存します（スキャンは実行しません）
    /// </summary>
    public void SelectFolderOnly()
    {
        if (IsScanning)
        {
            return;
        }

        string? selectedPath = _selectFolderDialog(HasCurrentFolderPath ? CurrentFolderPath : null);
        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            return;
        }

        PersistSelectedFolderPath(selectedPath);
        ScanStatusText = "スキャン対象フォルダを変更しました。「指定済みのフォルダをスキャン」でライブラリと同期できます。";
    }

    /// <summary>
    /// フォルダ選択ダイアログを開き、新たに指定されたフォルダを保存して即時スキャンを実行します
    /// </summary>
    public void ScanNewFolder()
    {
        if (IsScanning)
        {
            return;
        }

        string? selectedPath = _selectFolderDialog(HasCurrentFolderPath ? CurrentFolderPath : null);
        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            return;
        }

        ExecuteFolderScan(selectedPath, persistLastLibraryPath: true);
    }

    /// <summary>
    /// 現在指定済みのフォルダを再スキャンし、追加・削除された楽曲やアルバムをライブラリへ差分同期します
    /// </summary>
    public void RescanCurrentFolder()
    {
        if (IsScanning || !HasCurrentFolderPath)
        {
            return;
        }

        if (!_fileSystemService.DirectoryExists(CurrentFolderPath))
        {
            ScanStatusText = "指定済みのフォルダが見つかりません。フォルダの存在を確認するか、新しくフォルダを選択してください。";
            return;
        }

        ExecuteFolderScan(CurrentFolderPath, persistLastLibraryPath: false);
    }

    /// <summary>
    /// フォルダ選択ダイアログでフォルダを選び、表示名を入力してクイックアクセスへ登録します
    /// </summary>
    public void AddQuickAccessFolder()
    {
        if (IsScanning)
        {
            return;
        }

        string? selectedPath = _selectFolderDialog(HasCurrentFolderPath ? CurrentFolderPath : null);
        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            return;
        }

        RegisterQuickAccessFolderWithPrompt(selectedPath);
    }

    /// <summary>
    /// 現在の指定済みフォルダに名称を付けてクイックアクセスへ登録します
    /// </summary>
    public void PinCurrentFolderToQuickAccess()
    {
        if (IsScanning || !HasCurrentFolderPath)
        {
            return;
        }

        RegisterQuickAccessFolderWithPrompt(CurrentFolderPath);
    }

    /// <summary>
    /// 最近スキャンしたフォルダ履歴項目に名称を付けてクイックアクセスへ登録します
    /// </summary>
    /// <param name="recentItem">登録対象の履歴項目</param>
    public void PinRecentFolderToQuickAccess(FolderHistoryItemViewModel? recentItem)
    {
        if (IsScanning || recentItem is null || string.IsNullOrWhiteSpace(recentItem.Path))
        {
            return;
        }

        RegisterQuickAccessFolderWithPrompt(recentItem.Path);
    }

    /// <summary>
    /// 登録済みクイックアクセス項目の表示名を変更します
    /// </summary>
    /// <param name="item">名称変更対象のクイックアクセス項目</param>
    public void RenameQuickAccessFolder(QuickAccessFolderItemViewModel? item)
    {
        if (item is null || !QuickAccessFolders.Contains(item))
        {
            return;
        }

        string? newName = _promptNameDialog(
            "クイックアクセスフォルダの表示名を入力してください。",
            item.DisplayName);
        if (newName is null)
        {
            return;
        }

        string trimmed = newName.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            ScanStatusText = "クイックアクセス名は空にできません。";
            _toastService?.ShowWarning("クイックアクセス名は空にできません。");
            return;
        }

        item.Name = trimmed;
        PersistQuickAccessFolders();
        ScanStatusText = $"クイックアクセス名を「{item.DisplayName}」に変更しました。";
        _toastService?.ShowSuccess($"クイックアクセス名を「{item.DisplayName}」に変更しました");
    }

    /// <summary>
    /// 登録済みクイックアクセス項目を削除します
    /// </summary>
    /// <param name="item">削除対象のクイックアクセス項目</param>
    public void RemoveQuickAccessFolder(QuickAccessFolderItemViewModel? item)
    {
        if (item is null || !QuickAccessFolders.Remove(item))
        {
            return;
        }

        PersistQuickAccessFolders();
        OnPropertyChanged(nameof(HasQuickAccessFolders));
        UpdateFolderItemStates();
        CommandManager.InvalidateRequerySuggested();
        ScanStatusText = $"クイックアクセスから「{item.DisplayName}」を削除しました。";
        _toastService?.ShowInfo($"クイックアクセスから「{item.DisplayName}」を削除しました");
    }

    /// <summary>
    /// 指定されたクイックアクセスフォルダへ切り替え、即時スキャンを実行します
    /// </summary>
    /// <param name="item">スキャン対象のクイックアクセス項目</param>
    public void ScanQuickAccessFolder(QuickAccessFolderItemViewModel? item)
    {
        if (IsScanning || item is null || string.IsNullOrWhiteSpace(item.Path))
        {
            return;
        }

        SwitchAndScanFolder(item.Path, item.DisplayName);
    }

    /// <summary>
    /// 最近スキャンしたフォルダ履歴項目へ切り替え、即時スキャンを実行します
    /// </summary>
    /// <param name="item">スキャン対象の履歴項目</param>
    public void ScanRecentFolder(FolderHistoryItemViewModel? item)
    {
        if (IsScanning || item is null || string.IsNullOrWhiteSpace(item.Path))
        {
            return;
        }

        SwitchAndScanFolder(item.Path, item.DisplayName);
    }

    /// <summary>
    /// 最近スキャンしたフォルダ履歴から指定項目を削除します
    /// </summary>
    /// <param name="item">削除対象の履歴項目</param>
    public void RemoveRecentFolder(FolderHistoryItemViewModel? item)
    {
        if (item is null || !RecentScannedFolders.Remove(item))
        {
            return;
        }

        PersistRecentScannedFolders();
        OnPropertyChanged(nameof(HasRecentScannedFolders));
        CommandManager.InvalidateRequerySuggested();
        ScanStatusText = $"履歴から「{item.DisplayName}」を削除しました。";
    }

    /// <summary>
    /// 確認ダイアログのうえ、最近スキャンしたフォルダ履歴を全件クリアします
    /// </summary>
    public void ClearRecentFolders()
    {
        if (!HasRecentScannedFolders)
        {
            return;
        }

        bool confirmed = _dialogService.ShowConfirmation(
            "最近スキャンしたフォルダの履歴をすべて削除しますか？\n（登録済みのクイックアクセスやディスク上のファイルは削除されません）",
            "スキャン履歴のクリア",
            DialogIcon.Warning,
            DialogButtons.YesNo,
            isDestructive: true);

        if (!confirmed)
        {
            return;
        }

        RecentScannedFolders.Clear();
        PersistRecentScannedFolders();
        OnPropertyChanged(nameof(HasRecentScannedFolders));
        CommandManager.InvalidateRequerySuggested();
        ScanStatusText = "最近スキャンしたフォルダの履歴をクリアしました。";
        _toastService?.ShowInfo("最近スキャンしたフォルダの履歴をクリアしました");
    }

    private void RegisterQuickAccessFolderWithPrompt(string folderPath)
    {
        string normalizedPath = QuickAccessFolderEntry.NormalizeFolderPath(folderPath);
        if (string.IsNullOrEmpty(normalizedPath))
        {
            return;
        }

        var existing = QuickAccessFolders.FirstOrDefault(item => ArePathsEqual(item.Path, normalizedPath));
        string defaultName = existing?.DisplayName ?? QuickAccessFolderEntry.GetFallbackFolderName(normalizedPath);

        string? enteredName = _promptNameDialog(
            "クイックアクセスに登録するフォルダの表示名を入力してください。",
            defaultName);
        if (enteredName is null)
        {
            return;
        }

        string finalName = string.IsNullOrWhiteSpace(enteredName)
            ? QuickAccessFolderEntry.GetFallbackFolderName(normalizedPath)
            : enteredName.Trim();

        if (existing is not null)
        {
            existing.Name = finalName;
            PersistQuickAccessFolders();
            ScanStatusText = $"登録済みクイックアクセスの名称を「{existing.DisplayName}」へ更新しました。";
            _toastService?.ShowInfo($"クイックアクセス「{existing.DisplayName}」を更新しました");
            return;
        }

        var newItem = new QuickAccessFolderItemViewModel(
            finalName,
            normalizedPath,
            isCurrent: ArePathsEqual(normalizedPath, CurrentFolderPath));
        QuickAccessFolders.Add(newItem);
        PersistQuickAccessFolders();
        OnPropertyChanged(nameof(HasQuickAccessFolders));
        UpdateFolderItemStates();
        CommandManager.InvalidateRequerySuggested();
        ScanStatusText = $"クイックアクセスに「{newItem.DisplayName}」を登録しました。";
        _toastService?.ShowSuccess($"クイックアクセスに「{newItem.DisplayName}」を登録しました");
    }

    private void SwitchAndScanFolder(string folderPath, string displayName)
    {
        string normalizedPath = QuickAccessFolderEntry.NormalizeFolderPath(folderPath);
        if (string.IsNullOrEmpty(normalizedPath))
        {
            return;
        }

        if (!_fileSystemService.DirectoryExists(normalizedPath))
        {
            string warning = $"フォルダ「{displayName}」が見つかりません。フォルダの存在を確認してください。";
            ScanStatusText = warning;
            _toastService?.ShowWarning(warning);
            return;
        }

        ExecuteFolderScan(normalizedPath, persistLastLibraryPath: true);
    }

    private void LoadFolderCollections(AppSettings? settings)
    {
        QuickAccessFolders.Clear();
        if (settings?.Library.QuickAccessFolders is not null)
        {
            foreach (var entry in settings.Library.QuickAccessFolders)
            {
                if (entry is null)
                {
                    continue;
                }

                if (entry.Path.IsEmpty)
                {
                    continue;
                }

                string normalizedPath = entry.Path.Value;

                QuickAccessFolders.Add(new QuickAccessFolderItemViewModel(
                    entry.Name,
                    normalizedPath,
                    isCurrent: ArePathsEqual(normalizedPath, _currentFolderPath)));
            }
        }

        RecentScannedFolders.Clear();
        if (settings?.Library.RecentScannedFolders is not null)
        {
            foreach (var entry in settings.Library.RecentScannedFolders)
            {
                if (entry is null)
                {
                    continue;
                }

                if (entry.Path.IsEmpty)
                {
                    continue;
                }

                string normalizedPath = entry.Path.Value;

                RecentScannedFolders.Add(new FolderHistoryItemViewModel(
                    normalizedPath,
                    entry.LastScannedAtUtc,
                    isCurrent: ArePathsEqual(normalizedPath, _currentFolderPath),
                    isPinned: QuickAccessFolders.Any(q => ArePathsEqual(q.Path, normalizedPath))));
            }
        }
    }

    private void UpdateFolderItemStates()
    {
        foreach (var item in QuickAccessFolders)
        {
            item.IsCurrent = ArePathsEqual(item.Path, _currentFolderPath);
        }

        foreach (var item in RecentScannedFolders)
        {
            item.IsCurrent = ArePathsEqual(item.Path, _currentFolderPath);
            item.IsPinned = QuickAccessFolders.Any(q => ArePathsEqual(q.Path, item.Path));
        }

        OnPropertyChanged(nameof(IsCurrentFolderPinned));
    }

    private void RecordRecentScannedFolder(string folderPath, bool persistLastLibraryPath = false)
    {
        string normalizedPath = QuickAccessFolderEntry.NormalizeFolderPath(folderPath);
        if (string.IsNullOrEmpty(normalizedPath))
        {
            return;
        }

        DateTime scannedAtUtc = DateTime.UtcNow;

        RunOnUiThread(() =>
        {
            if (persistLastLibraryPath)
            {
                CurrentFolderPath = normalizedPath;
            }

            var existing = RecentScannedFolders.FirstOrDefault(item => ArePathsEqual(item.Path, normalizedPath));
            if (existing is not null)
            {
                existing.LastScannedAtUtc = scannedAtUtc;
                int existingIndex = RecentScannedFolders.IndexOf(existing);
                if (existingIndex > 0)
                {
                    RecentScannedFolders.Move(existingIndex, 0);
                }
            }
            else
            {
                RecentScannedFolders.Insert(0, new FolderHistoryItemViewModel(
                    normalizedPath,
                    scannedAtUtc,
                    isCurrent: ArePathsEqual(normalizedPath, _currentFolderPath),
                    isPinned: QuickAccessFolders.Any(q => ArePathsEqual(q.Path, normalizedPath))));
            }

            while (RecentScannedFolders.Count > LibrarySettings.MaxRecentScannedFolders)
            {
                RecentScannedFolders.RemoveAt(RecentScannedFolders.Count - 1);
            }

            List<RecentScannedFolderEntry> snapshot = RecentScannedFolders.Select(item => item.ToEntity()).ToList();
            SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithLibrary(library =>
            {
                LibrarySettings updated = library.WithRecentScannedFolders(snapshot);
                return persistLastLibraryPath ? updated.WithLastLibraryPath(normalizedPath) : updated;
            }));

            OnPropertyChanged(nameof(HasRecentScannedFolders));
            UpdateFolderItemStates();
            CommandManager.InvalidateRequerySuggested();
        });
    }

    private void PersistSelectedFolderPath(string selectedPath)
    {
        string normalized = QuickAccessFolderEntry.NormalizeFolderPath(selectedPath);
        SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithLibrary(library => library.WithLastLibraryPath(normalized)));
        CurrentFolderPath = normalized;
    }

    private void PersistQuickAccessFolders()
    {
        List<QuickAccessFolderEntry> snapshot = QuickAccessFolders.Select(item => item.ToEntity()).ToList();
        SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithLibrary(library => library.WithQuickAccessFolders(snapshot)));
    }

    private void PersistRecentScannedFolders()
    {
        List<RecentScannedFolderEntry> snapshot = RecentScannedFolders.Select(item => item.ToEntity()).ToList();
        SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithLibrary(library => library.WithRecentScannedFolders(snapshot)));
    }

    private void ExecuteFolderScan(string folderPath, bool persistLastLibraryPath = false)
    {
        string normalizedPath = QuickAccessFolderEntry.NormalizeFolderPath(folderPath);
        if (string.IsNullOrWhiteSpace(normalizedPath))
        {
            return;
        }

        _lastInitiatedScanPath = normalizedPath;
        RecordRecentScannedFolder(normalizedPath, persistLastLibraryPath);
        ScanStatusText = "フォルダをスキャンしています...";

        if (_libraryViewModel != null)
        {
            _libraryViewModel.LoadLibrary(normalizedPath);
        }
        else if (_loadLibraryCallback != null)
        {
            _lastInitiatedScanPath = null;
            _loadLibraryCallback(normalizedPath);
            ScanStatusText = "スキャンを実行しました。";
        }
    }

    private void OnLibraryViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_disposed || _libraryViewModel == null)
        {
            return;
        }

        RunOnUiThread(() =>
        {
            if (_disposed || _libraryViewModel == null)
            {
                return;
            }

            if (e.PropertyName == nameof(LibraryViewModel.IsLoading) ||
                e.PropertyName == nameof(LibraryViewModel.IsScanning))
            {
                IsScanning = _libraryViewModel.IsLoading;
                if (IsScanning && string.IsNullOrWhiteSpace(ScanStatusText))
                {
                    ScanStatusText = "フォルダをスキャンしています...";
                }
            }
            else if (e.PropertyName == nameof(LibraryViewModel.ScanProgress))
            {
                ScanProgress = _libraryViewModel.ScanProgress;
            }
            else if (e.PropertyName == nameof(LibraryViewModel.CurrentLibraryPath))
            {
                if (!string.IsNullOrWhiteSpace(_libraryViewModel.CurrentLibraryPath))
                {
                    CurrentFolderPath = _libraryViewModel.CurrentLibraryPath;
                }
            }
        });
    }

    private void OnLibrarySynced(LibrarySyncResult result)
    {
        if (_disposed)
        {
            return;
        }

        RunOnUiThread(() =>
        {
            if (_disposed)
            {
                return;
            }

            string? syncedPath = !string.IsNullOrWhiteSpace(_libraryViewModel?.CurrentLibraryPath)
                ? _libraryViewModel.CurrentLibraryPath
                : CurrentFolderPath;
            if (!string.IsNullOrWhiteSpace(syncedPath))
            {
                if (ArePathsEqual(syncedPath, _lastInitiatedScanPath))
                {
                    _lastInitiatedScanPath = null;
                }
                else
                {
                    RecordRecentScannedFolder(syncedPath);
                }
            }

            if (result.AddedCount == 0 && result.RemovedCount == 0 && result.UpdatedCount == 0)
            {
                ScanStatusText = string.Format(
                    CultureInfo.InvariantCulture,
                    "同期完了：変更はありません（全 {0:N0} 曲 / {1:N0} アルバム）",
                    result.TotalTrackCount,
                    result.TotalAlbumCount);
            }
            else if (result.UpdatedCount > 0)
            {
                ScanStatusText = string.Format(
                    CultureInfo.InvariantCulture,
                    "同期完了：追加 +{0:N0} 曲 / 削除 -{1:N0} 曲 / 更新 {2:N0} 曲（全 {3:N0} 曲 / {4:N0} アルバム）",
                    result.AddedCount,
                    result.RemovedCount,
                    result.UpdatedCount,
                    result.TotalTrackCount,
                    result.TotalAlbumCount);
            }
            else
            {
                ScanStatusText = string.Format(
                    CultureInfo.InvariantCulture,
                    "同期完了：追加 +{0:N0} 曲 / 削除 -{1:N0} 曲（全 {2:N0} 曲 / {3:N0} アルバム）",
                    result.AddedCount,
                    result.RemovedCount,
                    result.TotalTrackCount,
                    result.TotalAlbumCount);
            }
        });
    }

    private static bool ArePathsEqual(string? left, string? right)
    {
        string normalizedLeft = QuickAccessFolderEntry.NormalizeFolderPath(left);
        string normalizedRight = QuickAccessFolderEntry.NormalizeFolderPath(right);
        return !string.IsNullOrEmpty(normalizedLeft)
            && string.Equals(normalizedLeft, normalizedRight, StringComparison.OrdinalIgnoreCase);
    }

    private static void RunOnUiThread(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is not null
            && dispatcher.Thread.IsAlive
            && dispatcher.Thread.GetApartmentState() == ApartmentState.STA
            && !dispatcher.Thread.IsThreadPoolThread
            && !dispatcher.HasShutdownStarted
            && !dispatcher.HasShutdownFinished
            && !dispatcher.CheckAccess())
        {
            dispatcher.Invoke(action);
            return;
        }

        action();
    }

    private string? ShowOpenFolderDialog(string? initialDirectory)
    {
        var dialog = new OpenFolderDialog();
        if (!string.IsNullOrWhiteSpace(initialDirectory) && _fileSystemService.DirectoryExists(initialDirectory))
        {
            dialog.InitialDirectory = initialDirectory;
        }

        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }

    private static string? ShowInputNameDialog(string message, string defaultText)
    {
        var dialog = new InputBox(message, defaultText);
        var owner = System.Windows.Application.Current?.Windows
            .OfType<Window>()
            .FirstOrDefault(w => w.IsActive && w.IsLoaded)
            ?? System.Windows.Application.Current?.MainWindow;
        if (owner is not null && owner.IsLoaded && !ReferenceEquals(owner, dialog))
        {
            dialog.Owner = owner;
        }

        return dialog.ShowDialog() == true ? dialog.InputText : null;
    }

    /// <summary>
    /// イベント購読を解除しリソースを解放します
    /// </summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// マネージドリソースを解放します
    /// </summary>
    /// <param name="disposing">マネージドリソースを破棄するかどうか</param>
    protected virtual void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            if (disposing && _libraryViewModel != null)
            {
                _libraryViewModel.PropertyChanged -= OnLibraryViewModelPropertyChanged;
                _libraryViewModel.LibrarySynced -= OnLibrarySynced;
            }
            _disposed = true;
        }
    }
}
