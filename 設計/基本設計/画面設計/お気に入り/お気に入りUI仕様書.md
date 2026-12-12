# お気に入り UI仕様書

## 1. 概要 (Overview)

お気に入りとして登録した楽曲（`Track.IsFavorite == true` / `FavoriteTrackEntry`）を一覧表示し、再生・管理する画面。

- **主要操作対象オブジェクト**: [楽曲 (`Track`)](../../主要オブジェクト/01_楽曲_Track.md)、`FavoriteTrackEntry`
- **ユーザー体験**: 永続 `TrackId` 参照（#809 / #810）により、ファイルの移動・リネーム・音源フォーマット（MP3↔FLAC等）の差し替え後も失われないお気に入りコレクションの閲覧・再生・解除。

## 2. 実装イメージ（モックアップ）

### 2.1 ASCIIモックアップ

```text
+--------------------------------------------------------------------------------------------------------------------+
| +--------+  ★ お気に入り (Favorites)                                                                               |
| |  [★]   |  84 曲 • 5 時間 42 分 • お気に入りに登録された楽曲                                                      |
| | 100px  |                                                                                                         |
| +--------+  [▶ すべて再生]  [🔀 シャッフル]    [🔍 お気に入りを検索...                     ]                       |
+--------------------------------------------------------------------------------------------------------------------+
|    | #  | ★ | タイトル                     | アーティスト          | アルバム              | 時間  | 操作          |
|----+----+---+------------------------------+-----------------------+-----------------------+-------+---------------|
| || | 1  | ★ | Midnight City                | M83                   | Hurry Up, We're D...  | 04:03 | [★解除] [⋯]   |
| >  | 2  | ★ | Get Lucky (feat. Pharrell)   | Daft Punk             | Random Access Memo... | 06:09 | [★解除] [⋯]   |
|    | 3  | ★ | The Less I Know The Better   | Tame Impala           | Currents              | 03:36 | [★解除] [⋯]   |
|    | ...| ★ | ...                          | ...                   | ...                   | ...   | ...           |
+--------------------------------------------------------------------------------------------------------------------+
  ^ 選択行: 左端3pxシアンバー (||)      ^ 再生中 (>)                                     ^ クリックでお気に入り解除
```

