using System;
using System.Collections.ObjectModel;
using AudioEffector.Presentation.ViewModels;

namespace AudioEffector.Presentation.Services;

/// <summary>
/// トースト通知の種別
/// </summary>
public enum ToastType
{
    /// <summary>
    /// 操作成功の通知
    /// </summary>
    Success,

    /// <summary>
    /// 一般情報の通知
    /// </summary>
    Info,

    /// <summary>
    /// 警告・注意の通知
    /// </summary>
    Warning,

    /// <summary>
    /// エラー・失敗の通知
    /// </summary>
    Error
}

/// <summary>
/// 非ブロッキングなトースト通知の表示・消去を管理するサービスインターフェース
/// </summary>
public interface IToastService : IDisposable
{
    /// <summary>
    /// 現在表示中のトースト通知コレクション
    /// </summary>
    ObservableCollection<ToastNotification> Notifications { get; }

    /// <summary>
    /// 成功通知（<see cref="ToastType.Success"/>）を表示します
    /// </summary>
    /// <param name="message">通知メッセージ本文</param>
    /// <param name="duration">自動消去までの表示時間（未指定時は既定値を使用）</param>
    /// <returns>発行または集約された通知 ID（空メッセージや破棄済み時は <see cref="Guid.Empty"/>）</returns>
    Guid ShowSuccess(string message, TimeSpan? duration = null);

    /// <summary>
    /// 情報通知（<see cref="ToastType.Info"/>）を表示します
    /// </summary>
    /// <param name="message">通知メッセージ本文</param>
    /// <param name="duration">自動消去までの表示時間（未指定時は既定値を使用）</param>
    /// <returns>発行または集約された通知 ID（空メッセージや破棄済み時は <see cref="Guid.Empty"/>）</returns>
    Guid ShowInfo(string message, TimeSpan? duration = null);

    /// <summary>
    /// 警告通知（<see cref="ToastType.Warning"/>）を表示します
    /// </summary>
    /// <param name="message">通知メッセージ本文</param>
    /// <param name="duration">自動消去までの表示時間（未指定時は既定値を使用）</param>
    /// <returns>発行または集約された通知 ID（空メッセージや破棄済み時は <see cref="Guid.Empty"/>）</returns>
    Guid ShowWarning(string message, TimeSpan? duration = null);

    /// <summary>
    /// エラー通知（<see cref="ToastType.Error"/>）を表示します
    /// </summary>
    /// <param name="message">通知メッセージ本文</param>
    /// <param name="duration">自動消去までの表示時間（未指定時は既定値を使用）</param>
    /// <returns>発行または集約された通知 ID（空メッセージや破棄済み時は <see cref="Guid.Empty"/>）</returns>
    Guid ShowError(string message, TimeSpan? duration = null);

    /// <summary>
    /// 指定された ID のトースト通知を即座に消去します
    /// </summary>
    /// <param name="id">消去対象の通知 ID</param>
    void Dismiss(Guid id);

    /// <summary>
    /// 表示中のすべてのトースト通知を消去します
    /// </summary>
    void Clear();
}

/// <summary>
/// 非ブロッキングなトースト通知 1 件を表す表示モデル
/// </summary>
public sealed class ToastNotification : ViewModelBase
{
    private bool _isClosing;

    /// <summary>
    /// 通知を一意に識別する ID
    /// </summary>
    public Guid Id { get; }

    /// <summary>
    /// 通知メッセージ本文
    /// </summary>
    public string Message { get; }

    /// <summary>
    /// 通知種別
    /// </summary>
    public ToastType Type { get; }

    /// <summary>
    /// 通知の作成日時（UTC）
    /// </summary>
    public DateTimeOffset CreatedAt { get; }

    /// <summary>
    /// 自動消去までの表示時間
    /// </summary>
    public TimeSpan Duration { get; }

    /// <summary>
    /// フェードアウト終了演出中かどうかを取得または設定します
    /// </summary>
    public bool IsClosing
    {
        get => _isClosing;
        internal set => SetProperty(ref _isClosing, value);
    }

    /// <summary>
    /// 指定されたパラメータで <see cref="ToastNotification"/> を初期化します
    /// </summary>
    /// <param name="id">通知 ID</param>
    /// <param name="message">通知メッセージ本文</param>
    /// <param name="type">通知種別</param>
    /// <param name="createdAt">作成日時（UTC）</param>
    /// <param name="duration">表示時間</param>
    public ToastNotification(
        Guid id,
        string message,
        ToastType type,
        DateTimeOffset createdAt,
        TimeSpan duration)
    {
        Id = id;
        Message = message ?? string.Empty;
        Type = type;
        CreatedAt = createdAt;
        Duration = duration;
    }
}
