# イコライザー UI仕様書

## 1. 概要 (Overview)

周波数帯域ごとのゲイン、EQ バイパス（ON/OFF）、A/B 比較スロット、プリアンプ（Auto Gain / ソフトリミッター / 簡易出力ピークメーター）、マスター音量、およびエフェクトプリセットを操作する。対象は `EqualizerPreset` および `AppSettings` のイコライザー設定。

## 2. 実装イメージ（モックアップ）

### 2.1 ASCIIモックアップ

```text
+--------------------------------------------------------------------------------------------------------------------+
| [ EQ ON / BYPASS ]                                                          A/B: [ A ] [ B ]  [ A→B ] [ B→A ]     |
+--------------------------------------------------------------------------------------------------------------------+
| PREAMP     |   31    62   125   250   500    1k    2k    4k    8k   16k   |        VOL                             |
|  0.0 dB    |                                                              |        [＋]                            |
|  [●]  [|]  |   |     |     |     |    [●]    |     |     |     |     |    |         |                              |
|   |   [|]  |   |     |    [●]    |     |    [●]    |     |     |     |    |        [●]                             |
|   |  [CLIP]|   |    [●]    |    [●]    |     |    [●]    |     |     |    |         |                              |
| [x]AutoGain|  [●]    |     |     |     |     |     |    [●]   [●]    |    |         |                              |
| [x]Limiter |   |     |     |     |     |     |     |     |     |    [●]   |        [－]                            |
+--------------------------------------------------------------------------------------------------------------------+
|                      [ Rock            ▼ ]   [ SAVE ]   [ RESET ]   [ DELETE ]                                     |
+--------------------------------------------------------------------------------------------------------------------+
```

