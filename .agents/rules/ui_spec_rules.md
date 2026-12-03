---
description: Audio EffectorにおけるUI仕様書作成ルール。デザインシステム（デザイントークン、共通コントロールスタイル、全体レイアウト）の厳格な遵守規則、マークダウン記述標準、パフォーマンス制約を定義
---

# UI仕様書作成ルール (UI Specification Rules)

本ドキュメントは、Audio Effectorにおける各画面・ビュー・UIコンポーネントの仕様書（UI仕様書）を作成する際に、全エージェントおよび開発者が遵守すべき必須ルールを定めたものです。
[デザインシステム（設計/デザインシステム/）](../../設計/デザインシステム/index.md) の内容を完全に継承し、視覚的一貫性、操作のアフォーダンス、および描画パフォーマンスを担保することを目的とします。

---

## 1. ドキュメント配置とファイル命名規則

1. **配置ディレクトリ**:
   - `設計/画面設計/<機能名・画面名>/` 配下に作成します。
   - 例: `設計/画面設計/全曲一覧/`, `設計/画面設計/歌詞パネル/`
2. **仕様書ファイル名**:
   - 必ず日本語で `<機能名・画面名>UI仕様書.md` とします。
   - 例: `全曲一覧UI仕様書.md`, `歌詞パネルUI仕様書.md`
3. **モックアップとリンク構成**:
   - 仕様書内には大まかな部品配置・構造を定義する「ASCIIベースのモックアップ」を記載します。
   - 後続のFigma作成タスクで作成されるデザインファイルへの参照として「Figmaリンク」項目を設置します。

---

## 2. 必須セクション構成

作成するUI仕様書は、必ず以下の構成を含めてください：

```markdown
# <画面・コンポーネント名> UI仕様書

## 1. 概要 (Overview)
- 画面の目的、ユーザー体験、主要な操作対象オブジェクト（Track, Album等）の明示。

## 2. 実装イメージ（モックアップ）
### 2.1 ASCIIモックアップ
- 主要オブジェクト仕様に準拠した画面配置・レイアウトを表現するテキストアート（コードブロック）。

### 2.2 Figmaモックアップ
- Figmaデザインへのリンク（別タスクにて作成予定のプレースホルダー）。

## 3. 画面配置とペインレイアウト
- 全体レイアウト（全体レイアウト・ペイン構成UI仕様書）における位置付け（左サイドバー、中央ワークスペース、右パネル等）。
- グリッド構造（RowDefinitions / ColumnDefinitions）やサイズ（Width, Height, MinWidth）。

## 4. デザイントークンの適用
- 使用するカラートークン（背景・前景・アクセント・ボーダー）。
- タイポグラフィ（FontSize, FontWeight）、角丸（CornerRadius）、スペーシング（Margin, Padding）。
- 実色カラー見本（プレビューチップ）付きの対応テーブル。

## 5. 構成要素と共通コントロール
- 使用する共通コントロール（PrimaryButton, SearchBox, NeonSlider, VirtualizedListBox等）。
- オブジェクトの各状態スタイル（Normal, Hover, Pressed, Selected, Disabled, Active）。

## 6. アニメーションとインタラクション
- クリック、ダブルクリック、右クリック（コンテキストメニュー）、ドラッグ＆ドロップ（D&D）。
- 表示・非表示時のスライドアニメーション、展開・折りたたみ動作。

## 7. パフォーマンス最適化要件
- UI仮想化の指定、Visibility="Collapsed" 連動、高負荷エフェクトの排除確認。

## 8. 関連Issue・仕様書
- 親Issue、関連ユースケース、関連主要オブジェクト仕様書へのリンク。
```

---

## 3. デザインシステム遵守ルール

各UI仕様書を作成する際は、以下のデザインシステム仕様書を必ず確認し、その定義を厳格に適用してください：

