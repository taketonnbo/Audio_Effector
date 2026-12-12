# オブジェクト抽出テーブル: 楽曲 (Track)

## 1. 基本情報
- **オブジェクト名**: 楽曲
- **英語名**: Track（関連値オブジェクト・集約: `TagName`, `FavoriteTrackEntry`, `RecentTrackEntry`, `TrackListeningStat`, `TrackPlayRecord`）
- **分類**: プライマリオブジェクト（音楽再生・管理の最小単位）
- **責務**: 音声ファイルの実体およびメタデータ・音質情報・利用可能状態を保持し、再生・キュー追加・プレイリスト追加・お気に入り・カスタムタグ・再生履歴・統計・機器転送の基本単位となる。

## 2. コレクション / シングル構成

> [!IMPORTANT]
> **コレクション / シングル構成**:
> - **コレクション表示**: 以下の主要画面でコレクションとして表示・操作されます：
>   1. `AllSongsView.xaml`: ライブラリ全楽曲のフラットな一覧（4項目横断検索・5項目ソート対応、UIラッパー `AllSongsTrackItem` 使用）
>   2. `ArtistsView.xaml`: 選択したアーティスト（`ArtistGroup`）の所属楽曲一覧
>   3. `LibraryView.xaml`: 各アルバムを展開した際のインライン曲リスト（グリッド時ソケットトレイ / リスト時Expander）
>   4. `AlbumDetailView.xaml`: 選択したアルバムの全収録曲リスト（UI仮想化対応）
>   5. `FavoritesView.xaml` / `PlaylistSelectorView.xaml`: お気に入り楽曲リストおよび 2 ペインプレイリスト右ペインの楽曲リスト
>   6. `PlayQueueSidePanel.xaml` / `MiniPlayerWindow.xaml`: 再生キュー（予約キュー・アルバムの残り曲・ミニプレイヤー下部連結キュー）および再生履歴タブ
>   7. `RecentView.xaml`: 最近再生した曲一覧（`TrackListeningStat` から導出される `RecentTrackEntry` と再生日時 `PlayedAt` を表示）
>   8. `SmartTagsView.xaml`: 選択タグ条件（AND / OR）に一致する楽曲一覧
>   9. `LibraryStatsView.xaml` / `ListeningStatsView.xaml`: 再生回数ランキング（`TopTracks` / `TopPlayedTracks`）等の統計画面
> - **シングル表示**: メイン画面右側パネルの楽曲情報・Player Pod、上部プレイヤーバー、ミニプレイヤー（`MiniPlayerWindow.xaml`）、およびテーマ準拠の楽曲プロパティ専用ダイアログ（`TrackPropertiesDialog.xaml` / `ShowTrackPropertiesCommand`）として提供されます。

## 3. 属性（プロパティ）定義

Domain 層の純粋なエンティティ属性（`Track`）と、Presentation 層の表示整形・UI 一時状態（`TrackItemViewModel` / `TrackDisplayFormatter`）を明確に分離しています。

### 3.1 Domain 属性 ([Track.cs](../../../AudioEffector.Domain/Entities/Track.cs))

