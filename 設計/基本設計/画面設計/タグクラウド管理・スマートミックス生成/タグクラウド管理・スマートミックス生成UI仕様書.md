# タグクラウド管理・スマートミックス生成 UI仕様書

## 1. 概要 (Overview)

メイン画面右側パネル下部拡張領域の 3 タブ（`歌詞` / `ダッシュボード` / `タグ`）のうち `タグ` タブに表示し、上部で対象楽曲（または所属アルバム全曲）のカスタムタグ編集、下部でタグクラウドと AND / OR 条件指定によるスマートミックス即時再生を行う上下 2 分割パネルの UI 仕様を定義する。

- **主要対象オブジェクト**: [楽曲 (`Track`)](../../主要オブジェクト/01_楽曲_Track.md)、`TagName`、`TagSummary`
- **関連仕様書**: [機能仕様書](../../機能仕様/タグクラウド管理・スマートミックス生成.md) / [詳細設計書](../../../詳細設計/機能別/タグクラウド管理・スマートミックス生成.md) / [ユースケース仕様書](../../ユースケース/08_スマートタグ・スマートミックス.md)
- **配置コンポーネント**: `AudioEffector/Presentation/Views/SmartTagsView.xaml`（`DataContext`: `MainViewModel.SmartTags`）

---

## 2. 実装イメージ（モックアップ）

### 2.1 ASCIIモックアップ

```text
+-----------------------------------------------------------------------------------------+
| [Art 50] Midnight City / M83                                                     [🗖]   |
|          [Hi-Res] FLAC 96kHz/24bit                                                      |
|   [🔀] [|<] [ ▶ ] [>|] [🔁] [≡]   01:23 =======O========== 04:03        [+] [★]        |
+-----------------------------------------------------------------------------------------+
|         歌詞          |      ダッシュボード      |          タグ                         |
|                                                  +========================+             |
+-----------------------------------------------------------------------------------------+
| +-------------------------------------------------------------------------------------+ |
| | [選択中の曲を表示中]                                           [ 再生中の曲に戻す ]  | |
| | Midnight City                                                                       | |
| | M83                                                                                 | |
| | (●) この曲   ( ) アルバム全曲 (12曲)                                                | |
| | [#Chill ×]  [#Night ×]                                                              | |
| | [ ch________________________ ]  [ 追加 ]                                            | |
| | +---------------------------------------------------------------------------------+ | |
| | | #Chillout                                                                       | | |
| | | #MyChill                                                                        | | |
| | +---------------------------------------------------------------------------------+ | |
| +-------------------------------------------------------------------------------------+ |
| +-------------------------------------------------------------------------------------+ |
| | タグクラウド & スマートミックス                        [ AND | OR ]    [ クリア ]    | |
| | 8 曲一致                                                          #Chill & #Night   | |
| |                                                                                     | |
| | [*#Chill (18)*]  [*#Night (12)*]  [#Drive (9)]  [#Study (7)]  [#Ambient (4)]        | |
| |                                                                                     | |
| | [                             スマートミックスを再生                             ]  | |
| +-------------------------------------------------------------------------------------+ |
+-----------------------------------------------------------------------------------------+
```

