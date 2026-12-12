# オブジェクト抽出テーブル: リスニング統計 (TrackListeningStat)

## 1. 基本情報
- **オブジェクト名**: リスニング統計
- **英語名**: TrackListeningStat（関連値オブジェクト: `TrackPlayRecord`, `RecentTrackEntry`, `StatsDateRange` / 関連 ReadModel: `ListeningStatsSnapshot`, `LibraryStatsSnapshot`, `LibraryStatsSummary`, `RankedTrackStat`, `RankedArtistStat`, `RankedAlbumStat`, `ListeningTrendPoint`, `ListeningHabitDistribution`, `ListeningHabitBucket`）
- **分類**: プライマリオブジェクト / 独立集約ルート（`Track` とは `TrackId` で疎結合に紐づく）
- **責務**: 楽曲単位の累計再生回数・累計再生時間・最終再生完了日時および「最近再生した曲」表示用の最新再生日時を保持し、再生完了記録・履歴クリアの不変条件を保護する。日時毎の再生履歴（`TrackPlayRecord`）と組み合わせ、期間別統計・ランキング・聴取傾向の集計基盤となる。

## 2. コレクション / シングル構成

> [!IMPORTANT]
> **コレクション / シングル構成**:
> - **コレクション表示**:
>   - `RecentView.xaml`: 最近再生した曲一覧（`TrackListeningStat.ToRecentTrackEntry()` から導出される `RecentTrackEntry` を新しい順に表示・個別除外・全クリア対応）。
>   - `LibraryStatsView.xaml`: ライブラリ全体リスニング統計画面（期間フィルタ `StatsPeriodFilter` / 任意期間 `StatsDateRange` に基づく KPI サマリ、曲・アーティスト・アルバム各 TOP 10 ランキング、日別／月別推移グラフ、時間帯／曜日別聴取傾向）。
>   - `ListeningStatsView.xaml`: リスニング統計ダッシュボード（全体・アルバム別のよく聴く曲ランキング、総再生統計、全件リセット操作）。
> - **シングル表示**: 再生中楽曲・アルバム詳細・統計ランキング内での個別楽曲の累計再生回数・累計再生時間・最終再生日時表示（`ListeningStatsApplicationService.GetTrackStat(TrackId)`）。

## 3. 属性（プロパティ）定義

Domain 層の独立集約ルート（`TrackListeningStat`）、不変値オブジェクト（`TrackPlayRecord`, `RecentTrackEntry`, `StatsDateRange`）、および集計用読み取り専用モデル（`ReadModels`）を責務別に分離しています。

### 3.1 Domain エンティティ属性 ([TrackListeningStat.cs](../../../AudioEffector.Domain/Entities/TrackListeningStat.cs))

| プロパティ名 | 型 | 説明 | 統計画面表示 | 最近再生表示 |
| :--- | :--- | :--- | :---: | :---: |
| **Id / TrackId** | `TrackId` | `Entity<TrackId>` 基底クラスを継承する楽曲の一意識別子（`TrackId` は `Id` へ委譲。空 GUID 禁止、実型一致＋`TrackId` 基準で同一性判定） | ○ (楽曲解決キー) | ○ (楽曲解決キー) |
| **PlayCount** | `int` | 累計再生回数（再生完了判定ベース。コンストラクタで負値は `0` へクランプ） | ○ | - |
| **TotalListeningDuration** | `TimeSpan` | 累計再生時間（再生完了判定ベース。負値は `TimeSpan.Zero` へクランプ） | ○ | - |
| **LastPlayedAt** | `DateTime` | 最終再生完了日時（未完了のみの場合は `DateTime.MinValue`） | ○ | - |
| **RecentPlayedAt** | `DateTime?` | 「最近再生した曲」一覧表示用の最新再生日時（一覧から除外・クリア時は `null`。累計統計とは独立して管理） | - | ○ |

#### ドメインメソッドと不変条件
- **生成**: `TrackListeningStat.FromTrack(Track)` により対象楽曲の初期統計エントリを生成可能。
- **再生完了記録 (`RecordPlaybackCompleted`)**: `PlayCount` を `+1` し、正の再生時間を `TotalListeningDuration` へ加算、`LastPlayedAt` および `RecentPlayedAt` を新しい日時で更新する。
- **最近再生履歴の独立管理 (`RecordRecentPlayed` / `ClearRecentPlayed` / `ToRecentTrackEntry`)**: 最近再生日時のみを更新・クリアし、累計統計（`PlayCount` / `TotalListeningDuration` / `LastPlayedAt`）には影響を与えない。

### 3.2 関連値オブジェクト・ReadModel

