# スペクトラムアナライザ UI仕様書

- **対応する原典（Canon）**: [楽曲再生・再生制御 原典](../../../原典/機能要件/01_楽曲再生・再生制御.md) / [設定・カスタマイズ 原典](../../../原典/機能要件/10_設定・カスタマイズ.md)
- **実装ファイル**: `SpectrumAnalyzerDrawerView.xaml` / `SpectrumAnalyzerDrawerView.xaml.cs` / `SpectrumAnalyzerViewModel.cs`

## 1. 概要

再生音声のリアルタイム周波数スペクトラム、ステレオ位相・音量計測、およびシグナルパス情報をメインウィンドウ最下部に表示する開閉式ドロワーパネルです。
対象は `SpectrumAnalyzerViewModel` が保持する FFT 解析・計測データであり、`DataContext` には親 `MainWindow` の `MainViewModel`（各バインディングは `SpectrumAnalyzer.*` および再生・背景状態プロパティ）を使用します。

## 2. 画面イメージ（ASCII モックアップ）

```text
【格納時（ヘッダーバー 24px のみ）】
+------------------------------------------------------------------------------------------------------------+
| [FFT Spec] [Peak Freq]                 [▲ SPECTRUM ANALYZER]                                               |
+------------------------------------------------------------------------------------------------------------+

【展開時（ヘッダーバー 24px + 3 ペイン計器パネル 140px）】
+------------------------------------------------------------------------------------------------------------+
| [FFT Spec] [Peak Freq]   [▼ SPECTRUM ANALYZER] [BAR][M/S][SPEC]        [PEAK][dB] | [-14.2 LUFS][CLIP 0][⚙]|
+-------------------------+--------------------------------------------------+-------------------------------+
|  (Goniometer)  | L | R  |  60Hz   250Hz   500Hz   1kHz    4kHz   16k/20kHz | SIGNAL PATH       [BIT-EXACT] |
|    [88x88]     | █ | █  |                       ▄█                         | [Source] → [DSP] → [Output]   |
|                | █ | █  |          ▄█          ███▄        ▄█              | LIMITER GR     | CENTROID     |
| [-1 ===|=== +1]| █ | █  |  ▄█     ████   ▄█   ██████  ▄█  ████   ▄█        | [====----]     |  1.8 kHz     |
|  PEAK / RMS / CREST(DR) | ████▄▄▄███████████▄██████████████████▄████       | L 34%     M 42%      H 24%    |
|  [WIDE / NORM / LOUD]   | ──────────────────────────────────────────────── | [=======|==========|======]   |
+-------------------------+--------------------------------------------------+-------------------------------+
```

## 3. 画面配置とペインレイアウト

- **配置位置**: `MainWindow.xaml` の下部行（`Grid.Row="2"`）に常駐配置する `UserControl`。ルート `Grid` は 2 行構成（`Row 0 (Auto)`: ヘッダーバー、`Row 1 (Auto)`: 開閉アニメーションパネル `SpectrumSlidePanel`）。クリーン起動時は展開状態（ON、`IsSpectrumVisible = true`）を既定とする。
- **ヘッダーバー（高さ `24px`, 3 列 `Grid`: `* / Auto / *`）**:
  - **左列**: `ShowSpectrumHeaderTelemetry == true` のとき FFT 解析スペック（`FftSpecText`）と支配ピーク周波数（`PeakFrequencyText`）を表示。
  - **中央列**: 開閉ハンドルボタン（矢印アイコン＋`SPECTRUM ANALYZER`）、および展開時のみ表示する表示モード切替チップ（`BAR` / `M/S` / `SPEC`）。
  - **右列（展開時のみ表示）**: クイックオプション（`PEAK` / `dB`）、ヘッダー計測スロット（`MomentaryLufsText`・`CLIP` カウンタボタン）、およびクイック設定歯車トグル（`SpectrumSettingsButton`）＋上方向展開 `Popup`（モード切替 3 種、各オプション・ペイン表示チェックボックス 5 種、背景不透明度スライダー `0%〜100%`）。
