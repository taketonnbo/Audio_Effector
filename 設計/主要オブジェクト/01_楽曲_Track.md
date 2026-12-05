# オブジェクト抽出テーブル: 楽曲 (Track)

## 1. 基本情報
- **オブジェクト名**: 楽曲
- **英語名**: Track（関連エンティティ: `FavoriteTrackEntry`, `RecentTrackEntry`）
- **分類**: プライマリオブジェクト（音楽再生・管理の最小単位）
- **責務**: 音声ファイルの実体およびメタデータを保持し、再生・キュー追加・プレイリスト追加・お気に入り・再生履歴・機器転送の基本単位となる。

## 2. コレクション / シングル構成

> [!IMPORTANT]
> **コレクション / シングル構成**:
> - **コレクション表示**: 以下の主要画面でコレクションとして表示・操作されます：
>   1. `AllSongsView.xaml`: ライブラリ全楽曲のフラットな一覧（4項目横断検索・5項目ソート対応、UIラッパー `AllSongsTrackItem` 使用）
>   2. `ArtistsView.xaml`: 選択したアーティスト（`ArtistGroup`）の所属楽曲一覧
>   3. `LibraryView.xaml`: 各アルバムを展開した際のインライン曲リスト（グリッド時ソケットトレイ / リスト時Expander）
>   4. `FavoritesView.xaml` / `PlaylistSelectorView.xaml`: お気に入り楽曲リスト（#735）および 2 ペインプレイリスト右ペインの楽曲リスト（#736）
>   5. `PlayQueueSidePanel.xaml` / `MiniPlayerWindow.xaml`: 再生キュー（予約キュー・アルバムの残り曲・ミニプレイヤー下部連結キュー）および再生履歴タブ
>   6. `RecentView.xaml`: 最近再生した曲一覧（`RecentTrackEntry` として再生日時 `PlayedAt` とともに永続化・表示）
> - **シングル表示**: メイン画面右側パネルの楽曲情報・Player Pod、上部プレイヤーバー、ミニプレイヤー（`MiniPlayerWindow.xaml`）、およびテーマ準拠の楽曲プロパティ専用ダイアログ（`TrackPropertiesDialog.xaml` / `ShowTrackPropertiesCommand`、#723）として提供されます。

## 3. 属性（プロパティ）定義

