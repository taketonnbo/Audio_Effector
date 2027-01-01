# WPF 仮想化・レンダリング軽量化 詳細設計書

- **対応する原典（Canon）**: [プロジェクト憲法](../../原典/共通/00_プロジェクト憲法.md)

## 1. 目的と対象ボトルネック

左側タブ切替時の UI フリーズ解消、大規模アルバムグリッドのスクロール応答性確保、および再生中スペクトラム・背景描画の CPU / レイアウト / GC 負荷削減を実現します。

- **解決対象ボトルネック**:
  1. アルバムグリッドの非仮想化による全件ビジュアルツリー一斉生成
  2. タブ切替時の View 破棄・再生成に伴うレイアウト再構築とスクロール位置喪失
  3. アルバムカード内の未展開収録曲要素・`MarqueeTextBlock` の過剰ビジュアル生成および `DropShadowEffect` / `BlurEffect` によるソフトウェアレンダリング
  4. 高頻度スペクトラム描画における毎フレーム Measure / Arrange と `PropertyChangedEventArgs` 短命アロケーション

```mermaid
flowchart LR
    Nav["MainWindow<br/>(CurrentViewType 切替)"] --> Host["CachedViewHost<br/>(初回Lazy生成・非表示Collapsed保持)"]
    Host --> Grid["LibraryView<br/>(ListBox + VirtualizingWrapPanel)"]
    Grid --> Card["軽量カードテンプレート<br/>(展開時のみ収録曲生成・GPU描画)"]
    Card --> Marquee["MarqueeTextBlock<br/>(ホバー溢れ時のみスクロール要素生成)"]
    Spec["SpectrumAnalyzerDrawerView"] --> Canvas["SpectrumCanvasControl / GoniometerControl<br/>(OnRender / WriteableBitmap / ScaleTransform)"]
    Bg["TabBackgroundImageLoader"] --> CacheBg["事前ブラー Freeze済 BitmapSource<br/>(CacheMode=BitmapCache)"]
```

---

## 2. 適用方式・実装構成

### 2.1 グリッド UI 仮想化（`VirtualizingWrapPanel`）

| 方式名 | 適用対象 | 実装内容（As-Is） |
| :--- | :--- | :--- |
| **固定サイズ $O(1)$ 可視範囲算出** | `VirtualizingWrapPanel`（`VirtualizingPanel` 継承・`IScrollInfo` 実装） | 均一なカード占有サイズ（`ItemWidth` × `ItemHeight`）から列数 $C = \max(1, \lfloor W / w \rfloor)$、総行数 $R = \lceil N / C \rceil$、上下 1 行バッファ付き可視範囲 $[i_{\text{start}}, i_{\text{end}}]$、および行単位中央揃え X 座標を $O(1)$ で算出する |
| **コンテナリサイクルと状態整合** | `LibraryView.xaml`（`AlbumGridListBox`） / `BindingProxy` | `ListBox` に `IsVirtualizing="True"`, `VirtualizationMode="Recycling"`, `ScrollUnit="Pixel"`, `CanContentScroll="True"` を設定し、画面外コンテナを `IRecyclingItemContainerGenerator.Recycle` で再利用する。リサイクル時は `AlbumArtLoader` のパス一致ガード・`AlbumItemViewModel.IsTracksExpanded` 同期により旧カード残像を防止し、カード内から親 `LibraryViewModel` への寸法・コマンド参照は `Freezable` ベースの `BindingProxy`（`StaticResource`）経由とすることでビジュアルツリー着脱に伴う祖先バインディング未解決を防ぐ |
| **境界・リサイズ保護** | `VirtualizingWrapPanel` | アイテム 0 件・幅 0 / `Infinity` 時は安全に空レイアウトを返し、ウィンドウリサイズおよび `OnItemsChanged(Reset)` 時は `VerticalOffset` を有効範囲へクランプする |
| **右側再生リスト UI 仮想化と行モデル連番** | `MainWindow.xaml`（`PlaybackListBox`） / `TrackItemViewModel` | `<ScrollViewer>`＋`<ItemsControl AlternationCount="999">` を廃止し、UI 仮想化 4 属性（`IsVirtualizing="True"`, `VirtualizationMode="Recycling"`, `ScrollUnit="Pixel"`, `CanContentScroll="True"`）付き `ListBox` へ移行する。連番・ゼブラ背景は `AlternationIndex` 非依存の `TrackItemViewModel.PlaybackListNumber` / `IsPlaybackListOddRow` へバインドし、差分更新・コンテナリサイクル時のズレを防止する |

### 2.2 タブ View 遅延生成とインスタンス保持（`CachedViewHost`）