> **実装方針 (#735)**: `FavoritesView.xaml` / `FavoritesViewModel` として独立専用ビューへ分離し、`AllSongsView` / `RecentView` と同一の共通コントロールスタイル（`CommonControlStyles.xaml`）および半透明サーフェス（`SurfacePanelBorderStyle`）を適用する。

### 2.2 Figmaモックアップ
- [Figmaデザイン（準備中 / 別タスクにて作成予定）](#)

## 3. 画面配置とペインレイアウト

- **位置付け**: `CurrentViewType = Favorites` は専用ビュー `FavoritesView.xaml`（`DataContext = MainViewModel.Favorites` / `FavoritesViewModel`）を表示する（`CachedViewHost` により独立キャッシュ、`PlaylistTracksView` との共用を廃止）。
- **構造**: ルート `Grid` は透過背景（`Transparent`）とし、`MainWindow.xaml` の共通タブ背景レイヤー（`TabBackgroundLayer`：事前ブラー適用済みカスタム画像／アルバムアート／デフォルト）の上に、Row 0（ツールバー `Auto`、`SurfacePanelBorderStyle`）・Row 1（固定列ヘッダー `Auto`、`SurfacePanelBorderStyle`）・Row 2（仮想化楽曲 `ListBox` `*`＋Empty State）の 3 行で構成する（#666, #735）。

## 4. デザイントークンの適用

| トークン名 | カラー見本 (Preview) | カラーコード | 用途 |
| :--- | :---: | :--- | :--- |
| `SurfacePanelBrush` / `SurfacePanelBorderBrush` | <span style="background-color:#141820;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #CC141820</span> | `#CC141820` / `#CCFFFFFF` | Row 0 ツールバー・Row 1 固定列ヘッダー（`SurfacePanelBorderStyle`） |
| `ControlBackgroundBrush` | <span style="background-color:#232934;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #232934</span> | `#232934` | 検索ボックス・サムネイル枠・入力系不透明維持背景 |
| `TextForegroundBrush` | <span style="background-color:#F0F4F8;color:#161920;padding:2px 8px;border-radius:3px;">■ #F0F4F8</span> | `#F0F4F8` | 主テキスト（曲名） |
| `SecondaryTextForegroundBrush` | <span style="background-color:#A0AEC0;color:#161920;padding:2px 8px;border-radius:3px;">■ #A0AEC0</span> | `#A0AEC0` | アーティスト名・サマリー・形式バッジ文字 |
| `MutedTextForegroundBrush` | <span style="background-color:#718096;color:#161920;padding:2px 8px;border-radius:3px;">■ #718096</span> | `#718096` | 行番号・アルバム名・再生時間・ジャンル・プレースホルダー |
| `NeonCyanBrush` | <span style="background-color:#00FFFF;color:#161920;padding:2px 8px;border-radius:3px;">■ #00FFFF</span> | `#00FFFF` | 左端 3px 選択／再生中バー・再生中曲名・`★` アイコン |
| `OverlaySurfaceBrush` / `AlwaysNeonCyanBrush` | <span style="background-color:#161920;color:#00FFFF;padding:2px 8px;border-radius:3px;">■ #B3161920</span> | `#B3161920` / `#00FFFF` | サムネイル上の再生中 `▶` オーバーレイ |

## 5. 構成要素と永続化・`TrackId` 照合仕様

1. **画面表示要素 (`FavoritesView` / `FavoritesViewModel`)**:
   - **Row 0 ツールバー**: `▶ すべて再生`（`PrimaryButtonStyle`）、`シャッフル`（`SecondaryButtonStyle`）、インクリメンタル検索ボックス（`SearchBoxBorderStyle` + `SearchBoxTextBoxStyle`、200ms デバウンス・クリアボタン付）、ソート `ComboBox`（`NeonComboBoxStyle`：登録順／タイトル／アーティスト／アルバム／時間／形式／ジャンル）＋昇降順トグル（`SecondaryButtonStyle`）、曲数・総再生時間サマリー（`SummaryText`）。
   - **Row 1 固定列ヘッダー**: 非ソート列（`#`・`★`）は `ColumnHeaderTextStyle`、ソート対象 6 列（`タイトル`・`アーティスト`・`アルバム`・`時間`・`形式`・`ジャンル`）はクリック可能な `SortableColumnHeaderButtonStyle` ボタンとして表示し、選択中列に `NeonCyanBrush` 強調と方向インジケーター（`▲` / `▼`）を表示する（初期値 `登録順` 時はインジケーター非表示）。縦スクロールバー表示時はコードビハインドで右余白を自動補正する（機器転送の選択モード `IsSelectionMode` 時はチェックボックス列も連動）。
   - **Row 2 仮想化トラックリスト & Empty State**: `StandardListBoxItemStyle` を適用し、左端 3px シアンバー、転送選択用 `CheckBox`（転送中非活性）、24×24 サムネイル＋再生中 `▶` オーバーレイ、連番、`★` 解除ボタン、タイトル・アーティスト・アルバム・時間・形式バッジ（`FormatBadgeBorderStyle`）・ジャンルを表示する。お気に入り 0 件時（「お気に入りの楽曲がありません」）と検索ヒット 0 件時（「条件に一致するお気に入り楽曲がありません」）で Empty State 案内を出し分ける。
   - **リアルタイム同期**: `LibraryViewModel.FavoriteToggled` / `TrackRemoved` / `AlbumRemoved` / `LibrarySynced` を購読し、表示中（`IsActiveView = true`）はフレーム内コアレッシングで即時反映、非表示中は `_isDirty` 遅延再構築する。MCP 同期やデータ保存先変更時は `NotifyFavoritesChanged()` で再同期する。
2. **`TrackId` ベース永続化と照合仕様 (`FavoriteTrackEntry` / `JsonFavoriteRepository`)**:
   - **保存先とスキーマ**: `IDataDirectoryProvider` が解決するデータ保存先ディレクトリ（既定: `%AppData%\AudioEffector`、設定画面「データ管理・その他」から変更可能）配下の `favorites.json` に `TrackId` と `AddedAt` のみを持つ `FavoriteTrackEntry` の JSON 配列としてアトミック保存（`.tmp` 経由）する（#810）。保存先変更時は `LibraryViewModel.ReloadFavoritesFromRepository()` によりお気に入り一覧と表示状態を即時再読込し、一時的な I/O 読み取りエラー時には既存ファイルを空配列で上書き破壊しない保護機構を備える。
   - **照合・移動耐性**: 楽曲ファイルの移動・リネーム・フォーマット差し替え時の同一性維持はライブラリ側の `TrackIdentityResolver`（#809）が一元的に担うため、お気に入り機能は `HashSet<TrackId>` による O(1) 一致判定のみで自動追従する（詳細は [ドメイン層詳細設計書](../../../詳細設計/アーキテクチャ/ドメイン層詳細設計書.md) および [インフラストラクチャ層詳細設計書](../../../詳細設計/アーキテクチャ/インフラストラクチャ層詳細設計書.md) を参照）。

## 6. アニメーションとインタラクション

- **列ヘッダーワンクリックソート（`SortByColumnCommand`）**: `タイトル` / `アーティスト` / `アルバム` / `時間` / `形式` / `ジャンル` の各列ヘッダーをクリックすると、別列の場合はその列の昇順（`▲`）へ切り替え、現在選択中と同一の列を再クリックした場合は昇順（`▲`）⇔ 降順（`▼`）をトグルする。ツールバーの `SortComboBox` および昇降順トグルボタンと常時双方向同期する。
- **楽曲ダブルクリック**: `TracksListBox_MouseDoubleClick` で現在のお気に入り表示リストコンテキストのまま再生を開始する（行内の `ButtonBase` / `CheckBox` / `ScrollBar` クリックは誤再生を防止）。
- **一括再生・シャッフル**: ツールバーの「`▶ すべて再生`」「`シャッフル`」および楽曲ダブルクリック／個別再生は `AudioApplicationService.PlayCollectionAsync` 経由で表示中のお気に入りリストをコンテキストとして再生する（#891）。
- **右クリック（コンテキストメニュー）**: 「再生」「次に再生」「最後に再生（キューに追加）」「お気に入りから解除」「プレイリストに追加...」「LRC を自動生成...」「プロパティ」「ファイルの場所を開く」「ライブラリから削除」。
- **お気に入り解除**: 行内の星アイコン（`★`）ボタンまたはコンテキストメニューの「お気に入りから解除」押下により、確認ダイアログなしで即座にお気に入りを解除し一覧から除去・`favorites.json` を更新する。

## 7. パフォーマンス最適化要件

- 楽曲 `ListBox` は `VirtualizingPanel.IsVirtualizing="True"`, `VirtualizationMode="Recycling"`, `ScrollUnit="Pixel"`, `ScrollViewer.CanContentScroll="True"` の4属性を適用し、親 `ScrollViewer` を置かない。
- ライブラリスキャン時のお気に入り照合（`Reconcile`）はハッシュインデックスを用いた $O(T + F)$ の線形時間で処理し、大量楽曲環境でもスキャン速度を低下させない。2 回目以降の起動時に `tracks.json` キャッシュから即時復元する際も、Phase 1 の復元直後にお気に入り照合を適用して表示整合性を維持する。

## 8. 関連Issue・仕様書

- [FavoritesView.xaml](../../../../AudioEffector/Presentation/Views/FavoritesView.xaml) / [FavoritesView.xaml.cs](../../../../AudioEffector/Presentation/Views/FavoritesView.xaml.cs) / [FavoritesViewModel.cs](../../../../AudioEffector/Presentation/ViewModels/FavoritesViewModel.cs)
- [JsonFavoriteRepository.cs](../../../../AudioEffector.Infrastructure/Repository/JsonFavoriteRepository.cs)
- [ユースケース: 楽曲ライブラリ管理](../../ユースケース/02_楽曲ライブラリ管理.md)
- [主要オブジェクト一覧](../../主要オブジェクト/index.md)
- [デザイントークン](../../デザインシステム/01_デザイントークン仕様書.md)・[共通コントロール](../../デザインシステム/02_共通コントロールスタイル仕様書.md)
- [全曲一覧UI仕様書](../全曲一覧/全曲一覧UI仕様書.md)
- 関連Issue: [#265](https://github.com/taketonnbo/Audio_Effector/issues/265)、[#666](https://github.com/taketonnbo/Audio_Effector/issues/666)（独自固定背景・リアルタイム `BlurEffect` 撤去と共通タブ背景レイヤー連動）、[#735](https://github.com/taketonnbo/Audio_Effector/issues/735)（`FavoritesView` / `FavoritesViewModel` 専用ビュー分離・全曲画面準拠 UI 刷新）、[#800](https://github.com/taketonnbo/Audio_Effector/issues/800)（6 カラム列ヘッダーワンクリックソートおよび方向インジケーター追加）、[#810](https://github.com/taketonnbo/Audio_Effector/issues/810)（お気に入り永続化・照合の `TrackId` 統一および旧 `FavoriteTrackMatcher` 廃止）

- エンティティ UI 関心事分離同期（#811）: `FavoritesViewModel` の表示行（`AllSongsTrackItem`）が `LibraryViewModel` の共有 `TrackItemViewModel` を参照する構成へ移行し、再生中・お気に入り・表示整形の UI 状態を Presentation 層へ集約（画面レイアウト・操作仕様に変更なし）。
