# プレイリスト一覧 UI仕様書

## 1. 概要 (Overview)

ユーザーのプレイリストをカードから開き、新規作成・削除する。対象はUserPlaylist。

## 2. 実装イメージ（モックアップ）

### 2.1 ASCIIモックアップ

```text
+--------------------------------------------------------------------------------------------------------------------+
| [+ 新規プレイリスト作成]   [🔍 プレイリストを検索...                        ]                   全 12 プレイリスト |
+--------------------------------------------------------------------------------------------------------------------+
| +---------------+  +---------------+  +---------------+  +---------------+  +---------------+                      |
| | +-----+-----+ |  | +-----+-----+ |  | +-----+-----+ |  | +-----+-----+ |  |               |                      |
| | | A1  | A2  | |  | | B1  | B2  | |  | | C1  | C2  | |  | | D1  | D2  | |  |      [+]      |                      |
| | +-----+-----+ |  | +-----+-----+ |  | +-----+-----+ |  | +-----+-----+ |  |               |                      |
| | | A3  | A4  | |  | | B3  | B4  | |  | | C3  | C4  | |  | | D3  | D4  | |  | 新規作成      |                      |
| | +-----+-----+ |  | +-----+-----+ |  | +-----+-----+ |  | +-----+-----+ |  |               |                      |
| +---------------+  +---------------+  +---------------+  +---------------+  +---------------+                      |
| Driving Beats      Chillout Lounge    Synthwave 80s      Acoustic Favorites (クリックで作成)                       |
| 32 曲 • 2.1 時間   45 曲 • 3.2 時間   28 曲 • 1.9 時間   18 曲 • 1.2 時間                                          |
|                                                                                                                    |
| (カードホバー時: オーバーレイ再生ボタン [▶] およびメニュー [⋯] が表出)                                             |
+--------------------------------------------------------------------------------------------------------------------+
```

> **構想要素に関する注記**: モックアップ内のプレイリスト検索ボックス・件数/時間サマリー・末尾の新規作成カード・ホバー再生オーバーレイは拡張構想（関連Issue: #233, #242, #252）です。

