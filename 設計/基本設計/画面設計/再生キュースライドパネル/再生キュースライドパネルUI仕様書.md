# 再生キュースライドパネル UI仕様書

## 1. 概要 (Overview)

メイン画面右端にキューと再生履歴を表示し、予約順の確認・再生・削除を行う。対象はPlayQueueとTrack。

## 2. 実装イメージ（モックアップ）

### 2.1 ASCIIモックアップ

```text
+------------------------------------+
| 再生キュー               [🗑]  [X] |
+------------------------------------+
| [ 再生リスト (10) ] |   履歴 (12)  |
+------------------------------------+
| 予約キュー (2)       [予約をクリア] |
| +--------------------------------+ |
| | ⋮⋮ [Art 36] Starboy       03:50| |
| |             The Weeknd    [✕]  | |
| +--------------------------------+ |
| ======== (ネオンシアン挿入ライン) == |
| +--------------------------------+ |
| | ⋮⋮ [Art 36] Get Lucky     06:09| |
| |             Daft Punk     [✕]  | |
| +--------------------------------+ |
|                                    |
| 次のアルバムから: Random... 残り8曲|
| +--------------------------------+ |
| | ⋮⋮ [Art 36] Instant Crush 05:37| |
| |             Daft Punk     [✕]  | |
| +--------------------------------+ |
| | ⋮⋮ [Art 36] Lose Yourself 05:53| |
| |             Daft Punk     [✕]  | |
| +--------------------------------+ |
| | ...                            | |
+------------------------------------+
```

> **設計方針に関する注記**: 再生リスト内には現在再生中の楽曲は含めず、これから再生される未再生楽曲のみを2セクション（「予約キュー」「アルバムの残り曲」）に分けて表示します。各楽曲カードは左端のドラッグハンドル（またはカード本体）からドラッグ＆ドロップによる再生順並び替えに対応します（Issue #216）。

