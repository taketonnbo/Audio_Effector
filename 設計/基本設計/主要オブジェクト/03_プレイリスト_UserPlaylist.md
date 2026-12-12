# オブジェクト抽出テーブル: プレイリスト (UserPlaylist)

## 1. 基本情報
- **オブジェクト名**: プレイリスト
- **英語名**: UserPlaylist
- **分類**: プライマリオブジェクト / コンテナオブジェクト
- **責務**: ユーザーが定義した独自の楽曲コレクションを管理し、任意の再生順序（`TrackId` 列）および作成・更新日時を保持する。
  - ※2×2 分割サムネイル表示用パス等の UI 表現は Presentation 層の `PlaylistItemViewModel` が担う。

## 2. コレクション / シングル構成

> [!IMPORTANT]
> **2ペイン統合構成（マスター／ディテール）**:
> - **統合ビュー**: `PlaylistSelectorView.xaml`
>   - 左ペインに検索・ソート付きプレイリスト一覧（40×40 2×2 サムネイル＋曲数）、右ペインに選択中プレイリストのコンパクト Hero ヘッダー（84×84 2×2 サムネイル・サマリー・一括操作・楽曲検索）と仮想化楽曲テーブル（D&D 曲順並び替え対応）を配置する。
>   - 「お気に入り」画面（`ViewType.Favorites`）は専用ビュー `FavoritesView.xaml` へ分離済み。

## 3. 属性（プロパティ）定義

Domain 層の集約属性（`UserPlaylist`）と、Presentation 層のサムネイル・変更通知表現（`PlaylistItemViewModel`）を分離しています。

### 3.1 Domain 属性 ([UserPlaylist.cs](../../../AudioEffector.Domain/Entities/UserPlaylist.cs))

| プロパティ名 | 型 | 説明 | 左ペイン一覧 | 右ペイン詳細 |
| :--- | :--- | :--- | :---: | :---: |
| **Id** | `PlaylistId` | プレイリストの一意識別子（`Entity<PlaylistId>` 基底クラスを継承し、実型一致＋`Id` 基準で `Equals` / `GetHashCode` / `==` / `!=` を判定） | - | - |
| **Name** | `string` | プレイリストのタイトル（コンストラクタで空文字時は `"New Playlist"` へ補完） | ○ | ○ |
| **TrackIds** | `IReadOnlyList<TrackId>` | 登録楽曲の `TrackId` 一覧（順序保持・`playlists.json` の唯一の正本参照。楽曲移動後も `ITrackRepository` 経由で最新パスへ解決） | - | ○ (全曲リスト解決用) |
| **TrackCount** | `int` | 登録曲数（`TrackIds.Count`） | ○ | ○ |
| **CreatedAt** | `DateTime` | 作成日時（UTC） | - | - |
| **UpdatedAt** | `DateTime` | 最終更新日時（UTC） | - | - |

#### ドメインメソッドと不変条件
- **名称変更・復元**: `Rename(string)` / `RestoreMetadata(string, DateTime)` は空または空白のみの名称を禁止（`ArgumentException`）し、前後空白をトリムする。
- **基本情報**: [03_プレイリスト管理.md](../ユースケース/03_プレイリスト管理.md) ユースケースと連携し、`UserPlaylist` を正本とする。
- **楽曲列操作と `UpdatedAt` 更新**: `AddTrack`, `InsertTrack`, `RemoveTrack`, `RemoveAt`, `Reorder`, `Clear`, `ReplaceTracks`（自身の `TrackIds` や遅延列挙を受け取ってもスナップショット化により欠落させない）, `Rename`, `TouchUpdatedAt` の各ドメインメソッドは、状態変更時に `UpdatedAt` を `DateTime.UtcNow` で自動更新する。

### 3.2 Presentation 層の UI 表現 ([PlaylistItemViewModel.cs](../../../AudioEffector/Presentation/ViewModels/PlaylistItemViewModel.cs))
- `UserPlaylist` をラップし、2×2 分割サムネイル表示用の先頭最大 4 曲パス（`ThumbnailTrackPaths`, `Thumbnail1`〜`Thumbnail4`）を `UpdateThumbnailTrackPaths` 経由で管理する。
- ドメイン側の名称・曲数・更新日時変更時は `SyncFromModel()` により UI へ一括再通知する。

## 4. アクション（操作）定義

