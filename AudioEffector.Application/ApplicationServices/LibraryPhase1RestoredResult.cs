using System;
using System.Collections.Generic;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// 2フェーズ高速ロードの Phase 1（キャッシュ即時復元）結果を保持するモデル
/// </summary>
/// <param name="Tracks">キャッシュから即時復元されたトラック一覧</param>
/// <param name="FileLastWriteTimesUtc">復元されたトラックのファイル最終更新日時（UTC）マップ</param>
/// <param name="FileSizes">復元されたトラックのファイルサイズマップ</param>
/// <param name="PersistedAlbumIdsByKey">永続化済みアルバムキーと AlbumId の対応マップ</param>
/// <param name="ResolvedAlbumIdentities">バックグラウンドで事前計算されたアルバムグループ解決結果</param>
public sealed record LibraryPhase1RestoredResult(
    IReadOnlyList<Track> Tracks,
    IReadOnlyDictionary<string, DateTime> FileLastWriteTimesUtc,
    IReadOnlyDictionary<string, long> FileSizes,
    IReadOnlyDictionary<(string NormalizedAlbum, string NormalizedArtist), AlbumId> PersistedAlbumIdsByKey,
    IReadOnlyDictionary<TrackId, ResolvedAlbumIdentity> ResolvedAlbumIdentities);

/// <summary>
/// <see cref="LibraryApplicationService.LoadAndSyncFolderAsync"/> への入力パラメータ
/// </summary>
public sealed class LibraryFolderSyncRequest
{
    /// <summary>
    /// スキャン対象のルートフォルダパス
    /// </summary>
    public required string FolderPath { get; init; }

    /// <summary>
    /// 現在のメモリ上トラック一覧（初回ロード時は空、再スキャン時は表示中トラック）
    /// </summary>
    public IReadOnlyList<Track> CurrentTracks { get; init; } = Array.Empty<Track>();

    /// <summary>
    /// 前回スキャン時のファイル最終更新日時（UTC）キャッシュ
    /// </summary>
    public IReadOnlyDictionary<string, DateTime>? PreviousWriteTimesUtc { get; init; }

    /// <summary>
    /// 前回スキャン時のファイルサイズキャッシュ
    /// </summary>
    public IReadOnlyDictionary<string, long>? PreviousFileSizes { get; init; }

    /// <summary>
    /// 現在のアルバムキーと AlbumId の対応マップ（任意）
    /// </summary>
    public IReadOnlyDictionary<(string NormalizedAlbum, string NormalizedArtist), AlbumId>? ExistingAlbumIdsByKey { get; init; }

    /// <summary>
    /// 再スキャン時に更新日時・サイズ変更ファイルのメタデータ再解析を行うかどうか
    /// </summary>
    public bool DetectMetadataChanges { get; init; }

    /// <summary>
    /// Phase 2 完了時にリポジトリおよびスキャンキャッシュへ自動永続化するかどうか（既定: true）
    /// </summary>
    public bool AutoPersist { get; init; } = true;

    /// <summary>
    /// Phase 2 完了時にお気に入り状態を照合してトラックへ反映するかどうか（既定: true）
    /// </summary>
    public bool ReconcileFavorites { get; init; } = true;

    /// <summary>
    /// メタデータ並列抽出の最大並列度（既定: 4）
    /// </summary>
    public int MaxDegreeOfParallelism { get; init; } = 4;

    /// <summary>
    /// メタデータ抽出時にチャンク進捗通知を行う楽曲件数（0 以下の場合は <see cref="LibraryApplicationService.DefaultScanChunkSize"/> を使用）
    /// </summary>
    public int ScanChunkSize { get; init; } = LibraryApplicationService.DefaultScanChunkSize;

    /// <summary>
    /// フォルダ配下のファイル列挙を差し替えるデリゲート（主にテスト用）
    /// </summary>
    public Func<string, IEnumerable<string>>? FileEnumeratorOverride { get; init; }

    /// <summary>
    /// ファイルパスから Track を抽出する処理を差し替えるデリゲート（主にテスト用）
    /// </summary>
    public Func<string, Track?>? MetadataExtractorOverride { get; init; }
}

/// <summary>
/// 2フェーズ高速ロードおよび差分スキャンの実行結果
/// </summary>
public sealed class LibraryFolderSyncPlan
{
    /// <summary>
    /// 空の結果インスタンス
    /// </summary>
    public static LibraryFolderSyncPlan Empty { get; } = new();

    /// <summary>
    /// Phase 1 で永続化キャッシュからの即時復元が行われたかどうか
    /// </summary>
    public bool RestoredFromCache { get; init; }

    /// <summary>
    /// ファイル列挙に失敗して差分適用を安全中断したかどうか
    /// </summary>
    public bool EnumerationFailed { get; init; }

    /// <summary>
    /// 既存状態からの差分（追加・削除・更新・メタデータ補完）が存在したかどうか
    /// </summary>
    public bool HasDiff { get; init; }

    /// <summary>
    /// Phase 1 で復元されたトラック一覧
    /// </summary>
    public IReadOnlyList<Track> Phase1RestoredTracks { get; init; } = Array.Empty<Track>();

    /// <summary>
    /// ディスクから削除されたトラック一覧
    /// </summary>
    public IReadOnlyList<Track> RemovedTracks { get; init; } = Array.Empty<Track>();

    /// <summary>
    /// 新規追加され同一性解決済みのトラック一覧
    /// </summary>
    public IReadOnlyList<Track> AddedTracks { get; init; } = Array.Empty<Track>();

    /// <summary>
    /// メタデータが更新されたトラック（ファイルパスをキーとする再解析結果）
    /// </summary>
    public IReadOnlyDictionary<string, Track> ModifiedTracksByPath { get; init; }
        = new Dictionary<string, Track>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 旧キャッシュ移行レコードのファイルメタデータ補完対象パス一覧
    /// </summary>
    public IReadOnlyList<string> MetadataBackfillPaths { get; init; } = Array.Empty<string>();

    /// <summary>
    /// 最新スキャン時のファイル最終更新日時（UTC）マップ
    /// </summary>
    public IReadOnlyDictionary<string, DateTime> CurrentWriteTimesUtc { get; init; }
        = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 最新スキャン時のファイルサイズマップ
    /// </summary>
    public IReadOnlyDictionary<string, long?> CurrentFileSizes { get; init; }
        = new Dictionary<string, long?>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 永続化済みアルバムキーと AlbumId の対応マップ
    /// </summary>
    public IReadOnlyDictionary<(string NormalizedAlbum, string NormalizedArtist), AlbumId> PersistedAlbumIdsByKey { get; init; }
        = new Dictionary<(string NormalizedAlbum, string NormalizedArtist), AlbumId>();

    /// <summary>
    /// Phase 2 の事前計算済みアルバムグループ解決結果（メタデータ更新なし時）
    /// </summary>
    public IReadOnlyDictionary<TrackId, ResolvedAlbumIdentity>? Phase2PreResolvedIdentities { get; init; }

    /// <summary>
    /// 差分適用後の最終トラック一覧
    /// </summary>
    public IReadOnlyList<Track> FinalTracks { get; init; } = Array.Empty<Track>();

    /// <summary>
    /// スキャン時に除外（スキップ）した 0 バイト空ファイルの件数
    /// </summary>
    public int SkippedEmptyFileCount { get; init; }
}
