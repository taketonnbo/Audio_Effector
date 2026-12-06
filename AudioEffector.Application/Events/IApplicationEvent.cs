using System;

namespace AudioEffector.Application.Events;

/// <summary>
/// アプリケーション内で発生した出来事を表すアプリケーションイベントの基本インターフェース
/// </summary>
public interface IApplicationEvent
{
    /// <summary>
    /// イベント発生日時（UTC）
    /// </summary>
    DateTime OccurredOn { get; }
}
