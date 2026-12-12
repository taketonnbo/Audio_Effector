# [路線B] WPF UI 仮想化・レンダリング軽量化 詳細設計書

## 1. 概要

### 1.1 対象ボトルネックと解決目的
本設計書は、Audio Effector（WPF / .NET 8）における 3 大ボトルネックのうち、特に **「左側タブ切り替え時の UI フリーズ」** および **「アルバム一覧・スペクトラム描画時の CPU / レイアウト / GC 負荷増大」** を根本解消するための **路線 B（Epic #495）** の詳細設計を定義する。

解決対象の主要ボトルネックは以下の 4 点である：
1. **アルバム一覧グリッドビューの非仮想化（#504）**: `LibraryView.xaml` の既定表示であるグリッドビューが `ScrollViewer` + `ItemsControl` + 標準 `WrapPanel` で構成されており、画面外を含む全アルバム $N$ 件のビジュアルツリーが一斉生成されている。
2. **タブ切り替え時の主要 View 毎回破棄・再生成（#505）**: `MainWindow.xaml` の左側メイン領域が単一 `ContentControl` の `ContentTemplate` 差し替え方式であるため、別タブから「アルバム一覧」等へ戻るたびに `InitializeComponent()`・ビジュアルツリー構築・レイアウト計算がゼロから実行され、UI スレッドがブロックされる。
3. **アルバムカード `DataTemplate` と `MarqueeTextBlock` の過剰なビジュアルツリー・ソフトウェアレンダリング（#506）**:
   - 未展開カードの `Expander.Content` 内にある収録曲 `ItemsControl` が折りたたみ時にも全トラック分のビジュアルツリーを事前生成している。
   - 再生オーバーレイおよび `SocketTray` に配置された `DropShadowEffect` が WPF ソフトウェアレンダリングを誘発している。
   - `MarqueeTextBlock` が通常時（非ホバー・非溢れ時）にもスクロール用 `Canvas` と 2 本の `TextBlock` を常時保持している。
4. **スペクトラムバー 64 本の毎秒 30 回 `Height` バインディングによる高頻度レイアウト再計算と GC 負荷（#507）**:
   - `MainWindow.xaml` のスペクトラムバーが `Height="{Binding Value}"` に直接バインドされており、再生中は毎秒 30 回 × 64 本の Measure / Arrange が発火している。
   - `SpectrumBarItem.OnPropertyChanged` が更新のたびに `new PropertyChangedEventArgs` をヒープ確保している。

### 1.2 対象スコープ（関連プロジェクト・レイヤー・クラス）
- **対象プロジェクト**: `AudioEffector`（Presentation 層）、`AudioEffector.Tests`（WPF / 単体テスト）
- **対象レイヤー**: Presentation 層（Domain / Application / Infrastructure 層への破壊的変更なし）
- **主要クラス・XAML**:
  - `AudioEffector/Presentation/Controls/VirtualizingWrapPanel.cs`（新規：#504）
  - `AudioEffector/Presentation/Controls/CachedViewHost.cs`（新規：#505）
  - `AudioEffector/Presentation/Views/LibraryView.xaml` / `LibraryView.xaml.cs`（改修：#504, #506）
  - `AudioEffector/Presentation/Views/MainWindow.xaml` / `MainWindow.xaml.cs`（改修：#505, #507）
  - `AudioEffector/Presentation/Controls/MarqueeTextBlock.cs`（改修：#506）
  - `AudioEffector/Presentation/ViewModels/SpectrumBarItem.cs`（改修：#507）
  - `AudioEffector/Presentation/AttachedProperties/AlbumArtLoader.cs`（リサイクル時の整合性確認：#504）

### 1.3 上位方針との対応関係
本設計は [00_共通パフォーマンス設計方針.md](00_共通パフォーマンス設計方針.md) の以下の原則を具体化する：
- **原則 2（データバインディング最適化）**: `SpectrumBarItem` の閾値抑止維持と `PropertyChangedEventArgs` 静的キャッシュ（#507）
- **原則 5（UI 仮想化の徹底・親 `ScrollViewer` 禁止）**: `ListBox` + 自前 `VirtualizingWrapPanel` + リサイクルモード導入（#504）
- **原則 6（非表示 UI の `Visibility="Collapsed"` 徹底）**: タブ切替時の非アクティブ View を `Collapsed` で保持し、未展開収録曲・非ホバーオーバーレイの描画・生成を抑止（#505, #506）
- **原則 6.2（高負荷エフェクト排除）**: `DropShadowEffect` を廃止し GPU 描画可能な多層 `Path` / `Border` 表現へ置換、スペクトラム描画を `ScaleTransform`（GPU 合成）へ移行（#506, #507）。あわせて `MainWindow.xaml`（`TabBackgroundLayer`）および `SettingsDialog.xaml`（プレビュー枠）のリアルタイム `BlurEffect` を撤去し、縮小オフスクリーン事前ブラー生成＋`Freeze()` キャッシュ済み単一 `Image` と `CacheMode="BitmapCache"` 構成へ統一（#579）
- **原則 9（遅延初期化）**: タブ View の初回表示時遅延生成、`MarqueeTextBlock` のスクロール要素遅延生成、収録曲トレイの展開時遅延生成（#505, #506）

