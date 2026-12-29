using System.Collections.Generic;
using AudioEffector.Domain.Entities;

namespace AudioEffector.Domain.Services;

/// <summary>
/// ユーザー設定や楽曲メタデータ・再生統計に基づいてシャッフル再生順および次曲抽選を行うドメインサービスインターフェース
/// </summary>
public interface IShuffleOrderGenerator
{
    /// <summary>
    /// 候補トラック一覧から一巡分のシャッフル再生順を生成します
    /// </summary>
    /// <param name="context">シャッフル生成コンテキスト</param>
    /// <returns>シャッフル後のトラック一覧</returns>
    IReadOnlyList<Track> GenerateOrder(ShuffleContext context);

    /// <summary>
    /// 候補トラック一覧から次に再生する 1 曲を抽選します
    /// </summary>
    /// <param name="context">シャッフル生成コンテキスト</param>
    /// <returns>選出されたトラック（候補が空の場合は <see langword="null"/>）</returns>
    Track? SelectNextTrack(ShuffleContext context);
}
