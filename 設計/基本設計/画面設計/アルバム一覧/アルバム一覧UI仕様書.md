# アルバム一覧 UI仕様書

- **対応する原典（Canon）**: [楽曲ライブラリ管理 原典](../../../原典/機能要件/03_楽曲ライブラリ管理.md) / [楽曲再生・再生制御 原典](../../../原典/機能要件/01_楽曲再生・再生制御.md)
- **実装ファイル**: `LibraryView.xaml` / `LibraryView.xaml.cs` / `LibraryViewModel.cs` / `AlbumItemViewModel.cs`

## 1. 概要

ライブラリ内のアルバム（`Album` / `AlbumItemViewModel`）をグリッド表示またはリスト表示で閲覧し、7 項目ソート・リアルタイム検索・収録曲インライン展開・アルバム詳細遷移・再生・キュー追加を行うメイン画面（起動時初期表示）です。
`DataContext` には `MainViewModel.Library`（`LibraryViewModel`）を使用します。

## 2. 画面イメージ（ASCII モックアップ）

```text
【グリッド表示モード (IsGridView=True)】
+--------------------------------------------------------------------------------------------------------------------+
| [アーティスト ▼] [▲] [≡]   [アルバムを検索...                                  ✕]                       全 86 作品 |
+--------------------------------------------------------------------------------------------------------------------+
| +---------------+  +---------------+  +---------------+  +---------------+  +---------------+                      |
| |               |  |     [ ▶ ]     |  |               |  |               |  |               |                      |
| |  [Art 130px]  |  |   (Hover時)   |  |  [Art 130px]  |  |  [Art 130px]  |  |  [Art 130px]  |                      |
| |               |  | [v]       […] |  |               |  |               |  |               |                      |
| +---------------+  +---------------+  +---------------+  +---------------+  +---------------+                      |
| Random Access...   Hurry Up, We'...   Starboy            Currents           Discovery                              |
| Daft Punk          M83                The Weeknd         Tame Impala        Daft Punk                              |
|                                                                                                                    |
|                    +---------------+ <- 非破壊オーバーレイソケットトレイ (高さ 140px / 5曲表示・下端不足時は上向き自動反転) |
|                    |   22 Tracks   |                                                                               |
|                    | 01. Intro     |                                                                               |
|                    | 02. Midnight..|                                                                               |
|                    +---------------+                                                                               |
+--------------------------------------------------------------------------------------------------------------------+

【リスト表示モード (IsListView=True)】
+--------------------------------------------------------------------------------------------------------------------+
| [アーティスト ▼] [▲] [田]  [アルバムを検索...                                  ✕]                       全 86 作品 |
+--------------------------------------------------------------------------------------------------------------------+
| [v] [40x40] Random Access Memories / Daft Punk                                                                     |
|   +--------------------------------------------------------------------------------------------------------------+ |
|   |   |  #  | ★ | タイトル                       | アーティスト        | 形式            |  時間 |              | |
|   |---+-----+---+--------------------------------+---------------------+-----------------+-------+--------------| |
|   |   |  1  | ☆ | Give Life Back to Music        | Daft Punk           | [FLAC][Hi-Res]  | 04:34 |     [+]      | |
|   | | |  ▶  | ★ | Instant Crush                  | Daft Punk           | [FLAC][Hi-Res]  | 05:37 |     [+]      | |
|   +--------------------------------------------------------------------------------------------------------------+ |
| [>] [40x40] Hurry Up, We're Dreaming / M83                                                                         |
+--------------------------------------------------------------------------------------------------------------------+
```

## 3. 画面配置とペインレイアウト

- **配置位置**: `MainWindow` 中央ワークスペース（`CurrentViewType = ViewType.Albums`、起動時初期画面）。
- **レイアウト構造（ルート 2 行 `Grid`）**:
  - `Row 0 (Auto)`: 上部ツールバー（`Padding="12,10"`, 下部 `1px` 境界線）。3 列構成（`Auto` ソート `ComboBox` 幅 `160px`＋昇降順トグル `30×28px`＋表示切替ボタン、`*` アルバム検索ボックス、`Auto` 作品数サマリー `AlbumSummaryText`）。
  - `Row 1 (*)`: 表示モード切替領域（`IsGridView` 時は `ListBox` + `VirtualizingWrapPanel`、`IsListView` 時は縦 `ListBox`、非表示側は `Collapsed`）。アルバム 0 件時および検索一致 0 件時は中央に空状態パネル（`AlbumEmptyStatePanel`）を表示する。
