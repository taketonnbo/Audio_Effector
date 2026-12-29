---
description: Audio EffectorにおけるUI仕様書作成およびXAML実装時の必須ルール。CLDD画面設計方針、デザインシステム（デザイントークン、共通コントロールスタイル、選択状態ホバー規約）、マークダウン記述標準を定義
---

# UI仕様書作成・XAML実装ルール (UI Specification Rules)

本ドキュメントは、Audio Effector の画面・ビュー・UI コンポーネントの **画面設計（UI仕様書：CLDD 異本 / As-Is）** 作成および **XAML 実装** 時に遵守すべき必須ルールを定めます。
[CLDD 運用ルール (cldd_rules.md)](cldd_rules.md) および [デザインシステム（設計/基本設計/デザインシステム/）](../../設計/基本設計/デザインシステム/index.md) の内容を継承し、視覚的一貫性・操作アフォーダンス・テーマ整合性を担保します。

---

## 1. ドキュメント配置・テンプレート・記載方針

- **CLDD 位置づけ**: 画面設計 UI 仕様書は実実装（XAML / ViewModel）と同期する **異本（Variant / As-Is）** です。
- **配置先**:
  - 個別画面 UI 仕様書: `設計/基本設計/画面設計/<画面名>/<画面名>UI仕様書.md`（例: `設計/基本設計/画面設計/全曲一覧/全曲一覧UI仕様書.md`、ファイル名は日本語）
  - 画面設計横断 2 ファイル（`設計/基本設計/画面設計/` 直下）:
    - `設計/基本設計/画面設計/画面遷移・ナビゲーション設計書.md`（2 セクション構成：`## 1. 概要` / `## 2. 画面遷移図 (Mermaid)`）
    - `設計/基本設計/画面設計/インタラクション設計書.md`（4 セクション構成：アプリ全体で統一する画面の反応・動き・フィードバック体系）
- **目次更新**: 新規作成時は `設計/index.md`・`設計/基本設計/画面設計/index.md`・`設計/toc.yml` へ必ずリンクを追加し、新規画面カテゴリの場合は `設計/spec_map.json` も更新する。
- **標準テンプレート・3 分類ファイル作成単位**: 6 セクション構成・横断 2 ファイルテンプレート・As-Is ASCII モックアップ・作成後品質チェックリストの正本は [`create-ui-spec` スキル](../skills/create-ui-spec/SKILL.md) を参照する。
- **全ドキュメント共通の禁止事項**: 変更履歴ログ・同期ログ、異本間の「関連仕様書」セクション、普遍原則の重複記載の禁止は [cldd_rules.md](cldd_rules.md) Section 3 を参照する。
- **画面設計 UI 仕様書での記載禁止事項**:
  - **カラーコード（Hex）や HTML `<span>` カラー見本テーブルの重複記載**: 色値の正本は `DarkTheme.xaml` / `LightTheme.xaml` および [01_デザイントークン仕様書.md](../../設計/基本設計/デザインシステム/01_デザイントークン仕様書.md) とし、UI 仕様書には **トークン名・共通スタイル名と適用箇所のみ** を記載する。
  - **業務ルール・エラー判定条件・確認ダイアログ発火条件の重複記載**: 振る舞いの正本は機能仕様書へ一元化する。
  - **パフォーマンス最適化要件の重複記載**: UI 仮想化・描画抑止・禁止エフェクト等の最適化方針は非機能詳細設計（[00_共通パフォーマンス設計方針.md](../../設計/詳細設計/非機能設計/00_共通パフォーマンス設計方針.md)）へ一元化し、UI 仕様書本文には重複記載しない（※XAML 実装時は非機能詳細設計を必ず遵守すること）。
  - **アニメーション・モーション詳細の重複記載**: 時間軸・イージング・スライド／回転／フェード／自動スクロール等の画面の動きは横断文書 [インタラクション設計書.md](../../設計/基本設計/画面設計/インタラクション設計書.md) へ一元化し、個別画面 UI 仕様書の Section 6（`## 6. インタラクション`）には画面固有の操作トリガー・連携動作のみ記載する。
  - **空の Figma プレースホルダー（「準備中」等）および To-Be モックアップの強制**: 実リンクが存在する場合のみ Figma リンクを記載し、ASCII モックアップは現在の実装（As-Is）を正確に記述する。

---

## 2. デザインシステム・XAML 実装遵守ルール

UI 仕様書作成および XAML 実装時は、以下のデザインシステム規約を厳格に適用してください。