### 3.1 デザイントークンの適用 (`01_デザイントークン仕様書.md`)
- **任意カラーコードの直書き禁止**:
  - UI仕様書内で色を指定する際は、必ず定義済みのデザイントークン名（`WindowBackgroundBrush`, `PanelBackgroundBrush`, `NeonCyanBrush`, `BorderBrush`, `TextForegroundBrush` 等）を主キーとして記述してください。
- **XAML 実装における色直書き禁止・リソース整合性ルール（自動検証ガード）**:
  - **`Presentation/Views/` 配下および `App.xaml` での色直書き禁止**: HEX カラー（`#RGB`, `#ARGB`, `#RRGGBB`, `#AARRGGBB`）および名前付き色（`Transparent` を除く `White`, `Black`, `Red` 等）を属性値・`Setter`・`<Color>` 要素へ直書きしてはなりません。必ず `{DynamicResource <トークン名>}` を使用してください。
  - **未定義リソース参照禁止**: すべての `{DynamicResource}` / `{StaticResource}` 参照（属性構文・要素構文を含む）は、共通リソース辞書群（`DarkTheme.xaml` / `LightTheme.xaml` / `CommonControlStyles.xaml` / `ScrollBarResources.xaml` / `TitleBarResources.xaml` / `SpectrumAnalyzerResources.xaml` / `App.xaml`）または当該 XAML ファイル内のローカルリソースに定義済みでなければなりません。
  - **Dark / Light キー一致要件**: `DarkTheme.xaml` と `LightTheme.xaml` のリソースキー集合（ランタイムロード結果および XAML `x:Key` 定義の双方）は完全に一致させる必要があります。
  - **透過対象サーフェスと不透明維持サーフェスの分離**: カード・パネル等の透過対象サーフェスには `SurfaceCardBrush` / `SurfaceCardBorderBrush` / `SurfacePanelBrush` / `SurfacePanelBorderBrush` を使用し、入力欄・ドロップダウン・ポップアップ・コンテキストメニュー・ダイアログ・タイトルバー・ステータスバーには不透明維持サーフェス（`ControlBackgroundBrush` / `BorderBrush` / `PanelBackgroundBrush` / `TitleBar*Brush` 等）を使用してください（詳細は [01_デザイントークン仕様書.md](../../設計/デザインシステム/01_デザイントークン仕様書.md) 参照）。
  - **例外辞書（計器専用固定パレット）**: スペクトラムアナライザの暗色計器コンソール固定色は [`SpectrumAnalyzerResources.xaml`](../../AudioEffector/Presentation/Themes/SpectrumAnalyzerResources.xaml) に分離して管理し、通常 UI 画面への流用を禁止します。
  - **自動検証ガード**: 上記規約は [`ThemeResourceTests.cs`](../../AudioEffector.Tests/Presentation/Themes/ThemeResourceTests.cs)（`ViewsおよびApp_ハードコード色検証_HEXおよび名前付き色の直書きが0件であること`、`ViewsおよびApp_未定義リソース参照検証_全DynamicResourceおよびStaticResourceが定義済みであること`、`Theme_キー集合比較_DarkThemeとLightThemeのリソースキーが完全に一致すること` 等）により `dotnet test` 実行時に自動検証されます。
