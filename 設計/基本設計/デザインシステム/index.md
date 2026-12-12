# Audio Effector デザインシステム仕様書

- **対応する原典（Canon）**: [プロジェクト憲法](../../原典/共通/00_プロジェクト憲法.md)
- **実装正本リソース**: [`DarkTheme.xaml`](../../../AudioEffector/Presentation/Themes/DarkTheme.xaml) / [`LightTheme.xaml`](../../../AudioEffector/Presentation/Themes/LightTheme.xaml) / [`CommonControlStyles.xaml`](../../../AudioEffector/Presentation/Themes/CommonControlStyles.xaml) / [`ScrollBarResources.xaml`](../../../AudioEffector/Presentation/Themes/ScrollBarResources.xaml) / [`TitleBarResources.xaml`](../../../AudioEffector/Presentation/Themes/TitleBarResources.xaml) / [`SpectrumAnalyzerResources.xaml`](../../../AudioEffector/Presentation/Themes/SpectrumAnalyzerResources.xaml) / [`App.xaml`](../../../AudioEffector/App.xaml)

---

## 1. 概要と設計原則

本デザインシステムは、Audio Effector におけるオブジェクト指向 UI（OOUI）を支えるビジュアルデザインおよび WPF スタイル体系の As-Is 正本仕様です。
画面内の各要素について、オブジェクト種別・操作アフォーダンス・現在状態（再生中、選択中、ホバー、フォーカス、無効）を全画面で一貫したルールのもと視覚化します。

### 1.1 コア設計原則

1. **オブジェクトの知覚性（High Affordance & Object-First）**:
   - 楽曲・アルバム・プレイリスト・接続機器などの主要オブジェクトを、サーフェス階層・角丸・枠線・アクセント表示で明確に識別可能とする。
2. **テーマ適応とシグネチャーアクセント（Dark / Light Adaptive）**:
   - `DarkTheme.xaml` と `LightTheme.xaml` で同一キー集合（109 キー）を保持し、[`ThemeManager.cs`](../../../AudioEffector/Presentation/Themes/ThemeManager.cs) により実行時に動的切替する。
   - テーマ背景上のアクセントには `NeonCyanBrush` / `DarkNeonCyanBrush`、暗幕オーバーレイ上には両テーマ共通の不変色 `AlwaysNeonCyanBrush` を使い分ける。
3. **モードレス性と単一正本（Single Source of Truth）**:
   - カラー・タイポグラフィ・スペーシング・角丸・共通コントロールスタイルをリソース辞書群へ一元化し、各画面での色直書きおよび同等スタイルのローカル重複定義を禁止する。
   - 単体再利用コントロール（スクロールバー、共通ダイアログ、非ブロッキングトースト、`MarqueeTextBlock` 等）の視覚スタイル規約は個別画面設計へ分散させず、本デザインシステムで一元管理する。

---

## 2. ドキュメント構成と実装正本リソース

### 2.1 デザインシステム仕様書一覧

| 仕様書 | 担当レイヤーと役割 |
| :--- | :--- |
| [**01. デザイントークン仕様書**](01_デザイントークン仕様書.md) | テーマトークン・透過／不透明サーフェス分離・計器専用例外パレットの使い分け制約および全カテゴリ別トークン定義（カラー、タイポグラフィ、スペーシング、角丸、エレベーション、モーション） |
| [**02. 共通コントロールスタイル仕様書**](02_共通コントロールスタイル仕様書.md) | `CommonControlStyles.xaml`（全 28 スタイル）・`ScrollBarResources.xaml`・`TitleBarResources.xaml`・単体再利用コントロール（ステータスバー部品・`MarqueeTextBlock`・共通ダイアログ・トースト）の使い分け制約およびカテゴリ別スタイル定義 |

### 2.2 実装正本リソース辞書（`App.xaml` マージ順）

デザインシステムの実体は [`App.xaml`](../../../AudioEffector/App.xaml) の `MergedDictionaries` へ以下の順序で登録されます。