### 2.1 デザイントークンの適用 (`01_デザイントークン仕様書.md`)
- **任意カラーコードの直書き禁止**: UI 仕様書および XAML 実装では必ず定義済みデザイントークン名（`WindowBackgroundBrush`, `PanelBackgroundBrush`, `NeonCyanBrush`, `BorderBrush`, `TextForegroundBrush` 等）を使用する。
- **XAML 実装における色直書き禁止・リソース整合性ルール（自動検証ガード）**:
  - **`Presentation/Views/` 配下および `App.xaml` での色直書き禁止**: HEX カラー（`#RGB`, `#ARGB`, `#RRGGBB`, `#AARRGGBB`）および名前付き色（`Transparent` を除く）の直書きを禁止し、必ず `{DynamicResource <トークン名>}` を使用する。
  - **未定義リソース参照禁止**: すべての `{DynamicResource}` / `{StaticResource}` 参照は共通リソース辞書群（`DarkTheme.xaml` / `LightTheme.xaml` / `CommonControlStyles.xaml` / `ScrollBarResources.xaml` / `TitleBarResources.xaml` / `SpectrumAnalyzerResources.xaml` / `App.xaml`）または当該 XAML のローカルリソースに定義済みであること。
  - **Dark / Light キー一致要件**: `DarkTheme.xaml` と `LightTheme.xaml` のリソースキー集合は完全一致させる。
  - **透過対象サーフェスと不透明維持サーフェスの分離**: 透過対象サーフェスには `SurfaceCardBrush` / `SurfaceCardBorderBrush` / `SurfacePanelBrush` / `SurfacePanelBorderBrush`、入力欄・ドロップダウン・ポップアップ・ダイアログ・タイトルバー・ステータスバーには不透明維持サーフェス（`ControlBackgroundBrush` / `BorderBrush` / `PanelBackgroundBrush` / `TitleBar*Brush` 等）を使用する（詳細: [01_デザイントークン仕様書.md](../../設計/基本設計/デザインシステム/01_デザイントークン仕様書.md)）。
  - **状態オーバーレイ層（State Layer）の共通適用**: ホバー・選択・押下の状態表現には、不透明な `ControlBackgroundHighlightBrush` の直当てではなく、外枠 `RootBorder` と `ContentPresenter` の間に配置した `<Border x:Name="StateOverlay" Background="Transparent" IsHitTestVisible="False"/>` へ半透明の `StateHoverOverlayBrush` / `StateSelectedOverlayBrush` / `StatePressedOverlayBrush` を重ね掛けする（`Padding` は `ContentPresenter.Margin` へ移し、外枠 `BorderThickness="1"` の場合は `StateOverlay` の `CornerRadius` を外枠より `1` 小さく調整する。アクセント塗り・セマンティック枠線・バー専用・計器固定色の例外規定は [02_共通コントロールスタイル仕様書.md](../../設計/基本設計/デザインシステム/02_共通コントロールスタイル仕様書.md) を参照）。
  - **例外辞書（計器専用固定パレット）**: スペクトラムアナライザ固定色は [`SpectrumAnalyzerResources.xaml`](../../AudioEffector/Presentation/Themes/SpectrumAnalyzerResources.xaml) に分離管理し、通常 UI への流用を禁止する。
  - **自動検証ガード**: 上記規約は [`ThemeResourceTests.cs`](../../AudioEffector.Tests/Presentation/Themes/ThemeResourceTests.cs) により `dotnet test` で自動検証される。
- **タイポグラフィスケール**: `Display: 24pt`, `Header1: 20pt`, `Header2: 16pt`, `Subheader: 14pt`, `Body: 13pt`, `Caption: 11pt`, `Micro: 9pt` のみ使用し、独自サイズを新設しない。
- **4px グリッド・スペーシング**: 余白は `2px, 4px, 8px, 12px, 16px, 24px, 32px` を遵守する。
- **標準角丸スケール（4 / 6 / 8 / 12）**: 標準コントロール `4px`、ダイアログ内セクション・行ボタン・浮遊パネル・トースト `6px`、コンテンツカード `8px`、ピル型タグチップ・状態トグル・主要カード `12px`、円形ボタン・バブル `Radius.Pill (9999px)`。