- **展開パネル（`SpectrumSlidePanel`：格納時 `0px` / 展開時 `140px`, 3 列 `Grid`: `236px / * / 252px`）**:
  - **左ペイン（`LeftMeterPane`, 幅 `236px`）**: 3 列構成（`96px / 34px / *`）で、`GoniometerControl`（`88×88px`）＋位相相関バー（`-1`〜`+1`）、L/R 独立縦型 Peak & RMS メーター（高さ `96px`, ピークホールド線付き）、数値カード（`PEAK dBFS` / `RMS dBFS` / `CREST (DR)` 値および状態バッジ）。
  - **中央ペイン（`*`, `MaxWidth="768"`）**: 上段（`18px`）に 6 分割周波数ラベル（`60Hz`, `250Hz`, `500Hz`, `1kHz`, `4kHz`, `TopFrequencyLabel`）、下段にベースラインおよび `SpectrumCanvasControl`（`Bars` / `MidSide` / `Spectrogram` 描画）。
  - **右ペイン（`RightTelemetryPane`, 幅 `252px`）**: 3 行構成で、`SIGNAL PATH` 経路チップ（`Source → DSP → Output`）＋状態バッジ（`BIT-EXACT` / `RESAMPLED` 等）、`LIMITER GR` 減衰バー＋`CENTROID`（スペクトル重心）、3 帯域エネルギー比率（`L / M / H` 割合と 3 分割スタックバー）。
- **レスポンシブ退避**: コントロール実幅が `1100px` 未満（`SidePaneCollapseWidthThreshold`）のとき、または各ペイン表示設定 OFF のときは対象ペインを `Collapsed`・列幅 `0` にして中央スペクトラム領域を確保する。

## 4. 適用するデザインシステム要素

- **サーフェス区分**:
  - **不透明維持サーフェス（外殻 UI）**: ヘッダーバー（`ControlBackgroundBrush` / `BorderBrush`）およびクイック設定 `Popup`（`PanelBackgroundBrush` / `BorderBrush`, 角丸 `6px`）は標準テーマトークンで不透明維持。
  - **計器専用暗色サーフェス（展開パネル内部）**: 展開パネル背面の `SpectrumBackgroundOverlay` はテーマ非追従の例外リソース辞書 `SpectrumAnalyzerResources.xaml`（`SpectrumBackdropBrush`）を用い、カスタムタブ背景表示中のみ不透明度を `SpectrumBackgroundOverlayOpacity`（メインタブ背景非表示時は不透明度 `1.0` 固定）へ連動させる。
- **主要カラートークン**:
  - 標準テーマトークン（外殻 UI）: `ControlBackgroundBrush`, `PanelBackgroundBrush`, `BorderBrush`, `TextForegroundBrush`, `MutedTextForegroundBrush`, `StateHoverOverlayBrush`, `StateSelectedOverlayBrush`, `StatePressedOverlayBrush`（`ModeChipButtonStyle`・`OptionChipToggleStyle`・開閉ハンドル・非クリップ時 `CLIP` ボタンの `StateOverlay` 重ね掛け）
  - 計器専用固定トークン（`SpectrumAnalyzerResources.xaml`）: `SpectrumBackdropBrush`, `SpectrumDividerBrush`, `SpectrumMeterTrackBrush`, `SpectrumRmsOverlayBrush`, `SpectrumPeakHoldLineBrush`, `SpectrumPhaseTrackBrush`, `SpectrumPhaseCenterLineBrush`, `SpectrumPhasePositiveBarBrush`, `SpectrumPhaseNegativeBarBrush`, `SpectrumPhasePositiveTextBrush`, `SpectrumPhaseNegativeTextBrush`, `SpectrumClipBackgroundBrush`, `SpectrumClipBorderBrush`, `SpectrumClipHoverBackgroundBrush`, `SpectrumLimiterActiveBrush`, `SpectrumLowBandBrush`, `SpectrumMidBandBrush`, `SpectrumHighBandBrush`, `SpectrumStatusGoodBadgeBrush`, `SpectrumStatusNormalBadgeBrush`, `SpectrumStatusWarnBadgeBrush`, `SpectrumStatusNeutralBadgeBrush`, `SpectrumChipBackgroundBrush`, `SpectrumArrowForegroundBrush`, `SpectrumSignalOutputForegroundBrush`, `SpectrumLabelForegroundBrush`, `SpectrumValuePrimaryForegroundBrush`, `SpectrumValueSecondaryForegroundBrush`, `SpectrumValueHighlightForegroundBrush`, `SpectrumBadgeForegroundBrush`
  - アルバムアート連動動的ブラシ: `SpectrumBarBrush` / `SpectrumBorderBrush`（中央スペクトラム・ベースライン・Goniometer アクセント・L/R ピークメーター）
