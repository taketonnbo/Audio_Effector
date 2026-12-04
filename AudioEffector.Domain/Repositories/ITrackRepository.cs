using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Repositories;

/// <summary>
/// 楽曲（トラック）の永続化および検索アクセスを担当するリポジトリインターフェース
/// </summary>
public interface ITrackRepository
{
    /// <summary>
    /// 指定されたIDのトラックを非同期で取得します
    /// </summary>
    /// <param name="id">トラックID</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>トラックエンティティ（存在しない場合はnull）</returns>
    Task<Track?> GetByIdAsync(TrackId id, CancellationToken cancellationToken = default);

    /// <summary>
    /// 指定されたファイルパスのトラックを非同期で取得します
    /// </summary>
    /// <param name="filePath">音声ファイルパス</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>トラックエンティティ（存在しない場合はnull）</returns>
    Task<Track?> GetByPathAsync(AudioPath filePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// 登録されているすべてのトラック（オフライン含む全件）を非同期で取得します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>全トラックの読み取り専用コレクション</returns>
    Task<IReadOnlyList<Track>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 現在ライブラリ上に実在する利用可能なトラックのみを非同期で取得します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>利用可能なトラックの読み取り専用コレクション</returns>
    Task<IReadOnlyList<Track>> GetAvailableAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// キーワード（タイトル・アーティスト・アルバム）でトラックを検索します
    /// </summary>
    /// <param name="keyword">検索キーワード</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>一致したトラックのコレクション</returns>
    Task<IReadOnlyList<Track>> SearchAsync(string keyword, CancellationToken cancellationToken = default);

    /// <summary>
    /// トラック情報を保存または更新します
    /// </summary>
    /// <param name="track">保存対象のトラック</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    Task SaveAsync(Track track, CancellationToken cancellationToken = default);

    /// <summary>
    /// 複数のトラック情報を一括で保存または更新します
    /// </summary>
    /// <param name="tracks">保存対象のトラックコレクション</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    Task SaveRangeAsync(IEnumerable<Track> tracks, CancellationToken cancellationToken = default);

    /// <summary>
    /// 指定されたトラック群を既存レコードへ差分マージ（追加・更新）します。含まれない既存トラックは削除せず保持します
    /// </summary>
    /// <param name="tracks">追加または更新するトラックコレクション</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    Task UpsertRangeAsync(IEnumerable<Track> tracks, CancellationToken cancellationToken = default);

    /// <summary>
    /// スキャン結果の利用可能トラック一覧をリポジトリへ同期します。
    /// 一覧に含まれるトラックは利用可能（IsAvailable = true）として追加・更新し、
    /// 一覧に含まれない既存トラックは物理削除せず利用不可（IsAvailable = false）として保持します
    /// </summary>
    /// <param name="availableTracks">現在利用可能な確定済みトラックコレクション</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    Task SyncAvailabilityAsync(IEnumerable<Track> availableTracks, CancellationToken cancellationToken = default);

    /// <summary>
    /// 指定されたIDのトラックを削除します
    /// </summary>
    /// <param name="id">削除対象のトラックID</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    Task DeleteAsync(TrackId id, CancellationToken cancellationToken = default);
}