### 2.2 共通コントロールスタイルの優先利用ルール (`02_共通コントロールスタイル仕様書.md`)
- **`CommonControlStyles.xaml` の優先利用とローカル重複スタイル禁止**: View 内に同等機能のローカルスタイルを重複定義せず、[`CommonControlStyles.xaml`](../../AudioEffector/Presentation/Themes/CommonControlStyles.xaml) の共通スタイル群（全 28 キー）を優先利用する。
- **`{DynamicResource}` 参照の必須化**: テーマ切替へ動的追従させるため `Style="{DynamicResource <StyleKey>}"` で参照し、画面固有の幅・高さ・余白等は要素属性で微調整する（`Style.BasedOn` には `DynamicResource` 不可）。
- **透過／不透明スタイルの使い分け**: 透過対象には `SurfaceCardBorderStyle` / `SurfacePanelBorderStyle`、不透明維持領域には `DialogSectionCardStyle` / `StandardTextBoxStyle` / `SearchBoxBorderStyle` / `NeonComboBoxStyle` 等を使用する。
- **仕様書へのスタイルキー明記**: コントロール一覧に適用スタイルキーを明記し、楽曲・コレクション系リスト項目には行選択時の **左端ネオンシアンアクセント縦バー（幅 3px）** とホバーハイライト仕様を定義する。

### 2.3 選択状態を持つ WPF ボタンのホバー配色・トリガー設計規約
選択状態（`IsSelected` / `IsChecked` / モード選択等）を持つ WPF ボタン（セグメントボタン・トグルボタン・タグチップ等）では、Dark / Light 両テーマでの視認性破綻と下地塗り潰しを防ぐため以下を厳守する：

1. **`ControlTemplate.Triggers` での `RootBorder.Background` 無条件上書き禁止と `StateOverlay` 分離**:
   - `ControlTemplate.Triggers` は `Style.Triggers` より優先順位が高いため、ここで `IsMouseOver="True"` に対して `RootBorder.Background` を無条件上書きすると、選択中文字色（`InverseTextForegroundBrush` 等）と衝突して LightTheme で白地＋白文字・DarkTheme で低コントラストになる。
   - 外枠 `RootBorder`（ベース背景・枠線・角丸）内の `Grid` に `<Border x:Name="StateOverlay" Background="Transparent" IsHitTestVisible="False"/>` と `<ContentPresenter Margin="{TemplateBinding Padding}" .../>` を重ね、非選択時のホバー／押下は `StateOverlay` への半透明重ね掛けで表現する（外枠 `BorderThickness="1"` の場合は `StateOverlay` の `CornerRadius` を外枠より `1` 小さく設定する）。