| 対象型 | 配置 | 主なプロパティ・役割 |
| :--- | :--- | :--- |
| **`TrackPlayRecord`** | `AudioEffector.Domain.ValueObjects` | 1 回分の楽曲再生完了記録（`PlayedAt`, `TrackId`, `PlayedDuration`）を表す不変 `sealed record`。期間別統計集計の正本データ |
| **`RecentTrackEntry`** | `AudioEffector.Domain.ValueObjects` | 最近再生した曲の軽量参照（`TrackId`, `PlayedAt`）を表す不変 `sealed record` |
| **`StatsDateRange`** | `AudioEffector.Domain.ValueObjects` | ライブラリ全体統計の任意半開区間 `[StartInclusive, EndExclusive)` 判定モデル（`AllTime` 共有インスタンス提供） |
| **`ListeningStatsSnapshot`** | `AudioEffector.Domain.ReadModels` | 全楽曲の累計統計一覧（`TrackStats`）と再生履歴記録一覧（`PlayRecords`）を束ねる不変スナップショット（`Empty` 提供） |
| **`LibraryStatsSnapshot` / `LibraryStatsSummary`** | `AudioEffector.Domain.ReadModels` | 対象期間の KPI サマリ・TOP N ランキング（`RankedTrackStat` / `RankedArtistStat` / `RankedAlbumStat`）・推移（`ListeningTrendPoint`）・聴取傾向（`ListeningHabitDistribution` / `ListeningHabitBucket`）を束ねる不変集計モデル |

### 3.3 永続化分離 ([IListeningStatsRepository.cs](../../../AudioEffector.Domain/Repositories/IListeningStatsRepository.cs))
- 永続化は `IListeningStatsRepository`（および `IRecentTrackRepository`）を実装する Infrastructure 層 `JsonListeningStatsRepository` が `ListeningStats.json` へ一元保存する（`SchemaVersion` やファイル丸ごとコンテナは内部 DTO / ストアへ隔離済み）。

## 4. アクション（操作）定義

| アクション名 | 動詞 | トリガー / 操作 | 影響・結果 | 状態 | 関連コマンド / 実装 |
| :--- | :--- | :--- | :--- | :---: | :--- |
| **再生完了の自動記録** | Record Playback | `IAudioService.TrackPlaybackEnded` 発火時 | `TrackListeningStat` の累計更新および `TrackPlayRecord` の追記・永続化 | 実装済み | `ListeningStatsApplicationService.RecordPlaybackCompleted` ([ListeningStatsApplicationService.cs](../../../AudioEffector.Application/ApplicationServices/ListeningStatsApplicationService.cs)) |
| **最近再生した曲の記録・除外・クリア** | Manage Recent | 楽曲再生開始、または `RecentView.xaml` の除外／全クリア操作 | `RecentPlayedAt` の更新・解除（累計統計と `TrackPlayRecord` は保全） | 実装済み | `RecordRecentTrackAsync`, `RemoveRecentTrackAsync`, `ClearRecentTracksAsync` |
| **期間別ライブラリ統計の集計・閲覧** | View Library Stats | サイドバー「統計」選択、期間フィルタ／任意期間指定 | 対象期間の KPI・ランキング・推移・聴取傾向を集計表示 | 実装済み | `LibraryStatsApplicationService.GetStats(LibraryStatsQuery)` ([LibraryStatsApplicationService.cs](../../../AudioEffector.Application/ApplicationServices/LibraryStatsApplicationService.cs)) |
| **よく聴く曲ランキング表示** | View Top Tracks | ダッシュボード／アルバム統計表示 | 全体またはアルバム内の再生回数 TOP N を抽出 | 実装済み | `GetTopPlayedTracks`, `GetTopPlayedTracksForAlbum` |
| **リスニング統計の全件リセット** | Reset All Stats | 統計画面または設定画面のリセット操作（確認ダイアログ付き） | 累計統計および再生履歴記録を全消去し `StatsReset` を通知 | 実装済み | `ListeningStatsApplicationService.ResetAllStats` |

## 5. 関連仕様書
- [リスニング統計ダッシュボード（機能仕様）](../機能仕様/リスニング統計ダッシュボード.md) / [詳細設計](../../詳細設計/機能別/リスニング統計ダッシュボード.md)
- [ライブラリ全体リスニング統計（機能仕様）](../機能仕様/ライブラリ全体リスニング統計.md) / [詳細設計](../../詳細設計/機能別/ライブラリ全体リスニング統計.md)
- [09. リスニング統計・ライブラリ全体統計（ユースケース）](../ユースケース/09_リスニング統計・ライブラリ全体統計.md)
