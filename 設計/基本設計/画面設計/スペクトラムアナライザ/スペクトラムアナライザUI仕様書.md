# スペクトラムアナライザ UI仕様書

## 1. 概要 (Overview)

再生音声の周波数帯域ごとの強度を下部に表示する。対象は `SpectrumAnalyzer.SpectrumValues`（#774 で `PlayerControlViewModel` から `SpectrumAnalyzerViewModel` へ責務分離）。

## 2. 実装イメージ（モックアップ）

### 2.1 ASCIIモックアップ

```text
【格納時 (高さ22px)】
+--------------------------------------------------------------------------------------------------------------------+
|                                              [▲] SPECTRUM ANALYZER                                                 |
+--------------------------------------------------------------------------------------------------------------------+

【展開時 (ハンドル22px + パネル140px)】
+--------------------------------------------------------------------------------------------------------------------+
|                                              [▼] SPECTRUM ANALYZER                                                 |
| +----------------------------------------------------------------------------------------------------------------+ |
| | 60Hz         250Hz         500Hz         1kHz          4kHz          16kHz                                     | |
| |                                     ▄█                                                                         | |
| |                         ▄█         ███▄                                                                        | |
| |                  ▄█    ████       █████▄       ▄█                                                              | |
| |                 ████  ██████     ████████     ████  ▄█                                                         | |
| |          ▄█    ██████████████   ██████████▄  ██████████  ▄█                                                    | |
| | ▄█      ████  ████████████████▄█████████████████████████████▄      ▄█                                          | |
| |████▄▄▄▄███████████████████████████████████████████████████████▄▄▄▄████                                         | |
| +----------------------------------------------------------------------------------------------------------------+ |
+--------------------------------------------------------------------------------------------------------------------+
```

