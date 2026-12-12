# アルバム一覧 UI仕様書

## 1. 概要 (Overview)

アルバムと収録曲を閲覧し、再生・キュー追加・プレイリスト追加を行う。主要対象はAlbumとTrack。

## 2. 実装イメージ（モックアップ）

### 2.1 ASCIIモックアップ

```text
【グリッド表示モード (Grid View)】
+--------------------------------------------------------------------------------------------------------------------+
| [ソート: アーティスト名 ▼] [▲昇順]   [田 グリッド | ≡ リスト]   [🔍 アルバムを検索...              ]     全 86 作品 |
+--------------------------------------------------------------------------------------------------------------------+
| +---------------+  +---------------+  +---------------+  +---------------+  +---------------+                      |
| |               |  |  [▶ 再生]     |  |               |  |               |  |               |                      |
| |  [Art 160px]  |  |  (Hover時)    |  |  [Art 160px]  |  |  [Art 160px]  |  |  [Art 160px]  |                      |
| |               |  | [≡ 展開]  […] |  |               |  |               |  |               |                      |
| +---------------+  +---------------+  +---------------+  +---------------+  +---------------+                      |
| Random Access M... Hurry Up, We're... Starboy            Currents           Discovery                              |
| Daft Punk          M83                The Weeknd         Tame Impala        Daft Punk                              |
| 2013 • 13曲        2011 • 22曲        2016 • 18曲        2015 • 13曲        2001 • 14曲                            |
|                                                                                                                    |
| (トレイ展開時: カード直下に収録曲がインライン展開)                                                                 |
| +-----------------------------------------------------------------------------------------+                        |
| | [▼] Random Access Memories - 収録曲 (13曲, 74分)                       [▶ 全曲再生] [✕] |                        |
| |   1. Give Life Back to Music (04:34)    2. The Game of Love (05:22)                     |                        |
| |  >3. Giorgio by Moroder (09:04)         4. Within (03:48)                               |                        |
| |   5. Instant Crush (05:37)              6. Lose Yourself to Dance (05:53)               |                        |
| +-----------------------------------------------------------------------------------------+                        |
+--------------------------------------------------------------------------------------------------------------------+

【リスト表示モード (List View)】
+--------------------------------------------------------------------------------------------------------------------+
| [ソート: アルバム名 ▼]     [▲昇順]   [田 グリッド | ≡ リスト]                                                       |
+--------------------------------------------------------------------------------------------------------------------+
| [v] [40x40] Random Access Memories / Daft Punk                                                                     |
|   +--------------------------------------------------------------------------------------------------------------+ |
|   |   |  #  | ★ | タイトル                       | アーティスト        | 形式            |  時間 |              | |
|   |---+-----+---+--------------------------------+---------------------+-----------------+-------+--------------| |
|   |   |  1  | ☆ | Give Life Back to Music        | Daft Punk           | [FLAC][Hi-Res]  | 04:34 |     [+]      | |
|   | | |  ▶  | ★ | Instant Crush                  | Daft Punk feat. ... | [FLAC][Hi-Res]  | 05:37 |     [+]      | |
|   |   |  -  | ☆ | Bonus Track                    | Daft Punk           | [MP3]           | 03:12 |     [+]      | |
|   +--------------------------------------------------------------------------------------------------------------+ |
| [>] [40x40] Hurry Up, We're Dreaming / M83                                                                         |
+--------------------------------------------------------------------------------------------------------------------+
```

> **実装反映注記**: ツールバーの統一デザイン化（`PanelBackgroundBrush` パネル、`NeonComboBoxStyle`、ツールバーボタン統一、ダーク／ライト両テーマ対応）は Issue #200 にて、アルバム検索ボックス（リアルタイム絞り込み・クリアボタン・空状態表示）は Issue #687 にて、ツールバー右端の作品数サマリー表示（`AlbumSummaryText`）は Issue #688 にて実装済みです（親 Epic: #686）。リスト表示の展開楽曲リスト詳細列（トラック番号、再生中インジケーター、お気に入りトグル、アーティスト、形式/音質バッジ、再生時間）は Issue #264 にて、ソート基準の 7 項目拡張および日本語ラベル化は Issue #798 にて実装済みです。