| プロパティ名 | 型 | 説明 | コレクション表示 | シングル表示 |
| :--- | :--- | :--- | :---: | :---: |
| **Id** | `TrackId` | 楽曲の一意識別子（`Entity<TrackId>` 基底クラスを継承し、実型一致＋`TrackId` のみで同一性判定 `Equals` / `GetHashCode` / `==` / `!=` を行う。多段照合によりファイル移動・リネーム・フォルダ切替後も維持） | - | - |
| **AlbumId** | `AlbumId` | 所属アルバムの一意識別子（`AlbumId.New()` ベースで作品単位に割り当て・`tracks.json` へ永続化） | - | - |
| **ContentHash** | `AudioContentHash?` | 音声コンテンツの高速パーシャルハッシュ（SHA-256 64文字16進文字列。ID3v2/ID3v1 タグ領域を除外した音声データ領域の中央 64KB × 3 チャンクから算出、ファイル移動・リネーム時の同一性照合に利用） | - | - |
| **IsAvailable** | `bool` | 現在ライブラリ上に実在し再生可能かどうか（別フォルダ切替・一時消失時は `false` でオフライン保持し、再出現・移動時に復帰） | - | - |
| **FilePath** | `AudioPath` | ローカル音声ファイルパスを表す値オブジェクト（パス操作・ディレクトリ抽出・拡張子なしファイル名取得を集約。カバーアートは Presentation 層の `AlbumArtLoader.SourcePath` 等で `FilePath` 起点に非同期読込） | ○ (アート読込起点) | ○ |
| **Title** | `string` | 楽曲タイトル（曲名） | ○ | ○ |
| **Artist** | `string` | アーティスト名（各曲の演奏者） | ○ | ○ |
| **AlbumArtist** | `string` | アルバムアーティスト名（作品単位の代表アーティスト、コンピレーション・客演曲のアルバム識別に利用） | - | - |
| **Album** | `string` | 所属アルバム名 | ○ (全曲/アーティスト/最近再生) | ○ |
| **Duration** | `TimeSpan` | 再生時間 | ○ | ○ |
| **TrackNumber** | `uint` | アルバム内トラック番号 | ○ (アルバム展開/詳細/アーティスト) | ○ |
| **Year** | `uint` | リリース年 | - | ○ |
| **Genre** | `string` | ジャンル | ○ (全曲一覧) | ○ |
| **Format** | `string` | 音声フォーマット（MP3, FLAC, WAV, AIFF, ALAC, WMA Lossless, DSF, DFF 等。`AudioQualityClassifier` で正規化） | - | ○ |
| **Bitrate** | `int` | ビットレート (kbps) | - | ○ |
| **SampleRate** | `int` | サンプルレート (Hz。DSD は 2,822,400Hz 等の 1-bit レートを保持) | - | ○ |
| **BitsPerSample** | `int` | 量子化ビット数 (bit。DSD は `1`) | - | ○ |
| **IsLossless** | `bool` | 可逆圧縮・非圧縮音源かどうか（`AudioQualityClassifier` で全層統一判定） | - | ○ |
| **IsHiRes** | `bool` | ハイレゾ音源かどうか（`SampleRate > 48000 || BitsPerSample > 16` または DSD 形式を全層統一判定） | - | ○ |
| **IsFavorite** | `bool` | お気に入り状態（`FavoriteTrackEntry` により `TrackId` ベースで `favorites.json` へ永続化） | ○ (星/ハートアイコン) | ○ |
| **Tags** | `IReadOnlyList<TagName>` | 楽曲に付与されているカスタムタグ一覧（読み取り専用。操作は `AddTag` / `RemoveTag` / `HasTag` / `ReplaceTags` 経由で大文字・小文字非区別重複防止を保護し、永続化は `TrackTags.json` で独立管理） | ○ (タグチップ) | ○ |
| **FileSizeBytes** | `long?` | 音声ファイルのサイズ（バイト、未取得時は `null`。アルバム合計容量表示・データサイズソート・プロパティ表示に利用。※スキャンキャッシュ差分検知用の `FileLastWriteTimeUtc` は Infrastructure 層 `ITrackScanCacheStore` へ分離） | - | ○ |

### 3.2 Presentation 層の UI 状態・表示整形 ([TrackItemViewModel.cs](../../../AudioEffector/Presentation/ViewModels/TrackItemViewModel.cs) / [TrackDisplayFormatter.cs](../../../AudioEffector/Presentation/ViewModels/TrackDisplayFormatter.cs))

| プロパティ名 | 型 | 説明 | コレクション表示 | シングル表示 |
| :--- | :--- | :--- | :---: | :---: |
| **DurationString** | `string` | `TrackDisplayFormatter.FormatDuration` による再生時間の表示文字列（例: `03:45` / `1:23:45`） | ○ | ○ |
| **QualityLabel / QualityInfo** | `string` | `TrackDisplayFormatter` による音質バッジ表記（`Hi-Res` / `Lossless` / 空文字）と詳細文字列（例: `24bit/96.0kHz FLAC`、DSD は `1bit/2.8MHz DSF (DSD64)` 等の専用表記に対応） | - | ○ (右側パネル/プロパティ) |
| **IsPlaying** | `bool` | 現在再生対象かどうか（`SetPlaying` で更新） | ○ (再生アイコン/シアン強調) | ○ |
| **IsSelected** | `bool` | 機器転送選択モード等の選択状態（`IsOnDevice == true` の場合は選択不可） | ○ (CheckBox) | - |
| **IsOnDevice** | `bool` | 接続先デバイスの指定フォルダ配下に既に存在するかどうか（`true` 遷移時は `IsSelected` を自動解除） | ○ (グレーアウト) | - |

### 3.3 値オブジェクト `TagName` によるカスタムタグ管理と永続化分離 ([TagName.cs](../../../AudioEffector.Domain/ValueObjects/TagName.cs))
- ユーザー定義タグは不変値オブジェクト `TagName`（前後空白・先頭 `#` / `＃` 除去、空文字拒否、大文字・小文字非区別等価性）として表現し、`Track` エンティティの読み取り専用コレクション `Tags` および操作メソッド（`AddTag` / `RemoveTag` / `HasTag` / `ReplaceTags`）を通じて重複防止の不変条件を保護します（#869）。
- 永続化は音声ファイルのメタデータを一切改変せず、`ITagRepository`（具象: `JsonTagRepository` 内部ストア）が `TrackId` をキーに `TrackTags.json` へ独立保存し、ライブラリ読込・タグ更新時の `Track.Tags` ハイドレーション／同期を Application 層（`LibraryApplicationService` / `SmartTagsApplicationService`）が一貫管理します。
- UI 上では `SmartTagsView.xaml` からタグ付与・削除・AND / OR 条件抽出を操作できます。