---

## 2. 現状分析とボトルネック詳細

### 2.1 現状の処理フローと課題
```mermaid
flowchart TD
    NAV["左側サイドバーでタブ切替<br/>(CurrentViewType 変更)"] --> CC["MainWindow.xaml ContentControl<br/>DataTrigger で ContentTemplate 差し替え"]
    CC --> DISPOSE["旧 View インスタンスを毎回破棄"]
    CC --> CREATE["LibraryView を毎回新規生成<br/>(InitializeComponent)"]
    CREATE --> SV["GridScrollViewer + ItemsControl + WrapPanel<br/>(高さ Infinity → 仮想化完全無効)"]
    SV --> GEN["全アルバム N 件のカードを UI スレッドで一斉生成"]
    GEN --> CARD["各カード内で以下を一斉生成<br/>・MarqueeTextBlock × 2 (各6要素)<br/>・未展開 Expander.Content (全収録曲 ItemsControl)<br/>・DropShadowEffect × 2 (ソフトウェア描画)"]
    CARD --> FREEZE["UI スレッド長時間ブロック（タブ切替フリーズ）"]

    PLAY["再生中 30fps スペクトラム更新"] --> VM["SpectrumBarItem.Value 更新<br/>(毎回 new PropertyChangedEventArgs)"]
    VM --> LAYOUT["MainWindow Border.Height バインド更新<br/>(64本 × 30fps の Measure / Arrange 発火)"]
    LAYOUT --> CPU["CPU・GC 負荷増大（オーディオ再生へ悪影響）"]
```

### 2.2 発生箇所と定量的課題
| 対象領域 | 発生箇所 | 現状構成 | 呼び出し頻度 / 規模 | ボトルネック要因 |
| :--- | :--- | :--- | :--- | :--- |
| グリッド仮想化 | `LibraryView.xaml` (L814-830) | `ScrollViewer` > `ItemsControl` > `WrapPanel` | 起動時・タブ切替時・フィルタ変更時 / $O(N)$ | 全アルバム $N$ 件のビジュアルコンテナを一斉生成。500 アルバム時に数万要素が同時生成される |
| タブ切替 | `MainWindow.xaml` (L585-700) | `ContentControl` + 12 個の `DataTrigger` (`ContentTemplate`) | タブ切替のたび | 毎回ビジュアルツリー破棄＋再構築＋バインディング再評価・スクロール位置喪失 |
| カード `DataTemplate` | `LibraryView.xaml` (L87-89, L887-891, L946-1033) | 未展開 `ItemsControl` 常時生成 + `DropShadowEffect` × 2 | 全生成カード × 収録曲数 | 折りたたみ時も全収録曲の `Button` / `ContextMenu` / `MarqueeTextBlock` が生成され、ソフトウェア描画も発生 |
| マーキー表示 | `MarqueeTextBlock.cs` (L154-209) | コンストラクタで `Grid` + `TextBlock` × 3 + `Canvas` + `TranslateTransform` を常時生成 | カード 1 件につき 2 個 + 展開曲ごと | 非ホバー・非溢れ時にも 6 要素（内 3 つの `TextBlock`）を保持し、プロパティ変更ごとに 3 箇所へ反映 |
| スペクトラム描画 | `MainWindow.xaml` (L1815-1837)<br/>`SpectrumBarItem.cs` (L16-64) | `Border.Height="{Binding Value}"` + 毎回 `new PropertyChangedEventArgs` | 再生中 30fps × 64 本（最大 1,920 回/秒） | 毎フレームのレイアウト再計算（Measure / Arrange）および短命オブジェクトの大量確保 |

---

## 3. アーキテクチャと改善設計

