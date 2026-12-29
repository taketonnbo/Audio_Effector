using System.Collections.Generic;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// お気に入り楽曲一覧および永続お気に入りエントリ一覧の取得結果を表す不変 DTO
/// </summary>
/// <param name="Tracks">ライブラリ上で利用可能な一致トラック一覧（お気に入り登録順、未解決取得時は空）</param>
/// <param name="Entries">お気に入りリポジトリから取得した永続エントリ一覧（登録順）</param>
public sealed record LibraryFavoriteTracksResult(
    IReadOnlyList<Track> Tracks,
    IReadOnlyList<FavoriteTrackEntry> Entries);