### 2.2 Figmaモックアップ
- [Figmaデザイン（準備中 / 別タスクにて作成予定）](#)

## 3. 画面配置とペインレイアウト

`CurrentViewType = Playlists`、`DataContext` は `MainViewModel.Playlist`（`PlaylistViewModel`）。行0が新規作成ボタン（`Auto`）、行1がプレイリストカード一覧（`*`）。`ListBox` の `ItemsPanel` は中央揃えの `WrapPanel` で、ウィンドウ幅に応じてカードを折り返す。

## 4. デザイントークンの適用

| トークン名 | カラー見本 (Preview) | カラーコード | 用途 |
| :--- | :---: | :--- | :--- |
| `ControlBackgroundBrush` | <span style="background-color:#232934;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #232934</span> | `#232934` | 作成ボタン・カード背景 |
| `ControlBackgroundHighlightBrush` | <span style="background-color:#2F3746;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #2F3746</span> | `#2F3746` | ボタン・カードホバー背景 |
| `TextForegroundBrush` | <span style="background-color:#F0F4F8;color:#161920;padding:2px 8px;border-radius:3px;">■ #F0F4F8</span> | `#F0F4F8` | プレイリスト名テキスト |
| `BorderBrush` | <span style="background-color:#343E4E;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #343E4E</span> | `#343E4E` | ボタン・カード境界線 |

## 5. 構成要素と共通コントロール

- 上部に「`+ Create New Playlist`」ボタン、一覧領域に `UserPlaylists` のカード、各カード右上に削除「`-`」ボタンを配置する。
- **2×2分割サムネイル抽出仕様**: 各プレイリストの登録曲から親ディレクトリ（アルバムフォルダ）単位で重複を排除して最大4曲のパスを抽出し、`Thumbnail1`〜`Thumbnail4` プロパティ経由で左上→右上→右下→左下の順に `AlbumArtLoader` で非同期表示する。
- **永続化仕様**: プレイリスト一覧は `PlaylistApplicationService` の正規非同期ユースケース API（`GetAllPlaylistsAsync` / `CreatePlaylistAsync` / `RenamePlaylistAsync` / `AddTracksAsync` / `RemoveTracksAsync` / `ReorderTrackAsync` / `DeletePlaylistAsync`）経由で `TrackIds` のみを正本として `%AppData%\AudioEffector\playlists.json` に永続化され、2×2 サムネイルも `TrackIds` から `LibraryApplicationService.GetPersistedTracksAsync` 経由で最新ファイルパスを解決する（#809, #837, #893）。

## 6. アニメーションとインタラクション

- **新規作成**: 左ペイン上部の「`＋ 新規プレイリスト作成`」ボタン（`CreatePlaylistCommand`）押下で `IDialogService.ShowInput` 経由の日本語入力ダイアログを表示し、名称を入力して新規作成・自動選択・保存する。また、リスニング統計ビューの「`＋ プレイリスト化`」アクションから `CreatePlaylistWithTracks` 経由で TOP 10 楽曲を順序保持で一括登録した新規プレイリストを作成・一覧へ即時追加できる。
- **2ペイン詳細切替**: 左ペインのプレイリスト選択（`SelectedPlaylist`）またはパンくずリストの兄弟ドロップダウン選択で、画面遷移なく右ペインのコンパクト Hero ヘッダーおよび仮想化楽曲テーブルが即座に切り替わる（#736）。
- **検索・ソート**: 左ペイン上部の検索ボックス（`PlaylistSearchKeyword`）・ソート `ComboBox`（更新日順／名前順／曲数順）・昇降順切替ボタンによりリアルタイムに一覧を絞り込み・並び替えできる。
- **コンテキストメニュー**: 左ペイン行の右クリックで「再生」（`PlayPlaylistCommand`）「シャッフル再生」（`ShufflePlayPlaylistCommand`）「名前の変更」（`RenamePlaylistCommand`）「削除」（`DeletePlaylistCommand`）を表示する（再生系コマンドは `AudioApplicationService.PlayCollectionAsync` 経由で実行し、登録曲が0件のプレイリストに対する再生・シャッフル再生は何も行わない、#891）。
- **削除確認・操作完了トースト通知 (#714, #837)**: カード右上の「`-`」ボタンまたは右クリック「削除」実行時は、共通カスタムダイアログ（`IDialogService` / `CommonMessageDialog`、破壊的操作確認として安全側「いいえ」既定）を表示した上で `PlaylistApplicationService.DeletePlaylistAsync` により非同期削除・保存する（自己削除中の `PlaylistUpdatedEvent` 再入抑止および `PlaylistId` 比較により選択中プレイリスト削除時も UI スレッドをブロックせず次プレイリスト選択・一覧遷移を完了する。保存失敗時の警告通知も `IDialogService` 経由で表示する）。プレイリスト作成・名称変更の完了時は成功トースト（`IToastService.ShowSuccess`）、削除完了時は情報トースト（`IToastService.ShowInfo`）を発行する。

## 7. パフォーマンス最適化要件

ListBox内のWrapPanelは仮想化パネルではない。標準の大量コレクション向けRecycling／Pixel条件はこの構成に適用されない。アートはAlbumArtLoaderで取得する。画面切替は親が担当。

共通要件は[共通パフォーマンス設計方針](../../../詳細設計/非機能設計/00_共通パフォーマンス設計方針.md)および[UI スレッド・非同期制御・コレクション更新最適化詳細設計書](../../../詳細設計/非機能設計/03_UIスレッド・非同期制御・コレクション更新最適化.md)に従う。プレイリスト一覧の永続化読み込みは起動時同期ロードを廃止し、初回タブ表示時の `EnsurePlaylistsLoadedAsync()` で遅延読み込みする（#510）。多数の項目の標準指定は `IsVirtualizing=True / VirtualizationMode=Recycling / ScrollUnit=Pixel / CanContentScroll=True`。上記の個別構成と区別して適用範囲を判断する。

## 8. 関連Issue・仕様書

- [PlaylistSelectorView.xaml](../../../../AudioEffector/Presentation/Views/PlaylistSelectorView.xaml)
- [ユースケース](../../ユースケース/03_プレイリスト管理.md)
- [主要オブジェクト一覧](../../主要オブジェクト/index.md)
- [デザイントークン](../../デザインシステム/01_デザイントークン仕様書.md)・[共通コントロール](../../デザインシステム/02_共通コントロールスタイル仕様書.md)
- [プレイリスト内楽曲UI仕様書](../プレイリスト内楽曲/プレイリスト内楽曲UI仕様書.md)
- [文字入力ダイアログUI仕様書](../文字入力ダイアログ/文字入力ダイアログUI仕様書.md)
- [コードビハインド](../../../../AudioEffector/Presentation/Views/PlaylistSelectorView.xaml.cs)
- [PlaylistViewModel](../../../../AudioEffector/Presentation/ViewModels/PlaylistViewModel.cs)
- 関連Issue: [#666](https://github.com/taketonnbo/Audio_Effector/issues/666)（遷移先 `PlaylistTracksView` の独自背景撤去・`Playlists` 共通タブ背景設定への統一連動）、[#715](https://github.com/taketonnbo/Audio_Effector/issues/715)（`PlaylistViewModel` のプレイリスト追加系コマンド `CanExecute` 事前ガード化および `PlaylistSelectionDialog` 未選択時 `ADD` ボタン無効化・本一覧画面のレイアウト影響なし）、[#725](https://github.com/taketonnbo/Audio_Effector/issues/725)（プレイリスト新規作成・名称変更時の入力ダイアログを `IDialogService.ShowInput` 経由の日本語 UI・重複名インラインバリデーション対応へ統合）
- テーマトークン同期（#746）: `PlaylistSelectorView.xaml` の削除ボタン・ホバー背景直書きを `DangerBrush` / `ControlBackgroundHighlightBrush` へ統一。
- 共通スタイル同期（#750）: `PlaylistSelectionDialog.xaml` の追加・キャンセルボタンを `PrimaryButtonStyle` / `SecondaryButtonStyle` へ統一。
- 共通スタイル同期（#752）: 関連する `PlaylistSelectionDialog.xaml` のリスト行コンテナを `StandardListBoxItemStyle` へ統一。
- 責務分離同期（#735）: `PlaylistViewModel` からお気に入り画面共用分岐（`IsFavoritesView` / `ShowFavorites` / `AddFavoriteTrack` / `FavoriteRemovalRequested`）を分離し、`FavoritesViewModel` へ移管（プレイリスト一覧 UI への影響なし）。
- 2ペイン・マスター／ディテール刷新（#736）: `PlaylistSelectorView.xaml` を左ペイン（`260px` リサイズ可能、`SurfacePanelBrush`、`＋ 新規プレイリスト作成`・検索ボックス・ソート `ComboBox`＋昇降順・仮想化 `ListBox`・40×40 2×2 サムネイル＋フォールバック・件数フッター・Empty State）＋右ペイン（選択中プレイリストのコンパクト Hero ヘッダー・楽曲内検索・固定列ヘッダー・仮想化楽曲テーブル）の 2 ペイン統合ビューへ刷新し、旧 `PlaylistTracksView` を統合廃止。英語表記を全廃し、`CommonControlStyles.xaml` および半透明サーフェス規約へ完全準拠。
- D&D曲順並び替え実装（#737）: 右ペイン楽曲行のドラッグハンドル（`≡`）・`NeonCyanBrush` 挿入インジケーターによる D&D 並び替え・即時永続化・サムネイル再計算・検索中無効化を追加。
- 追加ダイアログ連携同期（#738）: `PlaylistViewModel.ShowAddTracksDialog` から複数曲追加時の件数（`tracks.Count`）を `PlaylistSelectionDialog` へ渡すよう更新。
- 参照キー統一同期（#810）: `PlaylistViewModel` のお気に入り状態適用を `TrackId` ベースへ統一（UI レイアウト・操作仕様への変更なし）。
- エンティティカプセル化同期（#819）: `PlaylistViewModel` のプレイリスト生成・リネーム・更新日時ロールバックを `UserPlaylist` ドメインメソッド（`Rename` / `TouchUpdatedAt` / `RestoreMetadata`）経由へ統一（UI 仕様への変更なし）。

- エンティティ UI 関心事分離同期（#811）: `PlaylistViewModel.FilteredPlaylists`・`SelectedPlaylistItem`・`CurrentViewingPlaylistItem` を `PlaylistItemViewModel` へ移行し、2×2 サムネイル（`ThumbnailTrackPaths` / `Thumbnail1`〜`Thumbnail4`）を Presentation 層で管理する構成へ更新（画面レイアウト・操作仕様に変更なし）。
- 内部型同期（#864）: イベント定義の `AudioEffector.Application.Events`（`IApplicationEvent`）移設に伴い `PlaylistViewModel` のイベント参照を更新（UI 仕様への変更なし）。