| 順 | リソースファイル | 定義内容（As-Is） | 対応仕様書 |
| :---: | :--- | :--- | :--- |
| 1 | [`DarkTheme.xaml`](../../../AudioEffector/Presentation/Themes/DarkTheme.xaml) / [`LightTheme.xaml`](../../../AudioEffector/Presentation/Themes/LightTheme.xaml) | Dark / Light 両テーマのセマンティックトークン（同一 109 キー）。`ThemeManager.cs` により動的差し替え | [01. デザイントークン仕様書](01_デザイントークン仕様書.md) |
| 2 | [`CommonControlStyles.xaml`](../../../AudioEffector/Presentation/Themes/CommonControlStyles.xaml) | サーフェス・ダイアログ・ボタン・入力・バッジ・タブ／セグメント・リスト行・ユーティリティの共通 28 スタイル | [02. 共通コントロールスタイル仕様書](02_共通コントロールスタイル仕様書.md) |
| 3 | [`ScrollBarResources.xaml`](../../../AudioEffector/Presentation/Themes/ScrollBarResources.xaml) | 全画面の `ScrollBar` へ自動適用される Fluent 風暗黙グローバルスタイル（名前付き 5 キー＋暗黙 1 スタイル） | [02. 共通コントロールスタイル仕様書](02_共通コントロールスタイル仕様書.md) |
| 4 | [`TitleBarResources.xaml`](../../../AudioEffector/Presentation/Themes/TitleBarResources.xaml) | カスタムタイトルバー・上部メニューバー・コマンドセンター検索トリガー・状態チップ専用スタイル群（12 スタイル＋3 テンプレート） | [02. 共通コントロールスタイル仕様書](02_共通コントロールスタイル仕様書.md) |
| 5 | [`SpectrumAnalyzerResources.xaml`](../../../AudioEffector/Presentation/Themes/SpectrumAnalyzerResources.xaml) | スペクトラムアナライザ暗色計器コンソール専用のテーマ非追従固定パレット（30 ペア・60 キー） | [01. デザイントークン仕様書](01_デザイントークン仕様書.md) |
| — | [`App.xaml`](../../../AudioEffector/App.xaml) | 上記 5 辞書の統合マージおよびグローバル `IValueConverter` 6 種（`BoolToVis`, `InvertBool`, `IndexConverter`, `IndexIsOddConverter`, `EnumToBool`, `NullToVis`）の登録 | 本索引 |

---

## 3. レイヤー構造（トークンから UI への展開）

```mermaid
flowchart TD
    subgraph Layer1 ["1. 実装正本テーマ値 (DarkTheme / LightTheme / SpectrumAnalyzerResources)"]
        C_Raw["カラー定義・グラデーション・静的シャドウ"]
        S_Raw["4px グリッド余白・標準角丸スケール"]
        F_Raw["タイポグラフィ階層・モーション時間軸"]
    end

    subgraph Layer2 ["2. セマンティックトークン (01_デザイントークン仕様書)"]
        C_Sem["不透明サーフェス / 透過サーフェス / 前景 / アクセント / セマンティック / バー専用 / 計器例外"]
        S_Sem["Spacing (2px-32px) / CornerRadius (0-12, Pill)"]
        T_Sem["Typography (Display-Micro) / Motion (Instant-Slow)"]
    end

    subgraph Layer3 ["3. 共通コントロールスタイル (02_共通コントロールスタイル仕様書)"]
        CommonStyle["CommonControlStyles (全 28 スタイル)"]
        ScrollStyle["ScrollBarResources (暗黙グローバルスタイル)"]
        BarStyle["TitleBarResources / StatusBar 部品"]
        ReusableCtrl["単体再利用部品 (MarqueeTextBlock / 共通ダイアログ / トースト)"]
    end

    subgraph Layer4 ["4. 各画面・ビュー (Presentation/Views)"]
        Views["メインウィンドウ・ワークスペース各画面・拡張パネル・モーダルダイアログ・ミニプレイヤー"]
    end

    Layer1 --> Layer2
    Layer2 --> Layer3
    Layer3 --> Layer4
```
