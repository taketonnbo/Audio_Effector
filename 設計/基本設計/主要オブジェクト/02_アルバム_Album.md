# オブジェクト抽出テーブル: アルバム (Album)

## 1. 基本情報
- **オブジェクト名**: アルバム
- **英語名**: Album
- **分類**: プライマリオブジェクト / コンテナオブジェクト（`Track` 群から `AlbumGroupingResolver` によって導出される読み取り寄りのドメインモデル。独立リポジトリ非保持）
- **責務**: 同一作品としてまとめられた楽曲群を集約し、音質フラグ・収録曲数・総再生時間・合計容量とともに音楽作品としてのまとまりを提供する。

## 2. コレクション / シングル構成

> [!IMPORTANT]
> **コレクション / シングル構成**:
> - **コレクション表示**:
>   - `LibraryView.xaml`: グリッド表示（カード形式）とリスト表示（行形式）をツールバーの `ToggleViewCommand` で切り替え可能。ソート基準（`Artist` / `Album` / `ReleaseYear` / `TrackCount` / `TotalDuration` / `AudioQuality` / `DataSize` の 7 種類、日本語ラベル表示）および昇順/降順の切り替えに対応。
>   - `ArtistsView.xaml`: 選択アーティストの右ペイン上部にて所属アルバムカードを横スクロール一覧表示。
> - **展開・詳細表示**:
>   - `LibraryView.xaml` の各アルバムカード/行において、インラインで収録曲リストを展開表示（グリッド時はソケット風オーバーレイトレイ、リスト時はExpander）します。
>   - 独立したシングル詳細画面 `AlbumDetailView.xaml`（`ViewType.AlbumDetail`、[アルバム情報UI仕様書](../画面設計/アルバム情報/アルバム情報UI仕様書.md)）にて、大判高精細カバーアート・アルバムメタデータ・音質バッジ・クイックアクションボタン群・UI仮想化収録曲リストを中央ワークスペースにフルビュー表示します。
>   - また、メイン画面右側パネルに選択・再生中アルバムのアートワークと収録曲リストが表示されます。

## 3. 属性（プロパティ）定義

Domain 層の集約属性（`Album`）と、Presentation 層の表示・UI 状態属性（`AlbumItemViewModel`）を分離して管理します。

### 3.1 Domain 属性 ([Album.cs](../../../AudioEffector.Domain/Entities/Album.cs))

| プロパティ名 | 型 | 説明 | コレクション表示 | 展開・詳細表示 |
| :--- | :--- | :--- | :---: | :---: |
| **Id** | `AlbumId` | アルバムを一意に識別する強型付け ID（`Entity<AlbumId>` 基底クラスを継承。`AlbumId.New()` で採番し所属トラックおよび `tracks.json` へ永続化。同一性判定 `Equals` / `GetHashCode` / `==` / `!=` は `Id` 基準） | - | - |
| **Title / Name** | `string` | アルバムタイトル名（`Name` は `Title` の別名。読み取り専用・`public set` 禁止。コンストラクタおよび `UpdateMetadata` で空文字時は `"Unknown Album"` へ補完） | ○ | ○ |
| **Artist** | `string` | アルバムアーティスト名（読み取り専用・`public set` 禁止。コンストラクタおよび `UpdateMetadata` で空文字時は `"Unknown Artist"` へ補完） | ○ | ○ |
| **Year** | `uint` | リリース年（読み取り専用・更新は `UpdateMetadata` 経由） | - | ○ |
| **Tracks** | `IReadOnlyList<Track>` | 所属楽曲の読み取り専用コレクション（変更は `AddTrack` / `RemoveTrack` / `ReplaceTracks` / `ClearTracks` ドメインメソッド経由。コンストラクタ・`AddTrack`・`ReplaceTracks` で同一 `TrackId` の重複混入を防止） | - | ○ (インライン展開/詳細) |
| **TrackCount** | `int` | 収録楽曲数 | ○ (アーティスト画面等) | ○ (トレイヘッダー等) |
| **TotalDuration** | `TimeSpan` | アルバム総再生時間 | - | ○ |
| **TotalFileSizeBytes** | `long` | 所属トラックのファイルサイズ合計（バイト、`FileSizeBytes == null` は `0L` 扱い、データサイズソートに使用） | - | - |
| **ContainsHiRes / ContainsLossless** | `bool` | ハイレゾ / ロスレス楽曲を含むか | ○ (音質バッジ) | ○ |

### 3.2 Presentation 層の UI 状態・表示属性 ([AlbumItemViewModel.cs](../../../AudioEffector/Presentation/ViewModels/AlbumItemViewModel.cs))

| プロパティ名 | 型 | 説明 | コレクション表示 | 展開・詳細表示 |
| :--- | :--- | :--- | :---: | :---: |
| **Tracks** | `ObservableCollection<TrackItemViewModel>` | 収録トラックの UI ラッパー一覧 | - | ○ |
| **RepresentativeTrackFilePath** | `string` | `TrackDisplayFormatter.GetRepresentativeTrackFilePath` によるアート遅延読込用の代表トラックファイルパス（カバーアートは `AlbumArtLoader.SourcePath` / `AlbumDetailViewModel.CoverImage` で非同期読込） | ○ (`AlbumArtLoader`) | ○ |
| **IsOnDevice** | `bool` | 接続機器に全収録曲が転送済みか | ○ (機器転送選択時グレーアウト) | - |
| **IsSelected** | `bool` | 機器転送選択モード時の選択状態 | ○ (CheckBox) | - |
| **IsTracksExpanded** | `bool` | トラック展開中かどうか（グリッド時は単一排他展開） | ○ | - |