- **ローカルスタイル**: `ModeChipButtonStyle`（表示モードチップ：`Tag` バインディング＋`StateOverlay` による非選択ホバー・選択中・押下表現）, `OptionChipToggleStyle`（`PEAK` / `dB` / 歯車トグル：`StateOverlay` による非選択ホバー・選択中・押下表現）。
- **アイコンアセット**: `Presentation/Themes/Icons.xaml`（Google Material Symbols `Outlined`）から開閉矢印 `IconKeyboardArrowDown` / `IconKeyboardArrowUp` を参照する。

## 5. 構成要素と状態表現

- **開閉ハンドル矢印**: `IsSpectrumVisible == true` で下向き矢印、`false` で上向き矢印へ切り替わる（ホバー／押下は `StateOverlay` へ `StateHoverOverlayBrush` / `StatePressedOverlayBrush`）。展開時のみモードチップ・オプション群・歯車ボタンを表示する。
- **CLIP カウンタボタン**: 通常時（`HasAudioClip == false`）は透明背景・`BorderBrush` 枠・`MutedTextForegroundBrush` 文字とし、ホバー／押下時は `StateOverlay` へ `StateHoverOverlayBrush` / `StatePressedOverlayBrush` を重ね掛けする。`HasAudioClip == true` では計器専用固定トークン（`SpectrumClipBackgroundBrush` / `SpectrumClipBorderBrush` / `SpectrumBadgeForegroundBrush`）へ強調し、ホバー時は `MultiDataTrigger` により `SpectrumClipHoverBackgroundBrush`（例外維持）へ切り替える。
- **計測ステータスバッジと警告表示**:
  - 位相相関数値は `IsPhaseNegative == true` で `SpectrumPhaseNegativeTextBrush` へ切り替え、逆相バーを中央から左へ伸長させる。
  - `CREST (DR)` バッジは `WIDE`（Good）/ `NORM`（Normal）/ `LOUD`（Warn）/ その他（Neutral）で背景トークンを切り替える。
  - `SIGNAL PATH` バッジは空文字時 `Collapsed`、`IsSignalPathBitExact`（Good）/ `IsSignalPathResampled`（Warn）/ その他（Neutral）で強調色を切り替える。
  - `LIMITER GR` 数値は `IsLimiterGrActive == true` で `SpectrumLimiterActiveBrush` へ切り替える。
- **周波数ラベルと dB グリッド余白**: 再生中（`IsPlaying == true`）のみ 6 分割周波数ラベルを表示し、`ShowDbGrid` の ON/OFF に応じて左マージン（`32px` / `4px`）を切り替えて `SpectrumCanvasControl` の目盛幅と整列させる。

## 6. インタラクション

- **操作トリガー**:
  - ヘッダー中央の開閉ハンドルクリックで `SpectrumAnalyzer.ToggleSpectrumCommand` を実行する。
  - `BAR` / `M/S` / `SPEC` ボタン（およびポップアップ内 `64-Bar` / `Mid/Side` / `Waterfall` ボタン）で `SetSpectrumDisplayModeCommand` を実行し表示モードを切り替える。各モード・オプション（`PEAK` / `dB`）・瞬間音量（`Momentary LUFS`）・`CLIP` カウンタには専門用語の意味が直感的に分かる日本語ツールチップ（例: 「中央成分（Mid）と左右成分（Side）を2色で重ねて表示」「瞬間音量（Momentary LUFS・聴感補正あり）」「音割れ（0 dBFS 超過）の検出回数（クリックでリセット）」）を設定する。
  - `PEAK` / `dB` トグルおよび歯車ポップアップ内の各チェックボックス・背景不透明度スライダーで表示カスタマイズを即時反映する（ポップアップ外クリックで自動クローズ `StaysOpen="False"`）。
  - `CLIP` カウンタボタンクリックで `ResetAudioClipCountCommand` を実行しクリップ回数をリセットする。
  - `SIGNAL PATH` ブロックのホバーで詳細ツールチップ（`SignalPathDetailToolTip`）を表示する。
- **画面間連携**:
  - 右側パネル最大化時は開閉に連動して右側アルバムアートおよび左カラム幅が追従し、機器転送画面（`ViewType.DeviceSync`）へ遷移した際は自動格納される。