| プロパティ名 | 型 | 説明 | コレクション表示 | シングル表示 | 実装プロパティ ([Track.cs](../../AudioEffector.Domain/Entities/Track.cs)) |
| :--- | :--- | :--- | :---: | :---: | :--- |
| **Id** | `TrackId` | 楽曲の一意識別子（エンティティの同一性判定 `Equals` / `GetHashCode` は `TrackId` のみで行う。多段照合によりファイル移動・リネーム・フォルダ切替後も維持） | - | - | `Track.Id` |
| **AlbumId** | `AlbumId` | 所属アルバムの一意識別子（`AlbumId.New()` ベースで作品単位に割り当て・`tracks.json` へ永続化） | - | - | `Track.AlbumId` |
| **ContentHash** | `AudioContentHash?` | 音声コンテンツの高速パーシャルハッシュ（SHA-256 64文字16進文字列。ID3v2/ID3v1 タグ領域を除外した音声データ領域の中央 64KB × 3 チャンクから算出、ファイル移動・リネーム時の同一性照合に利用） | - | - | `Track.ContentHash` |
| **IsAvailable** | `bool` | 現在ライブラリ上に実在し再生可能かどうか（別フォルダ切替・一時消失時は `false` でオフライン保持し、再出現・移動時に `Relocate` / `MarkAvailable` で `true` へ復帰） | - | - | `Track.IsAvailable` |
| **Title** | `string` | 楽曲タイトル（曲名） | ○ | ○ | `Track.Title` |
| **Artist** | `string` | アーティスト名（各曲の演奏者） | ○ | ○ | `Track.Artist` |
| **AlbumArtist** | `string` | アルバムアーティスト名（作品単位の代表アーティスト、コンピレーション・客演曲のアルバム識別に利用） | - | - | `Track.AlbumArtist` |
| **Album** | `string` | 所属アルバム名 | ○ (全曲/アーティスト/最近再生) | ○ | `Track.Album` |
| **Duration** | `TimeSpan` | 再生時間（分:秒。※表示整形 `DurationString` は Presentation 層の `TrackItemViewModel` / `TrackDisplayFormatter` へ分離、#811） | ○ | ○ | `Track.Duration` |
| **TrackNumber** | `uint` | アルバム内トラック番号 | ○ (アルバム展開/アーティスト) | ○ | `Track.TrackNumber` |
| **Year** | `uint` | リリース年 | - | ○ | `Track.Year` |
| **Genre** | `string` | ジャンル | ○ (全曲一覧) | ○ | `Track.Genre` |
| **Format** | `string` | 音声フォーマット（MP3, FLAC, WAV, AIFF, ALAC, WMA Lossless, DSF, DFF 等。`AudioQualityClassifier` で `.aif`→`AIFF` およびコーデック判定を正規化） | - | ○ | `Track.Format` |
| **Bitrate** | `int` | ビットレート (kbps) | - | ○ | `Track.Bitrate` |
| **SampleRate** | `int` | サンプルレート (Hz。DSD は 2,822,400Hz 等の 1-bit レートを保持) | - | ○ | `Track.SampleRate` |
| **BitsPerSample** | `int` | 量子化ビット数 (bit。DSD は `1`) | - | ○ | `Track.BitsPerSample` |
| **IsLossless** | `bool` | 可逆圧縮・非圧縮音源かどうか（`AudioQualityClassifier` により拡張子および `.m4a` 内 ALAC・`.wma` 内 WMA Lossless・DSF/DFF を統一判定） | - | ○ | `Track.IsLossless` |
| **IsHiRes** | `bool` | ハイレゾ音源かどうか（`AudioQualityClassifier` により `SampleRate > 48000 || BitsPerSample > 16` または DSD 形式を全層統一判定） | - | ○ | `Track.IsHiRes` |
| **QualityLabel / QualityInfo** | `string` | 音質バッジ表記（`Hi-Res` / `Lossless`）と詳細文字列（DSD は `1bit/2.8MHz DSF (DSD64)` 等の専用表記に対応。※Presentation 層の `TrackItemViewModel` / `TrackDisplayFormatter` で整形、#811） | - | ○ (右側パネル) | `TrackItemViewModel.QualityLabel`, `TrackItemViewModel.QualityInfo` |
| **IsFavorite** | `bool` | お気に入り状態（`FavoriteTrackEntry` により `TrackId` ベースで永続化） | ○ (星アイコン) | ○ | `Track.IsFavorite` |
| **IsPlaying** | `bool` | 現在再生対象かどうか（※Presentation 層の `TrackItemViewModel` で管理、#811） | ○ (再生アイコン/シアン強調) | ○ | `TrackItemViewModel.IsPlaying` |
| **FilePath** | `AudioPath` | ローカル音声ファイルパスを表す値オブジェクト（パス操作・ディレクトリ抽出・拡張子なしファイル名取得を集約。カバーアートは Presentation 層の `AlbumArtLoader.SourcePath` 等で `FilePath` 起点に非同期読込、#818） | ○ (アート読込起点) | ○ | `Track.FilePath` |
| **FileSizeBytes** | `long?` | 音声ファイルのサイズ（バイト、未取得時は `null`。アルバム合計容量表示・データサイズソート・プロパティ表示に利用。※スキャンキャッシュ差分検知用の `FileLastWriteTimeUtc` は Infrastructure 層 `ITrackScanCacheStore` へ分離、#818） | - | ○ | `Track.FileSizeBytes` |
| **IsSelected / IsOnDevice** | `bool` | 機器転送等の選択状態・転送済み状態（※Presentation 層の `TrackItemViewModel` で管理、#811） | ○ (CheckBox) | - | `TrackItemViewModel.IsSelected`, `TrackItemViewModel.IsOnDevice` |
| **Tags** | `string[]` | ユーザー定義タグ / 検索タグ | - | - | 拡張構想（#233） |

