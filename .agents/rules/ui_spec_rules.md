---
description: Audio EffectorにおけるUI仕様書作成ルール。デザインシステム（デザイントークン、共通コントロールスタイル、選択状態ホバー規約）、パフォーマンス制約、マークダウン記述標準を定義
---

# UI仕様書作成ルール (UI Specification Rules)

本ドキュメントは、Audio Effector の画面・ビュー・UI コンポーネントの仕様書（UI 仕様書）作成および XAML 実装時に遵守すべき必須ルールを定めます。
[デザインシステム（設計/デザインシステム/）](../../設計/デザインシステム/index.md) の内容を継承し、視覚的一貫性・操作アフォーダンス・描画パフォーマンスを担保します。

---

## 1. ドキュメント配置と命名規則

- **配置先**: `設計/画面設計/<機能名・画面名>/<機能名・画面名>UI仕様書.md`（例: `設計/画面設計/全曲一覧/全曲一覧UI仕様書.md`、ファイル名は日本語）。
- **目次更新**: 新規作成時は `設計/index.md` および `設計/toc.yml` へ必ずリンクを追加する。

---

## 2. 必須セクション構成・モックアップ策定手順

UI 仕様書の 8 セクションテンプレート・ASCII／Figma モックアップ策定手順・作成後品質チェックリストの正本は [`create-ui-spec` スキル](../skills/create-ui-spec/SKILL.md) を参照してください。
- モックアップは現行実装に左右されない **To-Be 構成の ASCII アート** と **Figma プレースホルダー** の 2 段階とし、`tools/MockupRenderer` 等の XAML 画面キャプチャは仕様書本文へ直接配置せず実装差分比較用として利用します。

---

## 3. デザインシステム遵守ルール

UI 仕様書作成および XAML 実装時は、以下のデザインシステム規約を厳格に適用してください。

### 3.1 デザイントークンの適用 (`01_デザイントークン仕様書.md`)
- **任意カラーコードの直書き禁止**: UI 仕様書では必ず定義済みデザイントークン名（`WindowBackgroundBrush`, `PanelBackgroundBrush`, `NeonCyanBrush`, `BorderBrush`, `TextForegroundBrush` 等）を主キーとして記述する。
- **XAML 実装における色直書き禁止・リソース整合性ルール（自動検証ガード）**:
  - **`Presentation/Views/` 配下および `App.xaml` での色直書き禁止**: HEX カラー（`#RGB`, `#ARGB`, `#RRGGBB`, `#AARRGGBB`）および名前付き色（`Transparent` を除く）の直書きを禁止し、必ず `{DynamicResource <トークン名>}` を使用する。
  - **未定義リソース参照禁止**: すべての `{DynamicResource}` / `{StaticResource}` 参照は共通リソース辞書群（`DarkTheme.xaml` / `LightTheme.xaml` / `CommonControlStyles.xaml` / `ScrollBarResources.xaml` / `TitleBarResources.xaml` / `SpectrumAnalyzerResources.xaml` / `App.xaml`）または当該 XAML のローカルリソースに定義済みであること。
  - **Dark / Light キー一致要件**: `DarkTheme.xaml` と `LightTheme.xaml` のリソースキー集合は完全一致させる。
  - **透過対象サーフェスと不透明維持サーフェスの分離**: 透過対象サーフェスには `SurfaceCardBrush` / `SurfaceCardBorderBrush` / `SurfacePanelBrush` / `SurfacePanelBorderBrush`、入力欄・ドロップダウン・ポップアップ・ダイアログ・タイトルバー・ステータスバーには不透明維持サーフェス（`ControlBackgroundBrush` / `BorderBrush` / `PanelBackgroundBrush` / `TitleBar*Brush` 等）を使用する（詳細: [01_デザイントークン仕様書.md](../../設計/デザインシステム/01_デザイントークン仕様書.md)）。
  - **例外辞書（計器専用固定パレット）**: スペクトラムアナライザ固定色は [`SpectrumAnalyzerResources.xaml`](../../AudioEffector/Presentation/Themes/SpectrumAnalyzerResources.xaml) に分離管理し、通常 UI への流用を禁止する。
  - **自動検証ガード**: 上記規約は [`ThemeResourceTests.cs`](../../AudioEffector.Tests/Presentation/Themes/ThemeResourceTests.cs) により `dotnet test` で自動検証される。
- **実色カラー見本（プレビュー）の記載義務**: 色テーブルには必ず「カラー見本 (Preview)」列（HTML インラインスタイルのスウォッチ）を記載する（書式例は [`create-ui-spec`](../skills/create-ui-spec/SKILL.md) 参照）。
- **タイポグラフィスケール**: `Display: 24pt`, `Header1: 20pt`, `Header2: 16pt`, `Subheader: 14pt`, `Body: 13pt`, `Caption: 11pt`, `Micro: 9pt` のみ使用し、独自サイズを新設しない。
- **4px グリッド・スペーシング**: 余白は `2px, 4px, 8px, 12px, 16px, 24px, 32px` を遵守する。
- **標準角丸スケール（4 / 6 / 8 / 12）**: 標準コントロール `4px`、ダイアログ内セクション・行ボタン・浮遊パネル・トースト `6px`、コンテンツカード `8px`、ピル型タグチップ・状態トグル・主要カード `12px`、円形ボタン・バブル `Radius.Pill (9999px)`。