### 3.1 クラス構成・依存関係
```mermaid
classDiagram
    class MainWindow {
        +CachedViewHost LeftViewHost
        +ItemsControl SpectrumBarsControl
    }
    class CachedViewHost {
        -Dictionary~ViewType, UIElement~ _viewCache
        +ViewType CurrentViewType
        +OnCurrentViewTypeChanged()
        +ClearCache()
    }
    class LibraryView {
        +ListBox AlbumGridListBox
        -GridListBox_PreviewMouseDown()
    }
    class VirtualizingWrapPanel {
        +double ItemWidth
        +double ItemHeight
        +bool CenterItems
        +MeasureOverride(Size availableSize) Size
        +ArrangeOverride(Size finalSize) Size
        +SetVerticalOffset(double offset)
        +LineUp() / LineDown() / MouseWheelUp() / MouseWheelDown()
    }
    class MarqueeTextBlock {
        -Grid _container
        -TextBlock _staticTextBlock
        -Canvas? _scrollCanvas
        -TextBlock? _scrollTextBlock1
        -TextBlock? _scrollTextBlock2
        -TranslateTransform? _transform
        -EnsureScrollVisuals()
    }
    class SpectrumBarItem {
        +double MaxBarHeight$
        +double MinVisibleHeight$
        +double Value
        +double ScaleY
        +double PeakValue
        -PropertyChangedEventArgs ValueChangedArgs$
        -PropertyChangedEventArgs ScaleYChangedArgs$
        -PropertyChangedEventArgs PeakValueChangedArgs$
    }
    MainWindow --> CachedViewHost : タブView遅延生成・Collapsed保持
    CachedViewHost --> LibraryView : Albums表示時に初回生成・再利用
    LibraryView --> VirtualizingWrapPanel : ListBox.ItemsPanel
    LibraryView --> MarqueeTextBlock : タイトル/アーティスト表示
    MainWindow --> SpectrumBarItem : ScaleTransform.ScaleY バインド
```

### 3.2 主要コンポーネントの責務とインターフェース設計

#### 3.2.1 グリッドビュー UI 仮想化方式の選定と `VirtualizingWrapPanel`（#504）

**方式比較と選定結果**:
| 評価軸 | 案 A: 自前 `VirtualizingWrapPanel`（採用） | 案 B: 外部 OSS NuGet 導入 | 案 C: ViewModel 行グループ化 + `VirtualizingStackPanel` |
| :--- | :--- | :--- | :--- |
| 外部依存・ライセンス | 増加なし（追加ライセンス不要） | 外部パッケージ依存・`THIRD-PARTY-NOTICES.md` 保守が必要 | 増加なし |
| 中央揃え・浮遊トレイ対応 | `ArrangeOverride` で行単位中央揃えと `Panel.ZIndex="100"` を完全制御可能 | ライブラリ制約により中央揃えや `ClipToBounds="False"` の挙動制御が困難 | 行コンテナを跨ぐ `Panel.ZIndex` 制御が複雑化 |
| MVVM 境界 | Presentation 層内で完結（ViewModel 変更不要） | Presentation 層内で完結 | ViewModel がビューポート幅に依存し責務違反 |
| テスト容易性 | 列数・可視範囲・オフセット・リサイクルを単体検証可能 | 内部ロジックの検証がブラックボックス化 | 行再構築のテストが煩雑 |

**結論**: **案 A（自前 `VirtualizingWrapPanel`：`AudioEffector/Presentation/Controls/VirtualizingWrapPanel.cs`）** を採用する。

**設計詳細**:
- **継承・実装**: `VirtualizingPanel` 継承、`IScrollInfo` 実装。
- **カードサイズ固定特性の活用**:
  - アルバムカードは `AlbumGridExpanderStyle`（`Width="160"`, `Margin="5"`）と `AlbumCardGrid`（`Height="170"`）で構成され、展開時の収録曲トレイ（`SocketTray`）は `Height="0"` の `Canvas` に浮遊オーバーレイされるため、**全アイテムのレイアウト占有サイズは均一（`ItemWidth = 170.0`, `ItemHeight = 180.0`）** である。
  - これにより、列数・総行数・可視インデックス範囲 $[i_{\text{start}}, i_{\text{end}}]$・スクロール全体高さが $O(1)$ で確定できる。
- **XAML 適用ルール（`LibraryView.xaml`）**:
  - 外側 `ScrollViewer` + `ItemsControl` + `WrapPanel` を、自前スクロールポートを持つ `ListBox`（`x:Name="AlbumGridListBox"`）へ置換する。
  - 共通パフォーマンス設計方針 6.3 に準拠し、以下を明示設定する：
    - `ScrollViewer.CanContentScroll="True"`
    - `ScrollViewer.HorizontalScrollBarVisibility="Disabled"`
    - `ScrollViewer.VerticalScrollBarVisibility="Auto"`
    - `VirtualizingPanel.IsVirtualizing="True"`
    - `VirtualizingPanel.VirtualizationMode="Recycling"`
    - `VirtualizingPanel.ScrollUnit="Pixel"`
  - `ListBox.ItemContainerStyle` で `ListBoxItem` の標準選択ハイライト・フォーカス枠を排除（`<ContentPresenter/>` テンプレート）しつつ、展開時の `Panel.ZIndex="100"` トリガーを `ListBoxItem` スタイルへ移植する。