### 2.2 Figmaモックアップ
- [Figmaデザイン（準備中 / 別タスクにて作成予定）](#)

## 3. 画面配置とペインレイアウト

`CurrentViewType = Equalizer`、`DataContext` は `MainViewModel.Equalizer`（`EqualizerViewModel`）。
- **上部ツールバー (`Auto`)**: 左側に EQ ON/OFF バイパストグル（`IsEqualizerEnabled` / `BypassStatusText`）、右側に A/B 比較スロット切替ボタン（`SelectSlotCommand`）および A→B / B→A コピーボタン（`CopySlotCommand`）を配置する。
- **スマート自動切替バー (`Auto`)**: ツールバー直下に配置し、「自動切替 ON/OFF」チェックボックス（`IsAutoSwitchEnabled`）、現在の出力機器名、再生中トラックのジャンル／タグ、現在自動適用中のプリセット名・適用理由（タグ優先／ジャンル一致／出力機器既定）、および「自動切替ルール設定」ボタン（`EqualizerAutoSwitchSettingsDialog`）を提供する。
- **中央メイン領域 (`*`)**: 左端に PREAMP パネル（`-12dB`〜`+12dB` 縦スライダー、現在 dB 値、簡易出力ピークメーター、`CLIP` 警告バッジ、`Auto Gain` / `Limiter` チェックボックス）、中央にタブ切替コントロール（「スライダー」タブ：10 バンド周波数スライダー列＋現在 dB 値＋ダブルクリック 0dB リセット / 「カーブ」タブ：`EqualizerCurveControl` による 10 バンド合成周波数特性カーブ・A/B 非アクティブ側ゴーストカーブ・ドラッグ操作・64 バンドスペクトラム重ね合わせ表示＆ON/OFF トグル・ホバー中バンド情報表示）、右端にマスター音量列（`"VOL"`）を配置する。選択タブおよびスペクトラム重ね合わせ ON/OFF は Presentation 層 `UiSettings`（`EqualizerSelectedTab`, `ShowEqualizerSpectrumOverlay`、#815）へ永続化・復元される。
- **下部プリセット領域 (`Auto`)**: 中央寄せでプリセット選択 `ComboBox`、`"SAVE"`、`"RESET"`、`"DELETE"`、`"IMPORT"`（JSON 読込）、`"EXPORT"`（JSON 書出）、および `"AutoEQ"`（`AutoEqImportDialog` による Equalizer APO ParametricEQ / GraphicEQ 形式プロファイル取込・プレビュー）ボタンを配置する。

## 4. デザイントークンの適用

| トークン名 | カラー見本 (Preview) | カラーコード | 用途 |
| :--- | :---: | :--- | :--- |
| `ControlBackgroundBrush` | <span style="background-color:#232934;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #232934</span> | `#232934` | ボタン・ComboBox背景 |
| `ControlBackgroundHighlightBrush` | <span style="background-color:#2F3746;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #2F3746</span> | `#2F3746` | ホバー背景・スライダー未充填レール |
| `TextForegroundBrush` | <span style="background-color:#F0F4F8;color:#161920;padding:2px 8px;border-radius:3px;">■ #F0F4F8</span> | `#F0F4F8` | ボタン・ComboBoxテキスト |
| `SecondaryTextForegroundBrush` | <span style="background-color:#A0AEC0;color:#161920;padding:2px 8px;border-radius:3px;">■ #A0AEC0</span> | `#A0AEC0` | 周波数ラベル・VOL見出し |
| `NeonCyanBrush` | <span style="background-color:#00FFFF;color:#161920;padding:2px 8px;border-radius:3px;">■ #00FFFF</span> | `#00FFFF` | バンドスライダー充填・Thumb |

帯域ラベル `12pt`、縦 `Slider` の最小高さ `250px`、つまみ `10×10px`、レール幅 `4px`。プリセット `ComboBox` は `200×30px`、下部操作 `Button` は `80×30px`、上下の `＋`／`－` ボタンは `30×30px`。

## 5. 構成要素と共通コントロール

- **EQ ON/OFF バイパストグル**: `IsEqualizerEnabled` に双方向バインドし、OFF（`BYPASS`）時は各バンドのスライダー値を保持したまま DSP フィルターを完全バイパスする。選択状態は `DarkNeonCyanBrush` / `InverseTextForegroundBrush` で強調し、`MultiTrigger` によりホバー時の選択ハイライト上書きを防止する。また、タイトルバー右上の EQ 状態チップ（`HeaderStatusText`: `"EQ ON"` / `"EQ OFF"`、`HeaderStatusToolTip`: 現在プリセット名を含む、`ToggleBypassCommand`）ともリアルタイムに双方向同期する（#678）。
- **A/B 比較・コピー**: インメモリの 2 スロット（`A` / `B`）を切り替えて即時 DSP 反映し、`A→B` / `B→A` で 10 バンドゲインを複製する。
- **PREAMP / Auto Gain / Limiter / ピークメーター**: `PreampDb`（`-12`〜`+12 dB`）、`IsAutoGainEnabled`（全バンド最大正ゲインに応じて `-maxGain` へ自動減衰）、`IsLimiterEnabled`（閾値超過時のソフトクリッピング）、および `OutputPeakLevel`（`0.0`〜`1.0`）・`IsClipping`（`CLIP` 赤色バッジ）を提供する。バイパス・プリアンプ・Auto Gain・Limiter の状態は `AppSettings.Equalizer`（`EqualizerSettings`）へ不変更新・永続化・起動時復元される。
- 各バンドの縦スライダー（`NeonVerticalSliderStyle`）の `Gain` 範囲は `-10`〜`+10 dB`。
- 右側のマスター音量スライダー（`NeonVolumeSliderStyle`、充填色 `#008B8B`）の範囲は `0.0`〜`1.0` で、`AppSettings.Playback.Volume` と双方向同期・永続化される。
- プリセット `ComboBox` は `EqualizerApplicationService.GetPresetsAsync` により組み込みプリセットおよび `presets.json` に保存されたカスタムプリセットを表示し、選択中のプリセット名は `AppSettings.Equalizer.LastUsedEffectPreset` に保存・起動時復元される（自動切替ルール設定ダイアログの候補一覧は `SmartTagsApplicationService.GetAllTagNamesAsync` および `LibraryApplicationService.GetPersistedTracksAsync` 経由で取得し、リポジトリ直接依存を持たない、#837）。

## 6. アニメーションとインタラクション

- **ゲイン・音量変更**: スライダー操作または `＋`／`－` ボタン押下（増減幅 `±0.05`）によりリアルタイムでDSPへ反映。
- **保存 (`SAVE`)**: `SavePresetCommand` により `InputBox` ダイアログ（初期値 `"User Preset MM-dd HH:mm"`）を表示し、カスタムプリセットとして `presets.json` に保存する（既存の同名カスタムプリセットがある場合は上書き更新）。保存完了時は非ブロッキングの成功トースト通知（`IToastService.ShowSuccess`）を発行する。
- **リセット (`RESET`)**: `ResetCommand` により全バンドを `0 dB`（Flat）に戻す。
- **削除 (`DELETE`)**: `DeletePresetCommand` を実行。組み込み（デフォルト）プリセットが選択されている場合（`!preset.IsCustom`）は `DeletePresetCommand` の `CanExecute` を `false` にして `DELETE` ボタンを無効化し、ツールチップ（`ToolTipService.ShowOnDisabled="True"`）で「デフォルトプリセットは削除できません」と案内する（削除不可警告 `MessageBox` は廃止、#715）。カスタムプリセット選択時は即時有効化され、共通カスタムダイアログ（`IDialogService` / `CommonMessageDialog`、破壊的操作確認として安全側「いいえ」既定）を経て削除・保存する（削除完了時は情報トースト `IToastService.ShowInfo` を発行する）。
- **AutoEQ 取込 (`AutoEqImportDialog`)**: ファイルサイズ上限超過（1MB 超）・ファイル読込失敗・プロファイル解析失敗時はモーダル `MessageBox` を重ねず、入力欄直下のインラインエラーバナー（`ErrorBannerBorder` / `ErrorBannerTextBlock`）へエラー内容を表示する。プリセット名／プロファイルテキストの再入力または別ファイル選択時にエラーバナーを自動クリアする（#715）。なお、JSON エクスポート／インポート・AutoEQ 取込の完了時は成功トースト通知（`IToastService.ShowSuccess`）を発行し、エラー通知は `IDialogService` 経由で表示する（#714）。
- **外部連携からのリアルタイム同期**: MCP ツール（IPC 経由）や自動切替など画面外から `EqualizerPresetChangedEvent` / `EqualizerParametersChangedEvent` が発行された場合、10 バンドスライダー・周波数特性カーブ・EQ ON/OFF バイパス・プリアンプ・リミッター状態を UI スレッド上で即時同期する。保存済みカスタムプリセットが適用された場合は `Presets` 一覧と `SelectedPreset` へ反映し、手動調整や A/B スロット用の一時名（`"Custom"`, `"Slot A"`, `"Slot B"`）は一覧へ混入させない。また、タイトルバー上部メニューバーの「再生 → EQ プリセット」サブメニューから `SelectPresetCommand` 経由でプリセットを選択・適用できる。

## 7. パフォーマンス最適化要件

10バンド＋音量1本の固定要素で構成されるためコレクションのUI仮想化は対象外。スライダーテンプレートに `DropShadowEffect` / `BlurEffect` は使用しない。

## 8. 関連Issue・仕様書

- [EqualizerView.xaml](../../../../AudioEffector/Presentation/Views/EqualizerView.xaml)
- [ユースケース](../../ユースケース/04_イコライザー・エフェクト.md)
- [主要オブジェクト一覧](../../主要オブジェクト/index.md)
- [デザイントークン](../../デザインシステム/01_デザイントークン仕様書.md)・[共通コントロール](../../デザインシステム/02_共通コントロールスタイル仕様書.md)
- [コードビハインド](../../../../AudioEffector/Presentation/Views/EqualizerView.xaml.cs)
- [EqualizerViewModel](../../../../AudioEffector/Presentation/ViewModels/EqualizerViewModel.cs)
- 関連Issue: [#725](https://github.com/taketonnbo/Audio_Effector/issues/725)（プリセット保存時の名称入力を `IDialogService.ShowInput` 経由の日本語 UI・組み込みプリセット名衝突インラインバリデーション対応へ統合）
- テーマトークン同期（#746）: `EqualizerView.xaml`・`AutoEqImportDialog.xaml` のハードコード色（`ClipWarningBrush`・`NeonVolumeBrush`・スライダーThumb・プリセットComboBox・削除ボタン・エラーバナー等）を `DangerBrush` / `DangerSurfaceBrush` / `DarkNeonCyanBrush` / `SliderThumbBrush` 等へ統一。
- 共通スタイル同期（#749）: EqualizerView.xaml の 3 セクションパネルへ SurfacePanelBorderStyle（角丸 8px 統一）を適用。
- 共通スタイル同期（#750）: `EqualizerView.xaml` / `AutoEqImportDialog.xaml` / `EqualizerAutoSwitchSettingsDialog.xaml` のボタンを共通ボタンスタイル群（`PrimaryButtonStyle` / `SecondaryButtonStyle` / `DestructiveButtonStyle` / `IconButtonStyle`）へ統一。
- 共通スタイル同期（#751）: EqualizerView.xaml の冗長 ComboBoxItem ローカルスタイルを撤去し、AutoEqImportDialog.xaml の入力欄を StandardTextBoxStyle へ統一。
- 共通スタイル同期（#752）: `EqualizerView.xaml` の A/B スロット・スライダー/カーブタブを `SegmentToggleButtonStyle`、縦スライダーを `CommonControlStyles.xaml` の `NeonVerticalSliderStyle` へ統一。
- 集約指向リポジトリ同期（#819）: `EqualizerViewModel` の自動切替設定ダイアログにおける既存タグ一覧取得を `ITagRepository.GetAllTagAssignmentsAsync` へ移行（UI 仕様への変更なし）。
- 内部型同期（#864）: イベント定義の `AudioEffector.Application.Events`（`IApplicationEvent`）移設に伴い `EqualizerViewModel` のイベント参照を更新（UI 仕様への変更なし）。
- 1 対 1 リファクタリング同期（#894）: `EqualizerViewModel` の Auto Gain 算出を Domain 層 `EqualizerSettings.CalculateAutoGainPreampDb` へ、出力デバイス列挙を `IAudioOutputDeviceMonitor` へ、`ISettingsService` 呼び出しを非同期 API / `SettingsSyncRunner` へ追従（UI 仕様への変更なし）。