### 2.2 Figmaモックアップ
- [Figmaデザイン（準備中 / 別タスクにて作成予定）](#)

## 3. 画面配置とペインレイアウト

`CurrentViewType = Albums`（起動時初期画面）、`DataContext` は `MainViewModel.Library`（`LibraryViewModel`、永続化・お気に入り管理は `LibraryApplicationService` の正規非同期 API `LoadAndSyncFolderAsync` / `GetFavoritesAsync(includeTracks: false)` / `SetFavoriteStateAsync` / `SyncLibraryTracksAsync` 経由で実行、#837, #893）。2行 `Grid` の上部ツールバー（`PanelBackgroundBrush`＋下部 `BorderBrush` 1px、`Padding="12,10"` の `Border` コンテナ、3列 `Grid` の `Auto` / `*` / `Auto` 構成）に左寄せのソート基準 `ComboBox`（`AlbumSortOption` による 7 項目日本語ラベル表示、`NeonComboBoxStyle`、幅 `160px`・高さ `28px`）、昇降順トグルボタン、表示切替ボタン（グリッド / リスト、高さ `28px`・`SecondaryButtonStyle`）、中央列にアルバム検索ボックス（`ControlBackgroundBrush` / `BorderBrush` 枠線、プレースホルダー「アルバムを検索...」、クリアボタン `✕`）、右端に作品数サマリー `TextBlock`（`AlbumSummaryText`、`SecondaryTextForegroundBrush`、`FontSize="12"`）、下部がアルバム一覧（`FilteredAlbums` バインド、検索 0 件時は「一致するアルバムが見つかりません」を表示）。`IsListView` では縦 `ListBox`、`IsGridView` では `ListBox` + `VirtualizingWrapPanel`（仮想化対応・中央揃え）のカード配置を使用する。

## 4. デザイントークンの適用

| トークン名 | カラー見本 (Preview) | カラーコード | 用途 |
| :--- | :---: | :--- | :--- |
| `WindowBackgroundBrush` | <span style="background-color:#161920;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #161920</span> | `#161920` | 画面背景 |
| `PanelBackgroundBrush` | <span style="background-color:#1B2028;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #1B2028</span> | `#1B2028` | 上部ツールバー背景 |
| `BorderBrush` | <span style="background-color:#343E4E;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #343E4E</span> | `#343E4E` | ツールバー下部ボーダー・コントロール枠線 |
| `ControlBackgroundBrush` | <span style="background-color:#232934;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #232934</span> | `#232934` | カード・トレイ・コントロール背景 |
| `ControlBackgroundHighlightBrush` | <span style="background-color:#2F3746;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #2F3746</span> | `#2F3746` | ツールバーボタン・ドロップダウン項目ホバー背景 |
| `TextForegroundBrush` | <span style="background-color:#F0F4F8;color:#161920;padding:2px 8px;border-radius:3px;">■ #F0F4F8</span> | `#F0F4F8` | アルバム名・曲名テキスト・ツールバーアイコン |
| `SecondaryTextForegroundBrush` | <span style="background-color:#A0AEC0;color:#161920;padding:2px 8px;border-radius:3px;">■ #A0AEC0</span> | `#A0AEC0` | アーティスト名・ツールバー作品数サマリー |
| `MutedTextForegroundBrush` | <span style="background-color:#718096;color:#161920;padding:2px 8px;border-radius:3px;">■ #718096</span> | `#718096` | 補助テキスト・トラック番号 |
| `NeonCyanBrush` | <span style="background-color:#00FFFF;color:#161920;padding:2px 8px;border-radius:3px;">■ #00FFFF</span> | `#00FFFF` | テーマ連動アクセント |
| `AlwaysNeonCyanBrush` | <span style="background-color:#00FFFF;color:#161920;padding:2px 8px;border-radius:3px;">■ #00FFFF</span> | `#00FFFF` | アート暗幕上の再生・操作アクセント |

## 5. 構成要素と共通コントロール

- 一覧は `Albums`（作品単位に割り当てられた `Track.AlbumId` 単位で集約され、コンピレーション・客演曲は 1 枚に統合、別作品の同名アルバムは別カード／別行として表示。差分同期時のメタデータおよび収録曲更新は `Album.UpdateMetadata` / `ReplaceTracks` ドメインメソッド経由で不変条件を保護）、各アルバムの収録曲は `Tracks`。アルバムタイトル・アーティスト名およびグリッド展開トレイ内のトラックタイトルには `MarqueeTextBlock`（ホバー連動シームレスループ）を適用する。
- グリッド表示のアルバムカード・アートワーク表示サイズは、設定画面「一般 ＞ ライブラリ表示設定 ＞ アルバム一覧のアートサイズ」（`UiSettings.AlbumArtSize`、`AlbumArtGridSize`、Issue #190 / #815）と連動して 4 段階で動的にスケールする（既定: `Medium`）。
  - `Small`: アート `100px` / カード幅 `110px` / カード高 `140px` / Expander幅 `130px` / セル寸法 `140×150px` / 再生アイコン `38px`
  - `Medium`（標準）: アート `130px` / カード幅 `140px` / カード高 `170px` / Expander幅 `160px` / セル寸法 `170×180px` / 再生アイコン `50px`
  - `Large`: アート `170px` / カード幅 `180px` / カード高 `210px` / Expander幅 `200px` / セル寸法 `210×220px` / 再生アイコン `64px`
  - `ExtraLarge`: アート `210px` / カード幅 `220px` / カード高 `250px` / Expander幅 `240px` / セル寸法 `250×260px` / 再生アイコン `78px`
  - 各サイズ切替時は `VirtualizingWrapPanel` のセル寸法（`ItemWidth` / `ItemHeight`、`LibraryViewModel.AlbumGridItemWidth` / `AlbumGridItemHeight` へ動的バインド、#578）、角丸クリップ領域（`AlbumArtBorder.SizeChanged`）、左下アルバム曲表示トグルボタン、右下アルバム情報ボタン、およびソケット展開トレイ（`SocketTray` の `Width`・`Canvas.Top`）がカード寸法に追従する。
  - アルバムアート `<Image>` には高品質スケーリング（`RenderOptions.BitmapScalingMode="Fant"`）を適用し、グリッド表示ではアートサイズ設定（`AlbumArtDisplaySize`）およびモニター DPI スケール（`LibraryView.Loaded` / `OnDpiChanged` → `LibraryViewModel.UpdateDpiScale`）に応じた解像度バケット（`150` / `300` / `440` px、`LibraryViewModel.AlbumArtDecodePixelWidth`）を `AlbumArtLoader.DecodePixelWidth` へバインドして鮮明に表示する（#608）。
- グリッド表示の収録曲トレイ（ミニトラックリスト：`AlbumSocketTracksTemplate`）はカード配置を押し広げずにカード直下へオーバーレイ展開され、**単一排他展開制御**（別アルバム展開時、トレイ外クリック時、ソート変更時、グリッド/リスト表示切替時に自動で閉じる）を行う。各トラック行はトラック番号と曲名（`MarqueeTextBlock`）の 2 列構成とし、機器転送選択モード時（`IsSelectionMode = True`）も含めてチェックボックスは表示しない（#554）。
- リスト表示の展開領域は、`AllSongsView` と統一したコンパクトな列ヘッダー行（`#`、`★`、`タイトル`、`アーティスト`、`形式`、`時間`）と各楽曲行で構成する（グリッド表示の収録曲トレイと同様、機器転送選択モード時 `IsSelectionMode = True` も含めて楽曲行のチェックボックスは表示しない、#665）。
  - 各楽曲行は `Border` コンテナ（ホバー時 `ControlBackgroundHighlightBrush`）上に、左端3px再生中アクセントバー、トラック番号（`TrackNumber`、`0` は `-`、再生中は `▶` + `NeonCyanBrush`）、お気に入りトグルボタン（`★`/`☆`、`ToggleFavoriteCommand`）、曲名（`Title`、省略＋`ToolTip`、再生中 `NeonCyanBrush` ハイライト）、アーティスト（`Artist`、省略＋`ToolTip`）、フォーマット/音質バッジ（`Format` + `QualityLabel`、`ToolTip` に `QualityInfo`）、再生時間（`DurationString`、右揃え）、プレイリスト追加 `+` ボタン（`Playlist.ShowAddToPlaylistDialogCommand`）の 8 列を配置する。
  - 行コンテナを非ネストの `Border` とし、子ボタン（お気に入り・`+`）押下時は行クリック再生（`PlayTrackCommand`）を発火させない。
- 機器転送選択モード時（`IsSelectionMode = True`）のアルバム行 `CheckBox` は `AlbumItemViewModel.IsSelected` に連動し、接続機器上に全曲存在するアルバム（`IsOnDevice = True`）は非活性となる。

## 6. アニメーションとインタラクション

- **ソート・表示切替 (#798)**: ソート基準は `AlbumSortOption`（`SelectedSortOptionItem` / 互換キー `SelectedSortOption`）による 7 項目（`Artist`: アーティスト、`Album`: アルバム名、`ReleaseYear`: リリース年、`TrackCount`: 収録数、`TotalDuration`: 収録時間、`AudioQuality`: ハイレゾ・ロスレス、`DataSize`: データサイズ）。昇降順は `ToggleSortDirectionCommand` で切り替え、同値時は決定論的タイブレーク（`Artist` → `Title`、`OrdinalIgnoreCase`）を適用する。`ReleaseYear` は未設定（`Year == 0`）を昇降順にかかわらず末尾に配置し、`AudioQuality` は Hi-Res（2）＞ Lossless（1）＞ 標準（0）の 3 段階ランク、`DataSize` は `Album.TotalFileSizeBytes` で比較する。ソート変更・昇降順切替時は展開中の収録曲トレイ（`ExpandedAlbum`）を自動クローズする。グリッド/リスト切替は `ToggleViewCommand`。
- **アルバム検索・クリア (Issue #687)**: `AlbumSearchKeyword` の入力に応じて既定 200ms のデバウンス後に `FilteredAlbums` をリアルタイム絞り込みする（`Album.Title` / `Album.Artist` / 収録 `Track.Title` に対する大文字小文字非区別の空白区切り AND 部分一致）。他機能が参照する元コレクション `Albums` は破壊せず、キーワード変更時は展開中の収録曲トレイ（`ExpandedAlbum`）を自動クローズする。クリアボタン（`✕`、`ClearAlbumSearchCommand`）押下で即時全件復元し、一致 0 件時は空状態メッセージ（`IsAlbumSearchEmpty`）を表示する。
- **作品数サマリー表示 (Issue #688)**: `AlbumSummaryText` は通常時 `全 {0:N0} 作品`（`CultureInfo.InvariantCulture` による 3 桁カンマ区切り）、検索絞り込み時は `{0:N0} / {1:N0} 作品` 形式で表示し、ライブラリ読み込み・差分同期・削除・検索絞り込み・検索クリアに応じて即時更新する。
- **再生**: アルバムの再生ボタンまたは右クリック「再生」は `PlayAlbumCommand`（シャッフルON時はアルバム内のランダム曲から再生開始）、展開トラックのクリックは `PlayTrackCommand` を `AudioApplicationService.PlayCollectionAsync` 経由で実行する（#891）。
- **コンテキストメニュー**:
  - アルバム: 「再生」「次に再生」「最後に再生」「アルバム詳細情報を表示」「お気に入りに追加/解除」「プレイリストに追加...」「削除」
  - トラック: 「再生」「次に再生」「最後に再生」「お気に入りに追加/解除」「プレイリストに追加...」「プロパティ」「ファイルの場所を開く」「削除」
- **削除確認**: `DeleteAlbumCommand` / `DeleteTrackCommand` は共通カスタムダイアログ（`IDialogService` / `CommonMessageDialog`、破壊的操作確認として安全側「いいえ」既定）を表示し、ライブラリおよびお気に入り（`favorites.json`）から除外する（ディスク上の実ファイルは削除しない）。
- **楽曲プロパティ表示 (#723)**: トラック右クリック「プロパティ」（`ShowTrackPropertiesCommand`）はテーマ準拠の専用ダイアログ `TrackPropertiesDialog` をオーナーウィンドウ中央に表示し、基本メタデータ・音質詳細（フォーマット・音質ラベル／バッジ・サンプルレート・量子化ビット数・ビットレート）・ファイルサイズ・ファイルパスの閲覧に加え、「パスをコピー」（`IToastService` 連携＋インラインフィードバック）および「ファイルの場所を開く」（存在チェック付き）操作を提供する。
- **データ保存先変更時の再同期 (Issue #45)**: 設定画面でデータ保存先ディレクトリが変更された場合、`ReloadFavoritesFromRepository()` により新しい保存先の `favorites.json` を再読み込みし、表示中トラックのお気に入り状態（`IsFavorite`）を即時同期する。
- **アルバムアートサイズ設定のリアルタイム反映 (Issue #190)**: 設定画面で `SelectedAlbumArtSize` を変更すると、`SettingsViewModel.AlbumArtSizeChanged` 経由で `LibraryViewModel.ApplyAlbumArtSize()` が即時呼ばれ、グリッド表示のカード・アート・ソケットトレイ・再生アイコンがリアルタイムにスケーリングされる（設定ダイアログ終了時も `ReloadAlbumArtSize()` で整合を維持）。
- **詳細情報画面への遷移**: グリッド表示カードの右下アルバム情報ボタン（`…`、三点リーダーボタン、`ShowAlbumInfoCommand`）およびグリッド／リスト表示のアルバム右クリックコンテキストメニュー「アルバム詳細情報を表示」により、中央ワークスペースを `ViewType.AlbumDetail`（[アルバム情報UI仕様書](../アルバム情報/アルバム情報UI仕様書.md)）へ遷移させる。
- **操作完了トースト通知 (#714)**: ライブラリスキャン／再スキャン完了時は差分ありで成功トースト（新規・更新・削除件数）、変更なしで情報トーストを発行する。また、アルバム・楽曲の「次に再生」「再生キューに追加」実行時に情報トースト（`IToastService.ShowInfo`）を発行する。

## 7. パフォーマンス最適化要件

リスト側は `ListBox`（`VirtualizingStackPanel.IsVirtualizing=True`、`VirtualizationMode=Recycling`、`ScrollUnit=Pixel`、`ScrollViewer.CanContentScroll=True`）、グリッド側は `ListBox` + 自前 `VirtualizingWrapPanel`（`VirtualizingPanel.IsVirtualizing=True`、`VirtualizationMode=Recycling`、`ScrollUnit=Pixel`、`ScrollViewer.CanContentScroll=True`、`ItemWidth` / `ItemHeight` はアートサイズ設定連動の `AlbumGridItemWidth` / `AlbumGridItemHeight` へ動的バインド、#578）を指定し、可視領域および上下バッファ行のみコンテナを生成・再利用する（詳細: [02_WPF仮想化・レンダリング軽量化.md](../../../詳細設計/非機能設計/02_WPF仮想化・レンダリング軽量化.md)）。非選択表示は `BoolToVis` で `Collapsed`。グリッドカードの収録曲リストは `IsTracksExpanded == True` の展開時にのみテンプレート（`AlbumSocketTracksTemplate`）から遅延生成し、Play Overlay は非ホバー時 `Visibility="Collapsed"` とする。また、グリッドカードの `SocketTray` および Play Overlay に常時付与されていた `DropShadowEffect` を廃止し GPU 描画可能な枠線・多層 `Path` 表現へ置換している（リスト表示の展開楽曲行内にも高負荷エフェクトは使用しない。なおリスト側 Play Overlay およびホバー時限定ボタンのエフェクトは既存維持）。

共通要件は[共通パフォーマンス設計方針](../../../詳細設計/非機能設計/00_共通パフォーマンス設計方針.md)、[キャッシュ戦略・ディスク I/O 最適化詳細設計書](../../../詳細設計/非機能設計/01_キャッシュ戦略・ディスクIO最適化.md)、および[UI スレッド・非同期制御・コレクション更新最適化詳細設計書](../../../詳細設計/非機能設計/03_UIスレッド・非同期制御・コレクション更新最適化.md)に従う。2 回目以降の起動時は `tracks.json` キャッシュ（`IsAvailable == true` の対象フォルダ楽曲）からアルバム・楽曲一覧を即時復元してローディングオーバーレイ（`IsLoading`）を早期解除し、ファイル追加・移動・リネーム・更新・削除の差分スキャン、多段照合による永続 `TrackId` 解決（キャッシュヒット時はハッシュ再計算なし）、および `SyncAvailabilityAsync` による非破壊同期はバックグラウンドで実行する（差分なし時は `TagLib` 再解析および `tracks.json` 再書き込みをスキップ）。また、`Tracks` / `Albums` コレクションには `BulkObservableCollection<T>` を採用し、事前ソート済みリストからの一括反映（単一 `Reset` 通知）により二重反映と過剰な UI 再レイアウトを抑止している（#509）。さらに起動時コンストラクタの同期お気に入り読み込みを廃止して `LoadLibraryAsync` Phase 1 照合前までの非同期合流・先行参照時保証へ移行し、スキャン進捗通知は CAS 40ms スロットリング＋`InvokeAsync(Background)` コアレッシングで非ブロッキング反映する（#510）。多数の項目の標準指定は `IsVirtualizing=True / VirtualizationMode=Recycling / ScrollUnit=Pixel / CanContentScroll=True`。上記の個別構成と区別して適用範囲を判断する。

## 8. 関連Issue・仕様書

- [LibraryView.xaml](../../../../AudioEffector/Presentation/Views/LibraryView.xaml)
- [アルバム情報UI仕様書](../アルバム情報/アルバム情報UI仕様書.md)
- [画面遷移・ナビゲーション設計書](../画面遷移・ナビゲーション設計書.md)
- [ユースケース](../../ユースケース/02_楽曲ライブラリ管理.md)
- [主要オブジェクト一覧](../../主要オブジェクト/index.md)
- [デザイントークン](../../デザインシステム/01_デザイントークン仕様書.md)・[共通コントロール](../../デザインシステム/02_共通コントロールスタイル仕様書.md)
- [コードビハインド](../../../../AudioEffector/Presentation/Views/LibraryView.xaml.cs)
- [LibraryViewModel](../../../../AudioEffector/Presentation/ViewModels/LibraryViewModel.cs)
- 関連Issue（設計経緯）: [#166](https://github.com/taketonnbo/Audio_Effector/issues/166)、[#167](https://github.com/taketonnbo/Audio_Effector/issues/167)、[#168](https://github.com/taketonnbo/Audio_Effector/issues/168)、[#190](https://github.com/taketonnbo/Audio_Effector/issues/190)、[#200](https://github.com/taketonnbo/Audio_Effector/issues/200)（ツールバーの統一デザイン化・`NeonComboBoxStyle`・テーマ対応）、[#264](https://github.com/taketonnbo/Audio_Effector/issues/264)、[#291](https://github.com/taketonnbo/Audio_Effector/issues/291)、[#509](https://github.com/taketonnbo/Audio_Effector/issues/509)、[#510](https://github.com/taketonnbo/Audio_Effector/issues/510)、[#554](https://github.com/taketonnbo/Audio_Effector/issues/554)（グリッド収録曲トレイの不要 CheckBox 削除）、[#578](https://github.com/taketonnbo/Audio_Effector/issues/578)、[#608](https://github.com/taketonnbo/Audio_Effector/issues/608)（アルバム一覧グリッドの高解像度デコード・サイズ/DPI連動キャッシュ・`Fant` 高品質スケーリング）、[#542](https://github.com/taketonnbo/Audio_Effector/issues/542)（DSD `.dsf`/`.dff` の取り込み・音質バッジおよび `QualityInfo` 表示対応）、[#562](https://github.com/taketonnbo/Audio_Effector/issues/562)（`AudioPath` / `AudioQualityClassifier` による拡張子・ALAC/WMA Lossless・Hi-Res 判定一元化）、[#665](https://github.com/taketonnbo/Audio_Effector/issues/665)（リスト表示展開楽曲リストの不要 CheckBox 削除）、[#687](https://github.com/taketonnbo/Audio_Effector/issues/687)（ツールバーへのアルバム検索ボックス・デバウンス絞り込み・空状態表示追加）、[#688](https://github.com/taketonnbo/Audio_Effector/issues/688)（ツールバー右端への作品数サマリー表示追加）、[#723](https://github.com/taketonnbo/Audio_Effector/issues/723)（楽曲プロパティ専用ダイアログ `TrackPropertiesDialog` の実装）、[#798](https://github.com/taketonnbo/Audio_Effector/issues/798)（アルバム一覧ソート基準の 7 項目拡張・日本語ラベル化）
- テーマトークン同期（#746）: `LibraryView.xaml` の暗幕・ソケットトレイ・ホバー色直書きを `OverlayBackdropBrush` / `OverlaySurfaceBrush` / `OverlayBorderBrush` / `AccentHoverBackgroundBrush` / `AccentSelectedBackgroundBrush` へ統一。
- 共通スタイル同期（#749）: LibraryView.xaml の上部ツールバーおよび展開トラック枠へ SurfacePanelBorderStyle を適用。
- 共通スタイル同期（#750）: `LibraryView.xaml` のツールバーボタンおよびトラック行アイコンボタンを `SecondaryButtonStyle` / `IconButtonStyle` へ統一。
- 共通スタイル同期（#751）: LibraryView.xaml のアルバム検索バーを SearchBoxBorderStyle / SearchBoxTextBoxStyle へ統一。
- 共通スタイル同期（#752）: `LibraryView.xaml` の展開楽曲リスト列ヘッダを `ColumnHeaderTextStyle`、形式バッジを `FormatBadgeBorderStyle`（角丸 4 統一）へ統一。
- 参照キー統一同期（#810）: `LibraryViewModel` のお気に入り照合・更新を `TrackId` ベースへ統一（UI レイアウト・操作仕様への変更なし）。
- キャッシュ分離・値オブジェクト同期（#818）: `LibraryViewModel` のスキャンキャッシュ更新日時管理を `ITrackScanCacheStore` へ分離し、`Track.FilePath` の `AudioPath` 統一および `FolderPath` 配下判定へ移行（UI 仕様・キャッシュ性能への変更なし）。
- エンティティカプセル化同期（#819）: `LibraryViewModel` の楽曲メタデータ・音質・ファイルサイズ・アルバムID・再生/お気に入り状態更新を `Track` ドメインメソッド経由へ統一（UI 仕様への変更なし）。

- レイヤー境界分離・スキャン一元化同期（#820）: `LibraryViewModel` の 2 フェーズ高速ロード・差分スキャン・メタデータ抽出を `LibraryApplicationService.LoadAndSyncFolderAsync` / `IFileSystemService` へ一元化し、Infrastructure・`TagLib` 直接参照を撤廃（UI 仕様・表示速度への変更なし）。

- エンティティ UI 関心事分離同期（#811, #871）: `LibraryViewModel.FilteredAlbums` / `AlbumItems` を `AlbumItemViewModel`（収録曲は共有 `TrackItemViewModel`）へ移行し、`IsSelected`・`IsOnDevice`・`IsTracksExpanded`・`RepresentativeTrackFilePath` を Presentation 層で管理する構成へ更新するとともに、設定参照を不変 `AppSettings.Library`（`LibrarySettings`）へ追従（UI 仮想化・外観・操作仕様に変更なし）。
- 1 対 1 リファクタリング同期（#894）: `ISettingsService` の非同期単一公開統一に伴い、`LibraryViewModel` の設定読込を `LoadSettingsAsync` / `SettingsSyncRunner` 経由へ追従（UI 仕様への変更なし）。
