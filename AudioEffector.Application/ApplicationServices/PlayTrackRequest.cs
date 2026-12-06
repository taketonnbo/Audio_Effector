using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// 単一楽曲の再生開始要求（<see cref="Track"/> 直接指定または <see cref="TrackId"/> 指定）を表す不変リクエストモデルです（UC-PLY-01）。
/// </summary>
/// <param name="Track">再生対象のトラック実体（<see cref="TrackId"/> 指定時は省略可）。</param>
/// <param name="TrackId">再生対象のトラック ID（<see cref="Track"/> 指定時は省略可）。</param>
/// <param name="InsertAtBeginning">再生キューの先頭に挿入して再生するかどうか（既定値: <see langword="false"/>）。</param>
public sealed record PlayTrackRequest(
    Track? Track = null,
    TrackId? TrackId = null,
    bool InsertAtBeginning = false)
{
    /// <summary>
    /// トラック実体を指定して再生開始要求を生成します。
    /// </summary>
    /// <param name="track">再生対象のトラック。</param>
    /// <param name="insertAtBeginning">再生キューの先頭に挿入して再生するかどうか。</param>
    /// <returns>生成された <see cref="PlayTrackRequest"/>。</returns>
    public static PlayTrackRequest FromTrack(Track? track, bool insertAtBeginning = false)
        => new(Track: track, InsertAtBeginning: insertAtBeginning);

    /// <summary>
    /// トラック ID を指定して再生開始要求を生成します。
    /// </summary>
    /// <param name="trackId">再生対象のトラック ID。</param>
    /// <param name="insertAtBeginning">再生キューの先頭に挿入して再生するかどうか。</param>
    /// <returns>生成された <see cref="PlayTrackRequest"/>。</returns>
    public static PlayTrackRequest FromTrackId(TrackId trackId, bool insertAtBeginning = false)
        => new(TrackId: trackId, InsertAtBeginning: insertAtBeginning);
}