### 3.4 ライフサイクル遷移・不変条件
- **オフライン保持と復帰遷移（`IsAvailable` / `Relocate`）**:
  - ライブラリ再スキャン時に実ファイルが見つからない楽曲や別フォルダへ切り替えた楽曲は即座に破棄せず、`MarkUnavailable()` で `IsAvailable = false` のオフライン状態へ遷移させてお気に入り・プレイリスト・タグ・統計の参照を維持します。
  - 同一ファイルの再出現や移動・リネームを検知した場合は、`Relocate(AudioPath)`（ファイルパス更新＋`MarkAvailable()`）または `MarkAvailable()` で `IsAvailable = true` へ復帰します。
- **不変条件・デフォルト補完**:
  - 21 引数コンストラクタで `Title` が空の場合は `filePath.FileName`、`Artist` が空の場合は `"Unknown Artist"`、`Album` が空の場合は `"Unknown Album"`、`Format` が空の場合は `"Unknown"` へ補完します（引数なし `Track()` は既定値初期化・テスト用オブジェクト初期化子向けであり、プロダクションコードでは正規化付きコンストラクタを使用）。
  - 21 引数コンストラクタおよび `init` プロパティの双方で、`Duration < TimeSpan.Zero` は `TimeSpan.Zero` へ、`Bitrate` / `SampleRate` / `BitsPerSample` / `FileSizeBytes` の負値は `0` へ一貫してクランプします（#867）。
  - メタデータ一括更新は `UpdateMetadata` / `UpdateCatalogMetadata` / `UpdateAudioQuality` / `SyncMetadataFrom` のドメインメソッド経由で行います。

## 4. アクション（操作）定義

| アクション名 | 動詞 | トリガー / 操作 | 影響・結果 | 状態 | 関連コマンド / 実装 |
| :--- | :--- | :--- | :--- | :---: | :--- |
| **再生する** | Play | 楽曲ダブルクリック/ボタンクリック、または右クリック「再生」 | 選択曲の再生開始 | 実装済み | `PlayTrackCommand` ([PlayerControlViewModel.cs](../../../AudioEffector/Presentation/ViewModels/PlayerControlViewModel.cs)) |
| **次に再生** | Play Next | 楽曲右クリック「次に再生」 | 予約キューの先頭に割り込み挿入 | 実装済み | `PlayNextCommand` |
| **最後に再生** | Enqueue | 楽曲右クリック「最後に再生」 | 再生キューの末尾へ追加 | 実装済み | `EnqueueTrackCommand` / `PlayLastCommand` |
| **お気に入り切替** | Toggle Favorite | お気に入りボタン、または右クリック「お気に入りに追加/解除」 | `IsFavorite` の反転と `favorites.json` への `TrackId` 永続化 | 実装済み | `ToggleFavoriteCommand` ([LibraryViewModel.cs](../../../AudioEffector/Presentation/ViewModels/LibraryViewModel.cs)) |
| **プレイリスト追加** | Add to Playlist | `+` ボタン、または右クリック「プレイリストに追加...」 | プレイリスト選択ダイアログから対象リストへ楽曲を追加 | 実装済み | `ShowAddToPlaylistDialogCommand` ([PlaylistViewModel.cs](../../../AudioEffector/Presentation/ViewModels/PlaylistViewModel.cs)) |
| **プロパティ表示** | Properties | 楽曲右クリック「プロパティ」／ミニプレイヤー「プロパティ表示」 | テーマ準拠の `TrackPropertiesDialog` を表示し、基本メタデータ・音質詳細・ファイルサイズ・ファイルパスを表示。ダイアログ内から「パスをコピー」（`IToastService` 連携）・「ファイルの場所を開く」・「閉じる」／`Esc` を提供 | 実装済み | `ShowTrackPropertiesCommand` ([LibraryViewModel.cs](../../../AudioEffector/Presentation/ViewModels/LibraryViewModel.cs) / [TrackPropertiesDialog.xaml](../../../AudioEffector/Presentation/Views/TrackPropertiesDialog.xaml)) |
| **ファイルの場所** | Open Location | 楽曲右クリック「ファイルの場所を開く」 | エクスプローラーで該当ファイルを選択表示 | 実装済み | `OpenFileLocationCommand` |
| **削除する** | Delete | 楽曲右クリック「削除」 | 確認ダイアログのうえライブラリおよびお気に入りから除外（実ファイルは非削除） | 実装済み | `DeleteTrackCommand` |
| **複数選択一括操作 / D&D 投入 / Undo** | Bulk / D&D / Undo | 複数行選択後のD&D投入、一括ファイルメタデータ編集、`Ctrl+Z` 取り消し | キュー・プレイリストへの直接D&D投入および操作復元 | 拡張構想 (#233) | — |

## 5. 拡張設計指針
- **直接操作（ダイレクトマニピュレーション）**: コンテキストメニューに加え、選択楽曲群を再生キュー（`PlayQueueSidePanel`）やサイドバーのプレイリストへ直接ドラッグ＆ドロップ投入できる操作系への拡張。
- **操作の取り消し（Undo）**: 楽曲の除外・削除・並び替え等の変更操作を `Ctrl+Z` で復元できる履歴管理機構の導入。
