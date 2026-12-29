using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Events;

namespace AudioEffector.Application.Common;

/// <summary>
/// アプリケーションイベントのハンドラーインターフェース
/// </summary>
/// <typeparam name="TEvent">処理対象のアプリケーションイベント型</typeparam>
public interface IHandle<in TEvent>
    where TEvent : IApplicationEvent
{
    /// <summary>
    /// アプリケーションイベントを非同期で処理します
    /// </summary>
    /// <param name="applicationEvent">受信したアプリケーションイベント</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    Task HandleAsync(TEvent applicationEvent, CancellationToken cancellationToken = default);
}
