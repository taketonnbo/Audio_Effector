# 主要オブジェクト仕様書: リスニング統計 (TrackListeningStat)

- **対応する原典（Canon）**: [ドメインルール 原典](../../原典/共通/01_ドメインルール.md)
- **正本実装**: `AudioEffector.Domain/Entities/TrackListeningStat.cs`（関連値オブジェクト: `TrackPlayRecord.cs`, `RecentTrackEntry.cs`, `StatsDateRange.cs` / 関連 ReadModel: `ListeningStatsSnapshot.cs`, `LibraryStatsSnapshot.cs` ほか）

## 1. 基本情報（ドメイン責務）

- **オブジェクト名**: リスニング統計
- **英語名**: `TrackListeningStat`
- **分類**: 独立集約ルート / エンティティ（`Entity<TrackId>` 継承、`Track` とは `TrackId` で 1 対 1 に疎結合）
- **責務**: 楽曲単位の累計再生回数・累計再生時間・最終再生完了日時および「最近再生した曲」用の最新再生日時を保持し、再生完了記録の累積加算と「最近再生した曲」操作（記録・除外・クリア）の累計統計非破壊性を保護する（`[CN-DOM-INV-008]`）。日時別の不変再生記録（`TrackPlayRecord`）および集計期間（`StatsDateRange`）と組み合わせ、期間別統計・ランキング・聴取傾向集計の正本モデルとなる。

## 2. 主要属性の定義

### 2.1 `TrackListeningStat` エンティティ属性

| 属性名 | 型 | 意味・不変制約 |
| :--- | :--- | :--- |
| **Id** / **TrackId** | `TrackId` | 対象楽曲の一意識別子（`TrackId` は基底 `Entity<TrackId>.Id` へ委譲）。実型一致＋`TrackId` 等価で同一性判定、空 GUID 禁止（`ArgumentException`、`[CN-DOM-INV-001]`）。ファイルパスではなく `TrackId` で `Track` を参照する（`[CN-DOM-INV-002]`）。 |
| **PlayCount** | `int` | 累計再生回数（再生完了判定ベース）。負値は `0` へクランプする。 |
| **TotalListeningDuration** | `TimeSpan` | 累計再生時間（再生完了判定ベース）。負値は `TimeSpan.Zero` へクランプする。 |
| **LastPlayedAt** | `DateTime` | 最終再生完了日時（未完了のみの場合は `DateTime.MinValue`）。より新しい日時でのみ前進更新する。 |
| **RecentPlayedAt** | `DateTime?` | 「最近再生した曲」用の最新再生日時（除外・クリア時は `null`）。累計統計 3 項目とは独立して管理する（`[CN-DOM-INV-008]`）。 |

### 2.2 関連値オブジェクト属性（`TrackPlayRecord` / `RecentTrackEntry` / `StatsDateRange`）

| 属性名 | 型 | 意味・不変制約 |
| :--- | :--- | :--- |
| **TrackPlayRecord.PlayedAt** | `DateTime` | 1 回分の再生完了日時（ローカル時刻、不変）。期間別集計・推移・傾向分析の基準時刻となる。 |
| **TrackPlayRecord.TrackId** | `TrackId` | 再生された楽曲の一意識別子（空 GUID 禁止、`ArgumentException`、`[CN-DOM-INV-002]`）。 |
| **TrackPlayRecord.PlayedDuration** | `TimeSpan` | 当該再生の再生時間（負値は `TimeSpan.Zero` へクランプ）。 |
| **RecentTrackEntry.TrackId** / **PlayedAt** | `TrackId` / `DateTime` | 「最近再生した曲」1 件分の楽曲 ID（空 GUID 禁止、`ArgumentException`）と再生日時を保持する不変参照。 |
| **StatsDateRange.StartInclusive** / **EndExclusive** | `DateTime?` / `DateTime?` | 期間別統計の半開区間 `[StartInclusive, EndExclusive)`。両方指定時は `EndExclusive >= StartInclusive` 必須（違反時は `ArgumentException`）。全期間は共有インスタンス `StatsDateRange.AllTime`（`IsUnbounded == true`）。 |

### 2.3 集計読み取りモデル（`ReadModels`）

| 属性名 | 型 | 意味・不変制約 |
| :--- | :--- | :--- |
| **ListeningStatsSnapshot** | `ListeningStatsSnapshot` | 全楽曲の累計統計一覧（`TrackStats`）と日時別再生記録一覧（`PlayRecords`）を束ねる不変スナップショット（空時は `Empty`）。 |
| **LibraryStatsSnapshot** | `LibraryStatsSnapshot` | 対象期間の KPI サマリ（`LibraryStatsSummary`）・ランキング（`RankedTrackStat` / `RankedArtistStat` / `RankedAlbumStat`）・推移（`ListeningTrendPoint`）・聴取傾向（`ListeningHabitDistribution` / `ListeningHabitBucket`）を束ねる不変集計モデル。 |

## 3. アクション（操作）定義

| アクション名 | 動詞 | 状態変化・結果 |
| :--- | :--- | :--- |
| **初期統計生成（`TrackListeningStat.FromTrack`）** | Create | 指定 `Track` の `Id` を引き継ぎ、`PlayCount = 0`・`TotalListeningDuration = Zero`・`RecentPlayedAt = null` の初期統計エンティティを生成する。 |
| **再生完了記録（`RecordPlaybackCompleted`）** | Record Playback | `PlayCount` を `+1` し、正の `playedDuration` を `TotalListeningDuration` へ加算、`LastPlayedAt` および `RecentPlayedAt` をより新しい日時で更新する。 |
| **最近再生日時の単独記録（`RecordRecentPlayed`）** | Record Recent | `RecentPlayedAt` のみを指定日時へ更新し、`PlayCount`・`TotalListeningDuration`・`LastPlayedAt` は一切変更しない（`[CN-DOM-INV-008]`）。 |
| **最近再生日時のクリア（`ClearRecentPlayed`）** | Clear Recent | `RecentPlayedAt` を `null` に設定し、累計統計 3 項目は一切変更しない（`[CN-DOM-INV-008]`）。 |
| **最近再生エントリ変換（`ToRecentTrackEntry`）** | Convert | `RecentPlayedAt` が設定済みの場合に `RecentTrackEntry(TrackId, RecentPlayedAt)` を返す（未設定時は `null`）。 |
| **再生記録生成（`TrackPlayRecord.FromTrack`）** | Create Record | 指定 `Track` と再生日時・再生時間（省略時は `Track.Duration`）から不変の `TrackPlayRecord` を生成する。 |
| **集計期間生成・包含判定（`StatsDateRange.FromPeriodFilter` / `ForWeekContaining` / `ForSpecificMonth` / `ForSpecificYear` / `ForDateRange` / `Contains`）** | Evaluate Range | 期間フィルタ（`StatsPeriodFilter`）または任意指定から半開区間を生成し、指定日時が `[StartInclusive, EndExclusive)` に含まれるか判定する。 |