- **コンテナリサイクル時の状態整合性**:
  - **`AlbumArtLoader`**: `OnSourcePathChanged` 完了時の `if (GetSourcePath(image) == path)` チェックにより非同期レースを防止する。さらに、リサイクルで `Tracks` が空のアルバムまたは `null` パスに切り替わった場合は即座に `GetDefaultImage()` へリセットされることを確認する。
  - **`Expander` 展開状態・アニメーション**: コンテナリサイクル時に `DataContext` が別アルバムへ差し替わった際、`AlbumItemViewModel.IsTracksExpanded` のバインディングが新アルバムの値へ正しく追従し、前アルバムの閉じアニメーション残像や `SocketTray` の `Opacity` / `TranslateTransform.Y` が残留しないよう、非展開時は確実に非表示・初期位置へ収束させる。
  - **外側クリック閉鎖**: 既存の `GridScrollViewer_PreviewMouseDown` は `AlbumGridListBox` の `PreviewMouseDown`（`AlbumGridListBox_PreviewMouseDown`）へ引き継ぎ、`SocketTray` および `AlbumTracksToggleButton` 外側クリック時の `vm.CloseExpandedAlbum()` を維持する。

#### 3.2.2 タブ切替時の View インスタンス保持設計（`CachedViewHost`：#505）

**設計方針（遅延生成＋`Visibility="Collapsed"` キャッシュ）**:
- 起動時に全 12 View を一斉生成すると起動時間が悪化するため、**初回表示時にのみ View インスタンスを生成してキャッシュし、非アクティブ時は破棄せず `Visibility="Collapsed"` に切り替える** `CachedViewHost`（`AudioEffector/Presentation/Controls/CachedViewHost.cs`）を導入する。
- **インターフェース**:
  - `CachedViewHost` は `Grid` 継承（または `ContentControl` ラッパー）とし、依存関係プロパティ `CurrentViewType`（`ViewType` 型）および `ViewFactory` / XAML 定義の `DataTemplate` マッピングを受け取る。
  - 各 `ViewType` と View / DataContext の対応：
    - `AllSongs` → `AllSongsView` (`MainViewModel.AllSongs`)
    - `Albums` → `LibraryView` (`MainViewModel.Library`)
    - `AlbumDetail` → `AlbumDetailView` (`MainViewModel.AlbumDetail`)
    - `Artists` → `ArtistsView` (`MainViewModel.Artists`)
    - `Folders` → `FolderView` (`MainViewModel.Folder`)
    - `Favorites` → `FavoritesView` (`MainViewModel.Favorites`) ※お気に入り専用 View として独立構成
    - `Playlists` / `PlaylistTracks` → `PlaylistSelectorView` (`MainViewModel.Playlist`) ※2 ペイン統合ビュー（#736）のため `CacheKey="Playlists"` で同一キャッシュインスタンスを共有し、二重バインディング・スクロール競合を防止する
    - `Recent` → `RecentView` (`MainViewModel.Recent`)
    - `ListeningStats` → `LibraryStatsView` (`MainViewModel.LibraryStats`)
    - `Equalizer` → `EqualizerView` (`MainViewModel.Equalizer`)
    - `DeviceSync` → `DeviceSyncView` (`MainViewModel.DeviceBrowser`)
- **非表示時の抑止とライフサイクル**:
  - 切替時、旧アクティブ View は `Visibility = Visibility.Collapsed` に設定（WPF のレイアウト・描画・ヒットテストを完全抑止しつつ、スクロール位置・展開状態・生成済み仮想化コンテナを保持）。
  - 新アクティブ View はキャッシュに存在すれば `Visibility = Visibility.Visible` へ切替（0ms 級の即時切替）、未生成であれば初回のみ生成して `Children.Add` し `Visibility = Visibility.Visible` とする。
  - `MainWindow` クローズ時（`Unloaded` / `Closed`）に `ClearCache()` を呼び出し、保持している View 参照を解放してメモリリークを防止する。
- **XAML 検証互換性**:
  - `tools/check_equivalence.py` がバインディングパスを静的に検証できるよう、View への `DataContext` 設定は XAML または明示的なバインディング定義と整合させる。

#### 3.2.3 アルバムカード `DataTemplate` および `MarqueeTextBlock` 軽量化設計（#506）

1. **未展開収録曲 `ItemsControl` の展開時遅延生成（`LibraryView.xaml`）**:
   - 現状の `<Expander>` 内に直書きされた `<ItemsControl ItemsSource="{Binding Tracks}">` は、`IsExpanded="False"` でもカード生成時に全トラック分のビジュアルツリーを生成する。
   - 改善後：収録曲 `ItemsControl` を `DataTemplate` リソース（例: `AlbumSocketTracksTemplate`）へ切り出し、`Expander` の `ContentTemplate`（または内部 `ContentControl` の `ContentTemplate`）を **`IsExpanded="True"` のときのみ適用**、折りたたみ時は `{x:Null}` に設定する。
   - これにより、未展開カードにおける収録曲要素の生成数を **0 件** とし、展開操作時のみ当該 1 カード分の収録曲リストを生成する。
