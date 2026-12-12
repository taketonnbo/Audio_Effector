# 全体レイアウト・ペイン構成 UI仕様書

## 1. 概要 (Overview)

ライブラリの画面切替、楽曲再生、右側の再生情報、再生キューを統合するメインウィンドウ。主要対象は Track、Album、UserPlaylist、Device。

## 2. 実装イメージ（モックアップ）

### 2.1 ASCIIモックアップ

```text
+--------------------------------------------------------------------------------------------------------------------+
| [Icon] Audio Effector                           Now Playing: Song Title - Artist                     [_] [口] [X]  | <- タイトルバー (36px)
+----+---------------------------------------------------------------------------------+-----------------------------+
|    | [Play/Pause] [Prev] [Next]  01:23 ======O============= 03:45   Vol: =====O===   |                             | <- 上部プレイヤー (60px)
|    +---------------------------------------------------------------------------------+-----------------------------+
| [=]| [検索: 楽曲・アルバム・アーティスト...                     ]                    | [右側情報パネル] (340px)    |
|    |                                                                                 | +-------------------------+ |
| [M]| +-----------------------------------------------------------------------------+ | |                         | |
|    | | #  | ★ | タイトル             | アーティスト      | アルバム            | 時間  | | |    [ アルバムアート ]    | |
| [A]| |----+---+----------------------+-------------------+---------------------+-------| | |                         | |
|    | | 1  | ★ | Track Title 01       | Artist Name       | Album Title         | 03:45 | | +-------------------------+ |
| [P]| |>2  | ☆ | Current Playing Song | Artist Name       | Album Title         | 04:12 | | Track: Current Playing    |
|    | | 3  | ☆ | Another Track        | Various Artists   | Compilation Vol.1   | 02:58 | | Artist: Artist Name       |
| [E]| | 4  | ★ | Favorite Melody      | Solo Pianist      | Piano Works         | 05:20 | | Album: Album Title (2024) |
|    | | 5  | ☆ | Acoustic Evening     | Guitar Duo        | Unplugged Sessions  | 03:33 | | [Lyrics / Tag Info]       |
| [D]| +-----------------------------------------------------------------------------+ | +-------------------------+ |
|    |                                                                                 | [<<] スライドキュー (360px) |
| [S]| 中央ワークスペース (ContentControl: 12画面切替)                                 | (オーバーレイ開閉)          |
+----+---------------------------------------------------------------------------------+-----------------------------+
| [▲] スペクトラムアナライザ (Toggle: 22px / 展開時: 140px) [ ▂▃▅▆▇█▇▆▅▃  ▂▃▅▆▇█▇▆▅▃ ]                               |
+--------------------------------------------------------------------------------------------------------------------+
  ^ 左サイドバー (50px)                                                      ^ 開閉ハンドル (< / >)
```

> **構想要素に関する注記**: モックアップ内のタイトルバー再生曲表示、上部プレイヤー内音量スライダー、右パネル内タグ表示は拡張構想（関連Issue: #121, #233）です。右パネル右上の歌詞表示ボタンおよび下部拡張領域（`Grid.Row="1"`）の歌詞表示パネル（`LyricsView`）は[歌詞表示UI仕様書](../歌詞表示/歌詞表示UI仕様書.md)（関連Issue: #401, #403）で定義します。`TitleBarView.xaml` 中央の `CommandCenterHost` にはグローバル検索・コマンドパレットトリガーボタン（`Ctrl+K`）を配置し、`MainWindow.xaml` ルート `Grid` 上へ `CommandPaletteOverlayView`（`Panel.ZIndex="100"`）を重ねて表示します（#681）。上部プレイヤー右端はミュートボタンのみ、右パネルは `1* : 1*` 分割のアルバム情報・Player Pod・収録曲リスト構成となります。