- **グリッド表示 4 段階アートサイズ連動（`UiSettings.AlbumArtSize`）**:
  - `Small`: アート `100px` / カード `110×140px` / セル `140×150px` / 再生アイコン `38px`
  - `Medium`（既定）: アート `130px` / カード `140×170px` / セル `170×180px` / 再生アイコン `50px`
  - `Large`: アート `170px` / カード `180×210px` / セル `210×220px` / 再生アイコン `64px`
  - `ExtraLarge`: アート `210px` / カード `220×250px` / セル `250×260px` / 再生アイコン `78px`

## 4. 適用するデザインシステム要素

- **サーフェス区分**:
  - **透過対象サーフェス**: 上部ツールバーおよびリスト表示の展開トラック枠（`SurfacePanelBorderStyle`）。
  - **不透明維持サーフェス**: 検索ボックス（`SearchBoxBorderStyle` / `SearchBoxTextBoxStyle`）、ソート `ComboBox`（`NeonComboBoxStyle`）、操作ボタン・コンテキストメニュー・形式バッジ。
- **主要カラートークン**:
  - `OverlayBackdropBrush` / `OverlaySurfaceBrush` / `OverlayTraySurfaceBrush` / `OverlayForegroundBrush` / `OverlayBorderBrush`（アート上ホバー暗幕、左下展開・右下情報丸ボタン、グリッド収録曲ソケットトレイ専用の高不透明暗色背景および曲名明色前景色）
  - `AlwaysNeonCyanBrush`（暗幕上の再生アイコン、ソケットトレイ枠線・曲数・トラック番号、スリムスクロールバー）
  - `NeonCyanBrush`（リスト展開行の左端 `3px` 再生中アクセントバー・再生中曲名・`▶`・お気に入り `★`）
  - `AccentHoverBackgroundBrush` / `AccentSelectedBackgroundBrush`（ソケットトレイ内トラック行ホバー・ヘッダー境界線）
  - `StateHoverOverlayBrush` / `StatePressedOverlayBrush`（リスト展開行 `ListTrackRowBorderStyle` のホバー重ね掛け、および `SecondaryButtonStyle` / `IconButtonStyle` の `StateOverlay`）
  - `TextForegroundBrush` / `SecondaryTextForegroundBrush` / `MutedTextForegroundBrush`（アルバム名・アーティスト名・サマリー・補足情報）
  - `AlbumGridArtDropShadowEffect` / `AlbumListArtDropShadowEffect`（グリッド・リスト各アルバムアート背面の凍結済み静的ドロップシャドウ）
- **共通コントロールスタイル**:
  - `SurfacePanelBorderStyle`、`SecondaryButtonStyle`、`AccentOutlineButtonStyle`、`IconButtonStyle`、`SearchBoxBorderStyle`、`SearchBoxTextBoxStyle`、`NeonComboBoxStyle`、`ColumnHeaderTextStyle`、`FormatBadgeBorderStyle`。
- **アイコンアセット**: `Presentation/Themes/Icons.xaml`（Google Material Symbols `Outlined`）から `IconLibraryMusic`（空状態パネル）、`IconKeyboardArrowDown`、`IconMoreHoriz`、`IconArrowDropDown`、`IconArrowDropUp`、`IconGridView`、`IconViewList`、`IconPlayArrow`（外周グロー多重 `Path` を含む）を参照する。

## 5. 構成要素と状態表現

- **ツールバー**:
  - ソート基準 7 項目（アーティスト／アルバム名／リリース年／収録数／収録時間／ハイレゾ・ロスレス／データサイズ）＋昇降順トグルボタン＋グリッド／リスト切替ボタン。
  - 検索ボックス（クリア `✕` ボタン付き）、作品数サマリー（通常時 `全 N 作品`、検索時 `M / N 作品`）。