2. **`DropShadowEffect` の排除と GPU フレンドリー表現への置換（`LibraryView.xaml`）**:
   - **再生オーバーレイ（L862-894）**:
     - 非ホバー時は `Opacity="0"` ではなく `Visibility="Collapsed"` を基本とし（ホバー時のみ `Visibility="Visible"`）、非ホバーカードの描画コストを削減する。
     - `<DropShadowEffect>` を削除し、背面に半透明・太めストロークのグロー用 `Path`（例: `Stroke="{DynamicResource AlwaysNeonCyanBrush}"`, `StrokeThickness="6"`, `Opacity="0.28"`）を重ねる GPU 描画構成でネオンシアン発光を再現する。
   - **`SocketTray`（L87-89）**:
     - `<DropShadowEffect>` を削除し、外側グローを表現する半透明 `Border`（または `BorderBrush` / `Background` のコントラスト調整）によりダーク/ライト両テーマで浮遊感と視認性を維持する。
3. **`MarqueeTextBlock` の内部ビジュアルツリー遅延生成（`MarqueeTextBlock.cs`）**:
   - コンストラクタでは `_container`（`Grid`）と `_staticTextBlock`（`TextBlock`）のみ生成し、`_scrollCanvas`・`_scrollTextBlock1`・`_scrollTextBlock2`・`_transform` は `null` のまま保持する（通常時の内部要素数を 6 → 2、テキスト要素を 3 → 1 へ削減）。
   - `StartMarqueeAnimation()` 実行時（ホバー＋待機時間経過＋テキスト溢れ確定時）に初めて `EnsureScrollVisuals()` を呼び出してスクロール要素を生成・スタイル同期・`_container.Children` へ追加する。
   - `OnTextPropertyChanged` や `UpdateTextBlockStyle()` では、`_scrollTextBlock1` / `_scrollTextBlock2` が生成済み（非 `null`）の場合のみ更新する。
   - 公開 API（`Text`, `ScrollSpeed`, `HoverDelay`, `EndDelay`, `IsHovered`, `IsScrolling`, `IsOverflowing()`, `MeasureTextWidth()`）および外部仕様（[テキストループ表示機能.md](../../基本設計/機能仕様/テキストループ表示機能.md)）は完全維持する。

#### 3.2.4 スペクトラムバー描画の `ScaleTransform` 化設計（#507）

1. **`MainWindow.xaml`（L1815-1837）の `RenderTransform` 移行**:
   - 各バー `Border` の `Height` を固定最大値 `Height="80"`（`MinHeight` / `MaxHeight` 削除）とし、`RenderTransformOrigin="0.5,1"`（下端中央基準で上下伸縮）を設定する。
   - `<Border.RenderTransform>` に `<ScaleTransform ScaleY="{Binding ScaleY}"/>` をバインドする。
   - `Opacity` は `ScaleY`（または既存 `Value`）の `ZeroToTransparent` コンバータを維持し、無音時（`ScaleY == 0`）は完全透明とする。
   - これにより、再生中 30fps × 64 本のバー更新において Measure / Arrange（レイアウトパス）を **0 回** にし、GPU コンポジットのみで描画する。
   - **視覚トレードオフ**: `CornerRadius="3"` の `Border` に `ScaleY` を適用するとバーが低い際に上端の角丸が垂直方向に圧縮されるが、バー幅 `6px`・`RenderOptions.EdgeMode="Aliased"` のスリムバーであるため視覚的差異は極めて微小である。実機／レンダリング確認時に下限視認性（`MinVisibleHeight = 3.0px` 相当）を検証する。
2. **`SpectrumBarItem.cs` の正規化プロパティ追加とゼロアロケーション通知**:
   - 定数: `public const double MaxBarHeight = 80.0;`, `public const double MinVisibleHeight = 3.0;`
   - 正規化計算（`CalculateScaleY(double value)`）:
     - `value <= 0.0` または `double.IsNaN(value)` → `0.0`
     - `value > 0.0` → `Math.Clamp(Math.Max(value, MinVisibleHeight) / MaxBarHeight, 0.0, 1.0)`
   - プロパティ `ScaleY`: `Value` 更新時（既存閾値 `Math.Abs(_value - value) > 0.5` を満たした時、または `0.0` へのリセット時）に同期計算し、値変化時に通知する。
   - `PropertyChangedEventArgs` の静的キャッシュ：
     ```csharp
     private static readonly PropertyChangedEventArgs ValueChangedArgs = new(nameof(Value));
     private static readonly PropertyChangedEventArgs ScaleYChangedArgs = new(nameof(ScaleY));
     private static readonly PropertyChangedEventArgs PeakValueChangedArgs = new(nameof(PeakValue));
     ```
     既知プロパティはキャッシュ済みインスタンスで `PropertyChanged?.Invoke(this, args)` を直接呼び出し、30fps × 64 本更新時のヒープ確保をゼロにする。

