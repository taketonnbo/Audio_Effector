# 主要オブジェクト一覧とモデリング (Audio Effector)

本ディレクトリでは、Audio Effectorのコアオブジェクト（名詞）の定義、属性・操作仕様、および相互関係をまとめています。

---

## 1. コレクション / シングル対応表

| オブジェクト名 | 英名 | 分類 | コレクション表示 (一覧) | シングル表示 (詳細) | 拡張設計指針 | 詳細定義 |
| :--- | :--- | :--- | :--- | :--- | :--- | :---: |
| **楽曲** | Track | プライマリ | `AllSongsView.xaml`（全曲一覧）、`FavoritesView.xaml`（お気に入り）、`ArtistsView.xaml`（アーティスト別楽曲）、`LibraryView.xaml`（アルバム展開）、`AlbumDetailView.xaml`（アルバム詳細収録曲）、`PlaylistSelectorView.xaml`（2ペインプレイリスト詳細）、`PlayQueueSidePanel.xaml`（再生キュー/履歴）、`RecentView.xaml`（最近再生した曲）、`SmartTagsView.xaml`（スマートタグ抽出曲）、`LibraryStatsView.xaml` / `ListeningStatsView.xaml`（統計ランキング）。<br>※お気に入り永続化は `FavoriteTrackEntry`（`ValueObjects`）、カスタムタグは `TagName`（`ValueObjects`・`Track.Tags` 公開、`JsonTagRepository` が `TrackTags.json` へ独立永続化）、再生履歴・統計永続化は `TrackListeningStat` / `TrackPlayRecord` / `RecentTrackEntry`（Infrastructure 層 `JsonListeningStatsRepository` 内部ストアで `ListeningStats.json` へ永続化）が担う。 | 右側パネルの再生情報・Player Pod、上部プレイヤーバー、`MiniPlayerWindow.xaml`、および `TrackPropertiesDialog.xaml`。 | 複数選択一括操作、ファイルメタデータ編集ビューの提供。 | [01_楽曲_Track.md](01_楽曲_Track.md) |
| **アルバム** | Album | プライマリ / コンテナ | `LibraryView.xaml`（グリッド表示・リスト表示）、`ArtistsView.xaml`（右ペイン所属アルバム一覧）。 | `AlbumDetailView.xaml`（独立アルバム詳細画面）、`LibraryView.xaml` 内のインライン展開（グリッド時ソケットトレイ、リスト時Expander）、および右側パネルのアルバム情報。 | リスト表示の展開トラック情報拡充・追加日時等の拡張メタデータ表示。 | [02_アルバム_Album.md](02_アルバム_Album.md) |
| **プレイリスト** | UserPlaylist | プライマリ / コンテナ | `PlaylistSelectorView.xaml`（左ペイン: 検索・ソート付き一覧 / 右ペイン: Hero ヘッダー＋仮想化楽曲テーブル＋D&D 曲順並び替えの 2 ペイン構成）。 | 同 2 ペイン右ペインへ統合済み。 | スマートプレイリスト・M3U インポート/エクスポート。 | [03_プレイリスト_UserPlaylist.md](03_プレイリスト_UserPlaylist.md) |
| **再生キュー** | PlayQueue | コンテナ / ワークスペース（ランタイム状態） | `PlayQueueSidePanel.xaml`（2層セクション `UserQueue` + `AlbumQueue`、D&D 並び替え・昇格移動、および `PlayHistory` タブ）、`MiniPlayerWindow.xaml`（下部連結キュー）。 | 右側パネルおよび上部バーの現在再生曲表示。 | 複数選択やミニプレイヤー側キュー操作の拡張。 | [04_再生キュー_PlayQueue.md](04_再生キュー_PlayQueue.md) |
| **エフェクトプリセット** | EqualizerPreset | セカンダリ / 設定 | プリセット選択コンボボックス（`EqualizerViewModel.Presets`）。 | `EqualizerView.xaml`（Sliders / Frequency Curve 2 タブ、10バンド EQ、A/B スロット比較、Bypass、Preamp/AutoGain/Limiter、AutoSwitch、マスター音量）。 | 再生画面と併用しやすいモードレス配置への拡張。 | [05_エフェクトプリセット_EqualizerPreset.md](05_エフェクトプリセット_EqualizerPreset.md) |
| **接続機器** | Device | セカンダリ / ロケーション | `DeviceSyncView.xaml` のデバイス選択コンボボックス（`DeviceBrowserViewModel.RemovableDrives` / 要素: `MainViewModel.DeviceViewModel`）。 | `DeviceSyncView.xaml` のディレクトリブラウザ（既定フォルダ記憶・容量予測バー・形式変換・`.lrc` 同梱転送・キャンセル対応）および `DeviceManagerDialog.xaml`（`DeviceAlbum` / `DeviceTrack` の一覧・削除・端末→PC 取り込み）。 | 常時接続ドライブの除外設定等の細分化。 | [06_接続機器_Device.md](06_接続機器_Device.md) |
| **リスニング統計** | TrackListeningStat | プライマリ / 独立集約ルート | `LibraryStatsView.xaml`（期間別 KPI・TOP 10・推移・聴取傾向）、`ListeningStatsView.xaml`（よく聴く曲ランキング）、`RecentView.xaml`（最近再生した曲一覧）。 | 個別楽曲の累計再生回数・累計再生時間・最終再生日時（`ListeningStatsApplicationService.GetTrackStat`）。 | 期間比較・エクスポート機能の検討。 | [07_リスニング統計_TrackListeningStat.md](07_リスニング統計_TrackListeningStat.md) |
| **アプリ設定** | AppSettings | セカンダリ / 不変設定ルート | — | `SettingsDialog.xaml`（5 つの不変設定 VO：`Playback`, `Equalizer`, `Library`, `DeviceTransfer`, `LrcGeneration` をカテゴリ別セクションで編集。システム運用設定は Application 層 `SystemAppSettings`、UI 設定は Presentation 層 `UiSettings` へ分離）。 | プロファイル切替・設定インポート／エクスポートの検討。 | [08_アプリ設定_AppSettings.md](08_アプリ設定_AppSettings.md) |
| **歌詞ドキュメント** | LyricsDocument | セカンダリ / 値オブジェクト | — | `LyricsView.xaml`（同期ハイライト・自動スクロール・行クリックシーク・非同期閲覧）および `LrcGeneratorDialog.xaml`（テキスト強制アライメント／音声文字起こし生成・オフセット調整プレビュー）。 | 歌詞編集・マルチ言語訳詞表示の拡張。 | [09_歌詞ドキュメント_LyricsDocument.md](09_歌詞ドキュメント_LyricsDocument.md) |