## 4. アクション（操作）定義

| アクション名 | 動詞 | トリガー / 操作 | 影響・結果 | 状態 | 関連コマンド / 実装 |
| :--- | :--- | :--- | :--- | :---: | :--- |
| **再生する** | Play | 楽曲ダブルクリック/ボタンクリック、または右クリック「再生」 | 選択曲の再生開始 | 実装済み | `PlayTrackCommand` ([PlayerControlViewModel.cs](../../AudioEffector/Presentation/ViewModels/PlayerControlViewModel.cs)) |
| **次に再生** | Play Next | 楽曲右クリック「次に再生」 | 予約キューの先頭に割り込み挿入 | 実装済み | `PlayNextCommand` |
| **最後に再生** | Enqueue | 楽曲右クリック「最後に再生」 | 再生キューの末尾へ追加 | 実装済み | `EnqueueTrackCommand` |
| **お気に入り切替** | Toggle Favorite | お気に入りボタン、または右クリック「お気に入りに追加/解除」 | `IsFavorite` の反転と `favorites.json` への `TrackId` 永続化 | 実装済み | `ToggleFavoriteCommand` ([LibraryViewModel.cs](../../AudioEffector/Presentation/ViewModels/LibraryViewModel.cs)) |
| **プレイリスト追加** | Add to Playlist | `+` ボタン、または右クリック「プレイリストに追加...」 | プレイリスト選択ダイアログから対象リストへ楽曲を追加 | 実装済み | `ShowAddToPlaylistDialogCommand` ([PlaylistViewModel.cs](../../AudioEffector/Presentation/ViewModels/PlaylistViewModel.cs)) |
| **プロパティ表示** | Properties | 楽曲右クリック「プロパティ」／ミニプレイヤー「プロパティ表示」 | テーマ準拠の `TrackPropertiesDialog` を表示し、基本メタデータ（タイトル・アーティスト・アルバム・ジャンル・リリース年・トラック番号・再生時間）・音質詳細（フォーマット・音質ラベル／バッジ・サンプルレート・量子化ビット数・ビットレート）・ファイルサイズ・ファイルパスを表示。ダイアログ内から「パスをコピー」（`IToastService` 連携＋インラインフィードバック）・「ファイルの場所を開く」（存在チェック付き）・「閉じる」／`Esc` を提供（#723） | 実装済み | `ShowTrackPropertiesCommand` ([LibraryViewModel.cs](../../AudioEffector/Presentation/ViewModels/LibraryViewModel.cs) / [TrackPropertiesDialog.xaml](../../AudioEffector/Presentation/Views/TrackPropertiesDialog.xaml)) |
| **ファイルの場所** | Open Location | 楽曲右クリック「ファイルの場所を開く」 | エクスプローラーで該当ファイルを選択表示 | 実装済み | `OpenFileLocationCommand` |
| **削除する** | Delete | 楽曲右クリック「削除」 | 確認ダイアログのうえライブラリおよびお気に入りから除外（実ファイルは非削除） | 実装済み | `DeleteTrackCommand` |
| **複数選択一括操作 / D&D / Undo** | Bulk / D&D / Undo | 複数行選択後のD&D投入、一括タグ編集、`Ctrl+Z` 取り消し | キュー・プレイリストへの直接D&D投入および操作復元 | 拡張構想 (#233) | — |

## 5. 拡張設計指針
- **直接操作（ダイレクトマニピュレーション）**: コンテキストメニューに加え、選択楽曲群を再生キュー（`PlayQueueSidePanel`）やサイドバーのプレイリストへ直接ドラッグ＆ドロップ投入できる操作系への拡張。
- **操作の取り消し（Undo）**: 楽曲の除外・削除・並び替え等の変更操作を `Ctrl+Z` で復元できる履歴管理機構の導入。
