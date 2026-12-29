# 主要オブジェクト仕様書: 再生キュー (PlayQueue)

- **対応する原典（Canon）**: [ドメインルール 原典](../../原典/共通/01_ドメインルール.md)
- **正本実装**: 独立した Domain エンティティクラスは持たず、ランタイム状態契約は `AudioEffector.Application/ApplicationServices/IAudioService.cs`・`AudioApplicationService.cs`（再生順序戦略: `AudioEffector.Domain/Services/IPlaybackOrderStrategy.cs` ほか）

## 1. 基本情報（ドメイン責務）

- **オブジェクト名**: 再生キュー
- **英語名**: `PlayQueue`
- **分類**: ランタイムコンテナ（セッション内インメモリ状態・非永続化）
- **責務**: 現在再生中楽曲（`CurrentTrack`）を除いたこれから再生予定の未再生楽曲リストを 2 層構造（優先予約キュー `UserQueue` ＋ 後続アルバム／リスト残り曲キュー `AlbumQueue`）として管理し、セッション再生履歴とあわせて優先消費・シャッフル局所化・並び替え・昇格移動・クリアの規則を維持する。`UserPlaylist` の変更によって再生中の `PlayQueue` 状態を意図せず破壊しない境界を保持する（`[CN-DOM-INV-005]`）。

## 2. 主要属性の定義

| 属性名 | 型 | 意味・不変制約 |
| :--- | :--- | :--- |
| **CurrentTrack** | `Track?` | 現在ロード・再生対象の楽曲（未選択・完全停止時は `null`）。未再生キュー（`UserQueue` / `AlbumQueue`）からは除外される。 |
| **UserQueue** | `IReadOnlyList<Track>` | ユーザーが「次に再生」等で予約した優先キュー（公開ウィンドウ最大 100 曲、実残り総曲数は `RemainingUserQueueCount` で取得）。`AlbumQueue` より常に優先して次曲消費され、シャッフル順序変更の影響を受けない。 |
| **AlbumQueue** | `IReadOnlyList<Track>` | 現在再生中のアルバムまたはプレイリストから引き続いて再生予定の後続未再生楽曲リスト（公開ウィンドウ最大 100 曲、実残り総曲数は `RemainingAlbumQueueCount` で取得）。シャッフル有効時は順序再構成の対象となる。 |
| **PlaybackQueue** | `IReadOnlyList<Track>` | `UserQueue` に続いて `AlbumQueue` を連結した未再生楽曲全体リスト（導出ビュー）。 |
| **IsShuffleEnabled** | `bool` | シャッフル再生の有効状態。有効時は `ShuffleSettings` に従って後続順序を生成する。 |
| **IsRepeatEnabled** | `bool` | リピート再生の有効状態。 |
| **ShuffleSettings** | `ShuffleSettings` | シャッフル選曲モード（`ShuffleMode`）および連続性・分散・再生回数バランス（各 `-1.0`〜`+1.0` へクランプ、非有限値は `0.0`）を保持する不変値オブジェクト（`[CN-DOM-INV-007]`）。 |
| **PlayHistory** | `IReadOnlyList<Track>` | 同一セッション内で再生終了・スキップされた楽曲を最新順で保持するインメモリ履歴（上限 100 件、非永続化）。 |

## 3. アクション（操作）定義

| アクション名 | 動詞 | 状態変化・結果 |
| :--- | :--- | :--- |
| **コレクション再生によるキュー構築（`PlayCollectionAsync` / `SetPlaylist`）** | Set Queue | 指定楽曲コレクションから開始曲を `CurrentTrack` へ設定し、後続の未再生楽曲で `AlbumQueue` を構築する（`UserPlaylist` 編集とは独立、`[CN-DOM-INV-005]`）。 |
| **予約キュー追加（`EnqueueTracks`）** | Enqueue | `playNext == true` の場合は `UserQueue` 先頭へ割り込み挿入し、`playNext == false` の場合はキュー末尾へ追加する。 |
| **予約キュー内並び替え（`MoveUserQueueItem`）** | Reorder | `fromIndex`・`toIndex` がともに有効範囲かつ異なる場合のみ `UserQueue` 内の曲順を変更し、合成キューへ反映する（範囲外・同一位置は無動作）。 |
| **アルバム残り曲内並び替え（`MoveAlbumQueueItem`）** | Reorder | `fromIndex`・`toIndex` がともに有効範囲かつ異なる場合のみ `AlbumQueue` 内の曲順を変更し、合成キューへ反映する。 |
| **予約キューへの昇格移動（`MoveAlbumQueueItemToUserQueue`）** | Promote | `AlbumQueue` の指定要素を取り出し、挿入位置を `0..UserQueue.Count` へクランプして `UserQueue` へ移動する。 |
| **1 曲除外（`RemoveFromQueue` / `RemoveTrack`）** | Remove | `CurrentTrack` および再生状態を維持したまま、指定楽曲を未再生キューから除外する（キュー残り 1 曲の削除時も再生を停止しない）。 |
| **予約キューのみクリア（`ClearUserQueue`）** | Clear User Queue | `AlbumQueue` および `CurrentTrack` を維持したまま `UserQueue` のみを空にする。 |
| **再生キュー全クリア（`ClearQueueAsync` / `ClearQueue`）** | Clear Queue | `CurrentTrack` および再生状態を維持したまま、`UserQueue`・`AlbumQueue`（未補充バックログを含む）のみを空にする。 |
| **次曲／前曲遷移（`NextTrackAsync` / `PreviousTrackAsync`）** | Navigate | `UserQueue` 優先→`AlbumQueue` の順、および `IPlaybackOrderStrategy`・シャッフル／リピート状態に従って `CurrentTrack` を遷移させる。 |