- **グリッド表示カード**:
  - アルバムアート、タイトル・アーティスト（`MarqueeTextBlock`）。アートの角丸クリップ層（`AlbumArtBorder` / `CornerRadius="3"`）は子画像・オーバーレイの鮮明さとホバー時再ラスタライズ回避のため `Effect` を持たせず、親 `Grid` 内の空の背面兄弟 `Border`（`AlbumArtShadowBorder` / `IsHitTestVisible="False"`）へ `AlbumGridArtDropShadowEffect` を適用して立体的な影を表現する。ホバー時はアート上へ暗幕＋中央再生ボタン、左下収録曲トグルボタン（`20×20px` 円形）、右下アルバム情報ボタン（`…`、`20×20px` 円形、通常時 `Opacity="0"` → アートホバー時 `Opacity="1"`）を表示する。なお、仮想化コンテナのリサイクル時に親 `LibraryViewModel` への寸法・コマンド参照が切断されないよう、テンプレート内の親参照は `<UserControl.Resources>` 定義の `BindingProxy`（`LibraryViewModelProxy`）経由でバインドする。
  - **収録曲ソケットトレイ（`SocketTray`）**: カード配置を押し広げない `Canvas` オーバーレイ（高さ `140px`、背景 `OverlayTraySurfaceBrush`、曲数ヘッダー＋5 曲表示・幅 `3px` スリムスクロールバー）。単一排他展開とし、各行は 2 桁連番（`AlwaysNeonCyanBrush`）＋曲名（`MarqueeTextBlock` / `OverlayForegroundBrush`）の 2 列（機器転送選択モード時もチェックボックスは表示しない）。`AlbumGridListBox` 可視領域下端との相対座標を判定し、下方向に必要高さ（`140px`＋安全余白 `8px`）を確保できない場合は上方向へ自動反転する（`AlbumItemViewModel.IsTrayFlippedUp`）。下向き展開時はカードの文字領域下端（`AlbumCardHeight`）起点・スライド `-30 -> 0`、上向き展開時はカード上端（`-140px`）起点・スライド `+30 -> 0` とし、タイトル・アーティスト名との重なりを回避しつつ `ListBoxItem` の `Panel.ZIndex="100"` により最前面に描画する。展開トグルボタン（`AlbumTracksToggleButton`）のシェブロン向きも反転有無に連動し、下向き展開時は `180°`（上向き）、上向き展開時は `0°`（下向き）とする。
- **リスト表示行**:
  - アルバムヘッダー（展開アイコン、機器転送選択モード時のみアルバム単位 `CheckBox`〔機器上全曲存在時または機器転送中は非活性。状態は `Window` 祖先の `DataContext` から `FallbackValue=False` で参照〕、`40×40px` アート、タイトル・アーティスト）。ミニアートはグリッド同様に、角丸クリップ層（`ListAlbumArtBorder` / `CornerRadius="2"`）の背面兄弟 `Border`（`ListAlbumArtShadowBorder` / `IsHitTestVisible="False"`）へ `AlbumListArtDropShadowEffect` を適用する。
  - 展開領域は列ヘッダー（`#` / `★` / `タイトル` / `アーティスト` / `形式` / `時間`）と各楽曲行（`ListTrackRowBorderStyle`：通常透明・ホバー時 `StateHoverOverlayBrush`、左端 `3px` 再生中バー、トラック番号または再生中 `▶`、お気に入り `☆`/`★`、曲名、アーティスト、形式＋音質バッジ、時間、プレイリスト追加 `+` ボタン）。楽曲行にチェックボックスは表示しない。