### 3.3 改善後の処理フロー・スレッドモデル
```mermaid
flowchart TD
    NAV["左側サイドバーでタブ切替<br/>(CurrentViewType 変更)"] --> HOST["CachedViewHost"]
    HOST --> HIDE["旧 View を Visibility=Collapsed 化<br/>(レイアウト・描画抑止 / 状態保持)"]
    HOST --> CHECK{"対象 View が<br/>キャッシュ済みか?"}
    CHECK -- Yes --> SHOW["キャッシュ済み View を Visibility=Visible 化<br/>(再生成ゼロ・即時表示)"]
    CHECK -- No --> LAZY["初回のみ対象 View を生成しキャッシュ登録"]
    LAZY --> VWP["LibraryView: ListBox + VirtualizingWrapPanel<br/>(可視領域 ± バッファ行のカードのみ生成・リサイクル)"]
    VWP --> LIGHT["軽量カード生成<br/>・MarqueeTextBlock は静的 TextBlock のみ<br/>・未展開収録曲は生成 0 件<br/>・DropShadowEffect なし (GPU描画)"]

    PLAY["再生中 30fps スペクトラム更新"] --> BAR["SpectrumBarItem.Value / ScaleY 更新<br/>(静的キャッシュ EventArgs・ゼロアロケーション)"]
    BAR --> GPU["MainWindow ScaleTransform.ScaleY 更新<br/>(Measure/Arrange 0回・GPU合成のみ)"]
```

---

## 4. アルゴリズム・データ構造・チューニング定数

### 4.1 `VirtualizingWrapPanel` のレイアウト・可視範囲計算アルゴリズム
ビューポート幅 $W$、ビューポート高さ $H$、垂直スクロールオフセット $y$、総アイテム数 $N$、固定アイテムサイズ $(w, h)$ に対し：

1. **1 行あたり列数 $C$**:
   $$C = \max\left(1,\ \left\lfloor \frac{W}{w} \right\rfloor\right)$$
2. **総行数 $R$ および全体コンテンツ高さ $H_{\text{extent}}$**:
   $$R = \left\lceil \frac{N}{C} \right\rceil, \quad H_{\text{extent}} = R \cdot h$$
3. **可視行範囲（上下に 1 行のプリフェッチバッファ付与）**:
   $$r_{\text{first}} = \max\left(0,\ \left\lfloor \frac{y}{h} \right\rfloor - 1\right), \quad r_{\text{last}} = \min\left(R - 1,\ \left\lfloor \frac{y + H}{h} \right\rfloor + 1\right)$$
4. **実現（Realize）するアイテムインデックス範囲**:
   $$i_{\text{start}} = r_{\text{first}} \cdot C, \quad i_{\text{end}} = \min\left(N - 1,\ (r_{\text{last}} + 1) \cdot C - 1\right)$$
5. **中央揃え X 座標（行インデックス $r$、列インデックス $c$ のアイテム）**:
   - 当該行の水平余白を均等配分する（全行で列位置を揃えるため、基準幅は $C_{\text{eff}} = \min(C, N)$ を用いた行幅 $C_{\text{eff}} \cdot w$ とする）：
   $$x_{\text{margin}} = \max\left(0,\ \frac{W - C_{\text{eff}} \cdot w}{2}\right), \quad x = x_{\text{margin}} + c \cdot w, \quad y_{\text{pos}} = r \cdot h - y$$
6. **コンテナリサイクル手順**:
   - `MeasureOverride` 内で `ItemContainerGenerator` を使い、範囲 $[i_{\text{start}}, i_{\text{end}}]$ のコンテナを生成・再利用して `Measure(new Size(w, h))` を実行。
   - 範囲外の既存子コンテナは `IRecyclingItemContainerGenerator.Recycle(position, 1)` + `RemoveInternalChildRange` でリサイクルプールへ返却する。

