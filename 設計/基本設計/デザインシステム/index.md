# Audio Effector デザインシステム仕様書

## 1. 理念と設計原則

本デザインシステムは、Audio Effectorにおけるオブジェクト指向UI（OOUI）を支えるビジュアルデザイン・スタイル体系の標準仕様です。
ユーザーが画面内の各要素を見た瞬間に「何であるか（オブジェクトの種別）」「何ができるか（アフォーダンス）」「現在の状態（再生中、選択中、無効等）」を直感的に把握できるよう設計されています。

### 1.1 コア設計原則

1. **オブジェクトの知覚性（High Affordance & Object-First）**:
   - 楽曲（Track）、アルバム（Album）、プレイリスト（Playlist）、機器（Device）などの主要オブジェクトは、形状、階層、アイコン、ホバーフィードバックにより明確に差別化され、直感的な直接操作（クリック、ドラッグ＆ドロップ、右クリック）を促します。
2. **サイバー・モダン・エレガンス（Dark/Light Adaptive × Neon Accent）**:
   - 滑らかな角丸と繊細な境界線をベースに、音楽の躍動感と没入感を高めるチャコール/ダークスレート背景（ダークテーマ）または高コントラストなクリーンサーフェス（ライトテーマ）と、シグネチャーカラーである**ネオンシアン（Dark: `#00FFFF` / Light: `#0078D7` / 固定: `AlwaysNeonCyanBrush #00FFFF`）**を融合します。
3. **モードレス性と視覚的一貫性（Modeless Consistency）**:
   - 画面遷移やパネル開閉によって操作体系やスタイルルールが分断されないよう、タイポグラフィ、余白、カラーパレット、コントロール形状を一元的にトークン化（Design Tokens）し、全画面で共通適用します。
4. **パフォーマンスへの配慮（Lightweight & Performant Rendering）**:
   - ソフトウェアレンダリングによるCPU負荷急増を防ぐため、高負荷エフェクト（動的なDropShadowやBlur）の乱用を排し、GPUアクセラレーションに適したソリッド/リニアグラデーション描画、UI仮想化（Virtualization）、完全描画抑止（`Visibility="Collapsed"` 連動）をデザイン仕様レベルで義務付けます。

---

## 2. ドキュメント構成

本デザインシステムは、以下の仕様書群で構成されます：

| 仕様書 | 内容と役割 |
| :--- | :--- |
| [**01. デザイントークン仕様書**](01_デザイントークン仕様書.md) | カラーパレット（ダーク/ライト両テーマの背景・前景・アクセント・タイトルバー・ステータスバー・スクロールバー・メタリック・透過サーフェス分離・スペクトラム計器専用）、タイポグラフィ、スペーシング、角丸、エレベーション、モーション定義 |
| [**02. 共通コントロールスタイル仕様書**](02_共通コントロールスタイル仕様書.md) | `CommonControlStyles.xaml`（全 27 スタイル）・`ScrollBarResources.xaml`・`TitleBarResources.xaml`・`App.xaml` のグローバル共通スタイル仕様、角丸/余白規約、透過/不透明サーフェス使い分け基準、ダイアログ・トースト・仮想化リスト・コンテキストメニュー標準仕様 |

---

## 3. リソースファイル一覧 (`AudioEffector/Presentation/Themes/`・`App.xaml`)

デザインシステムの実体は [`App.xaml`](../../AudioEffector/App.xaml) の `MergedDictionaries` へ以下の順序で登録されるテーマ・共通スタイル辞書群で構成されます。