---

## 2. オブジェクト関係図 (Mermaid)

Domain 層の主要エンティティ・永続化集約と、ランタイム状態（`PlayQueue`）・接続機器モデルの相互関係を示します。UI 一時状態や表示整形プロパティは Presentation 層の `*ItemViewModel` へ分離しています（第 3 節参照）。

```mermaid
classDiagram
    class Track {
        +TrackId Id
        +AlbumId AlbumId
        +AudioPath FilePath
        +string Title
        +string Artist
        +string AlbumArtist
        +string Album
        +TimeSpan Duration
        +bool IsFavorite
        +IReadOnlyList~TagName~ Tags
        +bool IsLossless
        +bool IsHiRes
        +bool IsAvailable
    }

    class FavoriteTrackEntry {
        +TrackId TrackId
        +DateTime AddedAt
    }

    class TagName {
        <<ValueObject>>
        +string Value
    }

    class TrackListeningStat {
        +TrackId Id
        +int PlayCount
        +TimeSpan TotalListeningDuration
        +DateTime LastPlayedAt
        +DateTime? RecentPlayedAt
    }

    class TrackPlayRecord {
        <<ValueObject>>
        +DateTime PlayedAt
        +TrackId TrackId
        +TimeSpan PlayedDuration
    }

    class RecentTrackEntry {
        +TrackId TrackId
        +DateTime PlayedAt
    }

    class Album {
        +AlbumId Id
        +string Title
        +string Artist
        +uint Year
        +bool ContainsHiRes
        +bool ContainsLossless
        +IReadOnlyList~Track~ Tracks
    }

    class UserPlaylist {
        +PlaylistId Id
        +string Name
        +IReadOnlyList~TrackId~ TrackIds
        +DateTime CreatedAt
        +DateTime UpdatedAt
    }

    class PlayQueue {
        <<runtime>>
        +IReadOnlyList~Track~ UserQueue
        +IReadOnlyList~Track~ AlbumQueue
        +ObservableCollection~Track~ PlayHistory
        +Track? CurrentTrack
    }

    class EqualizerPreset {
        +EqualizerPresetId Id
        +string Name
        +IReadOnlyList~FrequencyBand~ Bands
        +bool IsCustom
    }

    class DeviceViewModel {
        <<presentation>>
        +string Name
        +string DeviceKey
        +DriveInfo? Drive
        +MediaDevice? MtpDevice
    }

    class DeviceAlbum {
        +DevicePath Id
        +DevicePath Path
        +string Title
        +string Artist
        +IReadOnlyList~DeviceTrack~ Tracks
    }

    class DeviceTrack {
        +DevicePath Id
        +DevicePath Path
        +string Title
        +string Artist
        +string Album
        +long FileSizeBytes
    }

    class AppSettings {
        <<record>>
        +AudioPlaybackSettings Playback
        +EqualizerSettings Equalizer
        +LibrarySettings Library
        +DeviceTransferSettings DeviceTransfer
        +LrcGenerationSettings LrcGeneration
    }

    class LyricsDocument {
        <<ValueObject>>
        +IReadOnlyList~LyricLine~ Lines
        +bool IsSynced
        +LrcOriginType OriginType
        +TimeSpan Offset
        +LyricsSourceType SourceType
    }

    class LyricLine {
        <<ValueObject>>
        +int Index
        +TimeSpan? Timestamp
        +string Text
    }

    Album "1" *-- "1..*" Track : 内包 (Contains)
    FavoriteTrackEntry "0..1" ..> "1" Track : TrackId 参照 (favorites.json)
    Track "1" *-- "0..*" TagName : カスタムタグ保持 (TrackTags.json 永続化分離)
    TrackListeningStat "0..1" ..> "1" Track : TrackId 参照 (ListeningStats.json)
    TrackListeningStat "1" ..> "0..1" RecentTrackEntry : 最近再生を導出
    TrackPlayRecord "0..*" ..> "1" Track : TrackId 参照 (ListeningStats.json)
    RecentTrackEntry "0..1" ..> "1" Track : TrackId 参照
    UserPlaylist "0..*" o-- "0..*" Track : 参照・順序付き (playlists.json)
    PlayQueue "1" o-- "0..*" Track : 予約/アルバムキュー・履歴格納
    DeviceViewModel "1" o-- "0..*" DeviceAlbum : 転送済み管理 (DeviceAlbumItemViewModel経由)
    DeviceAlbum "1" *-- "0..*" DeviceTrack : 内包 (Contains)
    DeviceViewModel "0..*" ..> Track : 転送・取り込み
    DeviceViewModel "0..*" ..> Album : 転送・取り込み
    LyricsDocument "1" *-- "0..*" LyricLine : 歌詞行保持
    LyricsDocument "0..1" ..> "1" Track : 楽曲の同期/非同期歌詞
    AppSettings ..> EqualizerPreset : LastUsedEffectPreset / AutoSwitch 参照
```