| 方式名 | 適用対象 | 実装内容（As-Is） |
| :--- | :--- | :--- |
| **Lazy 生成＋`Collapsed` 保持** | `CachedViewHost` / `CachedViewEntry` / `MainWindow.xaml` | 初回表示時のみ対象 `ViewType` の View を生成してキャッシュ登録し、他タブ遷移時は破棄せず `Visibility="Collapsed"` へ切り替える（再訪時は 0ms 級表示・スクロール位置保持） |
| **共有キャッシュキー統合** | `Playlists` / `PlaylistTracks` | 2 ペイン統合ビュー（`PlaylistSelectorView`）は `CacheKey="Playlists"` で単一インスタンスを共有し、二重バインディングとスクロール競合を防止する。`Favorites` は独立した `FavoritesView` としてキャッシュする |
| **終了時解放** | `MainWindow`（`Closed` / `Unloaded`） | `CachedViewHost.ClearCache()` で保持 View 参照を解放しメモリリークを防止する |

### 2.3 カードテンプレート・`MarqueeTextBlock`・背景・スペクトラム軽量化

| 方式名 | 適用対象 | 実装内容（As-Is） |
| :--- | :--- | :--- |
| **収録曲トレイ遅延生成** | `LibraryView.xaml` | 未展開アルバムカードでは収録曲 `ItemsControl` のテンプレートを `{x:Null}` とし、`IsExpanded="True"` 時のみ対象 1 カード分の収録曲リストを生成する |
| **`DropShadowEffect` 排除と静的背面例外** | `LibraryView.xaml` ほか主要一覧 | 再生オーバーレイや浮遊トレイから `DropShadowEffect` を撤去し、非ホバー時は `Visibility="Collapsed"`、発光表現は半透明 `Path` / `Border` の GPU 描画へ置換する。なお、アルバム一覧グリッド・リストのアート背面影に限り、角丸クリップ層や子要素（画像・ホバーオーバーレイ）から分離した空の背面兄弟 `Border`（`IsHitTestVisible="False"`）へ `po:Freeze="True"` 済みの静的リソース（`AlbumGridArtDropShadowEffect` / `AlbumListArtDropShadowEffect`）を限定適用し、実機スクロール性能に課題が確認された場合は擬似シャドウ等へ再検討する |
| **事前ブラー＋`BitmapCache`** | `TabBackgroundImageLoader` / `MainWindow.xaml` | リアルタイム `BlurEffect` を撤去し、バックグラウンドで縮小解像度（長辺 `360px`）へ事前ブラーを適用・`Freeze()` キャッシュした単一画像を `CacheMode="BitmapCache"` レイヤーへ表示する |
| **`MarqueeTextBlock` 遅延生成** | `MarqueeTextBlock` | 初期状態は `_container`（`Grid`）と `_staticTextBlock` の 2 要素のみ生成し、ホバーかつテキスト溢れ確定時にのみ `EnsureScrollVisuals()` でスクロール用 `Canvas`・`TextBlock`×2・`TranslateTransform` を遅延生成する |
| **GPU 合成描画・静的 `EventArgs`** | `SpectrumCanvasControl` / `GoniometerControl` / `SpectrumBarItem` | `SpectrumCanvasControl` は `OnRender(DrawingContext)` と事前フリーズ済み `Pen`/`Brush` および `WriteableBitmap` 行シフトで描画し、バー伸縮は `ScaleTransform.ScaleY`（Measure/Arrange 0 回）を採用する。`SpectrumBarItem` は `PropertyChangedEventArgs` を静的キャッシュしてゼロアロケーション化する |

---

## 3. チューニング定数・計測観点

| 定数 / 指標 | 目標値 / 既定値 | 確認・計測方法 |
| :--- | :--- | :--- |
| `VirtualizingWrapPanel.ItemWidth` / `ItemHeight` | `170.0px` / `180.0px`（動的サイズ設定に追従） | `VirtualizingWrapPanelTests` |
| `VirtualizingWrapPanel` プリフェッチバッファ | 上下各 `1` 行 | `VirtualizingWrapPanelTests` |
| ホイール 1 ノッチ移動量 | `48.0px` | `VirtualizingWrapPanelTests` |
| `SpectrumBarItem.MaxBarHeight` / `MinVisibleHeight` | `80.0px` / `3.0px` | `SpectrumBarItemTests` |
| `SpectrumBarItem` 差分通知閾値 | `0.5`（`0.0` リセット時は閾値無視で即時通知） | `SpectrumBarItemTests` |
| 500 アルバム初期表示時の生成コンテナ数 | 画面可視領域＋上下バッファ分のみ（約 25〜35 件） | `VirtualizingWrapPanelTests` / 実機計測 |
| タブ再訪時の UI ブロック時間 | `16.6ms`〜`33.3ms` 以内（View 再生成 `0` 回） | `CachedViewHostTests` / 実機計測 |
| `SpectrumBarItem` 更新時 `EventArgs` 割当 | `0 bytes`（`ReferenceEquals` 同一インスタンス） | `SpectrumBarItemTests` |