### 2.2 Figmaモックアップ
- [Figmaデザイン（準備中 / 別タスクにて作成予定）](#)

## 3. 画面配置とペインレイアウト

`UserControl` 幅 `360px`、`MainWindow` 内のホストも幅 `360px`、右揃え、`Panel.ZIndex="30"`。パネル本体は行0がヘッダー（`Auto`：「再生キュー」見出し＋右端に現在タブ全クリアのゴミ箱アイコン `28×28` と閉じる `X` アイコン `28×28`）、行1がタブバー（`Auto`：「`再生リスト ({PlayQueue.Count})`」と「`履歴 ({PlayHistory.Count})`」）、行2がコンテンツ領域（`*`）の3行構成。格納時の `TranslateTransform.X` は `380`。

## 4. デザイントークンの適用

| トークン名 | カラー見本 (Preview) | カラーコード | 用途 |
| :--- | :---: | :--- | :--- |
| `WindowBackgroundBrush` | <span style="background-color:#161920;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #161920</span> | `#161920` | パネル背景 |
| `BorderBrush` | <span style="background-color:#1B2028;color:#343E4E;padding:2px 8px;border-radius:3px;border:1px solid #343E4E;">■ #343E4E</span> | Dark `#343E4E` / Light `#CCCCCC` | パネル左端外枠・ヘッダー／タブ下端境界線（#745 で未定義 `ControlBorderBrush` を統一） |
| `ControlBackgroundBrush` | <span style="background-color:#232934;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #232934</span> | `#232934` | セクションヘッダー背景 |
| `TextForegroundBrush` | <span style="background-color:#F0F4F8;color:#161920;padding:2px 8px;border-radius:3px;">■ #F0F4F8</span> | `#F0F4F8` | 主テキスト |
| `MutedTextForegroundBrush` | <span style="background-color:#718096;color:#161920;padding:2px 8px;border-radius:3px;">■ #718096</span> | `#718096` | 非選択タブ・再生時間・空状態テキスト |
| `AlwaysNeonCyanBrush` | <span style="background-color:#00FFFF;color:#161920;padding:2px 8px;border-radius:3px;">■ #00FFFF</span> | `#00FFFF` | アクティブタブ文字・下端2pxインジケーター・「予約をクリア」文字 |
| `NeonCyanBrush` | <span style="background-color:#00FFFF;color:#161920;padding:2px 8px;border-radius:3px;">■ #00FFFF</span> / <span style="background-color:#0078D7;color:#FFFFFF;padding:2px 8px;border-radius:3px;">■ #0078D7</span> | ダーク `#00FFFF` / ライト `#0078D7` | D&D挿入ラインインジケーター・空予約キュードロップ領域枠/ガイド文字 |

タブ高 `36px`、選択インジケーター高 `2px`。ヘッダー操作ボタン `28×28px`、曲アート `36×36px`。曲名 `13pt / SemiBold`、アーティスト `11pt`、時間 `mm:ss`。

## 5. 構成要素と共通コントロール

- **タブ0「再生リスト」 (`SelectedQueueTabIndex == 0`)**:
  - **セクション1「予約キュー (`UserQueue`)」**: `HasUserQueue == True` 時のみ表示。ヘッダー左に `予約キュー ({UserQueue.Count})`、右端に「`予約をクリア`」ボタン（`ClearUserQueueCommand`）を配置。
  - **セクション2「アルバムの残り曲 (`AlbumQueue`)」**: `HasAlbumQueue == True` 時のみ表示。ヘッダー左に `AlbumQueueTitle`（`次のアルバムから: {AlbumQueueSourceName}`、未選択時は `アルバムの残り曲`）、右端に `残り {AlbumQueue.Count} 曲` を表示。
  - **空状態表示**: `PlayQueue.Count == 0` の場合、「再生キューは空です」「楽曲を右クリックして「最後に再生」または「次に再生」できます」を表示。
- **タブ1「履歴」 (`SelectedQueueTabIndex == 1`)**:
  - `PlayHistory`（`IAudioService.TrackPlaybackEnded` 発火時に先頭追加、同一曲は先頭へ再配置、インメモリ最大 `100` 件）を仮想化 `ListBox` で表示。
  - **空状態表示**: `PlayHistory.Count == 0` の場合、「再生履歴はありません」「再生が終了した楽曲がここに表示されます」を表示。

## 6. アニメーションとインタラクション

- **パネル開閉**: 開く際は即座に `Visibility = Visible`・`IsHitTestVisible = True` にして `350ms` `CubicEase` (`EaseOut`) でスライドイン。閉じる際は `300ms` `CubicEase` (`EaseIn`) でスライドアウトし、アニメーション完了イベント（`Completed`）で `Visibility = Collapsed`・`IsHitTestVisible = False` へ変更する。
- **再生リスト操作**: アイテムクリックまたは右クリック「再生」で `PlayFromQueueCommand`、行末「✕」または右クリック「キューから削除」で `RemoveFromQueueCommand`。「予約をクリア」で予約キューのみ消去。
- **ドラッグ＆ドロップによる再生順並び替え**:
  - 楽曲カード左端にドラッグハンドル（8ドットグリップアイコン）を配置し、削除ボタン以外のカード領域を左ドラッグすることで並び替え操作を開始する。誤操作防止のためシステム規定のドラッグ閾値（`SystemParameters.MinimumHorizontalDragDistance` / `MinimumVerticalDragDistance`）以上移動した場合にのみ開始する。
  - ドラッグ中は対象アイテム境界にテーマ追従トークン `NeonCyanBrush`（ダーク `#00FFFF` / ライト `#0078D7`）の `2px` 水平挿入ライン（`QueueInsertionAdorner`、軽量GPU描画、`ScrollViewer` 内 `AdornerDecorator` によりクリップ）を表示し、スクロール領域上下端付近では自動スクロールを行う。
  - **セクション内並び替え**: `予約キュー` 内（`MoveUserQueueItem`）および `アルバムの残り曲` 内（`MoveAlbumQueueItem`）の順序変更に対応。
  - **セクション間移動ルール**: `アルバムの残り曲` → `予約キュー` へのドロップは予約キューへの昇格移動（`MoveAlbumQueueItemToUserQueue`）として許可し、逆方向（`予約キュー` → `アルバムの残り曲`）は移動不可（`DragDropEffects.None`）とする。予約キューが空（0件）の状態で `アルバムの残り曲` をドラッグ開始した場合は、上部に一時的なドロップ領域（「ここにドロップして予約キューへ追加」）を表示し、空状態からの昇格移動を可能とする。
  - ドロップ完了時に即座に `AudioApplicationService`（`MoveUserQueueItem` / `MoveAlbumQueueItem` / `MoveAlbumQueueItemToUserQueue`）経由で `IAudioService` の内部キュー（`_userQueue` / `_albumQueue` / `_playlist`）へ単一情報源（SSOT）で同期され、現在再生中の楽曲には影響を与えずに次曲遷移へ反映される（#891）。
- **履歴操作**: アイテムクリックまたは右クリック「再生」で `PlayFromHistoryCommand`（対象曲を `AudioApplicationService.PlayTrackAsync(PlayTrackRequest.FromTrack(track, insertAtBeginning: true))` で再生開始し、自動的にタブ0「再生リスト」へ切り替え）。右クリック「次に再生」「最後に再生」（実行時は情報トースト `IToastService.ShowInfo` を発行、#714）「履歴から削除」（`RemoveFromHistoryCommand`）に対応。
- **現在タブ全クリア**: ヘッダー右上のゴミ箱ボタン（`ClearCurrentTabCommand`）は、タブ0選択時は `ClearQueueWithConfirmation()`（キューに 1 件以上または再生中トラックあり時は `IDialogService.ShowConfirmation` による破壊的操作確認ダイアログ〔`Warning` / `YesNo` / 安全側既定〕を表示し、承諾時のみ `ClearQueue()` → `AudioApplicationService.ClearQueueAsync` で全キュー消去＋再生停止。空キューかつ未再生時は確認不要でスキップ、#724, #891）、タブ1選択時は `ClearHistory()`（履歴全消去）を実行する。

## 7. パフォーマンス最適化要件

履歴ListBoxにはIsVirtualizing=True、Recycling、Pixel、CanContentScroll=Trueを指定。キューのセクションはScrollViewer内のItemsControlでUI仮想化を行わない。閉状態はコードビハインドでCollapsed。動的な影やぼかしを曲行に追加しない。

共通要件は[共通パフォーマンス設計方針](../../../詳細設計/非機能設計/00_共通パフォーマンス設計方針.md)に従う。多数の項目の標準指定は `IsVirtualizing=True / VirtualizationMode=Recycling / ScrollUnit=Pixel / CanContentScroll=True`。上記の個別構成と区別して適用範囲を判断する。

## 8. 関連Issue・仕様書

- [PlayQueueSidePanel.xaml](../../../../AudioEffector/Presentation/Views/PlayQueueSidePanel.xaml)
- [ユースケース](../../ユースケース/01_楽曲再生・再生制御.md)
- [主要オブジェクト一覧](../../主要オブジェクト/index.md)
- [デザイントークン](../../デザインシステム/01_デザイントークン仕様書.md)・[共通コントロール](../../デザインシステム/02_共通コントロールスタイル仕様書.md)
- [コードビハインド](../../../../AudioEffector/Presentation/Views/PlayQueueSidePanel.xaml.cs)
- [PlayerControlViewModel](../../../../AudioEffector/Presentation/ViewModels/PlayerControlViewModel.cs)
- [リアルタイム音声コールバック軽量化 詳細設計書](../../../詳細設計/非機能設計/04_リアルタイム音声コールバック軽量化.md)
- 関連Issue（設計経緯）: [#211](https://github.com/taketonnbo/Audio_Effector/issues/211)、[#216](https://github.com/taketonnbo/Audio_Effector/issues/216)、[#217](https://github.com/taketonnbo/Audio_Effector/issues/217)、[#225](https://github.com/taketonnbo/Audio_Effector/issues/225)、[#542](https://github.com/taketonnbo/Audio_Effector/issues/542)（DSD 音源の再生・アートワーク連携対応）、[#622](https://github.com/taketonnbo/Audio_Effector/issues/622)（.NET 10 移行に伴う D&D の BinaryFormatter 非依存化対応）、[#638](https://github.com/taketonnbo/Audio_Effector/issues/638)（MCP 音量変更・ミュート切替・シーク連携時の `PlayerControlViewModel` 双方向同期・再生キュー非干渉）、[#613](https://github.com/taketonnbo/Audio_Effector/issues/613)・[#614](https://github.com/taketonnbo/Audio_Effector/issues/614)・[#615](https://github.com/taketonnbo/Audio_Effector/issues/615)・[#664](https://github.com/taketonnbo/Audio_Effector/issues/664)（`PlayerControlViewModel` 共有に伴うスペクトラム3ペイン計測器化・背景不透明度永続化・キュー動作影響なし確認）、[#715](https://github.com/taketonnbo/Audio_Effector/issues/715)（`ShortcutInputBox` の警告インライン表示化に伴う再生キュー動作影響なし確認）、[#724](https://github.com/taketonnbo/Audio_Effector/issues/724)（再生キュー全クリア操作に対する事前確認ガード追加）
- テーマトークン同期（#746）: 全 View ハードコード色廃止に伴う再生キュースライドパネル UI への影響なし確認。
- 共通スタイル同期（#749）: PlayQueueSidePanel.xaml のヘッダ・タブバーへ SurfacePanelBorderStyle を適用。
- 共通スタイル同期（#751）: ShortcutInputBox.xaml の共通入力スタイル（StandardTextBoxStyle）統一およびフォーカス背景トークン化を反映。
- 責務分離同期（#774）: `PlayerControlViewModel` からスペクトラムアナライザ責務を `SpectrumAnalyzerViewModel` へ分離（再生キュースライドパネル UI およびキュー操作仕様への変更なし）。
- エンティティカプセル化同期（#819）: `PlayerControlViewModel` の再生状態更新を `Track.SetPlaying` ドメインメソッド経由へ統一（UI 仕様への変更なし）。

- レイヤー境界分離同期（#820）: `PlayerControlViewModel` / `NowPlayingViewModel` のアートワーク読込を `IMetadataExtractor` / `IAlbumArtLoader` ポート経由へ移譲（UI 仕様への変更なし）。
- UI設定分離同期（#815）: `PlayerControlViewModel`・ショートカット関連クラスの UI 設定参照先を `AudioEffector.Presentation.Settings`（`IUiSettingsService` / `UiSettings`）へ分離（UI 仕様への変更なし）。

- エンティティ UI 関心事分離同期（#811）: `PlayerControlViewModel.SyncTrackPlayingStates` を共有 `TrackItemViewModel` 経由の再生状態更新へ移行（パネル構成・D&D 操作仕様に変更なし）。
- 内部型同期（#864）: イベント定義の `AudioEffector.Application.Events`（`IApplicationEvent`）移設に伴い `PlayerControlViewModel` / `NowPlayingViewModel` のイベント参照を更新（UI 仕様への変更なし）。
- 内部型同期（#866, #871）: `PlaybackState` / `RepeatMode` 等の `AudioEffector.Domain.Enums` 集約および `AppSettings.Playback` 不変設定 VO 分割に伴い `PlayerControlViewModel` の参照を追従（UI 仕様への変更なし）。
- 1 対 1 リファクタリング同期（#894）: `ISettingsService` の非同期単一公開統一に伴い、`PlayerControlViewModel` の設定読み書きを `SettingsSyncRunner` 経由へ追従（UI 仕様への変更なし）。