#### `AlbumItemViewModel` の親子連動ルール
- **未転送曲のみ選択連動**: `AlbumItemViewModel.IsSelected` は `IsOnDevice == true` の場合に変更を抑止します。`IsSelected = true` 設定時は配下の未転送トラック（`!track.IsOnDevice`）のみ `IsSelected = true` に連動させ、`false` 設定時は配下全トラックの選択を解除します。
- **全曲転送済み判定と弱参照購読**: 配下の各 `TrackItemViewModel.IsOnDevice` 変更を弱参照イベントブリッジ（`WeakTrackOnDeviceSubscription`）で購読し、`Tracks.Count > 0 && Tracks.All(t => t.IsOnDevice)` によりアルバム全体の `IsOnDevice` を自動更新します（`IsOnDevice` が `true` になった際は `IsSelected` も自動解除）。一括評価時は `ApplyTracksOnDeviceState` で中間再評価を抑止し、最後に 1 回だけ評価します。

## 4. アクション（操作）定義

| アクション名 | 動詞 | トリガー / 操作 | 影響・結果 | 状態 | 関連コマンド / 実装 |
| :--- | :--- | :--- | :--- | :---: | :--- |
| **一括再生する** | Play All | アルバムの再生ボタンクリック、または右クリック「再生」 | アルバム全曲をキューに展開し再生開始（シャッフルON時はランダム開始） | 実装済み | `PlayAlbumCommand` ([LibraryViewModel.cs](../../../AudioEffector/Presentation/ViewModels/LibraryViewModel.cs)) |
| **次に再生** | Play Next | アルバム右クリック「次に再生」 | アルバム全曲を予約キューの先頭に一括挿入 | 実装済み | `PlayNextAlbumCommand` |
| **最後に再生** | Enqueue | アルバム右クリック「最後に再生」 | アルバム全曲を再生キューの末尾に追加 | 実装済み | `EnqueueAlbumCommand` |
| **トラック一覧展開** | Expand Tracks | グリッド時: 下部トグルボタン押下 / リスト時: Expander押下 | 収録曲リスト（ソケットトレイまたはExpander）を展開 | 実装済み | `IsTracksExpanded` |
| **プレイリスト追加** | Add to Playlist | アルバム内 `+` ボタン、または右クリック「プレイリストに追加...」 | プレイリスト選択ダイアログからアルバム収録曲を一括追加 | 実装済み | `ShowAddAlbumToPlaylistDialogCommand` ([PlaylistViewModel.cs](../../../AudioEffector/Presentation/ViewModels/PlaylistViewModel.cs)) |
| **削除する** | Delete | アルバム右クリック「削除」 | 確認ダイアログのうえアルバムと収録曲をライブラリ・お気に入りから除外 | 実装済み | `DeleteAlbumCommand` ([LibraryViewModel.cs](../../../AudioEffector/Presentation/ViewModels/LibraryViewModel.cs)) |
| **フォルダスキャン** | Scan Folder | フォルダ画面の「SCAN FOLDER」ボタン | 指定フォルダを走査しアルバム・楽曲を構築 | 実装済み | `LoadAndSyncFolderAsync` ([LibraryApplicationService.cs](../../../AudioEffector.Application/ApplicationServices/LibraryApplicationService.cs)) |
| **詳細情報画面の表示** | Show Details | グリッド右下情報ボタン、または右クリック「アルバム詳細情報を表示」 | 中央ワークスペースに `AlbumDetailView`（`ViewType.AlbumDetail`）を表示し、詳細メタデータと全収録曲を操作可能にする | 実装済み | `ShowAlbumInfoCommand` ([LibraryViewModel.cs](../../../AudioEffector/Presentation/ViewModels/LibraryViewModel.cs)) / `AlbumDetailViewModel` |

## 5. 関連仕様・設計指針
- **一意の `AlbumId` と導出ドメインモデルの位置づけ（#332, #867）**: `Album` は `Entity<AlbumId>` を継承し、`TrackId` / `PlaylistId` と同じ純粋な強型付け GUID（`AlbumId.New()`）を識別子として同一性判定・ハッシュ化を行う。独立した永続化リポジトリは持たず、`Track` 群から `AlbumGroupingResolver`（`Track.AlbumArtist` 優先、未設定コンピレーションは `"Various Artists"` フォールバック）によって導出される読み取り寄りのドメインモデルとして位置づけ、同一作品の全トラックへ共通の `AlbumId` を割り当てて `tracks.json` へ永続化することで、WPF 本体・MCP サーバ・再起動を跨いで一貫した ID 指定操作（`LibraryApplicationService.GetAlbumByIdAsync` 等）が可能となる。メタデータ更新は `UpdateMetadata` 経由で正規化し、`AddTrack` / `ReplaceTracks` で同一 `TrackId` の重複混入を防止する。
- **アルバム詳細シングルビュー（実装済み）**: インライン展開に加え、選択アルバムの大判高精細アート・メタ情報・音質バッジ・クイックアクション・UI仮想化収録曲リストを中央ワークスペースで閲覧・操作できる詳細ビュー（[アルバム情報UI仕様書](../画面設計/アルバム情報/アルバム情報UI仕様書.md)）を提供する。
- **リスト表示の展開トラック情報拡充（拡張構想）**: リスト表示で展開したトラック行への再生時間・アーティスト・お気に入り・トラック番号・音質バッジおよび追加日時等のさらなる拡充。