| アクション名 | 動詞 | トリガー / 操作 | 影響・結果 | 状態 | 関連コマンド / 実装 |
| :--- | :--- | :--- | :--- | :---: | :--- |
| **新規作成** | Create | 左ペイン上部「`+ Create New Playlist`」ボタン | `InputBox` で名称を入力し新規プレイリストを作成・永続化 | 実装済み | `CreatePlaylistCommand` ([PlaylistViewModel.cs](../../../AudioEffector/Presentation/ViewModels/PlaylistViewModel.cs)) |
| **プレイリスト選択・詳細表示** | Select | 左ペインのプレイリスト行クリック | `SelectedPlaylistItem` を切り替え、右ペインへ収録曲を非同期ロード（世代番号で競合防止） | 実装済み | `SelectedPlaylistItem` / `ShowPlaylistCommand` |
| **一覧検索・ソート** | Filter / Sort | 左ペイン検索ボックス・ソート選択・昇降順ボタン | プレイリスト一覧の絞り込みおよび並び替えを実行 | 実装済み | `PlaylistSearchKeyword`, `ClearPlaylistSearchCommand`, `TogglePlaylistSortDirectionCommand` |
| **収録曲検索** | Filter Tracks | 右ペイン楽曲検索ボックス | 選択中プレイリスト内の収録曲をキーワード絞り込み（適用中は D&D 並び替えを自動無効化） | 実装済み | `TrackSearchKeyword`, `ClearTrackSearchCommand` |
| **一括再生する** | Play | 左ペイン右クリック「再生」、または右ペイン Hero ヘッダー再生ボタン | プレイリスト全曲をキューに読み込み先頭から再生開始（空リスト時は無動作） | 実装済み | `PlayPlaylistCommand` |
| **シャッフル再生** | Shuffle Play | 左ペイン右クリック「シャッフル再生」、または右ペイン Hero ヘッダーボタン | シャッフルを有効化してプレイリスト内のランダム曲から再生開始 | 実装済み | `ShufflePlayPlaylistCommand` |
| **名前を変更する** | Rename | 左ペイン右クリック「名前の変更」、または右ペイン Hero ヘッダーボタン | `InputBox` ダイアログ（現在名プリセット）で名称を更新・保存 | 実装済み | `RenamePlaylistCommand` |
| **削除する** | Delete | 左ペイン右クリック「削除」、または右ペイン Hero ヘッダー削除ボタン | 確認ダイアログのうえプレイリストを削除・保存 | 実装済み | `DeletePlaylistCommand` |
| **楽曲を追加する** | Add Track | 楽曲/アルバムの `+` ボタン、または右クリック「プレイリストに追加...」 | `PlaylistSelectionDialog` で選択したプレイリストへ重複を除いて楽曲を追加 | 実装済み | `ShowAddToPlaylistDialogCommand`, `ShowAddAlbumToPlaylistDialogCommand` |
| **収録曲を再生する** | Play Track | 右ペイン楽曲行のクリック、または右クリック「再生」 | 選択楽曲をプレイリスト文脈で再生開始 | 実装済み | `PlayTrackFromPlaylistCommand` |
| **楽曲を除外する** | Remove Track | 右ペイン楽曲行右端「`-`」ボタン、または右クリック「プレイリストから除外」 | 確認ダイアログのうえプレイリストから該当曲を除外・保存 | 実装済み | `RemoveFromPlaylistCommand` |
| **曲順 D&D 並び替え** | Reorder | 右ペイン楽曲行左端の `≡` ハンドルをドラッグ＆ドロップ | `QueueInsertionAdorner` で挿入位置を表示し、プレイリスト内曲順を更新・永続化（検索フィルタ適用中は `CanReorderTracks == false` で無効化） | 実装済み (#737) | `CanReorderTracks`, `ReorderTrackCommand`, [PlaylistApplicationService.cs](../../../AudioEffector.Application/ApplicationServices/PlaylistApplicationService.cs) |
| **スマートプレイリスト / M3U 入出力** | Smart / M3U | 条件抽出による動的プレイリスト、`.m3u` / `.m3u8` インポート・エクスポート | プレイリストの自動生成・外部連携 | 拡張構想 (#233) | — |

## 5. 拡張設計指針
- **スマートプレイリスト・M3U 連携**: 条件抽出による動的プレイリストおよび標準 `.m3u` / `.m3u8` ファイルのインポート・エクスポートへの拡張。
