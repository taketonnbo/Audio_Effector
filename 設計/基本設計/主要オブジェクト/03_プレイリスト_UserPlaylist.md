# 主要オブジェクト仕様書: プレイリスト (UserPlaylist)

- **対応する原典（Canon）**: [ドメインルール 原典](../../原典/共通/01_ドメインルール.md)
- **正本実装**: `AudioEffector.Domain/Entities/UserPlaylist.cs`（関連識別子: `PlaylistId.cs`）

## 1. 基本情報（ドメイン責務）

- **オブジェクト名**: プレイリスト
- **英語名**: `UserPlaylist`
- **分類**: 集約ルート / エンティティ（`Entity<PlaylistId>` 継承）
- **責務**: ユーザー定義の順序付き楽曲コレクションを `TrackId` 列として保持し、名称の非空・最大文字数（`MaxNameLength = 100`）検証・曲順操作・作成および最終更新日時の整合性を保護する。`UserPlaylist` への追加・削除・並び替え等の変更は、再生中の `PlayQueue` 状態へ干渉しない独立した集約境界を持つ（`[CN-DOM-INV-005]`）。

## 2. 主要属性の定義

| 属性名 | 型 | 意味・不変制約 |
| :--- | :--- | :--- |
| **Id** | `PlaylistId` | プレイリストの一意識別子（`Entity<PlaylistId>` 基底。実型一致＋`Id` 等価で同一性判定、空 GUID 禁止、`[CN-DOM-INV-001]`）。 |
| **Name** | `string` | プレイリスト名称（最大 `MaxNameLength = 100` 文字）。コンストラクタでは空・空白時に `"New Playlist"` へ補完し、非空時は前後空白除去後 100 文字超過を禁止（`ArgumentException`）。`Rename` / `RestoreMetadata` では空・空白のみおよび前後空白除去後 100 文字超過を禁止（`ArgumentException`）し前後空白をトリムする。 |
| **TrackIds** | `IReadOnlyList<TrackId>` | 登録楽曲の順序付き識別子一覧（読み取り専用）。ファイルパスではなく `TrackId` で `Track` を参照し、ファイル移動やリネーム後も関連データを保持する（`[CN-DOM-INV-002]`）。 |
| **TrackCount** | `int` | 登録曲数（`TrackIds.Count` の導出値）。 |
| **CreatedAt** | `DateTime` | 作成日時（UTC、不変。コンストラクタ未指定時は `DateTime.UtcNow`）。 |
| **UpdatedAt** | `DateTime` | 最終更新日時（UTC。名称変更・楽曲列変更の各ドメイン操作時に `DateTime.UtcNow` へ自動更新される）。 |

## 3. アクション（操作）定義

| アクション名 | 動詞 | 状態変化・結果 |
| :--- | :--- | :--- |
| **名称変更（`Rename`）** | Rename | 空・空白のみおよび前後空白除去後 100 文字超過（`MaxNameLength`）の名称を拒否（`ArgumentException`）し、前後空白トリム済み名称へ更新するとともに `UpdatedAt` を現在 UTC 時刻へ更新する。 |
| **メタデータ復元（`RestoreMetadata`）** | Restore | ロールバック用途で、空・空白および前後空白除去後 100 文字超過拒否とトリム検証のうえ `Name` と `UpdatedAt` を指定値へ復元する。 |
| **更新日時更新（`TouchUpdatedAt`）** | Touch | `UpdatedAt` を指定日時（省略時は現在 UTC 時刻）へ更新する。 |
| **末尾への楽曲追加（`AddTrack`）** | Add Track | `TrackIds` 末尾へ `TrackId` を追加し、`UpdatedAt` を更新する（再生中の `PlayQueue` は変更しない、`[CN-DOM-INV-005]`）。 |
| **指定位置への楽曲挿入（`InsertTrack`）** | Insert Track | 挿入インデックスを `0..TrackCount` へクランプして `TrackId` を挿入し、`UpdatedAt` を更新する。 |
| **楽曲除外（`RemoveTrack` / `RemoveAt`）** | Remove Track | 指定 `TrackId`（先頭一致 1 件）または有効インデックスの要素を除外し、削除成立時のみ `UpdatedAt` を更新して `true` を返す（再生中の `PlayQueue` は変更しない、`[CN-DOM-INV-005]`）。 |
| **曲順並び替え（`Reorder`）** | Reorder | `oldIndex`・`newIndex` がともに有効範囲かつ異なる場合のみ要素を移動し、`UpdatedAt` を更新する（範囲外・同一インデックス時は無動作）。 |
| **楽曲列一括置換（`ReplaceTracks`）** | Replace Tracks | 入力列を配列へスナップショット化（自身の `TrackIds` や遅延列挙の欠落を防止）して `TrackIds` を順序付き置換し、`UpdatedAt` を更新する。 |
| **全曲クリア（`Clear`）** | Clear | `TrackIds` を空にし、`UpdatedAt` を更新する。 |
