# プレイリスト内楽曲 UI仕様書

## 1. 概要 (Overview)

選択したプレイリストの楽曲を表示し、再生やプレイリストからの除外を行う。対象はUserPlaylistとTrack。

## 2. 実装イメージ（モックアップ）

### 2.1 ASCIIモックアップ

```text
+--------------------------------------------------------------------------------------------------------------------+
| [< プレイリスト一覧へ]                                                                                             |
| +--------+  Driving Beats                                                                                          |
| | [Cover]|  32 曲 • 2 時間 14 分 • ユーザー作成プレイリスト                                                        |
| | 100px  |                                                                                                         |
| +--------+  [▶ すべて再生]  [🔀 シャッフル]  [✏ 名前を変更]  [🗑 プレイリスト削除]                                 |
+--------------------------------------------------------------------------------------------------------------------+
|    | #  | アート | タイトル                     | アーティスト          | アルバム              | 時間  | 操作      |
|----+----+--------+------------------------------+-----------------------+-----------------------+-------+-----------|
| || | 1  | [40x40]| Midnight City                | M83                   | Hurry Up, We're D...  | 04:03 | [✕] [⋯]   |
|    | 2  | [40x40]| Starboy                      | The Weeknd            | Starboy               | 03:50 | [✕] [⋯]   |
| >  | 3  | [40x40]| Get Lucky (feat. Pharrell)   | Daft Punk             | Random Access Memo... | 06:09 | [✕] [⋯]   |
|    | 4  | [40x40]| Instant Crush                | Daft Punk             | Random Access Memo... | 05:37 | [✕] [⋯]   |
|    | 5  | [40x40]| Lose Yourself to Dance       | Daft Punk             | Random Access Memo... | 05:53 | [✕] [⋯]   |
|    | ...| ...    | ...                          | ...                   | ...                   | ...   | ...       |
+--------------------------------------------------------------------------------------------------------------------+
  ^ ドラッグ＆ドロップで曲順並び替え可能 (≡)                                                 ^ 除外ボタン [✕]
```

> **構想要素に関する注記**: モックアップ内のヘッダー一括操作ボタン群・曲数/総時間サマリー・D&D曲順並び替え（Domain/Application層 `ReorderTrackAsync` は実装済み）は拡張構想（関連Issue: #233, #242, #252）です。

