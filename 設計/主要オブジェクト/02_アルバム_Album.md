# オブジェクト抽出テーブル: アルバム (Album)

## 1. 基本情報
- **オブジェクト名**: アルバム
- **英語名**: Album
- **分類**: プライマリオブジェクト / コンテナオブジェクト
- **責務**: 同一アルバム名でまとめられた楽曲群を集約し、ジャケット画像・音質フラグとともに音楽作品としてのまとまりを提供する。

## 2. コレクション / シングル構成

> [!IMPORTANT]
> **コレクション / シングル構成**:
> - **コレクション表示**:
>   - `LibraryView.xaml`: グリッド表示（カード形式）とリスト表示（行形式）をツールバーの `ToggleViewCommand` で切り替え可能。ソート基準（`Artist` / `Album` / `ReleaseYear` / `TrackCount` / `TotalDuration` / `AudioQuality` / `DataSize` の 7 種類、日本語ラベル表示）および昇順/降順の切り替えに対応（#798）。
>   - `ArtistsView.xaml`: 選択アーティストの右ペイン上部にて所属アルバムカードを横スクロール一覧表示。
> - **展開・詳細表示**:
>   - `LibraryView.xaml` の各アルバムカード/行において、インラインで収録曲リストを展開表示（グリッド時はソケット風オーバーレイトレイ、リスト時はExpander）します。
>   - 独立したシングル詳細画面 `AlbumDetailView.xaml`（`ViewType.AlbumDetail`、[アルバム情報UI仕様書](../画面設計/アルバム情報/アルバム情報UI仕様書.md)）にて、大判高精細カバーアート・アルバムメタデータ・音質バッジ・クイックアクションボタン群・UI仮想化収録曲リストを中央ワークスペースにフルビュー表示します。
>   - また、メイン画面右側パネルに選択・再生中アルバムのアートワークと収録曲リストが表示されます。

## 3. 属性（プロパティ）定義