### 4.2 チューニング定数・閾値一覧
| コンポーネント | 定数・プロパティ名 | 既定値 | 役割・調整時の影響 |
| :--- | :--- | :--- | :--- |
| `VirtualizingWrapPanel` | `ItemWidth` | `170.0` (px) | アルバムカード 1 件の水平占有幅（本体 `160` + 左右 `Margin 5×2`） |
| `VirtualizingWrapPanel` | `ItemHeight` | `180.0` (px) | アルバムカード 1 件の垂直占有高さ（本体 `170` + 上下 `Margin 5×2`） |
| `VirtualizingWrapPanel` | `CacheRows`（バッファ行数） | `1` 行（上下各 1 行） | 高速スクロール時の白抜け防止バッファ。増やすほどメモリ増、減らすとスクロール端の描画遅延リスク |
| `VirtualizingWrapPanel` | `MouseWheelScrollDelta` | `48.0` (px/ノッチ) | ピクセル単位ホイールスクロールの 1 ノッチ移動量 |
| `SpectrumBarItem` | `MaxBarHeight` | `80.0` (px) | `ScaleY = 1.0` に対応するバー最大高（`MainWindow.xaml` の固定 `Height` と一致必須） |
| `SpectrumBarItem` | `MinVisibleHeight` | `3.0` (px) | `Value > 0` 時の最小表示高さ（`ScaleY = 0.0375`） |
| `SpectrumBarItem` | 差分通知閾値 (Epsilon) | `0.5` | 既存互換の微小変動通知抑止閾値（ただし `0.0` へのリセット時は確実に通知） |

### 4.3 エッジケース・異常系フォールバック
- **アイテム数 0 件 / 幅 0px（非表示時）**: `VirtualizingWrapPanel` は $N = 0$ または `availableSize.Width <= 0` / `double.IsInfinity(availableSize.Width)` 時に例外を出さず安全に `ExtentHeight = 0`・可視範囲空として処理する。
- **ウィンドウリサイズによる列数変化**: `MeasureOverride` で $W$ 変化を検知したらオフセットを `[0, Max(0, ExtentHeight - ViewportHeight)]` にクランプし、`ScrollOwner?.InvalidateScrollInfo()` を通知する。
- **フィルタリング・ソートによる `Albums` 全件差し替え**: `OnItemsChanged` オーバーライドで `Reset` 時に不要コンテナをクリーンアップし、`VerticalOffset` を範囲内へクランプする。
- **リサイクル時の非同期画像読み込み競合**: `AlbumArtLoader` の `GetSourcePath(image) == path` ガードおよび `null`/空文字列時の即座のプレースホルダ復元により、別アルバム画像の一瞬混入を防止する。
- **`SpectrumBarItem` の `0.0` リセット漏れ防止**: 現在値が `0.3`（`<= 0.5`）の状態で `Value = 0.0`（停止リセット）された場合、既存 `Math.Abs(_value - value) > 0.5` だけでは `ScaleY` が `0` に戻らないエッジケースがあるため、`value <= 0.0 && _value > 0.0` の場合は閾値に関わらず `0.0` へ更新・通知する。

---

## 5. サブ Issue 別実装計画と検証観点

### 5.1 サブ Issue 構成と依存関係
| 順序 | Issue | 変更対象ファイル | 依存関係 | 並列実行可否 |
| :--- | :--- | :--- | :--- | :--- |
| 1 | **#503**（本設計書） | `設計/詳細設計/速度改善/02_WPF仮想化・レンダリング軽量化.md`, `index.md`, `toc.yml`, `spec_map.json` | 前提: #493 | — |
| 2 | **#504** グリッド UI 仮想化 | `VirtualizingWrapPanel.cs`（新規）, `LibraryView.xaml`, `LibraryView.xaml.cs`, `AlbumArtLoader.cs`（必要時）, `アルバム一覧UI仕様書.md` | 前提: #503 | #507 と並列可（#506 とは `LibraryView.xaml` 競合のため順次） |
| 3 | **#505** タブ切替 View 保持 | `CachedViewHost.cs`（新規）, `MainWindow.xaml`, `MainWindow.xaml.cs`, `全体レイアウト・ペイン構成UI仕様書.md`, `プレゼンテーション層詳細設計書.md` | 前提: #503（#507 と `MainWindow.xaml` 競合注意） | #504・#506 と並列可 |
| 4 | **#506** カード・Marquee 軽量化 | `LibraryView.xaml`, `MarqueeTextBlock.cs`, `アルバム一覧UI仕様書.md`, `テキストループ表示機能.md` | 前提: #503, #504 完了後推奨 | #504 完了後に順次実行 |
| 5 | **#507** スペクトラム `ScaleTransform` 化 | `MainWindow.xaml`, `SpectrumBarItem.cs`, `スペクトラムアナライザ.md`, `スペクトラムアナライザUI仕様書.md` | 前提: #503 | #504・#506 と並列可（#505 と `MainWindow.xaml` 競合注意） |