- **実色カラー見本（プレビュー）の記載義務**:
  - 色を扱うテーブルには、必ず「カラー見本 (Preview)」列を設け、HTMLインラインスタイルによるカラースウォッチを記載してください。
  ```markdown
  | トークン名 | カラー見本 (Preview) | カラーコード | 用途 |
  | :--- | :---: | :--- | :--- |
  | `NeonCyanBrush` | <span style="background-color:#00FFFF; color:#10141B; padding:2px 8px; border-radius:3px; font-weight:bold;">■ #00FFFF</span> | `#00FFFF` | 主要アクション、アクティブ表示 |
  ```
- **タイポグラフィスケールの遵守**:
  - フォントサイズはデザイントークンのスケール（`Display: 24pt`, `Header1: 20pt`, `Header2: 16pt`, `Subheader: 14pt`, `Body: 13pt`, `Caption: 11pt`, `Micro: 9pt`）から選択し、中途半端な独自サイズ（例: 13.5pt, 15ptなど）を新設しないでください。
- **4pxグリッド・スペーシングの遵守**:
  - 余白（Padding, Margin, Gap）は `4pxベースグリッド`（2px, 4px, 8px, 12px, 16px, 24px, 32px）を遵守してください。
- **標準角丸スケールの遵守（4 / 6 / 8 / 12）**:
  - 標準コントロール（ボタン・入力欄・検索ボックス・コンボボックス・バッジ・リスト行）には `4px`、ダイアログ内セクション・行ボタン・浮遊パネル・トースト通知には `6px`、コンテンツカードには `8px`、ピル型タグチップ・状態トグル・主要カードには `12px`、円形ボタン・バブルには `Radius.Pill (9999px)` を適用してください。

### 3.2 共通コントロールスタイルの優先利用ルール (`02_共通コントロールスタイル仕様書.md`)
- **`CommonControlStyles.xaml` の優先利用とローカル重複スタイル禁止**:
  - 新規画面の作成および既存画面の改修時は、View 内に同等機能のローカルスタイルを重複定義せず、必ず [`CommonControlStyles.xaml`](../../AudioEffector/Presentation/Themes/CommonControlStyles.xaml) に定義された共通スタイル群（サーフェス・ダイアログ・ボタン・入力欄・コンボボックス・バッジ/タグチップ・タブ/セグメント・リスト行・列ヘッダ・進捗ゲージ・縦スライダーの全 27 キー）を優先利用してください。
- **`{DynamicResource}` 参照の必須化と要素属性による微調整**:
  - 共通スタイルはテーマ切替へ動的追従させるため必ず `Style="{DynamicResource <StyleKey>}"` で参照してください。
  - 幅・高さ・余白・配置等の画面固有調整は、共通スタイルを適用した上で要素属性（`Width` / `Height` / `Padding` / `Margin` 等）の個別指定で対応します（WPF の仕様上 `Style.BasedOn` に `DynamicResource` は使用できません）。
- **透過サーフェスと不透明維持スタイルの厳格な使い分け**:
  - ワークスペース内の透過対象カード・パネルには `SurfaceCardBorderStyle` / `SurfacePanelBorderStyle` を適用し、ダイアログ・入力欄・コンボボックス・ポップアップ・トースト通知等の不透明維持領域には `DialogSectionCardStyle` / `StandardTextBoxStyle` / `SearchBoxBorderStyle` / `NeonComboBoxStyle` 等の不透明維持スタイルを適用してください。
- **仕様書へのスタイルキー明記**:
  - UI 仕様書のコントロール一覧には、適用する共通スタイルキー（例: `PrimaryButtonStyle`, `SecondaryButtonStyle`, `StandardTextBoxStyle`, `NeonComboBoxStyle`, `SurfaceCardBorderStyle`, `StandardListBoxItemStyle` 等）を明記してください。
  - 楽曲・コレクション系のリスト項目には、行選択時の**「左端ネオンシアンアクセント縦バー（幅 3px）」**およびホバーハイライト仕様を漏れなく定義してください。

### 3.3 選択状態を持つ WPF ボタンのホバー配色・トリガー設計規約
選択状態（`IsSelected` / `IsChecked` / モード選択等）を持つ WPF ボタン（セグメントボタン・トグルボタン・タグチップ等）を設計・実装する際は、Dark / Light 両テーマでの視認性破綻を防ぐため、以下の規約を厳守してください：

1. **`ControlTemplate.Triggers` での `IsMouseOver` 背景無条件上書き禁止**:
   - WPF では `ControlTemplate.Triggers` が `Style.Triggers` より高い優先順位で適用されます。
   - 共通テンプレートの `ControlTemplate.Triggers` 内で `IsMouseOver="True"` 時に `Background` を無条件に `ControlBackgroundHighlightBrush` 等へ上書きすると、`Style.Triggers` 側で設定した選択中の文字色（`InverseTextForegroundBrush` 等）と背景色が衝突し、LightTheme で白地＋白文字（視認不可）・DarkTheme で低コントラストになる不具合が発生します。
   - テンプレート内の `Border.Background` は `{TemplateBinding Background}` を参照し、`ControlTemplate.Triggers` には無条件の `IsMouseOver` 背景色上書きを配置しないでください（押下時の `Opacity` 変化など、色コントラストを損なわないフィードバックのみに留めます）。
2. **`Style.Triggers` での `MultiDataTrigger` による状態別ホバー配色の明示分離**:
   - ホバー配色は `Style.Triggers` 側の `MultiDataTrigger`（または状態別の明示トリガー）を用いて、**非選択ホバー**と**選択中ホバー**を明示的に分離して定義してください：
     - **非選択ホバー**（選択状態 `False` かつ `IsMouseOver="True"`）: `Background="{DynamicResource ControlBackgroundHighlightBrush}"`、`Foreground="{DynamicResource TextForegroundBrush}"`
     - **選択中（通常）**（選択状態 `True`）: `Background="{DynamicResource NeonCyanBrush}"`、`Foreground="{DynamicResource InverseTextForegroundBrush}"`
     - **選択中ホバー**（選択状態 `True` かつ `IsMouseOver="True"`）: `Background="{DynamicResource DarkNeonCyanBrush}"`、`Foreground="{DynamicResource InverseTextForegroundBrush}"`（`Style.Triggers` の後発優先が効くよう、選択中 `DataTrigger` より後に配置します）
   ```xml
   <Style.Triggers>
       <MultiDataTrigger>
           <MultiDataTrigger.Conditions>
               <Condition Binding="{Binding IsSelected}" Value="False"/>
               <Condition Binding="{Binding IsMouseOver, RelativeSource={RelativeSource Self}}" Value="True"/>
           </MultiDataTrigger.Conditions>
           <Setter Property="Background" Value="{DynamicResource ControlBackgroundHighlightBrush}"/>
           <Setter Property="Foreground" Value="{DynamicResource TextForegroundBrush}"/>
       </MultiDataTrigger>
       <DataTrigger Binding="{Binding IsSelected}" Value="True">
           <Setter Property="Background" Value="{DynamicResource NeonCyanBrush}"/>
           <Setter Property="Foreground" Value="{DynamicResource InverseTextForegroundBrush}"/>
       </DataTrigger>
       <MultiDataTrigger>
           <MultiDataTrigger.Conditions>
               <Condition Binding="{Binding IsSelected}" Value="True"/>
               <Condition Binding="{Binding IsMouseOver, RelativeSource={RelativeSource Self}}" Value="True"/>
           </MultiDataTrigger.Conditions>
           <Setter Property="Background" Value="{DynamicResource DarkNeonCyanBrush}"/>
           <Setter Property="Foreground" Value="{DynamicResource InverseTextForegroundBrush}"/>
       </MultiDataTrigger>
   </Style.Triggers>
   ```
3. **Dark / Light 両テーマでの視認性検証必須**:
   - 選択状態を持つ WPF ボタンのスタイルを新規作成・変更した場合は、Dark / Light 両テーマで背景色と前景色のコントラスト破綻がないこと（`ControlTemplate.Triggers` による無条件 `IsMouseOver` 背景上書きが存在せず、非選択ホバーと選択中ホバーが分離されていること）を、XAML 構造テストまたは実 WPF テストで検証してください。

---

## 4. パフォーマンス最適化方針の遵守

[共通パフォーマンス設計方針](../../設計/詳細設計/速度改善/00_共通パフォーマンス設計方針.md)（および全体索引 [速度改善詳細設計書インデックス](../../設計/詳細設計/速度改善/index.md)）に基づき、以下のルールを仕様書に明記してください：

1. **コレクション表示のUI仮想化必須**:
   - 楽曲一覧、アルバム一覧、プレイリスト項目、再生キューなど、多数のオブジェクトを表示するコントロールには、親 `ScrollViewer` の内包を禁止し、以下のUI仮想化プロパティを必須とします：
     ```xml
     VirtualizingPanel.IsVirtualizing="True"
     VirtualizingPanel.VirtualizationMode="Recycling"
     VirtualizingPanel.ScrollUnit="Pixel"
     ScrollViewer.CanContentScroll="True"
     ```
2. **非表示パネル・ドロワーの完全描画抑止**:
   - 通常時に折りたたまれているパネル（右側スライドパネル、ドロワー、ポップアップ等）は、非表示時に必ず `Visibility="Collapsed"` と連動させる仕様としてください。
3. **高負荷エフェクトの排除**:
   - アニメーションや高頻度更新（スペクトラムバー、シークバー等）を伴う動的要素への `DropShadowEffect` や `BlurEffect` の適用を禁止します。

---

## 5. マークダウン記述と図表のルール

### 5.1 Mermaid構文の特殊文字クォート規則
Mermaidのパースエラーを防止するため、サブグラフ名やノードラベル内に以下の特殊文字が含まれる場合は、**必ずダブルクォート `["..."]` で保護**してください：
- 丸括弧 `()`、角括弧 `[]`、波括弧 `{}`
- コロン `:`、セミコロン `;`
- シャープ `#`（カラーコード等）
- 改行 `<br/>`
- 算術記号 `+`, `-`, `*`, `/`, `%`
- スラッシュ `/`