| プロパティ名 | 型 | 説明 | コレクション表示 | 展開・詳細表示 | 実装プロパティ ([Album.cs](../../AudioEffector.Domain/Entities/Album.cs)) |
| :--- | :--- | :--- | :---: | :---: | :--- |
| **Id** | `AlbumId` | アルバムを一意に識別する強型付けID（`AlbumId.New()` で採番し所属トラックおよび `tracks.json` へ永続化） | - | - | `Album.Id` |
| **Title / Name** | `string` | アルバムタイトル名 | ○ | ○ | `Album.Title`, `Album.Name` |
| **Artist** | `string` | アルバムアーティスト名 | ○ | ○ | `Album.Artist` |
| **Year** | `uint` | リリース年 | - | ○ | `Album.Year` |
| **RepresentativeTrackFilePath** | `string` | アート遅延読込用の代表トラックファイルパス（※Presentation 層の `AlbumItemViewModel` / `TrackDisplayFormatter` へ分離、#811。カバーアートは `AlbumArtLoader.SourcePath` / `AlbumDetailViewModel.CoverImage` で非同期読込） | ○ (`AlbumArtLoader`) | ○ | `AlbumItemViewModel.RepresentativeTrackFilePath` |
| **Tracks** | `IReadOnlyList<Track>` | 所属楽曲の読み取り専用コレクション（変更は `AddTrack` / `RemoveTrack` / `ReplaceTracks` / `ClearTracks` ドメインメソッド経由、#811） | - | ○ (インライン展開リスト) | `Album.Tracks` |
| **TrackCount** | `int` | 収録楽曲数 | ○ (アーティスト画面等) | ○ (トレイヘッダー等) | `Album.TrackCount` |
| **TotalDuration** | `TimeSpan` | アルバム総再生時間 | - | ○ | `Album.TotalDuration` |
| **TotalFileSizeBytes** | `long` | 所属トラックのファイルサイズ合計（バイト、`FileSizeBytes == null` は `0L` 扱い、データサイズソートに使用、#798） | - | - | `Album.TotalFileSizeBytes` |
| **ContainsHiRes / ContainsLossless** | `bool` | ハイレゾ / ロスレス楽曲を含むか | ○ (音質バッジ) | ○ | `Album.ContainsHiRes`, `Album.ContainsLossless` |
| **IsOnDevice** | `bool` | 接続機器に全収録曲が転送済みか（※Presentation 層の `AlbumItemViewModel` で管理、#811） | ○ (機器転送選択時グレーアウト) | - | `AlbumItemViewModel.IsOnDevice` |
| **IsSelected** | `bool` | 機器転送選択モード時の選択状態（配下トラックと連動。※Presentation 層の `AlbumItemViewModel` で管理、#811） | ○ (CheckBox) | - | `AlbumItemViewModel.IsSelected` |
| **IsTracksExpanded** | `bool` | トラック展開中かどうか（グリッド時は単一排他展開。※Presentation 層の `AlbumItemViewModel` で管理、#811） | ○ | - | `AlbumItemViewModel.IsTracksExpanded` |
| **BitrateDisplay / FormatDisplay / DateAdded** | 各種 | 代表ビットレート・フォーマット表示・追加日時 | - | - | 拡張構想 (#188 / #233) |

## 4. アクション（操作）定義

| アクション名 | 動詞 | トリガー / 操作 | 影響・結果 | 状態 | 関連コマンド / 実装 |
| :--- | :--- | :--- | :--- | :---: | :--- |
| **一括再生する** | Play All | アルバムの再生ボタンクリック、または右クリック「再生」 | アルバム全曲をキューに展開し再生開始（シャッフルON時はランダム開始） | 実装済み | `PlayAlbumCommand` ([LibraryViewModel.cs](../../AudioEffector/Presentation/ViewModels/LibraryViewModel.cs)) |
| **次に再生** | Play Next | アルバム右クリック「次に再生」 | アルバム全曲を予約キューの先頭に一括挿入 | 実装済み | `PlayNextAlbumCommand` |
| **最後に再生** | Enqueue | アルバム右クリック「最後に再生」 | アルバム全曲を再生キューの末尾に追加 | 実装済み | `EnqueueAlbumCommand` |
| **トラック一覧展開** | Expand Tracks | グリッド時: 下部トグルボタン押下 / リスト時: Expander押下 | 収録曲リスト（ソケットトレイまたはExpander）を展開 | 実装済み | `IsTracksExpanded` |
| **プレイリスト追加** | Add to Playlist | アルバム内 `+` ボタン、または右クリック「プレイリストに追加...」 | プレイリスト選択ダイアログからアルバム収録曲を一括追加 | 実装済み | `ShowAddToPlaylistDialogCommand` ([PlaylistViewModel.cs](../../AudioEffector/Presentation/ViewModels/PlaylistViewModel.cs)) |
| **削除する** | Delete | アルバム右クリック「削除」 | 確認ダイアログのうえアルバムと収録曲をライブラリ・お気に入りから除外 | 実装済み | `DeleteAlbumCommand` ([LibraryViewModel.cs](../../AudioEffector/Presentation/ViewModels/LibraryViewModel.cs)) |
| **フォルダスキャン** | Scan Folder | フォルダ画面の「SCAN FOLDER」ボタン | 指定フォルダを走査しアルバム・楽曲を構築 | 実装済み | `ScanFolderAsync` ([LibraryApplicationService.cs](../../AudioEffector.Application/ApplicationServices/LibraryApplicationService.cs)) |
| **詳細情報画面の表示** | Show Details | グリッド右下情報ボタン、または右クリック「アルバム詳細情報を表示」 | 中央ワークスペースに `AlbumDetailView`（`ViewType.AlbumDetail`）を表示し、詳細メタデータと全収録曲を操作可能にする | 仕様策定済み (#188 / #289) | `ShowAlbumInfoCommand` ([LibraryViewModel.cs](../../AudioEffector/Presentation/ViewModels/LibraryViewModel.cs)) / `AlbumDetailViewModel` |

## 5. 関連仕様・設計指針
- **一意の `AlbumId` と同一性ルール（Issue #332）**: `Album` は `TrackId` / `PlaylistId` と同じ純粋な強型付け GUID（`AlbumId.New()`）を識別子として持ち、`Album.Equals` / `GetHashCode` は `Id` 基準で判定する。作品単位の集約（`AlbumGroupingResolver`：`Track.AlbumArtist` 優先、未設定コンピレーションは `"Various Artists"` フォールバック）により同一作品の全トラックへ共通の `AlbumId` を割り当てて `tracks.json` へ永続化することで、WPF 本体・MCP サーバ・再起動を跨いで一貫した ID 指定操作（`LibraryApplicationService.GetAlbumByIdAsync` 等）が可能となる。
- **アルバム詳細シングルビュー（Issue #188 / #289）**: インライン展開に加え、選択アルバムの大判高精細アート・メタ情報・音質バッジ・クイックアクション・UI仮想化収録曲リストを中央ワークスペースで閲覧・操作できる詳細ビュー（[アルバム情報UI仕様書](../画面設計/アルバム情報/アルバム情報UI仕様書.md)）を提供する。
- **リスト表示の展開トラック情報拡充（Issue #264）**: リスト表示で展開したトラック行への再生時間・アーティスト・お気に入り・トラック番号・音質バッジの表示拡充。
