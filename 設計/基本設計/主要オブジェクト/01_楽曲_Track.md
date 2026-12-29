# 主要オブジェクト仕様書: 楽曲 (Track)

- **対応する原典（Canon）**: [ドメインルール 原典](../../原典/共通/01_ドメインルール.md)
- **正本実装**: `AudioEffector.Domain/Entities/Track.cs`（関連値オブジェクト: `TrackId.cs`, `AudioPath.cs`, `AudioContentHash.cs`, `TagName.cs`, `FavoriteTrackEntry.cs`）

## 1. 基本情報（ドメイン責務）

- **オブジェクト名**: 楽曲
- **英語名**: `Track`
- **分類**: 集約ルート / エンティティ（`Entity<TrackId>` 継承）
- **責務**: ローカル音声ファイル 1 件の最小単位として、識別子・ファイルパス・カタログメタデータ・音質属性・利用可能状態・お気に入り状態・カスタムタグ一覧（`TagName`）を保持する。ファイル移動やリネーム後も同一 `TrackId` を維持し、メタデータ更新・音質正規化・タグ重複防止・利用可否遷移の不変条件を保護する。

## 2. 主要属性の定義

### 2.1 `Track` エンティティ属性

| 属性名 | 型 | 意味・不変制約 |
| :--- | :--- | :--- |
| **Id** | `TrackId` | 楽曲の一意識別子（`Entity<TrackId>` 基底。実型一致＋`Id` 等価で同一性判定、空 GUID 禁止、`[CN-DOM-INV-001]`）。お気に入り・プレイリスト・統計等の参照キーとなる（`[CN-DOM-INV-002]`）。 |
| **AlbumId** | `AlbumId` | 所属アルバムの一意識別子（空 GUID 禁止。コンストラクタ未指定時は新規採番）。 |
| **FilePath** | `AudioPath` | ローカル音声ファイルパスを表す値オブジェクト。対応音声形式は 14 拡張子（`.mp3`, `.wav`, `.aiff`, `.aif`, `.wma`, `.m4a`, `.mp4`, `.flac`, `.aac`, `.ogg`, `.opus`, `.alac`, `.dsf`, `.dff`、大文字・小文字非区別、`AudioPath.SupportedExtensions`、`[CN-DOM-INV-003]`）。 |
| **ContentHash** | `AudioContentHash?` | 音声コンテンツの高速パーシャルハッシュ（小文字 64 文字の SHA-256 16 進文字列。未計算時は `null`）。ファイル移動・リネーム時の同一性照合に利用する。 |
| **IsAvailable** | `bool` | ライブラリ上に実在し再生可能かどうか（既定 `true`）。一時消失・別フォルダ切替時は `false` でオフライン保持し、関連データ参照を維持する。 |
| **Title** | `string` | 楽曲タイトル。正規化コンストラクタでは空・空白時に `FilePath.FileName` へ補完し、前後空白をトリムする。 |
| **Artist** | `string` | 演奏アーティスト名。正規化コンストラクタでは空・空白時に `"Unknown Artist"` へ補完し、前後空白をトリムする。 |
| **AlbumArtist** | `string` | 作品単位の代表アーティスト名（前後空白トリム、未設定時は空文字）。 |
| **Album** | `string` | 所属アルバム名。正規化コンストラクタでは空・空白時に `"Unknown Album"` へ補完し、前後空白をトリムする。 |
| **Duration** | `TimeSpan` | 再生時間。負値は `TimeSpan.Zero` へクランプする。 |
| **TrackNumber** | `uint` | アルバム内トラック番号。 |
| **Year** | `uint` | リリース年。 |
| **Genre** | `string` | ジャンル名（前後空白トリム、未設定時は空文字）。 |
| **Format** | `string` | 音声フォーマット名（正規化コンストラクタでは空・空白時に `"Unknown"` へ補完、`AudioQualityClassifier.ResolveFormatName` で正規化）。 |
| **Bitrate** | `int` | ビットレート（kbps）。負値は `0` へクランプする。 |
| **SampleRate** | `int` | サンプリング周波数（Hz、既定 `44100`）。負値は `0` へクランプする。 |
| **BitsPerSample** | `int` | 量子化ビット数（bit、既定 `16`、DSD は `1`）。負値は `0` へクランプする。 |
| **IsLossless** | `bool` | 可逆圧縮・非圧縮音源かどうか（`AudioQualityClassifier.IsLossless` による全機能単一基準判定、`[CN-DOM-INV-004]`）。 |
| **IsHiRes** | `bool` | ハイレゾ音源かどうか（DSD 形式、または PCM 系で `SampleRate > 48000` もしくは `BitsPerSample > 16`、`AudioQualityClassifier.IsHiRes` による全機能単一基準判定、`[CN-DOM-INV-004]`）。 |
| **IsFavorite** | `bool` | お気に入り登録状態（既定 `false`）。 |
| **Tags** | `IReadOnlyList<TagName>` | 楽曲に付与されているカスタムタグ一覧（読み取り専用）。空タグおよび大文字・小文字を区別した完全一致での重複を禁止する。 |
| **FileSizeBytes** | `long?` | 音声ファイルサイズ（バイト、未取得時は `null`）。負値は `0` へクランプする。 |