| リソースファイル | 役割・定義内容 | 対応仕様書 |
| :--- | :--- | :--- |
| [`DarkTheme.xaml`](../../AudioEffector/Presentation/Themes/DarkTheme.xaml) / [`LightTheme.xaml`](../../AudioEffector/Presentation/Themes/LightTheme.xaml) | Dark / Light 両テーマのセマンティックカラートークン（同一 111 リソースキー）。[`ThemeManager.cs`](../../AudioEffector/Presentation/Themes/ThemeManager.cs) により動的切替 | [01. デザイントークン仕様書](01_デザイントークン仕様書.md) |
| [`CommonControlStyles.xaml`](../../AudioEffector/Presentation/Themes/CommonControlStyles.xaml) | サーフェス・ダイアログ・ボタン・入力欄・コンボボックス・バッジ・タグチップ・タブ/セグメント・リスト行・ユーティリティの共通 27 スタイル | [02. 共通コントロールスタイル仕様書](02_共通コントロールスタイル仕様書.md) |
| [`ScrollBarResources.xaml`](../../AudioEffector/Presentation/Themes/ScrollBarResources.xaml) | 全画面の `ScrollBar` に自動適用される Fluent 風暗黙グローバルスタイル | [02. 共通コントロールスタイル仕様書](02_共通コントロールスタイル仕様書.md) / [スクロールバーUI仕様書](../画面設計/スクロールバー/スクロールバーUI仕様書.md) |
| [`TitleBarResources.xaml`](../../AudioEffector/Presentation/Themes/TitleBarResources.xaml) | カスタムタイトルバー・上部メニューバー・コマンドセンター検索トリガー・状態チップ専用スタイル群 | [02. 共通コントロールスタイル仕様書](02_共通コントロールスタイル仕様書.md) / [タイトルバーUI仕様書](../画面設計/タイトルバー/タイトルバーUI仕様書.md) |
| [`SpectrumAnalyzerResources.xaml`](../../AudioEffector/Presentation/Themes/SpectrumAnalyzerResources.xaml) | スペクトラムアナライザ計器コンソール専用のテーマ非追従固定パレット（30 ペア・60 キー） | [01. デザイントークン仕様書](01_デザイントークン仕様書.md) / [スペクトラムアナライザUI仕様書](../画面設計/スペクトラムアナライザ/スペクトラムアナライザUI仕様書.md) |
| [`App.xaml`](../../AudioEffector/App.xaml) | 上記リソース辞書の統合マージおよびグローバル `IValueConverter` 登録 | 本索引 / [プレゼンテーション層詳細設計書](../詳細設計/アーキテクチャ/プレゼンテーション層詳細設計書.md) |

---

## 4. レイヤー構造（トークンからUIへの展開）

```mermaid
flowchart TD
    subgraph Layer1 ["1. プリミティブトークン (Primitive Tokens)"]
        C_Raw["Raw Colors: #00FFFF, #161920, #F5F5F5..."]
        S_Raw["Raw Sizes: 4px, 8px, 16px..."]
        F_Raw["Font Metrics: 11pt, 13pt, 20pt..."]
    end

    subgraph Layer2 ["2. セマンティックトークン (DarkTheme / LightTheme)"]
        C_Sem["Surface / Foreground / Accent / Semantic / TitleBar / StatusBar / ScrollBar"]
        S_Sem["Spacing Grid 4px / CornerRadius 4-6-8-12"]
        T_Sem["Typography Scale: Display - Micro"]
    end

    subgraph Layer3 ["3. 共通コントロールスタイル (CommonControlStyles / TitleBar / ScrollBar)"]
        SurfStyle["Surface / Dialog Cards"]
        BtnStyle["Button / Icon / RankingRow Styles"]
        InpStyle["TextBox / SearchBox / ComboBox Styles"]
        MiscStyle["Badge / TagChip / Tab / Segment / ListBoxItem / Utility Styles"]
        SysStyle["TitleBar / ScrollBar Global Styles"]
    end

    subgraph Layer4 ["4. 各画面・ビュー (Application Views)"]
        TitleBar["CustomTitleBar & Top Player Bar"]
        Sidebar["Left Sidebar Navigation"]
        Workspace["Center Workspace Views & Dialogs"]
        RightArea["Right NowPlaying / Album Info & Spectrum Area"]
        QueuePanel["Right Overlay PlayQueueSidePanel & StatusBar"]
    end

    Layer1 --> Layer2
    Layer2 --> Layer3
    Layer3 --> Layer4
```

---

## 5. 関連仕様書

- [全体レイアウト・ペイン構成UI仕様書](../画面設計/全体レイアウト・ペイン構成/全体レイアウト・ペイン構成UI仕様書.md)
- [画面遷移・ナビゲーション設計書](../画面設計/画面遷移・ナビゲーション設計書.md)
- [インタラクション標準化ガイドライン](../主要オブジェクト/インタラクション標準化ガイドライン.md)
- [共通パフォーマンス設計方針](../詳細設計/速度改善/00_共通パフォーマンス設計方針.md)（[速度改善インデックス](../詳細設計/速度改善/index.md)）