### 2.2 Figmaモックアップ
- [Figmaデザイン（準備中 / 別タスクにて作成予定）](#)

## 3. 画面配置とペインレイアウト

`Window` の初期サイズは `1000×650` DIP（`Topmost` は `MainViewModel.IsAlwaysOnTop` / `AppSettings.IsAlwaysOnTop` と連動）。ルートは独立 `UserControl` のカスタムタイトルバー `TitleBarView`（`Row 0`, `Auto`、高さ `36px`、`WindowChrome.CaptionHeight="36"`、左上部メニューバー〔ファイル・再生・表示・ウィンドウ・ツール〕＋最前面ピン表示／中央コマンドセンター／右拡張〔EQ 状態チップ＋クイックレイアウトトグル 4 種〕＆ウィンドウ操作の 3 ゾーン骨格）、クライアント領域（`Row 1`, `*`）、および IDE 風下部ステータスバー `StatusBarView`（`Row 2`, `Auto`、高さ `24px`、#683）の 3 行で構成する。左サイドバー（`SidebarControl`）は `SidebarDisplayMode`（`MainViewModel.SidebarMode` / `AppSettings.SidebarMode` 永続化・旧 `IsSidebarPinned` 後方互換対応）により、自動展開（`AutoExpand`、既定：幅 `50px`・ホバー展開時 `200px` オーバーレイ）、常時展開（`PinnedExpanded`：幅 `200px` 常時展開）、および常時閉（`PinnedCollapsed`：幅 `50px` 固定・ホバー展開無効・項目 `ToolTip` 有効）の 3 状態でクライアント左端に `Panel.ZIndex="10"` で配置する（#678 / #731）。本文ルート（`MainWorkspaceRootGrid`）の左余白は `IsSidebarPinned`（`PinnedExpanded` 時のみ `true`）に連動して `50px` / `200px` を切り替え（常時展開時に本文と重ならない）、上部プレイヤー `Auto`（通常 `60px` / 右パネル開時 `0px`）、中央 `*`、スペクトラム `Auto`（ハンドル `22px`＋展開時 `140px`）の 3 行で構成する。

中央は左ワークスペース `1*`（`MinWidth="200"`）、開閉ハンドル `Auto`、右パネル `1* / 0*` の3列（初期値は `IsRightPanelOpen = false` の閉状態、`IsAlbumViewMaximized = true` の最大化モード）。右端には幅 `360px` の再生キュー用ホスト（`Panel.ZIndex="30"`）が重なり、スライド移動距離 `380px` で開閉する。

## 4. デザイントークンの適用

| トークン名 | カラー見本 (Preview) | カラーコード (Dark / Light) | 用途 |
| :--- | :---: | :--- | :--- |
| `WindowBackgroundBrush` | <span style="background-color:#161920;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #161920</span> | `#161920` / `#F5F5F5` | 画面ベース背景・`TabBackgroundOverlay`（`Opacity="0.45"`）暗幕ベース |
| `PanelBackgroundBrush` | <span style="background-color:#1B2028;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #1B2028</span> | `#1B2028` / `#EAEAEA` | `WorkspaceBackgroundBase`（背景画像未設定時の既定背面ベース・不透明維持）、左サイドバー（`SidebarControl`、全表示モードで不透明維持、#842） |
| `SurfacePanelBrush` | <span style="background-color:#141820;color:#F0F4F8;padding:2px 8px;border-radius:3px;border:1px solid #343E4E;">■ #CC141820</span> | `#CC141820` / `#CCFFFFFF` | 上部コンパクトプレイヤーバーの半透明パネル背景（#754, #755） |
| `SurfaceCardBrush` | <span style="background-color:#181D26;color:#F0F4F8;padding:2px 8px;border-radius:3px;border:1px solid #343E4E;">■ #A6181D26</span> | `#A6181D26` / `#B8FFFFFF` | 各ビュー内コンテンツカードの半透明背景（1px 枠線 `SurfaceCardBorderBrush`: Dark `#24FFFFFF` / Light `#1F000000`） |
| `MetallicCardBackgroundBrush` | <span style="background-color:#202734;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ グラデーション</span> | `#BD2C3545`→`#D1161A22` / `#C7FFFFFF`→`#CCDFE3E8` | 右側 Player Pod カードの半透明メタリックグラデーション背景（#754, #755） |
| `NeonCyanBrush` | <span style="background-color:#00FFFF;color:#161920;padding:2px 8px;border-radius:3px;">■ #00FFFF</span> | `#00FFFF` / `#0078D7` | 操作アクセント |

**透過レイヤー構成（Z-Order / 背面→前面、#754, #755, #756）**:
1. `WorkspaceBackgroundBase`（`Row 1..2`, `ZIndex="0"`、`PanelBackgroundBrush` 不透明ベース）
2. `TabBackgroundLayer`（`Row 1..2`, `ZIndex="0"`、`CacheMode="BitmapCache"`、カスタム画像または再生中アルバムアート）
3. `TabBackgroundOverlay`（`MainContentPaneGrid` 内 `ZIndex="0"`、`WindowBackgroundBrush` × `Opacity="0.45"`）
4. 左右ワークスペース各ビューの透過サーフェス（`SurfaceCardBrush` / `SurfacePanelBrush` / `MetallicCardBackgroundBrush`）
5. 不透明維持の操作・浮遊層（左サイドバー `ZIndex="10"`（#842）・タイトルバー・ステータスバー・入力欄・ドロップダウン・トースト通知 `ZIndex="60"`・コマンドパレット `ZIndex="100"`）

上部プレイヤーの格納条件は `IsRightPanelOpen = True` で、右側パネル内の最大化/コンパクト表示モードには依存しない。

## 5. 構成要素と共通コントロール

| 領域 | 表示条件・構成 |
| :--- | :--- |
| パンくずリスト | 中央ワークスペース（`LeftPaneGrid`）の上端（`Row 0`）に高 `28px` の `BreadcrumbBarView` を配置する。現在の `CurrentViewType` および各子 ViewModel の階層状態（アルバム詳細・プレイリスト内楽曲・アーティスト選択・フォルダパス・機器転送パス・イコライザープリセット）に追従して現在地を表示し、親階層クリックによる戻り操作と末尾 `▾` ドロップダウンによる兄弟要素への直接切替を提供する。`表示` メニューの「パンくずリストを表示」（`MainViewModel.IsBreadcrumbVisible` / `ToggleBreadcrumbVisibilityCommand`、`AppSettings.IsBreadcrumbBarVisible` 永続化・既定 `true`）で ON/OFF 切替でき、非表示時は `Visibility="Collapsed"` とする（#680） |
| ワークスペース | `CurrentViewType`（初期値: `ViewType.Albums`）の12値を `CachedViewHost` で切り替える（初回表示時のみ遅延生成し、非アクティブ画面は破棄せず `Visibility="Collapsed"` で保持。`Favorites` と `PlaylistTracks` は同一 `PlaylistTracksView` インスタンスを共有し、独自背景を撤去した透過構成で共通タブ背景へ連動する、#666）。クライアント領域ルート `Grid`（`MainWorkspaceRootGrid`）の `Row 1`〜`Row 2` 背面ベース（`WorkspaceBackgroundBase`、`PanelBackgroundBrush`）および最背面（`Grid.Row="1" Grid.RowSpan="2"`, `Panel.ZIndex="0"`）に共通タブ背景レイヤー（`TabBackgroundLayer`、`IsHitTestVisible="False"`、`Stretch="UniformToFill"`、Issue #130 / #579 / #580 / #664）を配置し、`MainContentPaneGrid`（`Grid.Row="1"`, `Background="Transparent"`, `ClipToBounds="True"`）側にのみテーマ連動 `WindowBackgroundBrush` 半透明オーバーレイ（`TabBackgroundOverlay`, `Opacity="0.45"`, #754, #755）を適用する。左カラム（`LeftPaneGrid`）・右カラム（`RightPaneGrid`）・右側下部拡張領域（`RightExtensionAreaGrid`）・右側子ビュー通常モード・および下部スペクトラムドロワー（`Grid.Row="2"`）の背景を `Transparent` とすることで、左右ペインと下部スペクトラム領域まで単一背景画像をシームレスに連続表示しつつ、右側パネルおよびスペクトラム開閉時の縮尺変化を防止する（個別設定→親タブ設定〔`AlbumDetail`→`Albums`, `PlaylistTracks`→`Playlists`〕→全体共通設定の優先順で解決したカスタム画像または再生中アルバムアートを表示） |
| 上部プレイヤー | 通常高 `60px`。右パネルの開状態（`IsRightPanelOpen = True`）に連動して高 `0px` へ格納 |
| 右側情報パネル | `IsRightPanelOpen`（初期 `false`）で開閉、`IsAlbumViewMaximized`（初期 `true`）で最大化/コンパクトを切替。右上ボタンは拡大／縮小ボタン（`ToggleAlbumViewSizeModeCommand`）の 1 つに統一し（楽曲未再生時は拡張領域を開けないガード付き）、コンパクト時の下部拡張領域（`Grid.Row="1"`）上部に 3 タブバー（`歌詞` / `ダッシュボード` / `タグ`）を配置して現在再生中・選択中の楽曲および所属アルバムに紐づく `LyricsView`・`LrcGeneratorView`・`ListeningStatsView`（対象曲統計＋アルバム内 TOP 5）・`SmartTagsView`（対象曲タグ編集＋タグクラウド＆スマートミックス生成）を排他表示 |
| 読込中オーバーレイ | `IsMainLoadingOverlayVisible = True`（`IsLoading = True` かつ `CurrentViewType != ViewType.Folders`）でワークスペース上に半透明オーバーレイと `"LOADING..."` テキストを表示（フォルダタブ表示中はフォルダタブ内の専用プログレスインジケーターへ表示を委譲） |
| 下部スペクトラム | 高 `22px` の開閉バーと高 `0 / 140px` の64バンド描画領域（固定高 `80px` + `ScaleTransform.ScaleY` によるレイアウト非発生な GPU 描画、`ViewType.DeviceSync` 遷移時は自動で `IsSpectrumVisible = false` に格納） |
| 下部ステータスバー（フッター） | ルート `Grid` 最下行（`Row 2`、下部スペクトラムドロワーの下、ウィンドウ全幅）に高さ `24px` の `StatusBarView`（`DataContext="{Binding StatusBar}"`）を配置する。左領域に再生ステータス（`Playing` / `Paused` / `Stopped`）・ライブラリ規模サマリ（総曲数・総アルバム数、クリックで `ViewType.AllSongs` へ遷移）・EQ 状態＆適用プリセット名（クリックでバイパス切替、右クリックで `ViewType.Equalizer` へ遷移）、右領域に再生中音源フォーマット＆音質バッジ（`AudioQualityClassifier` 連携、`FLAC 96kHz / 24bit` / `DSD64` 等）・接続中デバイス（接続時のみ表示、クリックで `ViewType.DeviceSync` へ遷移）・MCP サーバー稼働状態（`MCP: ON` / `MCP: OFF`、クリックでテーマ準拠の専用ダイアログ `McpServerStatusDialog` を表示し、稼働ステータスバッジ・IPC パイプ名〔ワンクリックコピー＋トースト／インラインフィードバック〕・既定起動モード `McpDefaultLaunchMode`・データ保存先・最新状態更新＆ステータスバー同期を提供、#722）を配置する。`表示` メニューの「下部ステータスバーを表示」およびコマンドパレット（`MainViewModel.IsStatusBarVisible` / `ToggleStatusBarCommand`、`AppSettings.IsStatusBarVisible` 永続化・既定 `true`）で ON/OFF 切替でき、非表示時は `Visibility="Collapsed"` とする（#683） |
| コマンドパレットオーバーレイ | `CommandPaletteOverlayView`（ルート `Grid` `Row 0..2`, `Panel.ZIndex="100"`）。`TitleBarView` 中央トリガーまたは `Ctrl+K` / `Ctrl+Shift+P` で開閉（閉時は `Visibility="Collapsed"`）。通常検索・`>` コマンド・`#` タグの 3 モードを仮想化 `ListBox`（上位 50 件）で提示 |
| フォーカスモード解除フロートボタン | `ZenModeExitButton`（クライアント領域右上、`Panel.ZIndex="40"`、`IsZenMode == true` 時のみ表示・非表示時は `Collapsed`、右パネル開時は右上サイズ切替ボタンと重ならないよう左へオフセット）。クリック（`ExitZenModeCommand`）または `Esc` キーで開始前に退避した `WorkspaceLayoutSnapshot`（サイドバー固定・右パネル・最大化/拡張タブ・再生キュー・スペクトラム・パンくず表示・ステータスバー表示）へ完全復帰する。コマンドパレット・モーダルダイアログ・メニュー展開中や IME 変換中の `Esc` は優先保護して誤解除しない |
| トースト通知オーバーレイ | `ToastOverlayHost` / `ToastOverlayItemsControl`（クライアント領域右下、`Panel.ZIndex="60"`、`MainViewModel.ToastNotifications` バインド、最大同時表示 3 件）。通知 0 件時は `IsHitTestVisible="False"` かつ `Visibility="Collapsed"`、表示中も背景 `null` かつ個別カード内テキスト／アイコン非ヒットテスト・閉じるボタン（`DismissToastCommand`）のみ操作可能とし、メインウィンドウの再生・一覧操作を阻害しない。再生キュースライドパネル開閉（`IsPlayQueuePanelOpen`）および下部スペクトラムドロワー開閉（`PlayerControl.IsSpectrumVisible`）に連動して右／下余白を自動調整し、他ペインとの重なりを回避する（#712） |

## 6. アニメーションとインタラクション

- 左サイドバーの項目選択で中央ワークスペースを即時切り替え。各子 ViewModel（`PlayerControl`, `Library`, `AllSongs`, `Favorites`, `Artists`, `Playlist`）は共有 `AudioApplicationService`（非 DI フォールバック時は `AudioApplicationServiceFactory.CreateForAudioService` で生成）を通じて再生・キュー追加コマンドを実行し、`MainViewModel` 経由の `EnqueueRequested` ハンドラも `AudioApplicationService.EnqueueTracks` へ一本化されている（#891）。
- `ウィンドウ` メニューおよびコマンドパレット（`>` コマンドモード）から、フォーカスモード（Zen Mode: `ToggleZenModeCommand`）の切替およびレイアウトプリセット（`ApplyLayoutPresetCommand`: 鑑賞モード `Listening`〔左サイドバー格納・右パネル最大化開・スペクトラム開・再生キュー閉〕／歌詞・タグ編集モード `Editing`〔左サイドバー固定・右パネルコンパクト＋拡張タブ開・スペクトラム閉・再生キュー閉〕／初期状態にリセット `Default`）を一括適用できる。
- 右側パネル開閉ハンドルは `600ms`、スペクトラムアナライザは開 `300ms`・閉 `250ms` でサイズをアニメーション変更する。
- `SystemAppSettings.StartMinimized = true` の場合は起動時に最小化状態（`UiSettings.DisableMiniPlayerOnMinimize == false` 時はミニプレイヤー、`true` 時はタスクバー最小化）で開始する。また、7種のキーボードショートカットおよびハードウェアメディアキーを `PreviewKeyDown` / `WM_APPCOMMAND`（`WindowShortcutHandler`）で処理し、USB/MTP デバイスの着脱通知を `WM_DEVICECHANGE`（ミニプレイヤーガードより前で判定、`MainViewModel.NotifyDeviceChange()` へ 300ms デバウンス集約）で受け取る。設定ダイアログ終了時の `SettingsUpdated` イベントで最新設定を反映する（データ保存先変更時は `DataDirectoryChanged` 経由でプレイリスト・お気に入り・再生履歴・左右リスニング統計・イコライザープリセットを即時再読込し、アルバム一覧アートサイズ変更時は `AlbumArtSizeChanged` 経由で `LibraryViewModel` のグリッド表示サイズを即時反映し、次アルバム自動移行設定変更時は `AutoPlayNextAlbumChanged` 経由およびダイアログ終了時の再同期で `MainViewModel` の再生終了挙動へ即時反映し、再生履歴・リスニング統計全リセット時は共有 `ListeningStatsApplicationService.StatsReset` 経由で最近再生した曲・右側ダッシュボード・左側リスニング統計の 3 画面を即座に空状態へ同期し、ログ出力設定変更時は `ILogConfigurationManager` で NLog 構成へ即時反映する）。
- メインウィンドウ最小化時は、`UiSettings.DisableMiniPlayerOnMinimize == false` の場合に `MiniPlayerWindow` を表示してメインウィンドウを非表示とし、`true` の場合は OS 標準のタスクバー最小化状態を維持する。データ転送中（`DeviceBrowser.IsTransferring`）の終了操作には共通カスタムダイアログ（`IDialogService` / `CommonMessageDialog`、破壊的操作確認として安全側「いいえ」既定）を表示し、終了を選択した場合は `DeviceBrowser.CancelTransfer()` により進行中の転送を安全にキャンセルして一時ファイル・不完全ファイルをクリーンアップしたうえで終了する。

## 7. パフォーマンス最適化要件

中央ワークスペースは `CachedViewHost`（`LeftViewHost`）により、初回訪問時のみ対象 View を遅延生成してキャッシュ保持し、非アクティブタブは `Visibility="Collapsed"` としてレイアウト・描画負荷を抑止する（ウィンドウ終了時に `ClearCache()` で解放。詳細: [02_WPF仮想化・レンダリング軽量化.md](../../../詳細設計/非機能設計/02_WPF仮想化・レンダリング軽量化.md)）。`TabBackgroundLayer` は背景種別が `Default` または有効画像が `null` のとき `Visibility="Collapsed"` として描画負荷をゼロに抑える。背景表示時はリアルタイム `BlurEffect` を使用せず、`TabBackgroundLayer` に `CacheMode="BitmapCache"` を設定した単一の `TabBackgroundImage` へ、`TabBackgroundImageLoader` がキャッシュ即時照会（I/O ゼロ）またはバックグラウンド非同期（`Task.Run`＋世代番号ガード）で生成した `Freeze()` 済み画像（ぼかし無効時は `BitmapCacheOption.OnLoad` + `DecodePixelWidth=960`、ぼかし有効時は長辺 `360px` 縮小オフスクリーン 3 パス Box Blur 事前適用済み、カスタム画像・アルバムアート両対応）を表示する（#579）。`IsLoading` のオーバーレイは `BoolToVis` で `Collapsed`。右列の開閉は幅の変更であり、列全体を `Collapsed` にする指定はない。キューパネル本体はコードビハインドで閉動作完了後に `Collapsed` となる。動的描画と大規模リストの個別条件は各仕様書に記載する。

共通要件は[共通パフォーマンス設計方針](../../../詳細設計/非機能設計/00_共通パフォーマンス設計方針.md)および[UI スレッド・非同期制御・コレクション更新最適化詳細設計書](../../../詳細設計/非機能設計/03_UIスレッド・非同期制御・コレクション更新最適化.md)に従う（`MainViewModel` から `DeviceBrowserViewModel` へは共有 `DataTransferApplicationService`、`RecentViewModel` へは共有 `ListeningStatsApplicationService`・`LibraryApplicationService` を明示注入し〔逆転送後のライブラリ配下判定は純粋ヘルパー `DevicePathHelper.IsPathWithinDirectory` を利用、#892〕、アルバム一覧参照は都度リスト複製せず `Albums` 直接参照で連携し、起動時は非表示 ViewModel の同期 I/O・同期集計・即時再構築を抑止して `CurrentViewType` 切替連動の `IsActiveView` および `PlaylistViewModel.EnsurePlaylistsLoadedAsync()` で遅延初期化する、#510, #837, #838）。多数の項目の標準指定は `IsVirtualizing=True / VirtualizationMode=Recycling / ScrollUnit=Pixel / CanContentScroll=True`。上記の個別構成と区別して適用範囲を判断する。

## 8. 関連Issue・仕様書

- [MainWindow.xaml](../../../../AudioEffector/Presentation/Views/MainWindow.xaml)
- [ユースケース](../../ユースケース/01_楽曲再生・再生制御.md)
- [主要オブジェクト一覧](../../主要オブジェクト/index.md)
- [デザイントークン](../../デザインシステム/01_デザイントークン仕様書.md)・[共通コントロール](../../デザインシステム/02_共通コントロールスタイル仕様書.md)
- [左サイドバーUI仕様書](../左サイドバー/左サイドバーUI仕様書.md)
- [再生操作UI仕様書](../再生操作/再生操作UI仕様書.md)
- [右側タブ開閉機能UI仕様書](../右側タブ開閉機能/右側タブ開閉機能UI仕様書.md)
- [右側アルバム情報表示サイズ切り替え機能UI仕様書](../右側アルバム情報表示サイズ切り替え機能/右側アルバム情報表示サイズ切り替え機能UI仕様書.md)
- [歌詞表示UI仕様書](../歌詞表示/歌詞表示UI仕様書.md)
- [LRC自動生成UI仕様書](../LRC自動生成/LRC自動生成UI仕様書.md)
- [コードビハインド](../../../../AudioEffector/Presentation/Views/MainWindow.xaml.cs)
- [MainViewModel](../../../../AudioEffector/Presentation/ViewModels/MainViewModel.cs)
- 関連Issue（設計経緯）: [#96](https://github.com/taketonnbo/Audio_Effector/issues/96)、[#233](https://github.com/taketonnbo/Audio_Effector/issues/233)、[#239](https://github.com/taketonnbo/Audio_Effector/issues/239)、[#240](https://github.com/taketonnbo/Audio_Effector/issues/240)、[#241](https://github.com/taketonnbo/Audio_Effector/issues/241)、[#242](https://github.com/taketonnbo/Audio_Effector/issues/242)、[#384](https://github.com/taketonnbo/Audio_Effector/issues/384)、[#385](https://github.com/taketonnbo/Audio_Effector/issues/385)、[#386](https://github.com/taketonnbo/Audio_Effector/issues/386)、[#387](https://github.com/taketonnbo/Audio_Effector/issues/387)、[#388](https://github.com/taketonnbo/Audio_Effector/issues/388)、[#401](https://github.com/taketonnbo/Audio_Effector/issues/401)、[#403](https://github.com/taketonnbo/Audio_Effector/issues/403)、[#406](https://github.com/taketonnbo/Audio_Effector/issues/406)、[#435](https://github.com/taketonnbo/Audio_Effector/issues/435)、[#442](https://github.com/taketonnbo/Audio_Effector/issues/442)、[#509](https://github.com/taketonnbo/Audio_Effector/issues/509)、[#510](https://github.com/taketonnbo/Audio_Effector/issues/510)、[#579](https://github.com/taketonnbo/Audio_Effector/issues/579)、[#580](https://github.com/taketonnbo/Audio_Effector/issues/580)、[#542](https://github.com/taketonnbo/Audio_Effector/issues/542)（DSD `.dsf`/`.dff` の再生・メタデータ・埋め込みアートワーク対応）、[#562](https://github.com/taketonnbo/Audio_Effector/issues/562)（`AudioPath` / `AudioQualityClassifier` によるフォーマット・音質判定一元化）、[#613](https://github.com/taketonnbo/Audio_Effector/issues/613)（下部スペクトラムドロワーを `SpectrumAnalyzerDrawerView` の 3 ペイン計測器構成へ抽出）、[#664](https://github.com/taketonnbo/Audio_Effector/issues/664)（`TabBackgroundLayer` の `Row 1..2` 昇格とスペクトラム背景連動・不透明度調整）、[#666](https://github.com/taketonnbo/Audio_Effector/issues/666)（お気に入り・プレイリスト内楽曲の独自背景撤去と共通タブ背景レイヤー統一連動）、[#677](https://github.com/taketonnbo/Audio_Effector/issues/677)（カスタムタイトルバーの `TitleBarView` 抽出・高さ `36px`・3 ゾーン骨格構築）、[#678](https://github.com/taketonnbo/Audio_Effector/issues/678)（ヘッダー右上クイックレイアウトトグル 4 種・EQ 状態チップ・左サイドバー固定展開 `IsSidebarPinned` 追加）、[#679](https://github.com/taketonnbo/Audio_Effector/issues/679)（ヘッダー上部メニューバー 5 メニュー・常に手前に表示 `IsAlwaysOnTop`・レイアウトリセット `ResetLayoutCommand`・テーマ切替追加）、[#680](https://github.com/taketonnbo/Audio_Effector/issues/680)（中央ワークスペース上部のパンくずリスト `BreadcrumbBarView`・親階層戻り・仮想化兄弟ドロップダウン切替・`AppSettings.IsBreadcrumbBarVisible` 永続化追加）、[#681](https://github.com/taketonnbo/Audio_Effector/issues/681)（ヘッダー中央グローバル検索・コマンドパレットおよび `Ctrl+K` / `Ctrl+Shift+P` 統合）、[#682](https://github.com/taketonnbo/Audio_Effector/issues/682)（フォーカスモード〔Zen Mode〕スナップショット退避／復元・`Esc` 解除フロートボタン・レイアウトプリセット 3 種切替追加）、[#683](https://github.com/taketonnbo/Audio_Effector/issues/683)（IDE 風下部ステータスバー `StatusBarView` / `StatusBarViewModel`、高さ `24px`、再生・ライブラリ・EQ・音源フォーマット・接続機器・MCP 状態表示および `AppSettings.IsStatusBarVisible` 永続化追加）、[#712](https://github.com/taketonnbo/Audio_Effector/issues/712)（`MainWindow` 右下非ブロッキング トースト通知オーバーレイおよび `IToastService` 接続追加）、[#714](https://github.com/taketonnbo/Audio_Effector/issues/714)（主要操作・完了通知および機器検出／切断自動退避のトースト通知統合）、[#722](https://github.com/taketonnbo/Audio_Effector/issues/722)（MCP サーバー状態確認専用ダイアログ `McpServerStatusDialog` の新設およびステータスバー MCP 項目からの遷移・同期対応）、[#724](https://github.com/taketonnbo/Audio_Effector/issues/724)（`MainWindow.OnClosing` の終了確認ガードへ LRC 自動生成中・Whisper モデルダウンロード中・未保存の LRC 生成結果／編集チェックおよび複数条件同時該当時統合ダイアログを追加）、[#745](https://github.com/taketonnbo/Audio_Effector/issues/745)（`MainWindow.xaml` の右パネル開閉トグル枠線を未定義 `ControlBorderBrush` から `BorderBrush` へ修正、および未使用のローカル縦スライダースタイルを削除）
- テーマトークン同期（#746）: `MainWindow.xaml` のローカル `NeonCyanColor`/`NeonCyanBrush` 直書き定義およびステータス・アイコン・オーバーレイ直書きを全廃し、`DynamicResource` テーマトークン参照へ統一。
- 共通スタイル同期（#749）: MainWindow.xaml のコンパクトプレイヤーバーへ SurfacePanelBrush を適用し、ToastCardBorder は不透明維持トークンを継続。
- 共通スタイル同期（#752）: `MainWindow.xaml` の右ペイン 3 タブを `UnderlineTabButtonStyle`、音質バッジを `FormatBadgeBorderStyle` へ統一。
- 責務分離同期（#774）: 下部スペクトラムドロワーのバインディングおよび `MainViewModel` 連携先を `PlayerControl.IsSpectrumVisible` から専用 `SpectrumAnalyzer.IsSpectrumVisible`（`SpectrumAnalyzerViewModel`）へ分離（レイアウト・開閉仕様への変更なし）。
- アイコン統一（#734）: `MainWindow.xaml`（右側プレイヤー大サイズ・コンパクトサイズ）および `SidebarControl.xaml` のお気に入りボタン／タブアイコンを星型ベクター `Path`＋`NeonCyanBrush`・日本語 `ToolTip="お気に入り切り替え"` へ統一。
- お気に入り専用ビュー分離（#735）: `MainWindow.xaml` の `CachedViewHost` における `ViewType.Favorites` を `PlaylistTracksView` 共用から専用ビュー `FavoritesView`（`DataContext="{Binding Favorites}"`）へ切替。
- プレイリスト2ペイン統合（#736）: `MainWindow.xaml` の `CachedViewHost` における `ViewType.Playlists` / `ViewType.PlaylistTracks` を `CacheKey="Playlists"` の 2 ペイン統合 `PlaylistSelectorView` へ統一し、旧 `PlaylistTracksView` を廃止。
- 参照キー統一同期（#810）: `MainViewModel` から旧 `Favorites.FallbackTrackLoader` 接続を削除（レイアウト・ペイン構成への変更なし）。
- リポジトリ集約化・エンティティカプセル化同期（#819）: `MainViewModel` における `RecentViewModel` への `IRecentTrackRepository` 注入統一および `Track` 状態更新のドメインメソッド移行（UI レイアウト仕様への変更なし）。

- レイヤー境界分離同期（#820）: `MainViewModel` から Infrastructure 具象クラス直接生成・`TagLib`・直接ファイルシステム操作を撤廃し、`AppCompositionRoot` / `IMetadataExtractor` / `IFileSystemService` 経由へ統一（UI レイアウト仕様への変更なし）。
- UI設定分離同期（#815）: `MainViewModel` / `MainWindow` のレイアウト・サイドバー・最前面・パンくず・ステータスバー・タブ背景・ショートカット設定を Presentation 層 `IUiSettingsService`（`UiSettings` / `ui_settings.json`）へ分離（UI レイアウト仕様への変更なし）。
- エンティティ UI 関心事分離同期（#811）: `MainWindow.xaml` の再生中楽曲バッジ・音質情報・お気に入り表示を `MainViewModel.CurrentTrackItem` へ、右側トラック一覧を `PlaybackListTrackItems`（`TrackItemViewModel`）へ移行（レイアウト・操作仕様に変更なし）。
- 左サイドバー不透明背景統一同期（#842）: 左サイドバー（`SidebarControl`, `ZIndex="10"`）のスライドモード展開時の背面透け込み防止に伴い、デザイントークン適用および透過レイヤー構成の分類を不透明維持（`PanelBackgroundBrush` / `BorderBrush`）へ同期。
- 1 対 1 リファクタリング同期（#894）: `ISettingsService` の非同期単一公開統一に伴い、`MainViewModel` / `MainWindow` の初期設定・システム設定読み書きを `SettingsSyncRunner`（`LoadSettingsAsync` / `LoadSystemSettingsAsync` / `UpdateSettingsAsync`）へ追従（UI 仕様への変更なし）。