### 2.2 Figmaモックアップ
- [Figmaデザイン（準備中 / 別タスクにて作成予定）](#)

## 3. 画面配置とペインレイアウト

`MainWindow.xaml` の最下行（`Grid.Row="2"`）に専用 UserControl `SpectrumAnalyzerDrawerView.xaml` を配置する。
- **ヘッダーバー（高さ `24px`）**: 左に FFT 解析スペック（`FftSpecText`）および支配周波数・音階名（`PeakFrequencyText`）、中央に開閉ハンドルボタン（`"SPECTRUM ANALYZER"`）と表示モード切替チップ（`BAR` / `M/S` / `SPEC`）、右にクイックオプション（`PEAK` / `dB`）・Momentary LUFS 数値・CLIP カウンタボタン（0 超過時は赤系警告ハイライト、クリックで `ResetAudioClipCountCommand`）・歯車クイック設定ポップアップ（各ペイン／オプション ON/OFF・モード切替・背景の不透明度スライダー `0%〜100%` を即時保存、#664）を配置する。
- **アニメーション開閉パネル (`SpectrumSlidePanel`)**: 高さ `0px`（格納時）／`140px`（展開時）。内部は 3 ペイン構成（左ペイン `236px`: `GoniometerControl` 96×96px 残像ベクトルスコープ・位相相関バー・L/R 縦型 Peak & RMS メーター・クレストファクター DR 数値＆状態バッジ、中央スペクトラム `* / MaxWidth=768px`、右ペイン `252px`: `SIGNAL PATH` 経路バッジ＆`BIT-EXACT`/`RESAMPLED` 状態バッジ・リミッター GR 減衰バー・スペクトル重心・3 帯域エネルギー比率スタックバー）とし、コントロール幅が `1100px` 未満のとき、または各ペイン表示設定 OFF 時は対象ペインを `Collapsed` にして中央スペクトラムの視認性を保つ。
- **中央スペクトラム (`SpectrumCanvasControl`)**: 上部に 6 分割周波数ラベル（`60Hz`, `250Hz`, `500Hz`, `1kHz`, `4kHz`, `16kHz`／ハイレゾ時 `20kHz`）、その下にカスタム `FrameworkElement` 描画領域（dB 水平グリッド `0/-20/-40/-60dB`、ピークホールド残像キャップ、`Bars` / `MidSide` / `Spectrogram` 3 モード）を配置する。

## 4. デザイントークンの適用

スペクトラムアナライザは、**テーマ連動する外殻 UI（ヘッダーバー・クイック設定ポップアップ）**に標準テーマトークンを、**テーマ非追従の暗色計器コンソール（展開パネル内の計測器・警告バッジ）**に専用リソース辞書 [`SpectrumAnalyzerResources.xaml`](../../../../AudioEffector/Presentation/Themes/SpectrumAnalyzerResources.xaml) を適用します。

### 4.1 テーマ連動トークン（ヘッダーバー・クイック設定ポップアップ）

| トークン名 | カラー見本 (Preview / Dark) | Dark Hex | Light Hex | 用途 |
| :--- | :---: | :--- | :--- | :--- |
| `ControlBackgroundBrush` | <span style="background-color:#232934;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #232934</span> | `#232934` | `#FFFFFF` | 開閉ハンドルヘッダーバー背景 |
| `PanelBackgroundBrush` | <span style="background-color:#1B2028;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #1B2028</span> | `#1B2028` | `#EAEAEA` | クイック設定ポップアップ背景 |
| `ControlBackgroundHighlightBrush` | <span style="background-color:#2F3746;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #2F3746</span> | `#2F3746` | `#F0F0F0` | モード切替チップホバー・オプションチップ選択背景 |
| `BorderBrush` | <span style="background-color:#1B2028;color:#343E4E;padding:2px 8px;border-radius:3px;border:2px solid #343E4E;">■ #343E4E</span> | `#343E4E` | `#CCCCCC` | ヘッダーバー上端境界線・ポップアップ外枠 |
| `TextForegroundBrush` | <span style="background-color:#1B2028;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #F0F4F8</span> | `#F0F4F8` | `#1E1E1E` | 支配周波数テキスト・選択中チップ・ポップアップ本文 |
| `MutedTextForegroundBrush` | <span style="background-color:#1B2028;color:#718096;padding:2px 8px;border-radius:3px;">■ #718096</span> | `#718096` | `#606060` | 開閉ハンドル文字・FFTスペック・非選択チップ文字 |

### 4.2 計器専用固定トークン（`SpectrumAnalyzerResources.xaml`）

暗色計器コンソール内の計測視認性を Dark / Light 両テーマで一定に保つため、`SpectrumAnalyzerDrawerView.xaml` および `App.xaml` にマージした [`SpectrumAnalyzerResources.xaml`](../../../../AudioEffector/Presentation/Themes/SpectrumAnalyzerResources.xaml) から全 30 ペア（Color / Brush）の専用トークンを参照します（全件定義は [01_デザイントークン仕様書.md](../../デザインシステム/01_デザイントークン仕様書.md) 2.3 節を参照）。

| 代表トークン名 | カラー見本 (Preview) | 固定 Hex | 用途 |
| :--- | :---: | :--- | :--- |
| `SpectrumBackdropBrush` | <span style="background-color:#0A0D14;color:#F1F5F9;padding:2px 8px;border-radius:3px;border:1px solid #334155;">■ #0A0D14</span> | `#0A0D14` | 計器パネル背面オーバーレイ (`SpectrumBackgroundOverlay`) |
| `SpectrumClipBackgroundBrush` | <span style="background-color:#DC2626;color:#FFFFFF;padding:2px 8px;border-radius:3px;">■ #DC2626</span> | `#DC2626` | CLIP 警告ボタン背景 |
| `SpectrumPhasePositiveBarBrush` | <span style="background-color:#10B981;color:#0A0D14;padding:2px 8px;border-radius:3px;">■ #10B981</span> | `#10B981` | 位相相関プラス側（同相）バー |
| `SpectrumPhaseNegativeBarBrush` | <span style="background-color:#EF4444;color:#FFFFFF;padding:2px 8px;border-radius:3px;">■ #EF4444</span> | `#EF4444` | 位相相関マイナス側（逆相警告）バー |
| `SpectrumLimiterActiveBrush` | <span style="background-color:#F59E0B;color:#0A0D14;padding:2px 8px;border-radius:3px;">■ #F59E0B</span> | `#F59E0B` | リミッター GR 減衰バー・作動インジケータ |
| `SpectrumLowBandBrush` / `SpectrumMidBandBrush` / `SpectrumHighBandBrush` | <span style="background-color:#38BDF8;color:#0A0D14;padding:2px 6px;border-radius:3px;">■ LOW</span> <span style="background-color:#34D399;color:#0A0D14;padding:2px 6px;border-radius:3px;">■ MID</span> <span style="background-color:#FBBF24;color:#0A0D14;padding:2px 6px;border-radius:3px;">■ HIGH</span> | `#38BDF8` / `#34D399` / `#FBBF24` | 3 帯域エネルギー比率スタックバー・凡例 |
| `SpectrumLabelForegroundBrush` / `SpectrumValuePrimaryForegroundBrush` | <span style="background-color:#0A0D14;color:#94A3B8;padding:2px 6px;border-radius:3px;">■ #94A3B8</span> <span style="background-color:#0A0D14;color:#F1F5F9;padding:2px 6px;border-radius:3px;">■ #F1F5F9</span> | `#94A3B8` / `#F1F5F9` | 計器ラベル・主要計測数値テキスト |

開閉ラベル `"SPECTRUM ANALYZER"` は `9pt / Bold`、周波数ラベルは `10pt / SemiBold`。バーは幅 `6px`、最小高 `3px`、最大高 `80px`（クランプ上限 `78.0`）、角丸 `3,3,1,1`、枠線 `1px`。

## 5. 構成要素と共通コントロール

- `SpectrumAnalyzer.IsSpectrumVisible` でパネルを開閉し、`IsPlaying = True` のときバーを表示する。
- 背景は独自のアルバムアート固定レイヤーおよびリアルタイム `BlurEffect Radius="30"` を撤去し、ルート `Grid` および `SpectrumSlidePanel` を `Transparent` とする（#664）。`MainWindow.xaml` の共通タブ背景レイヤー（`TabBackgroundLayer`、`Grid.Row="1" Grid.RowSpan="2"`）の下部分がシームレスに連続表示され、`SpectrumSlidePanel` 背面の `SpectrumBackgroundOverlay`（計器専用トークン `SpectrumBackdropBrush` / `#0A0D14`、不透明度 `SpectrumAnalyzer.SpectrumBackgroundOverlayOpacity = 1.0 - SpectrumBackgroundOpacity`）で透過度を制御する（メインタブ背景非表示 `IsTabBackgroundVisible == False` 時も `SpectrumBackdropBrush` 不透明とし、ダーク／ライト両テーマで左右計測パネルおよびバーの視認性を保護）。
- 各バー・ピークホールド・Mid/Side 重ね合わせ・ウォーターフォールはカスタム `FrameworkElement`（`SpectrumCanvasControl`）の `OnRender(DrawingContext)` と事前フリーズ済み `Pen`/`Brush`（アルバムアートのドミナントカラーから動的生成された `SpectrumBarBrush` / `SpectrumBorderBrush` を連動）および `WriteableBitmap` 行シフトで描画する。

## 6. アニメーションとインタラクション

- ハンドルクリックで `SpectrumAnalyzer.ToggleSpectrumCommand` を実行。開く際は `300ms`、閉じる際は `250ms` の高さアニメーションを行う。
- 右側パネルが最大化表示されている場合は、スペクトラムの開閉に連動して右側アルバムアートの寸法（`260px` ⇔ `330px`）および左カラム幅（`340px` ⇔ `380px`）もアニメーション追従する。
- 機器転送画面（`ViewType.DeviceSync`）へ遷移した際は、自動的に `IsSpectrumVisible = false` となって格納される。

## 7. パフォーマンス最適化要件

64本の固定要素であるためコレクションのUI仮想化は対象外。FFT更新は `SpectrumAnalyzerViewModel` で約30fps（`1000 / 30 ms`）にスロットリングし、非表示・停止・最小化時は解析を完全休止する。中央描画は `SpectrumCanvasControl` による単一要素 `OnRender` 描画とし、事前確保配列・DPI別キャッシュ済み `FormattedText`・フリーズ済み `Pen`/`Brush`・`WriteableBitmap` 行シフトを用いて 30fps 更新時のレイアウト再計算および GC 発生を極小化するとともに、`DropShadowEffect` や `VisualBrush`（水面反射）は一切使用しない（詳細: [02_WPF仮想化・レンダリング軽量化.md](../../../詳細設計/非機能設計/02_WPF仮想化・レンダリング軽量化.md)）。

## 8. 関連Issue・仕様書

- [SpectrumAnalyzerDrawerView.xaml](../../../../AudioEffector/Presentation/Views/SpectrumAnalyzerDrawerView.xaml)
- [SpectrumAnalyzerResources.xaml](../../../../AudioEffector/Presentation/Themes/SpectrumAnalyzerResources.xaml)
- [MainWindow.xaml](../../../../AudioEffector/Presentation/Views/MainWindow.xaml)
- [ユースケース](../../ユースケース/01_楽曲再生・再生制御.md)
- [主要オブジェクト一覧](../../主要オブジェクト/index.md)
- [デザイントークン](../../デザインシステム/01_デザイントークン仕様書.md)・[共通コントロール](../../デザインシステム/02_共通コントロールスタイル仕様書.md)
- [コードビハインド](../../../../AudioEffector/Presentation/Views/MainWindow.xaml.cs)
- [MainViewModel](../../../../AudioEffector/Presentation/ViewModels/MainViewModel.cs) / [SpectrumAnalyzerViewModel](../../../../AudioEffector/Presentation/ViewModels/SpectrumAnalyzerViewModel.cs)
- 関連Issue（設計経緯）: [#51](https://github.com/taketonnbo/Audio_Effector/issues/51)、[#87](https://github.com/taketonnbo/Audio_Effector/issues/87)、[#664](https://github.com/taketonnbo/Audio_Effector/issues/664)（メインタブ共通背景レイヤーの下部連動・リアルタイム `BlurEffect` 撤去・背景不透明度スライダー追加）、[#746](https://github.com/taketonnbo/Audio_Effector/issues/746)（計器専用リソース辞書 `SpectrumAnalyzerResources.xaml` への分離）、[#748](https://github.com/taketonnbo/Audio_Effector/issues/748)（デザイントークン仕様書および UI 仕様書の同期）、[#774](https://github.com/taketonnbo/Audio_Effector/issues/774)（`SpectrumAnalyzerViewModel` への責務分離）、[#815](https://github.com/taketonnbo/Audio_Effector/issues/815)（スペクトラム表示設定の Presentation 層 `IUiSettingsService` / `UiSettings` 分離）
