using System;
using System.Collections.Generic;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Services;

/// <summary>
/// シャッフル順序生成および単曲抽選に必要な入力コンテキストを保持するモデルクラス
/// </summary>
public sealed class ShuffleContext
{
    /// <summary>
    /// シャッフル対象の候補トラック一覧
    /// </summary>
    public IReadOnlyList<Track> Candidates { get; }

    /// <summary>
    /// 直前または現在再生中の基準トラック（未選択時は <see langword="null"/>）
    /// </summary>
    public Track? CurrentTrack { get; }

    /// <summary>
    /// 直近の再生履歴トラック一覧（古い順または直近順の参照用、空許容）
    /// </summary>
    public IReadOnlyList<Track> RecentHistory { get; }

    /// <summary>
    /// 楽曲ID（<see cref="TrackId"/>）をキーとした再生回数マップ（未提供時は <see langword="null"/>）
    /// </summary>
    public IReadOnlyDictionary<TrackId, int>? PlayCounts { get; }

    /// <summary>
    /// 適用するシャッフルカスタマイズ設定
    /// </summary>
    public ShuffleSettings Settings { get; }

    /// <summary>
    /// <see cref="ShuffleContext"/> の新しいインスタンスを初期化します
    /// </summary>
    /// <param name="candidates">シャッフル対象の候補トラック一覧</param>
    /// <param name="settings">適用するシャッフル設定（<see langword="null"/> の場合は既定値を使用）</param>
    /// <param name="currentTrack">現在再生中または直前のトラック（省略可）</param>
    /// <param name="recentHistory">直近の再生履歴トラック一覧（省略可）</param>
    /// <param name="playCounts">楽曲別再生回数マップ（省略可）</param>
    public ShuffleContext(
        IReadOnlyList<Track> candidates,
        ShuffleSettings? settings = null,
        Track? currentTrack = null,
        IReadOnlyList<Track>? recentHistory = null,
        IReadOnlyDictionary<TrackId, int>? playCounts = null)
    {
        Candidates = candidates ?? throw new ArgumentNullException(nameof(candidates));
        Settings = settings?.Clone() ?? new ShuffleSettings();
        CurrentTrack = currentTrack;
        RecentHistory = recentHistory ?? Array.Empty<Track>();
        PlayCounts = playCounts;
    }
}