---

## 3. レイヤー分離方針と関連永続化集約

### 3.1 Domain エンティティ基盤と Presentation `ItemViewModel` の分離（`#811` / `#813` / `#867`）
- **Domain 層（`AudioEffector.Domain/Entities/`）**: 識別子を持つ全ドメインエンティティ（`Track`, `Album`, `UserPlaylist`, `EqualizerPreset`, `TrackListeningStat`, `DeviceAlbum`, `DeviceTrack`）は抽象基底クラス `Entity<TId>` を継承し、実型一致＋`Id` 等価による同一性判定・ハッシュ計算を統一しています（`DeviceAlbum` / `DeviceTrack` は `DevicePath` 値オブジェクト、`Album` は `Track` 群から `AlbumGroupingResolver` で導出される独立リポジトリ非保持のモデル）。WPF 型・`INotifyPropertyChanged`・UI 一時状態（選択状態・展開状態・再生中フラグ・デバイス転送済みフラグ）・表示文字列整形を持たない純粋なドメインモデルとして設計しています。
- **Presentation 層（`AudioEffector/Presentation/ViewModels/`）**:
  - `TrackItemViewModel` / `TrackDisplayFormatter`: `Track` をラップし、`DurationString` / `QualityLabel` / `QualityInfo` の表示整形と、`IsPlaying` / `IsSelected` / `IsOnDevice` の UI 状態を管理します。
  - `AlbumItemViewModel`: `Album` をラップし、`RepresentativeTrackFilePath`・`IsTracksExpanded`・`IsSelected`・`IsOnDevice`（配下 `TrackItemViewModel` との弱参照イベントによる親子連動）を管理します。
  - `PlaylistItemViewModel`: `UserPlaylist` をラップし、2×2 分割サムネイル用パス（`ThumbnailTrackPaths` / `Thumbnail1`〜`Thumbnail4`）とメタデータ変更通知を管理します。
  - `DeviceAlbumItemViewModel` / `DeviceTrackItemViewModel`: `DeviceAlbum` / `DeviceTrack` をラップし、`IsSelected` / `IsExpanded` および UI コレクション変更通知を管理します。