### 5.2 追加・更新すべき単体テスト観点
- **#504（`VirtualizingWrapPanelTests.cs` / `LibraryViewTests.cs`）**:
  - 大量アイテム（例: 500 件）をバインドし、有限ビューポート（例: 800×600）で Measure/Arrange した際に、実現されるビジュアルコンテナ数が全件（500）より大幅に少ないこと（仮想化有効）。
  - スクロールオフセット変更時に可視範囲が追従し、画面外コンテナがリサイクルされること。
  - ビューポート幅変更（リサイズ）時に列数・総高さ・中央揃え X 座標が正しく再計算されること。
  - 0 件・幅 0・フィルタ再読込（Reset）時に例外が発生しないこと。
- **#505（`CachedViewHostTests.cs`）**:
  - 初回表示時にのみ対象 `ViewType` の View が生成され、未訪問タブの View は生成されないこと（Lazy 生成）。
  - 別タブへ切替時に旧 View が破棄されず `Visibility.Collapsed` になり、再訪時に同一インスタンスが `Visibility.Visible` で再利用されること。
  - `Favorites` は独立した `FavoritesView` としてキャッシュされ、`Playlists` と `PlaylistTracks` は `CacheKey="Playlists"` により共有 `PlaylistSelectorView` を整合的に切り替えられること。
  - `ClearCache()` で保持インスタンスが解放されること。
- **#506（`MarqueeTextBlockTests.cs` / `LibraryViewTests.cs`）**:
  - `MarqueeTextBlock` の初期生成時にスクロール用 `Canvas` / 追加 `TextBlock` がビジュアルツリーに存在せず、静的 `TextBlock` のみであること。
  - ホバーかつテキスト溢れ時にのみスクロール用要素が遅延生成され、ホバー解除で静止表示へ戻ること。
  - アルバムカードの折りたたみ状態（`IsExpanded=False`）で収録曲 `ItemsControl` の子要素が生成されず、展開時（`IsExpanded=True`）に生成されること。
- **#507（`SpectrumBarItemTests.cs`）**:
  - `Value` から `ScaleY` への正規化変換（`0.0` → `0.0`、`1.0` → `3.0/80.0`、`40.0` → `0.5`、`80.0` → `1.0`、`120.0` → `1.0` クランプ、負値/`NaN` → `0.0`）。
  - 閾値（`0.5`）未満の微小変化では `PropertyChanged` が発火しないこと、および微小値から `0.0` リセット時は確実に通知されること。
  - 連続更新時に渡される `PropertyChangedEventArgs` が同一の静的キャッシュインスタンス（`ReferenceEquals` が `true`）であること。

### 5.3 性能計測シナリオ（Before / After 記録用）
- **計測条件**: アルバム 500 件（総楽曲 5,000 曲相当）、ウィンドウサイズ 1280×800、Release ビルド
- **計測項目**:
  1. アルバム一覧グリッド初期表示時のビジュアルコンテナ生成数（Before: 500 件 → After: 約 25〜35 件）
  2. 他タブ（設定／全曲一覧等）→ アルバム一覧タブ切替の最大 UI スレッドブロック時間（目標: 16.6ms〜33.3ms 以内）
  3. アルバムカード 1 件あたり初期ビジュアル要素数（未展開時）
  4. スペクトラム再生中 60 秒間の `SpectrumBarItem` 由来 `PropertyChangedEventArgs` 確保回数（Before: 約 115,200 回 → After: 0 回）およびスペクトラムバー領域の Layout パス回数（After: 0 回）

---

## 6. 関連ドキュメント・Issue
- 全体インデックス: [index.md](index.md)
- 共通設計方針: [00_共通パフォーマンス設計方針.md](00_共通パフォーマンス設計方針.md)
- 関連 UI・機能・詳細仕様書:
  - [アルバム一覧UI仕様書.md](../../基本設計/画面設計/アルバム一覧/アルバム一覧UI仕様書.md)
  - [全体レイアウト・ペイン構成UI仕様書.md](../../基本設計/画面設計/全体レイアウト・ペイン構成/全体レイアウト・ペイン構成UI仕様書.md)
  - [スペクトラムアナライザ.md](../機能別/スペクトラムアナライザ.md)
  - [スペクトラムアナライザUI仕様書.md](../../基本設計/画面設計/スペクトラムアナライザ/スペクトラムアナライザUI仕様書.md)
  - [テキストループ表示機能.md](../../基本設計/機能仕様/テキストループ表示機能.md)
  - [プレゼンテーション層詳細設計書.md](../アーキテクチャ/プレゼンテーション層詳細設計書.md)
- 関連 Epic / Issue: #492, #493, #495, #503, #504, #505, #506, #507

- エンティティ UI 関心事分離同期（#811）: アルバム・トラック・プレイリストの UI 一時状態および表示整形を共有 `AlbumItemViewModel` / `TrackItemViewModel` / `PlaylistItemViewModel` へ分離しつつ、`BulkObservableCollection` 一括置換と `AlbumItemViewModel.ApplyTracksOnDeviceState` の一括状態反映・UI 仮想化 4 属性を維持。
