using System;
using AudioEffector.Domain.Entities;

namespace AudioEffector.Domain.Repositories;

/// <summary>
/// 楽曲単位のカスタムタグデータ（TrackTags.json）の永続化を担うリポジトリインターフェース
/// </summary>
public interface ITagRepository
{
    /// <summary>
    /// 永続化されている全楽曲のカスタムタグデータを読み込みます
    /// </summary>
    /// <returns>カスタムタグデータのスナップショット</returns>
    TrackTagData Load();

    /// <summary>
    /// カスタムタグデータ全体を保存します
    /// </summary>
    /// <param name="data">保存するカスタムタグデータ</param>
    void Save(TrackTagData data);

    /// <summary>
    /// ファイルロック下で最新のカスタムタグデータを読み込み、更新処理を実行して保存します
    /// </summary>
    /// <param name="update">読み込み済みデータに対する更新処理</param>
    /// <returns>更新・保存後のカスタムタグデータのスナップショット</returns>
    TrackTagData Update(Action<TrackTagData> update);
}