### 2.2 関連値オブジェクト属性（`TagName` / `FavoriteTrackEntry`）

| 属性名 | 型 | 意味・不変制約 |
| :--- | :--- | :--- |
| **TagName.Value** | `string` | 音声ファイルを改変せずに楽曲へ付与するカスタム分類ラベル。前後空白および先頭の `#` / `＃` を除去して正規化し、正規化後に空文字となる入力を禁止する（`ArgumentException`）。大文字・小文字を区別（`StringComparer.Ordinal` コードポイント順）して等価性および順序比較を判定する。 |
| **FavoriteTrackEntry.TrackId** | `TrackId` | お気に入り対象楽曲の一意識別子（空 GUID 禁止、`ArgumentException`、`[CN-DOM-INV-002]`）。 |
| **FavoriteTrackEntry.AddedAt** | `DateTime` | お気に入り登録日時（未指定時は現在時刻）。 |

## 3. アクション（操作）定義

| アクション名 | 動詞 | 状態変化・結果 |
| :--- | :--- | :--- |
| **ファイル再配置（`Relocate`）** | Relocate | `FilePath` を新しい `AudioPath` へ更新し、`MarkAvailable()` により `IsAvailable` を `true` へ復帰させる（`Id` および関連データは維持）。 |
| **利用可能化（`MarkAvailable`）** | Mark Available | `IsAvailable` を `true` に設定する。 |
| **オフライン化（`MarkUnavailable`）** | Mark Unavailable | `IsAvailable` を `false` に設定し、エンティティを破棄せずオフライン保持状態へ遷移させる。 |
| **お気に入り状態設定（`SetFavorite`）** | Set Favorite | `IsFavorite` を指定値へ更新する（関連エントリは `FavoriteTrackEntry.FromTrack` により `TrackId` 単位で生成）。 |
| **カスタムタグ追加（`AddTag`）** | Add Tag | 空でなく未付与の `TagName` を `Tags` へ追加し `true` を返す（大文字・小文字を区別した完全一致で重複時は無変更で `false`）。 |
| **カスタムタグ削除（`RemoveTag`）** | Remove Tag | 大文字・小文字を区別して一致する `TagName` を `Tags` から削除し、成否を返す。 |
| **カスタムタグ一括置換（`ReplaceTags`）** | Replace Tags | `Tags` をクリアし、指定集合から空タグ・重複を排除して反映する（`null` 指定時は全クリア）。 |
| **カスタムタグ保持判定（`HasTag`）** | Check Tag | 指定 `TagName` が大文字・小文字を区別して付与されているか判定する（状態変更なし）。 |
| **所属アルバム割当（`AssignAlbum`）** | Assign Album | `AlbumId` を指定された作品識別子へ更新する。 |
| **基本メタデータ更新（`UpdateMetadata`）** | Update Metadata | 非空白の `title`・`artist`・`album` のみを前後空白トリムして反映する。 |
| **カタログメタデータ一括更新（`UpdateCatalogMetadata`）** | Update Catalog | `Title`・`Artist`・`AlbumArtist`・`Album`・`Duration`（負値クランプ）・`Year`・`TrackNumber`・`Genre` を一括更新する。 |
| **音質属性一括更新（`UpdateAudioQuality`）** | Update Quality | `Bitrate`・`SampleRate`・`BitsPerSample`（各負値クランプ）・`Format`・`IsLossless`・`IsHiRes` を一括更新する。 |
| **ファイル属性更新（`UpdateFileSize` / `UpdateContentHash`）** | Update File Info | `FileSizeBytes`（負値クランプ、`null` 許容）および `ContentHash` を更新する。 |
| **別インスタンスからの同期（`SyncMetadataFrom`）** | Sync | 同期元 `Track` のカタログメタデータ・音質・ファイルサイズ・ハッシュ・利用可能状態を一括同期する（`Id`・`AlbumId`・`FilePath`・`IsFavorite`・`Tags` は保持）。 |