### 3.2 関連する永続化集約・値オブジェクト・ReadModel
- **`TagName`（`AudioEffector.Domain/ValueObjects/TagName.cs`）および `TrackTags.json`**: 音声ファイルのタグ領域を改変せず、`TagName` 値オブジェクト（正規化・大文字小文字非区別等価性）として `Track.Tags` に保持し、永続化辞書は Infrastructure 層 `JsonTagRepository` 内部ストアで `TrackId` 単位に独立管理します（`SmartTagsView.xaml` で利用、#869）。
- **`TrackListeningStat`（`AudioEffector.Domain/Entities/TrackListeningStat.cs`）および `TrackPlayRecord`（`ValueObjects` / `ListeningStats.json`）**: 楽曲単位の独立集約ルート `TrackListeningStat`（直近再生日時 `RecentPlayedAt` を含む）と不変の再生記録 `TrackPlayRecord` をドメイン中心モデルとし、ファイル丸ごとコンテナは Infrastructure 層 `JsonListeningStatsRepository` 内部ストアへ分離しています（読み取りスナップショットは `ReadModels/ListeningStatsSnapshot.cs`、`RecentView.xaml`・`LibraryStatsView.xaml`・`ListeningStatsView.xaml` で利用、#870）。詳細は [07_リスニング統計_TrackListeningStat.md](07_リスニング統計_TrackListeningStat.md) を参照してください。
- **`AppSettings` と 5 つの不変設定 VO（`AudioEffector.Domain/Entities/AppSettings.cs` / `ValueObjects/*Settings.cs`）**: 音楽ドメイン設定を 5 つの不変 `sealed record`（`AudioPlaybackSettings`, `EqualizerSettings`, `LibrarySettings`, `DeviceTransferSettings`, `LrcGenerationSettings`）へ分割して `AppSettings` で束ね、システム運用設定は Application 層 `SystemAppSettings`（`AudioEffector.Application/Settings/`）、UI 外観・レイアウト設定は Presentation 層 `UiSettings`（`AudioEffector/Presentation/Settings/`）へ 3 層分離しています（#815, #871）。詳細は [08_アプリ設定_AppSettings.md](08_アプリ設定_AppSettings.md) を参照してください。
- **`LyricsDocument` / `LyricLine`（`AudioEffector.Domain/ValueObjects/`）**: 同期／非同期歌詞データと O(log N) 二分探索による現在行特定・シーク位置計算を不変値オブジェクトとしてカプセル化しています（#868）。詳細は [09_歌詞ドキュメント_LyricsDocument.md](09_歌詞ドキュメント_LyricsDocument.md) を参照してください。
- **ドメイン層 6 ディレクトリ構成（#864〜#871 完了）**: `Entities/`（エンティティおよび設定ルート）、`Enums/`（全ドメイン列挙型を 1 ファイル 1 型で一元管理）、`ValueObjects/`（不変値オブジェクト群）、`ReadModels/`（集計・表示用読み取り専用モデル群）、`Services/`（純粋計算・照合ドメインサービス）、`Repositories/`（集約指向非同期リポジトリ契約）へ整理しています（詳細は [ドメイン層詳細設計書](../../詳細設計/アーキテクチャ/ドメイン層詳細設計書.md) を参照）。
