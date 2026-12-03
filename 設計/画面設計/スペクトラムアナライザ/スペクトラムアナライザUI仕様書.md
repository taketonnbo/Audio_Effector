# スペクトラムアナライザ UI仕様書

## 1. 概要 (Overview)

再生音声の周波数帯域ごとの強度を下部に表示する。対象はPlayerControl.SpectrumValues。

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

| トークン名 | カラー見本 (Preview) | カラーコード | 用途 |
| :--- | :---: | :--- | :--- |
| `PanelBackgroundBrush` | <span style="background-color:#1B2028;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #1B2028</span> | `#1B2028` | 開閉ハンドルバー背景 |
| `MutedTextForegroundBrush` | <span style="background-color:#718096;color:#161920;padding:2px 8px;border-radius:3px;">■ #718096</span> | `#718096` | ハンドル文字・周波数ラベル |
| `NeonCyanBrush` | <span style="background-color:#00FFFF;color:#161920;padding:2px 8px;border-radius:3px;">■ #00FFFF</span> | `#00FFFF` | ハンドルホバー時の文字・矢印アクセント |

開閉ラベル `"SPECTRUM ANALYZER"` は `9pt / Bold`、周波数ラベルは `10pt / SemiBold`。バーは幅 `6px`、最小高 `3px`、最大高 `80px`（クランプ上限 `78.0`）、角丸 `3,3,1,1`、枠線 `1px`。

## 5. 構成要素と共通コントロール

- `PlayerControl.IsSpectrumVisible` でパネルを開閉し、`IsPlaying = True` のときバーを表示する。
- 背景は独自のアルバムアート固定レイヤーおよびリアルタイム `BlurEffect Radius="30"` を撤去し、ルート `Grid` および `SpectrumSlidePanel` を `Transparent` とする（#664）。`MainWindow.xaml` の共通タブ背景レイヤー（`TabBackgroundLayer`、`Grid.Row="1" Grid.RowSpan="2"`）の下部分がシームレスに連続表示され、`SpectrumSlidePanel` 背面の `SpectrumBackgroundOverlay`（暗色計測器サーフェス `#0A0D14`、不透明度 `PlayerControl.SpectrumBackgroundOverlayOpacity = 1.0 - SpectrumBackgroundOpacity`）で透過度を制御する（メインタブ背景非表示 `IsTabBackgroundVisible == False` 時も `#0A0D14` 不透明とし、ダーク／ライト両テーマで左右計測パネルおよびバーの視認性を保護）。
- 各バー・ピークホールド・Mid/Side 重ね合わせ・ウォーターフォールはカスタム `FrameworkElement`（`SpectrumCanvasControl`）の `OnRender(DrawingContext)` と事前フリーズ済み `Pen`/`Brush`（アルバムアートのドミナントカラーから動的生成された `SpectrumBarBrush` / `SpectrumBorderBrush` を連動）および `WriteableBitmap` 行シフトで描画する。

## 6. アニメーションとインタラクション

- ハンドルクリックで `PlayerControl.ToggleSpectrumCommand` を実行。開く際は `300ms`、閉じる際は `250ms` の高さアニメーションを行う。
- 右側パネルが最大化表示されている場合は、スペクトラムの開閉に連動して右側アルバムアートの寸法（`260px` ⇔ `330px`）および左カラム幅（`340px` ⇔ `380px`）もアニメーション追従する。
- 機器転送画面（`ViewType.DeviceSync`）へ遷移した際は、自動的に `IsSpectrumVisible = false` となって格納される。

## 7. パフォーマンス最適化要件

64本の固定要素であるためコレクションのUI仮想化は対象外。FFT更新は `PlayerControlViewModel` で約30fps（`1000 / 30 ms`）にスロットリングし、非表示・停止・最小化時は解析を完全休止する。中央描画は `SpectrumCanvasControl` による単一要素 `OnRender` 描画とし、事前確保配列・DPI別キャッシュ済み `FormattedText`・フリーズ済み `Pen`/`Brush`・`WriteableBitmap` 行シフトを用いて 30fps 更新時のレイアウト再計算および GC 発生を極小化するとともに、`DropShadowEffect` や `VisualBrush`（水面反射）は一切使用しない（詳細: [02_WPF仮想化・レンダリング軽量化.md](../../詳細設計/速度改善/02_WPF仮想化・レンダリング軽量化.md)）。

## 8. 関連Issue・仕様書

- [MainWindow.xaml](../../../AudioEffector/Presentation/Views/MainWindow.xaml)
- [ユースケース](../../ユースケース/01_楽曲再生・再生制御.md)
- [主要オブジェクト一覧](../../主要オブジェクト/index.md)
- [デザイントークン](../../デザインシステム/01_デザイントークン仕様書.md)・[共通コントロール](../../デザインシステム/02_共通コントロールスタイル仕様書.md)
- [コードビハインド](../../../AudioEffector/Presentation/Views/MainWindow.xaml.cs)
- [MainViewModel](../../../AudioEffector/Presentation/ViewModels/MainViewModel.cs)
- 関連Issue（設計経緯）: [#51](https://github.com/taketonnbo/Audio_Effector/issues/51)、[#87](https://github.com/taketonnbo/Audio_Effector/issues/87)、[#664](https://github.com/taketonnbo/Audio_Effector/issues/664)（メインタブ共通背景レイヤーの下部連動・リアルタイム `BlurEffect` 撤去・背景不透明度スライダー追加）
- テーマトークン同期（#746）: `SpectrumAnalyzerDrawerView.xaml` 内の計器コンソール固定色 65 件を専用リソース辞書 `SpectrumAnalyzerResources.xaml`（`SpectrumBackdropBrush` 等）へ分離し、同 View および `App.xaml` へマージ。