2. **`MultiTrigger` / `MultiDataTrigger` による状態別ホバー・押下配色の明示分離**:
   - **非選択ホバー**（`IsSelected=False` かつ `IsMouseOver=True`）: `RootBorder` の下地を維持したまま `StateOverlay.Background="{DynamicResource StateHoverOverlayBrush}"` / `Foreground="{DynamicResource TextForegroundBrush}"`
   - **非選択押下**（`IsSelected=False` かつ `IsPressed=True`）: `StateOverlay.Background="{DynamicResource StatePressedOverlayBrush}"`
   - **選択中（通常）**（`IsSelected=True`）: 例外としてアクセント塗り `RootBorder.Background="{DynamicResource NeonCyanBrush}"` / `RootBorder.BorderBrush="{DynamicResource NeonCyanBrush}"` / `Foreground="{DynamicResource InverseTextForegroundBrush}"`（`StateOverlay` は `Transparent` を維持）
   - **選択中ホバー**（`IsSelected=True` かつ `IsMouseOver=True`）: `RootBorder.Background="{DynamicResource DarkNeonCyanBrush}"` / `RootBorder.BorderBrush="{DynamicResource DarkNeonCyanBrush}"` / `Foreground="{DynamicResource InverseTextForegroundBrush}"`（後発優先が効くよう選択中トリガーより後に配置）
   - **選択中押下**（`IsSelected=True` かつ `IsPressed=True`）: `RootBorder.Opacity="0.82"`
   ```xml
   <ControlTemplate TargetType="Button">
       <Border x:Name="RootBorder"
               Background="{TemplateBinding Background}"
               BorderBrush="{TemplateBinding BorderBrush}"
               BorderThickness="{TemplateBinding BorderThickness}"
               CornerRadius="4"
               SnapsToDevicePixels="True">
           <Grid>
               <Border x:Name="StateOverlay"
                       Background="Transparent"
                       CornerRadius="3"
                       IsHitTestVisible="False"/>
               <ContentPresenter Margin="{TemplateBinding Padding}"
                                 HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}"
                                 VerticalAlignment="{TemplateBinding VerticalContentAlignment}"
                                 RecognizesAccessKey="True"/>
           </Grid>
       </Border>
       <ControlTemplate.Triggers>
           <MultiDataTrigger>
               <MultiDataTrigger.Conditions>
                   <Condition Binding="{Binding IsMouseOver, RelativeSource={RelativeSource Self}}" Value="True"/>
                   <Condition Binding="{Binding IsSelected}" Value="False"/>
               </MultiDataTrigger.Conditions>
               <Setter TargetName="StateOverlay" Property="Background" Value="{DynamicResource StateHoverOverlayBrush}"/>
               <Setter Property="Foreground" Value="{DynamicResource TextForegroundBrush}"/>
           </MultiDataTrigger>
           <DataTrigger Binding="{Binding IsSelected}" Value="True">
               <Setter TargetName="RootBorder" Property="Background" Value="{DynamicResource NeonCyanBrush}"/>
               <Setter TargetName="RootBorder" Property="BorderBrush" Value="{DynamicResource NeonCyanBrush}"/>
               <Setter Property="Foreground" Value="{DynamicResource InverseTextForegroundBrush}"/>
           </DataTrigger>
           <MultiDataTrigger>
               <MultiDataTrigger.Conditions>
                   <Condition Binding="{Binding IsMouseOver, RelativeSource={RelativeSource Self}}" Value="True"/>
                   <Condition Binding="{Binding IsSelected}" Value="True"/>
               </MultiDataTrigger.Conditions>
               <Setter TargetName="RootBorder" Property="Background" Value="{DynamicResource DarkNeonCyanBrush}"/>
               <Setter TargetName="RootBorder" Property="BorderBrush" Value="{DynamicResource DarkNeonCyanBrush}"/>
               <Setter Property="Foreground" Value="{DynamicResource InverseTextForegroundBrush}"/>
           </MultiDataTrigger>
           <MultiDataTrigger>
               <MultiDataTrigger.Conditions>
                   <Condition Binding="{Binding IsPressed, RelativeSource={RelativeSource Self}}" Value="True"/>
                   <Condition Binding="{Binding IsSelected}" Value="False"/>
               </MultiDataTrigger.Conditions>
               <Setter TargetName="StateOverlay" Property="Background" Value="{DynamicResource StatePressedOverlayBrush}"/>
           </MultiDataTrigger>
           <MultiDataTrigger>
               <MultiDataTrigger.Conditions>
                   <Condition Binding="{Binding IsPressed, RelativeSource={RelativeSource Self}}" Value="True"/>
                   <Condition Binding="{Binding IsSelected}" Value="True"/>
               </MultiDataTrigger.Conditions>
               <Setter TargetName="RootBorder" Property="Opacity" Value="0.82"/>
           </MultiDataTrigger>
       </ControlTemplate.Triggers>
   </ControlTemplate>
   ```
3. **Dark / Light 両テーマでの視認性検証必須**: 新規作成・変更時は `ControlTemplate.Triggers` に無条件 `IsMouseOver` 背景上書きがなく、`StateOverlay` による非選択ホバー／押下と選択中アクセントホバー／押下が分離されていることを XAML 構造テストまたは実 WPF テストで検証する。

---

## 3. XAML 実装時のパフォーマンス参照（仕様書本文へは重複記載しない）

XAML 実装時は、非機能詳細設計（[00_共通パフォーマンス設計方針.md](../../設計/詳細設計/非機能設計/00_共通パフォーマンス設計方針.md) / [非機能設計書インデックス](../../設計/詳細設計/非機能設計/index.md)）に定められた UI 仮想化 4 属性・非表示要素の `Visibility="Collapsed"`・高負荷エフェクト排除・画像 `Freeze()` 等の規約を遵守してください（画面設計 UI 仕様書本文へ重複記載する必要はありません）。

---

## 4. マークダウン記述と図表のルール

### 4.1 Mermaid 構文の特殊文字クォート規則
パースエラー防止のため、サブグラフ名やノードラベル内に `()` `[]` `{}` `:` `;` `#` `<br/>` `+` `-` `*` `/` `%` を含む場合は、必ずダブルクォート `["..."]` で保護する：

```mermaid
%% Good:
flowchart LR
    subgraph Surfaces ["サーフェス層 (Surfaces)"]
        W["WindowBackgroundBrush<br/>ウィンドウ背景"]
    end
%% Bad: subgraph Surfaces [サーフェス層 (Surfaces)] / W[WindowBackgroundBrush<br>ウィンドウ背景]
```

### 4.2 As-Is 記述の徹底
画面設計 UI 仕様書は CLDD の異本（As-Is）であるため、未実装の予定機能や願望を混在させず、現在の実実装における構成・トークン適用・インタラクションを客観的・正確に記述すること。