### 2.2 Figmaモックアップ
- [Figmaデザイン（準備中 / 別タスクにて作成予定）](#)

---

## 3. 画面配置とペインレイアウト

- **位置付け**: `MainWindow.xaml` の右側パネル下部拡張領域（`Grid.Row="1"`）内、3 タブバー（高さ `34px`）直下のコンテンツ領域へ `LyricsView`・`LrcGeneratorView`・`ListeningStatsView` と排他配置する。
- **可視性連動**: `IsTagsViewVisible`（`IsRightPanelOpen && !IsAlbumViewMaximized && ActiveRightExtensionPanel == RightExtensionPanelType.Tags`）を `BoolToVis` でバインドし、非表示時は `Visibility="Collapsed"` とする。
- **上下 2 分割レイアウト**:
  - `Grid` の 2 行（`Height="*" MinHeight="150"` + `10px` 間隔 + `Height="*" MinHeight="150"`）で構成し、各セクション内を独立 `ScrollViewer` でスクロール可能とする。
  - **上部（① この曲のタグ編集）**:
    1. 再生中以外の曲表示時バナー＋「再生中の曲に戻す」ボタン（通常時は `Collapsed`）
    2. 対象曲タイトル・アーティスト
    3. 編集スコープ切替ラジオボタン（`この曲` / `アルバム全曲 (N曲)`）
    4. 付与済みタグチップ一覧（`WrapPanel`、各チップに `#タグ名` + `×` ボタン。未付与時は案内文を表示）
    5. タグ入力欄（`TextBox`、Enter キー対応）＋「追加」ボタン
    6. オートコンプリート候補リスト（入力一致候補がある場合のみ表示、クリックで即追加）
  - **下部（② タグクラウド＆スマートミックス）**:
    1. ヘッダー行：タイトル、`[AND | OR]` セグメント切替ボタン、「クリア」ボタン
    2. ステータス行：リアルタイム一致曲数表示＋再生リスト名プレビュー
    3. タグクラウド一覧（`WrapPanel` ベース、`#タグ名 (N)` チップ。未登録時はエンプティ案内表示）
    4. 「スマートミックスを再生」プライマリボタン（横幅いっぱい、0 件時は非活性）

---

## 4. デザイントークンの適用

| トークン名 | カラー見本 (Preview) | カラーコード (Dark / Light) | 用途 |
| :--- | :---: | :--- | :--- |
| `SurfaceCardBrush` | <span style="background-color:#181D26;color:#F0F4F8;padding:2px 8px;border-radius:3px;border:1px solid #343E4E;">■ #A6181D26</span> | `#A6181D26` / `#B8FFFFFF` | 上部カード（タグ編集）・下部カード（タグクラウド＆スマートミックス）の半透明背景（`SurfaceCardBorderStyle`、#754, #755） |
| `SurfaceCardBorderBrush` | <span style="background-color:#181D26;color:#F0F4F8;padding:2px 8px;border-radius:3px;border:1px solid #607088;">■ #24FFFFFF</span> | `#24FFFFFF` / `#1F000000` | 上下カードの 1px 半透明ハイライト枠線 |
| `PanelBackgroundBrush` | <span style="background-color:#1B2028;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #1B2028</span> | `#1B2028` / `#EAEAEA` | 親ペイン既定背景・オートコンプリート候補パネル背景（不透明維持）・非選択チップ背景 |
| `ControlBackgroundBrush` | <span style="background-color:#232934;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #232934</span> | `#232934` / `#FFFFFF` | タグ入力欄（`SearchBoxBorderStyle`）・セカンダリボタン背景（不透明維持） |
| `ControlBackgroundHighlightBrush` | <span style="background-color:#2F3746;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #2F3746</span> | `#2F3746` / `#F0F0F0` | 候補行ホバー背景・非活性プライマリボタン背景・選択曲バッジ背景 |
| `BorderBrush` | <span style="background-color:#343E4E;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #343E4E</span> | `#343E4E` / `#CCCCCC` | 入力欄枠線・オートコンプリート候補枠線・非選択チップ枠線（不透明維持） |
| `NeonCyanBrush` | <span style="background-color:#00FFFF;color:#161920;padding:2px 8px;border-radius:3px;">■ #00FFFF</span> | `#00FFFF` | 選択中タグチップ・アクティブ AND/OR・プライマリボタン・一致曲数強調 |
| `DarkNeonCyanBrush` | <span style="background-color:#00E5FF;color:#161920;padding:2px 8px;border-radius:3px;">■ #00E5FF</span> | `#00E5FF` | プライマリボタンホバー背景 |
| `TextForegroundBrush` | <span style="background-color:#F0F4F8;color:#161920;padding:2px 8px;border-radius:3px;">■ #F0F4F8</span> | `#F0F4F8` | 曲名・見出し・入力文字・非選択チップ文字 |
| `SecondaryTextForegroundBrush` | <span style="background-color:#A0AEC0;color:#161920;padding:2px 8px;border-radius:3px;">■ #A0AEC0</span> | `#A0AEC0` | アーティスト名・プレビューリスト名・非選択ラジオ文字 |
| `MutedTextForegroundBrush` | <span style="background-color:#718096;color:#161920;padding:2px 8px;border-radius:3px;">■ #718096</span> | `#718096` | エンプティ案内・非活性ボタン文字 |
| `InverseTextForegroundBrush` | <span style="background-color:#161920;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #161920</span> | `#161920` | シアン背景上の反転文字 |

- `DarkTheme.xaml` / `LightTheme.xaml` の両テーマへ `{DynamicResource ...}` で動的追従する。
- 軽量設計規約に準拠し、`DropShadowEffect` および `BlurEffect` は使用しない。
- 起動時コンストラクタの同期集計を廃止（初期 `_isDirty = true`）し、初回「タグ」タブ表示時（`IsActiveView = true`）に遅延集計する（#510）。

---

## 5. インタラクション

| 操作 | 期待される挙動 |
| :--- | :--- |
| タグ入力欄へ文字入力 | 既存タグのオートコンプリート候補をリアルタイム抽出・展開表示する |
| オートコンプリート候補クリック | 該当タグを現在のスコープ（この曲 / アルバム全曲）へ即追加し、入力欄と候補リストをクリアする |
| タグ入力欄で Enter または「追加」クリック | `TagName.Normalize` で正規化したタグを現在のスコープ（`SmartTagsApplicationService.AddTagToTracks`）へ追加し、付与済みチップ一覧・タグクラウド・一致曲数を即時更新する |
| 付与済みタグチップの `×` クリック | 現在のスコープから該当タグ（`SmartTagsApplicationService.RemoveTagFromTracks`）を解除し、一覧・タグクラウド・一致曲数を即時更新する |
| `◉ この曲` / `○ アルバム全曲` 切替 | 以降の追加・解除操作の適用対象範囲を切り替える |
| タグクラウドのチップクリック | 当該タグの選択状態をトグルし、シアン強調表示・一致曲数・プレビューリスト名・再生ボタン活性を即時更新する |
| `[AND \| OR]` 切替 | 一致条件モードを切り替え、一致曲数・プレビューリスト名・再生ボタン活性を即時更新する |
| 「クリア」ボタンクリック | 選択中タグを全解除し、再生ボタンを非活性化する |
| 「スマートミックスを再生」クリック | 一致楽曲をシャッフルして再生キューへセットし、規定フォーマットの再生リスト名（`SmartTagsMixHelper.BuildSmartMixPlaylistName`）で即座に再生開始するとともに成功トースト通知（`IToastService.ShowSuccess`）を発行する |
| 右側プレイリスト右クリック → 「タグを表示」 | 選択曲を対象として「タグ」タブを開き、再生中以外の曲表示バナーと「再生中の曲に戻す」ボタンを表示する |
| コマンドパレットで `#<タグ名>` を選択・確定 | 選択タグのスマートミックスをシャッフル生成して即座に再生開始するとともに成功トースト通知を発行する（該当曲なし時は再生中曲の「タグ」タブを開く） |
- 共通スタイル同期（#749）: SmartTagsView.xaml の 2 カードへ SurfaceCardBorderStyle を適用し、AutocompleteSuggestionsPanel は不透明維持トークンを継続。
- 共通スタイル同期（#750）: `SmartTagsView.xaml` の重複ボタンスタイルを撤去し、`PrimaryButtonStyle` / `AccentOutlineButtonStyle` へ統一。
- 共通スタイル同期（#751）: SmartTagsView.xaml のタグ入力欄を SearchBoxBorderStyle（CornerRadius=4・不透明）および SearchBoxTextBoxStyle へ統一。
- 共通スタイル同期（#752）: `SmartTagsView.xaml` のステータスバッジを `StatusBadgeBorderStyle`、タグチップを `TagChipBorderStyle`、AND/OR セグメント切替を `SegmentToggleButtonStyle` へ統一。
- 参照キー統一同期（#810）: `SmartTagsViewModel` のタグ取得・付与・解除およびアルバム解決を `TrackId` ベースへ統一（UI レイアウト・操作仕様への変更なし）。
- 内部型同期（#866）: TagMatchMode の AudioEffector.Domain.Enums 集約に伴い SmartTagsViewModel / SmartTagsView.xaml の名前空間参照を更新（UI 仕様への変更なし）。
- 内部型同期（#868）: `TagSummary` の `AudioEffector.Domain.ReadModels` 移設に伴い `SmartTagsViewModel` / `TagCloudItemViewModel` の参照を追従（UI 仕様への変更なし）。
