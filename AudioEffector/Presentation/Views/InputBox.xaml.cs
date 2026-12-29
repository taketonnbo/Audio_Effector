using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Interop;
using AudioEffector.Presentation.Services;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// テーマ準拠かつインラインバリデーションに対応した汎用テキスト入力ダイアログ
/// </summary>
public partial class InputBox : Window, INotifyPropertyChanged
{
    /// <summary>
    /// 既定の入力最大文字数
    /// </summary>
    public const int DefaultMaxLength = 100;

    /// <summary>
    /// 既定のダイアログタイトル
    /// </summary>
    public const string DefaultTitle = "入力";

    private string _dialogTitle = DefaultTitle;
    private string _message = string.Empty;
    private string _inputText = string.Empty;
    private int _maxLength = DefaultMaxLength;
    private Func<string, string?>? _validator;
    private string _validationError = string.Empty;
    private bool _canConfirm;

    /// <summary>
    /// ダイアログタイトル（ウィンドウタイトルおよびヘッダーに表示）
    /// </summary>
    public string DialogTitle
    {
        get => _dialogTitle;
        set
        {
            string normalized = string.IsNullOrWhiteSpace(value) ? DefaultTitle : value;
            if (!string.Equals(_dialogTitle, normalized, StringComparison.Ordinal))
            {
                _dialogTitle = normalized;
                Title = normalized;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>
    /// ダイアログに表示するプロンプトメッセージ
    /// </summary>
    public string Message
    {
        get => _message;
        set
        {
            string normalized = value ?? string.Empty;
            if (!string.Equals(_message, normalized, StringComparison.Ordinal))
            {
                _message = normalized;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>
    /// 入力されたテキスト
    /// </summary>
    public string InputText
    {
        get => _inputText;
        set
        {
            string normalized = value ?? string.Empty;
            if (!string.Equals(_inputText, normalized, StringComparison.Ordinal))
            {
                _inputText = normalized;
                OnPropertyChanged();
                ValidateInput();
            }
        }
    }

    /// <summary>
    /// 許可する最大文字数（0 以下の場合は文字数上限チェックを無効化）
    /// </summary>
    public int MaxLength
    {
        get => _maxLength;
        set
        {
            if (_maxLength != value)
            {
                _maxLength = value;
                OnPropertyChanged();
                ValidateInput();
            }
        }
    }

    /// <summary>
    /// 追加のカスタム検証デリゲート（エラー時はメッセージ、正常時は <see langword="null"/> または空文字を返却）
    /// </summary>
    public Func<string, string?>? Validator
    {
        get => _validator;
        set
        {
            if (!ReferenceEquals(_validator, value))
            {
                _validator = value;
                OnPropertyChanged();
                ValidateInput();
            }
        }
    }

    /// <summary>
    /// 現在のインラインバリデーションエラーメッセージ（エラーなし時は空文字）
    /// </summary>
    public string ValidationError => _validationError;

    /// <summary>
    /// バリデーションエラーが存在するかどうか
    /// </summary>
    public bool HasValidationError => !string.IsNullOrEmpty(_validationError);

    /// <summary>
    /// 現在の入力内容で確定（「OK」）可能かどうか
    /// </summary>
    public bool CanConfirm => _canConfirm;

    /// <summary>
    /// プロパティ変更イベント
    /// </summary>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// PropertyChangedイベントを発行します
    /// </summary>
    /// <param name="propertyName">変更されたプロパティ名</param>
    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    /// <summary>
    /// メッセージと初期テキストを指定してインスタンスを初期化します（既存 2 引数互換）
    /// </summary>
    /// <param name="message">表示メッセージ</param>
    /// <param name="defaultText">テキストボックスの初期値</param>
    public InputBox(string message, string defaultText = "")
        : this(message, defaultText, DefaultTitle, DefaultMaxLength, validator: null)
    {
    }

    /// <summary>
    /// メッセージ・初期値・タイトル・文字数上限・カスタム検証デリゲートを指定してインスタンスを初期化します
    /// </summary>
    /// <param name="message">表示メッセージ</param>
    /// <param name="defaultText">テキストボックスの初期値</param>
    /// <param name="title">ダイアログタイトル</param>
    /// <param name="maxLength">最大文字数（0 以下は上限なし）</param>
    /// <param name="validator">カスタム検証デリゲート</param>
    public InputBox(
        string message,
        string defaultText,
        string title,
        int maxLength = DefaultMaxLength,
        Func<string, string?>? validator = null)
    {
        InitializeComponent();
        WindowThemeHelper.EnableTitleBarTheme(this);

        _dialogTitle = string.IsNullOrWhiteSpace(title) ? DefaultTitle : title;
        Title = _dialogTitle;
        _message = message ?? string.Empty;
        _maxLength = maxLength;
        _validator = validator;
        _inputText = defaultText ?? string.Empty;

        ValidateInput();
        DataContext = this;

        Loaded += InputBox_Loaded;
    }

    private void InputBox_Loaded(object sender, RoutedEventArgs e)
    {
        _ = InputTextBox.Focus();
        InputTextBox.SelectAll();
    }

    private void ValidateInput()
    {
        string? error = EvaluateValidationError(_inputText);
        string normalizedError = string.IsNullOrWhiteSpace(error) ? string.Empty : error;
        bool canConfirm = string.IsNullOrEmpty(normalizedError);

        if (!string.Equals(_validationError, normalizedError, StringComparison.Ordinal))
        {
            _validationError = normalizedError;
            OnPropertyChanged(nameof(ValidationError));
            OnPropertyChanged(nameof(HasValidationError));
        }

        if (_canConfirm != canConfirm)
        {
            _canConfirm = canConfirm;
            OnPropertyChanged(nameof(CanConfirm));
        }

        UpdateInputBorderBrush();
    }

    private void UpdateInputBorderBrush()
    {
        if (HasValidationError)
        {
            InputTextBox.SetResourceReference(System.Windows.Controls.Control.BorderBrushProperty, "DangerBrush");
        }
        else
        {
            InputTextBox.ClearValue(System.Windows.Controls.Control.BorderBrushProperty);
        }
    }

    private string? EvaluateValidationError(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "入力内容を入力してください。";
        }

        if (_maxLength > 0 && value.Length > _maxLength)
        {
            return $"{_maxLength} 文字以内で入力してください。";
        }

        return _validator?.Invoke(value);
    }

    private void OkButton_Click(object sender, RoutedEventArgs e)
    {
        ValidateInput();
        if (!CanConfirm)
        {
            return;
        }

        TryCloseDialog(true);
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        TryCloseDialog(false);
    }

    private void TryCloseDialog(bool dialogResult)
    {
        if (ComponentDispatcher.IsThreadModal)
        {
            DialogResult = dialogResult;
        }
        else
        {
            Close();
        }
    }
}