### 3.2 共通コントロールスタイルの優先利用ルール (`02_共通コントロールスタイル仕様書.md`)
- **`CommonControlStyles.xaml` の優先利用とローカル重複スタイル禁止**: View 内に同等機能のローカルスタイルを重複定義せず、[`CommonControlStyles.xaml`](../../AudioEffector/Presentation/Themes/CommonControlStyles.xaml) の共通スタイル群（全 27 キー）を優先利用する。
- **`{DynamicResource}` 参照の必須化**: テーマ切替へ動的追従させるため `Style="{DynamicResource <StyleKey>}"` で参照し、画面固有の幅・高さ・余白等は要素属性で微調整する（`Style.BasedOn` には `DynamicResource` 不可）。
- **透過／不透明スタイルの使い分け**: 透過対象には `SurfaceCardBorderStyle` / `SurfacePanelBorderStyle`、不透明維持領域には `DialogSectionCardStyle` / `StandardTextBoxStyle` / `SearchBoxBorderStyle` / `NeonComboBoxStyle` 等を使用する。
- **仕様書へのスタイルキー明記**: コントロール一覧に適用スタイルキーを明記し、楽曲・コレクション系リスト項目には行選択時の **左端ネオンシアンアクセント縦バー（幅 3px）** とホバーハイライト仕様を必ず定義する。

### 3.3 選択状態を持つ WPF ボタンのホバー配色・トリガー設計規約
選択状態（`IsSelected` / `IsChecked` / モード選択等）を持つ WPF ボタン（セグメントボタン・トグルボタン・タグチップ等）では、Dark / Light 両テーマでの視認性破綻を防ぐため以下を厳守する：

1. **`ControlTemplate.Triggers` での `IsMouseOver` 背景無条件上書き禁止**:
   - `ControlTemplate.Triggers` は `Style.Triggers` より優先順位が高いため、ここで `IsMouseOver="True"` の `Background` を無条件上書きすると、選択中文字色（`InverseTextForegroundBrush` 等）と衝突して LightTheme で白地＋白文字・DarkTheme で低コントラストになる。
   - テンプレート内 `Border.Background` は `{TemplateBinding Background}` とし、`ControlTemplate.Triggers` は押下時 `Opacity` 等コントラストを損なわないフィードバックに留める。
2. **`Style.Triggers` での `MultiDataTrigger` による状態別ホバー配色の明示分離**:
   - **非選択ホバー**（`IsSelected=False` かつ `IsMouseOver=True`）: `Background="{DynamicResource ControlBackgroundHighlightBrush}"` / `Foreground="{DynamicResource TextForegroundBrush}"`
   - **選択中（通常）**（`IsSelected=True`）: `Background="{DynamicResource NeonCyanBrush}"` / `Foreground="{DynamicResource InverseTextForegroundBrush}"`
   - **選択中ホバー**（`IsSelected=True` かつ `IsMouseOver=True`）: `Background="{DynamicResource DarkNeonCyanBrush}"` / `Foreground="{DynamicResource InverseTextForegroundBrush}"`（後発優先が効くよう選択中 `DataTrigger` より後に配置）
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
3. **Dark / Light 両テーマでの視認性検証必須**: 新規作成・変更時は `ControlTemplate.Triggers` に無条件 `IsMouseOver` 背景上書きがなく、非選択ホバーと選択中ホバーが分離されていることを XAML 構造テストまたは実 WPF テストで検証する。

---

## 4. パフォーマンス最適化方針の遵守

[共通パフォーマンス設計方針](../../設計/詳細設計/速度改善/00_共通パフォーマンス設計方針.md)（全体索引: [速度改善詳細設計書インデックス](../../設計/詳細設計/速度改善/index.md)）に基づき、以下を仕様書に明記する：

1. **コレクション表示の UI 仮想化必須**: 多数の項目を表示するコントロールは親 `ScrollViewer` 内包を禁止し、`VirtualizingPanel.IsVirtualizing="True"`, `VirtualizingPanel.VirtualizationMode="Recycling"`, `VirtualizingPanel.ScrollUnit="Pixel"`, `ScrollViewer.CanContentScroll="True"` を必須とする。
2. **非表示パネル・ドロワーの完全描画抑止**: 折りたたみ可能なパネル・ドロワー・ポップアップ等は非表示時に必ず `Visibility="Collapsed"` 連動とする。
3. **高負荷エフェクトの排除**: アニメーションや高頻度更新（スペクトラムバー、シークバー等）を伴う動的要素への `DropShadowEffect` / `BlurEffect` 適用を禁止する。

---

## 5. マークダウン記述と図表のルール

### 5.1 Mermaid 構文の特殊文字クォート規則
パースエラー防止のため、サブグラフ名やノードラベル内に `()` `[]` `{}` `:` `;` `#` `<br/>` `+` `-` `*` `/` `%` を含む場合は、必ずダブルクォート `["..."]` で保護する：

```mermaid
%% Good:
flowchart LR
    subgraph Surfaces ["サーフェス層 (Surfaces)"]
        W["WindowBackground<br/>#161920"]:::wBg
    end
%% Bad: subgraph Surfaces [サーフェス層 (Surfaces)] / W[WindowBackground<br>#161920]
```

### 5.2 過渡的表現の完全禁止
UI 仕様書内で「未実装」「現状の」「現状」「今後実装予定」「現行の」等の過渡的表現は **一切使用禁止**。常に **ToBe（あるべき完成形仕様）** として客観的・断定的に記述すること。
