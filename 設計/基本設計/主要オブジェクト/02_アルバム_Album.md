# 主要オブジェクト仕様書: アルバム (Album)

- **対応する原典（Canon）**: [ドメインルール 原典](../../原典/共通/01_ドメインルール.md)
- **正本実装**: `AudioEffector.Domain/Entities/Album.cs`（関連識別子・ドメインサービス: `AlbumId.cs`, `AlbumGroupingResolver.cs`）

## 1. 基本情報（ドメイン責務）

- **オブジェクト名**: アルバム
- **英語名**: `Album`
- **分類**: エンティティ / コンテナ（`Entity<AlbumId>` 継承。独立した永続化対象を持たず、利用可能な `Track` 群から `AlbumGroupingResolver` によって導出される読み取り寄りのドメインモデル）
- **責務**: 同一作品（アルバム名＋アルバムアーティスト）に属する `Track` 群を集約し、同一 `TrackId` の重複混入を防止しつつ収録曲数・総再生時間・合計ファイルサイズ・音質集約フラグを提供する。

## 2. 主要属性の定義

| 属性名 | 型 | 意味・不変制約 |
| :--- | :--- | :--- |
| **Id** | `AlbumId` | アルバムの一意識別子（`Entity<AlbumId>` 基底。実型一致＋`Id` 等価で同一性判定、空 GUID 禁止、`[CN-DOM-INV-001]`）。`AlbumGroupingResolver` が既存作品キーから引き継ぎ、新規作品には `AlbumId.New()` を採番する。 |
| **Title** / **Name** | `string` | アルバムタイトル（`Name` は `Title` の別名、読み取り専用）。コンストラクタおよび `UpdateMetadata` で空・空白時は `"Unknown Album"` へ補完し、前後空白をトリムする。 |
| **Artist** | `string` | アルバムアーティスト名（読み取り専用）。空・空白時は `"Unknown Artist"` へ補完し前後空白をトリムする。コンピレーション作品解決時は `AlbumGroupingResolver` により `"Various Artists"` へフォールバックする。 |
| **Year** | `uint` | リリース年（読み取り専用、既定 `0`）。 |
| **Tracks** | `IReadOnlyList<Track>` | 所属楽曲の読み取り専用コレクション。同一 `TrackId` を持つ楽曲の重複保持を禁止する（先勝ち、`[CN-DOM-INV-006]`）。 |
| **TrackCount** | `int` | 収録楽曲数（`Tracks.Count` の導出値）。 |
| **TotalDuration** | `TimeSpan` | 収録楽曲の総再生時間（各 `Track.Duration` の合計）。 |
| **TotalFileSizeBytes** | `long` | 収録楽曲のファイルサイズ合計（バイト、`FileSizeBytes == null` は `0L` 扱い）。 |
| **ContainsHiRes** | `bool` | ハイレゾ楽曲（`Track.IsHiRes == true`）を 1 曲以上含むかどうか（`[CN-DOM-INV-004]`）。 |
| **ContainsLossless** | `bool` | ロスレス楽曲（`Track.IsLossless == true`）を 1 曲以上含むかどうか（`[CN-DOM-INV-004]`）。 |

## 3. アクション（操作）定義

| アクション名 | 動詞 | 状態変化・結果 |
| :--- | :--- | :--- |
| **作品単位の導出・ID 解決（`AlbumGroupingResolver.Resolve` / `ResolveAndApply`）** | Resolve | `Track` 群を正規化作品キー（アルバム名＋解決済みアルバムアーティスト）でグループ化し、既存 `AlbumId` を引き継ぎつつ各 `Track` へ単一の `AlbumId` を割り当てる。 |
| **メタデータ更新（`UpdateMetadata`）** | Update Metadata | `Title`・`Artist`（空文字補完＋前後空白トリム）および `Year` を更新する。 |
| **収録トラック追加（`AddTrack`）** | Add Track | `null` を拒否し、同一 `TrackId` の楽曲が未収録の場合のみ `Tracks` 末尾へ追加する（`[CN-DOM-INV-006]`）。 |
| **収録トラック除外（`RemoveTrack`）** | Remove Track | 指定楽曲を `Tracks` から除外し、除外できた場合は `true` を返す（`null` または未収録時は `false`）。 |
| **収録トラック一括置換（`ReplaceTracks`）** | Replace Tracks | `Tracks` を指定一覧で順序付き置換する。`null` 要素を拒否し、同一 `TrackId` の重複は先勝ちで除外する（`[CN-DOM-INV-006]`）。 |
| **収録トラック全消去（`ClearTracks`）** | Clear Tracks | `Tracks` を空にする。 |