### 2.2 Figmaモックアップ
- [Figmaデザイン（準備中 / 別タスクにて作成予定）](#)

## 3. 画面配置とペインレイアウト

2ペイン統合ビュー `PlaylistSelectorView.xaml`（`DataContext = MainViewModel.Playlist` / `PlaylistViewModel`）の右ペインとして表示する（`ViewType.Playlists` / `ViewType.PlaylistTracks` とも `CacheKey="Playlists"` で共有、旧 `PlaylistTracksView` は廃止、#736）。ルート `Grid` は透過背景（`Transparent`）とし、`MainWindow.xaml` 背面の共通タブ背景レイヤー（`TabBackgroundLayer`：プレイリスト個別設定 → すべてのタブ共通設定）の上に、Row 0（コンパクト Hero ヘッダー `Auto`、`SurfacePanelBorderStyle`）・Row 1（固定列ヘッダー `Auto`、`SurfacePanelBorderStyle`）・Row 2（仮想化楽曲 `ListBox` `*`＋Empty State）の 3 行構成とする（#666, #736）。

## 4. デザイントークンの適用

| トークン名 | カラー見本 (Preview) | カラーコード | 用途 |
| :--- | :---: | :--- | :--- |
| `ControlBackgroundBrush` | <span style="background-color:#232934;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #232934</span> | `#232934` | 行・カード背景 |
| `TextForegroundBrush` | <span style="background-color:#F0F4F8;color:#161920;padding:2px 8px;border-radius:3px;">■ #F0F4F8</span> | `#F0F4F8` | 主テキスト（プレイリスト名・曲名） |
| `SecondaryTextForegroundBrush` | <span style="background-color:#A0AEC0;color:#161920;padding:2px 8px;border-radius:3px;">■ #A0AEC0</span> | `#A0AEC0` | アーティスト名 |
| `MutedTextForegroundBrush` | <span style="background-color:#718096;color:#161920;padding:2px 8px;border-radius:3px;">■ #718096</span> | `#718096` | 再生時間 |
| `AlwaysNeonCyanBrush` | <span style="background-color:#00FFFF;color:#161920;padding:2px 8px;border-radius:3px;">■ #00FFFF</span> | `#00FFFF` | サムネイル上の再生状態アイコン |

## 5. 構成要素と共通コントロール

- ヘッダーの `CurrentPlaylistName`（2×2サムネイル `Thumbnail1`〜`4` 付き）と `PlaylistTracks` の楽曲行を表示する。
- 各楽曲行は、転送選択用 `CheckBox`（`IsSelectionMode` 連動、転送中 `DeviceBrowser.IsTransferring` 時は非活性）、アルバムアート（再生中は暗幕＋再生/一時停止アイコン）、曲名・アーティスト名、再生時間、および右端のプレイリスト除外ボタン「`-`」で構成する。
- プレイリスト切替時の非同期トラック読み込み（`PlaylistViewModel`）では、`CancellationTokenSource` と世代番号（`_trackLoadVersion`）を併用し、古い読み込み結果による表示上書き（レースコンディション）を防止する。

## 6. アニメーションとインタラクション

- **楽曲再生**: 行のクリックまたは右クリック「再生」で `PlaylistViewModel` から `AudioApplicationService.PlayCollectionAsync` 経由で再生キュー設定および再生開始を実行する（#891）。
- **プレイリストからの除外 vs ライブラリからの削除の区別**:
  - **行右端の「`-`」ボタン (`PlaylistViewModel.RemoveFromPlaylistCommand`)**: 共通カスタムダイアログ（`IDialogService` / `CommonMessageDialog`、破壊的操作確認として安全側「いいえ」既定）を表示した上で、**現在のプレイリストからのみ該当曲（`TrackId`）を除外**し、2×2サムネイルを再計算して `PlaylistApplicationService.RemoveTracksAsync` 経由で `playlists.json`（`TrackIds` 一本化形式、#809, #837, #893）を即時保存するとともに情報トースト通知（`IToastService.ShowInfo`）を発行する（ライブラリ本体からは削除されない。保存失敗時の警告通知も `IDialogService` 経由で表示する、#714）。
  - **右クリックメニューの「削除」 (`MainViewModel.DeleteTrackCommand`)**: ライブラリ全体（およびお気に入り）から該当曲を除外する。
- **その他の右クリックメニュー**: 「再生 / 停止」「次に再生」「最後に再生」「お気に入りに追加 / 解除」「プレイリストに追加...」「プロパティ」「ファイルの場所を開く」。
- **一覧へ戻る**: ヘッダー右上の `X` ボタンは `ShowPlaylistSelectorCommand` を実行し、`PlaylistSelectorView`（プレイリスト一覧）へ戻る。

## 7. パフォーマンス最適化要件

楽曲ListBoxはIsVirtualizing=True、Recycling、Pixel、CanContentScroll=Trueの4条件を指定し、親ScrollViewerは置かない。独自背景レイヤーおよびリアルタイム `BlurEffect` は撤去済みであり、事前ブラー・キャッシュ機構を備えた共通タブ背景レイヤー（`TabBackgroundLayer`）を透過表示する（#666）。アートは非同期取得、表示切替は親のContentTemplateで行う。

共通要件は[共通パフォーマンス設計方針](../../../詳細設計/非機能設計/00_共通パフォーマンス設計方針.md)および[UI スレッド・非同期制御・コレクション更新最適化詳細設計書](../../../詳細設計/非機能設計/03_UIスレッド・非同期制御・コレクション更新最適化.md)に従う。プレイリスト一覧の読み込みは初回表示時の `EnsurePlaylistsLoadedAsync()` で遅延実行し、起動時の同期 I/O を回避する（#510）。多数の項目の標準指定は `IsVirtualizing=True / VirtualizationMode=Recycling / ScrollUnit=Pixel / CanContentScroll=True`。上記の個別構成と区別して適用範囲を判断する。

## 8. 関連Issue・仕様書

- [PlaylistSelectorView.xaml](../../../../AudioEffector/Presentation/Views/PlaylistSelectorView.xaml)（2ペイン統合済み、#736）
- [ユースケース](../../ユースケース/03_プレイリスト管理.md)
- [主要オブジェクト一覧](../../主要オブジェクト/index.md)
- [デザイントークン](../../デザインシステム/01_デザイントークン仕様書.md)・[共通コントロール](../../デザインシステム/02_共通コントロールスタイル仕様書.md)
- [お気に入りUI仕様書](../お気に入り/お気に入りUI仕様書.md)
- [ライブラリ全体リスニング統計UI仕様書](../ライブラリ全体リスニング統計/ライブラリ全体リスニング統計UI仕様書.md)
- [コードビハインド](../../../../AudioEffector/Presentation/Views/PlaylistSelectorView.xaml.cs)
- [PlaylistViewModel](../../../../AudioEffector/Presentation/ViewModels/PlaylistViewModel.cs)
- 関連Issue: [#666](https://github.com/taketonnbo/Audio_Effector/issues/666)（独自背景・リアルタイム `BlurEffect` 撤去と共通タブ背景レイヤー連動）、[#715](https://github.com/taketonnbo/Audio_Effector/issues/715)（`PlaylistViewModel` のプレイリスト追加系コマンド `CanExecute` 事前ガード化により未選択警告 `MessageBox` を廃止）、[#725](https://github.com/taketonnbo/Audio_Effector/issues/725)（`PlaylistViewModel` の新規作成・リネーム入力を `IDialogService.ShowInput` へ統合・本画面レイアウト影響なし）
- テーマトークン同期（#746）: `PlaylistTracksView.xaml` の削除ボタン前景色直書きを `DangerBrush` へ統一。
- 共通スタイル同期（#750）: `PlaylistSelectionDialog.xaml` の追加・キャンセルボタンを `PrimaryButtonStyle` / `SecondaryButtonStyle` へ統一。
- 共通スタイル同期（#752）: 関連する `PlaylistSelectionDialog.xaml` のリスト行コンテナを `StandardListBoxItemStyle` へ統一。
- お気に入り画面分離（#735）: `PlaylistTracksView.xaml` からお気に入り共用分岐（`IsFavoritesView`）および壊れた画像参照（`Assets/Images/.png`）を撤去し、プレイリスト内楽曲専用ビューへ整理。
- 2ペイン右ペイン統合刷新（#736）: 旧 `PlaylistTracksView.xaml` を廃止し、`PlaylistSelectorView.xaml` の右ペイン（コンパクト Hero ヘッダー・一括再生/シャッフル/名前変更/削除・楽曲内検索・固定列ヘッダー・仮想化楽曲テーブル・星アイコンお気に入りトグル・除外 `✕` ボタン・Empty State）へ統合。
- D&D曲順並び替え実装（#737）: 右ペイン楽曲行左端にドラッグハンドル（`≡`）と `QueueInsertionAdorner`（`NeonCyanBrush` 水平ライン）による D&D 曲順並び替え・`PlaylistViewModel.ReorderTrackAsync`（即時永続化・サムネイル再計算・失敗時ロールバック・検索フィルタ中無効化）を実装。
- 追加ダイアログ連携同期（#738）: `PlaylistViewModel.ShowAddTracksDialog` から複数曲追加時の件数（`tracks.Count`）を `PlaylistSelectionDialog` へ渡すよう更新。
- 参照キー統一同期（#810）: `PlaylistViewModel` のお気に入り状態適用を `TrackId` ベースへ統一（UI レイアウト・操作仕様への変更なし）。
- エンティティカプセル化同期（#819）: `PlaylistViewModel` のプレイリスト更新・ロールバックを `UserPlaylist` ドメインメソッド経由へ統一（UI 仕様への変更なし）。

- エンティティ UI 関心事分離同期（#811）: 右ペインの楽曲行（`AllSongsTrackItem`）を共有 `TrackItemViewModel` ベースへ移行し、ヘッダーサムネイルを `CurrentViewingPlaylistItem.Thumbnail1`〜`4` バインディングへ更新（画面レイアウト・操作仕様に変更なし）。
- 内部型同期（#864）: イベント定義の `AudioEffector.Application.Events`（`IApplicationEvent`）移設に伴い `PlaylistViewModel` のイベント参照を更新（UI 仕様への変更なし）。