- **空状態パネル（`AlbumEmptyStatePanel`）**:
  - 表示条件は `IsAlbumListEmpty`（`FilteredAlbums.Count == 0`）とし、グリッド表示・リスト表示の双方で中央表示する。
  - 構成はアイコン（`IconLibraryMusic`、`40×40px`、`MutedTextForegroundBrush` / `Opacity="0.65"`）、見出し（`AlbumEmptyTitle`、`TextForegroundBrush`）、補足文言（`AlbumEmptySubtitle`、`MutedTextForegroundBrush`）、およびライブラリ空時のみの操作ボタン（`EmptyAlbumScanFolderButton`、`AccentOutlineButtonStyle`、`Visibility={Binding HasNoAlbums}`）。
  - ライブラリ自体が空（`HasNoAlbums == true`）の場合は「表示するアルバムがありません」／「フォルダをスキャンして楽曲を追加してください」＋「フォルダをスキャン」ボタンを表示し、アルバムが存在する状態で検索一致 0 件（`HasNoAlbums == false`）の場合は「一致するアルバムが見つかりません」／「検索キーワードを変更またはクリアしてください」を表示してボタンを非表示にする。

## 6. インタラクション

- **操作トリガー**:
  - **空状態からのフォルダスキャン導線**: 「フォルダをスキャン」ボタン押下で `OpenFolderScanCommand` → `FolderScanRequested` イベント経由で `MainViewModel.ScanFolderFromMenu()`（フォルダ画面へ遷移しスキャンダイアログを起動）を呼び出す。
  - **アルバム再生・展開・詳細遷移**: カード再生ボタンまたは右クリック「再生」で `PlayAlbumCommand`、左下ボタンでソケットトレイ単一排他展開（展開開始時・スクロール時・ウィンドウリサイズ時・アートサイズ変更時に上下スマート反転を再評価し、別アルバム展開・トレイ外クリック・ソート／検索／表示切替・詳細遷移時に自動格納および反転状態リセット）、右下 `…` ボタンまたは右クリック「アルバム詳細情報を表示」で `ViewType.AlbumDetail` へ遷移する。
  - **手動リフレッシュ同期**: 手動画面リフレッシュ時は `ReloadFavoritesFromRepositoryAsync` により永続化リポジトリからお気に入り状態をバックグラウンド非同期で再読み込みし、ライブラリ内トラックの `IsFavorite` 表示を非破壊同期する（読み込み失敗時は既存のお気に入り表示を維持しエラーを通知）。
  - **初回・大量スキャン時の段階表示・完了通知**: フォルダスキャン中は既定 50 曲ごとのチャンク進捗通知を世代ガード付きで段階反映し、全件解析完了前でも表示済みアルバムの閲覧・再生を開始できる（スキャン完了時に 5 段階照合およびアルバムグルーピングを最終整合し、キャンセル・フォルダ切替時は `Dispatcher`／ヘッドレス排他ロックで直列化して古い世代の仮チャンクと仮アルバムを確実に破棄・ロールバックする）。スキャン完了時の `IToastService` 通知では、0 バイト空ファイルを 1 件以上スキップした場合のみ「空ファイル N 件をスキップしました」を統合表示し、キャッシュ復元かつ差分なしの場合でもスキップ件数が 1 件以上あれば通知を発行する（0 件時は既存文言・挙動を維持）。
  - **トラック操作**: 展開行クリックで `PlayTrackCommand`（子ボタン押下時は行クリック再生を発火させない）。
  - **コンテキストメニュー**:
    - アルバム: 再生、次に再生、最後に再生、アルバム詳細情報を表示、お気に入りに追加／解除、プレイリストに追加...、削除（`CommonMessageDialog` 確認）。
    - トラック: 再生／停止、次に再生、最後に再生、お気に入りに追加／解除（実際の状態変化が発生した UI 操作は共通 `IUndoRedoService` へ記録し、`Ctrl+Z` / `Ctrl+Y` 等で復元・再適用可能）、プレイリストに追加...、プロパティ（`TrackPropertiesDialog`）、ファイルの場所を開く、削除（`CommonMessageDialog` 確認）。なお、オフライン状態（`IsAvailable == false`）の楽曲に対する再生・キュー追加・プロパティ・ファイルの場所を開く操作、および実ファイル不在楽曲に対するプロパティ・ファイルの場所を開く操作は `LibraryViewModel` の `CanExecute` および実行ガードで抑止される。