```mermaid
%% 良い例 (Good):
flowchart LR
    subgraph Surfaces ["サーフェス層 (Surfaces)"]
        W["WindowBackground<br/>#161920"]:::wBg
    end

%% 悪い例 (Bad - パースエラー):
flowchart LR
    subgraph Surfaces [サーフェス層 (Surfaces)]
        W[WindowBackground<br>#161920]
    end
```

### 5.2 過渡的表現の完全禁止
本プロジェクトの全設計書と同様、UI仕様書内において過渡的表現（「未実装」「現状の」「現状」「今後実装予定」「現行の」など）は**一切使用してはなりません**。
常に**「ToBe（あるべき完成形仕様）」**として客観的・断定的に記述してください。

---

## 6. UIモックアップ策定方針（ASCIIアートおよびFigma連携）

UI仕様書における画面モックアップは、以下の2段階プロセスに基づき作成・管理します：

1. **ASCIIベースのモックアップ（レイアウト・配置の確定）**:
   - 各仕様書内に、主要オブジェクト仕様（Track, Album, UserPlaylist, PlayQueue, EqualizerPreset, Device等）に基づいた**本来あるべき画面構成（To-Be）**のASCIIアートを記載します。
   - 現在のコードベースの実装状況（仮画面やComing Soon等）に左右されることなく、主要オブジェクト通りの正式なコントロール配置・属性一覧・アクション動線を表現します。
2. **Figmaリンクの設置（グラフィック・スタイルの確定）**:
   - ASCIIベースで部品配置を確定した後、Figmaを用いて詳細なグラフィックデザインを整えます（Figma作成タスクは別タスクとして実施）。
   - UI仕様書には該当Figmaフレームへのリンク（プレースホルダー）を記載します。
3. **XAML画面キャプチャの位置付け（実装比較用）**:
   - tools/MockupRenderer 等によるXAML画面キャプチャは、仕様書本文のモックアップとしては直接配置せず、**Figmaで作成した完成イメージと実際の実装結果との差分比較・検証用**として利用します。
