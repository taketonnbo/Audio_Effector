# イコライザー UI仕様書

- **対応する原典（Canon）**: [イコライザー・オーディオエフェクト 原典](../../../原典/機能要件/05_イコライザー・オーディオエフェクト.md)
- **実装ファイル**: `EqualizerView.xaml` / `EqualizerView.xaml.cs` / `EqualizerViewModel.cs` / `AutoEqImportDialog.xaml` / `AutoEqImportDialog.xaml.cs` / `EqualizerAutoSwitchSettingsDialog.xaml` / `EqualizerAutoSwitchSettingsDialog.xaml.cs`

## 1. 概要

10 バンド周波数ゲイン、EQ 有効／バイパス切替、A/B 比較スロット、スマート自動切替ステータス、プリアンプ（Auto Gain / リミッター / 出力ピークメーター）、マスター音量、およびプリセット管理（上書き保存・新規追加・名称変更・リセット・削除・JSON 入出力・AutoEQ 取込）を操作するメインワークスペース画面です。
対象オブジェクトは `EqualizerPreset` および `AppSettings` のイコライザー設定であり、`DataContext` には `MainViewModel.Equalizer`（`EqualizerViewModel`）を使用します。本画面専用モーダルである `AutoEqImportDialog` および `EqualizerAutoSwitchSettingsDialog` の UI 構成も本仕様書へ統合記載します。

## 2. 画面イメージ（ASCII モックアップ）

```text
+------------------------------------------------------------------------------------------------------------+
| [ EQ ON / BYPASS ]                                                  A/B: [ A ] [ B ]  [ A→B ] [ B→A ]      |
+------------------------------------------------------------------------------------------------------------+
| [x] 自動切替  出力: (デバイス名)  (ジャンル/タグ)  適用: (プリセット名) (理由)          [自動切替ルール設定] |
+------------------------------------------------------------------------------------------------------------+
| PREAMP    | [スライダー] [カーブ]                             (カーブ時: バンド情報 / [x]スペクトラム重ね) |
|  0.0 dB   |     31    62   125   250   500    1k    2k    4k    8k   16k   |      VOL                        |
|  [=]  [|] |+10   |     |     |     |    [=]    |     |     |     |     |   |      [+]                        |
|   |   [|] |  0 --|-----|----[=]----|-----|----[=]----|-----|-----|-----|   |       |                         |
|   | [CLIP]|      |    [=]    |    [=]    |     |    [=]    |     |     |   |      [=]                        |
| [x]AutoGn |     [=]    |     |     |     |     |     |    [=]   [=]    |   |       |                         |
| [x]Limit  |-10   |     |     |     |     |     |     |     |     |    [=]  |      [-]                        |
|           |     0.0   +2.0  -1.0  +0.0  +4.0  +1.5  -2.0  +3.0  +1.0  -3.5 |                                 |
+------------------------------------------------------------------------------------------------------------+
|  [ Rock        ▼ ] [SAVE] [NEW SAVE] [RENAME] [RESET] [DELETE]  [IMPORT] [EXPORT] [AutoEQ]                 |
+------------------------------------------------------------------------------------------------------------+
```

## 3. 画面配置とペインレイアウト

- **配置位置**: 中央ワークスペース（`CurrentViewType = Equalizer`）。外枠 `ScrollViewer`（`RootScrollViewer`, `HorizontalScrollBarVisibility="Disabled"`, `VerticalScrollBarVisibility="Auto"`）内に `Border`（`RootContentBorder`, `Padding="20,4"`, `MinHeight="{Binding ViewportHeight, ElementName=RootScrollViewer}"`）および 4 行構成（`Auto / Auto / * / Auto`）のルート `Grid`（`RootContentGrid`）を配置する。通常〜コンパクト高（`1000×650` ＋ 下部スペクトラムドロワー展開相当）では縦スクロールバーを出さずに全コントロールを一画面へ収め、極小ウィンドウ高時のみ縦スクロールで下部コントロールへ到達可能とする。
- **行レイアウト構成**:
  - **Row 0（上部ツールバー）**: `Border`（`Padding="12,4"`, `Margin="0,0,0,4"`）内 `DockPanel` 左端に EQ バイパストグル（`MinWidth="84"`, `Height="28"`）、右端に `A/B:` ラベル、スロット切替ボタン `A` / `B`（各 `34×28px`）、コピーボタン `A→B` / `B→A`（`Height="28"`）を配置。
  - **Row 1（スマート自動切替バー）**: `Border`（`Padding="12,4"`, `Margin="0,0,0,4"`）内左端に `自動切替` チェックボックス、右端に `自動切替ルール設定` ボタン（`Height="28"`）、中央 `WrapPanel` に現在の出力デバイス名・トラックコンテキスト（ジャンル／タグ）・適用中プリセット名と適用理由を表示。
  - **Row 2（中央 3 列 `Grid`：`Auto / * / Auto`）**: 利用可能な高さ（`RootScrollViewer.ActualHeight` から固定行・余白を差し引いた値）に応じて、各縦スライダーおよび出力ピークメーターの高さを `EqualizerView` の `UpdateVerticalLayout()` で単方向更新する。
    - **Col 0（PREAMP パネル）**: `Border`（`Padding="10,6"`, `Margin="0,0,16,0"`）内に `PREAMP` 見出し、現在 dB 値、プリアンプ縦スライダー（`-12`〜`+12 dB`, 可変 `100`〜`240px`）、縦出力ピークメーター（`Width="8"`, 可変 `76`〜`220px`）＋ `CLIP` バッジ、`Auto Gain`・`Limiter` チェックボックスを縦配置。
    - **Col 1（タブ切替エリア）**: 上部ヘッダー（`Margin="0,0,0,6"`）に `スライダー` / `カーブ` 切替ボタン（`Height="28"`）、カーブ選択時のみ右端にホバー中バンド情報（`HoveredBandInfo`）と `スペクトラム重ね合わせ` チェックボックスを表示。下部コンテンツは以下を排他表示：
      - **スライダータブ**: 左端 dB スケール列（`BandScaleLabels`: `+10` / `0` / `-10`, `Consolas` `9pt`, `Margin="0,22,8,0"`, `VerticalAlignment="Top"`）と、背面に `0 dB` 水平基準ガイドライン（`ZeroDbGuideLineHost` 内 `ZeroDbGuideLine`, `Height="1"`, `Opacity="0.35"`, `Margin="0,22,0,0"`, `VerticalAlignment="Top"`）を備えた `ScrollViewer`（`HorizontalScrollBarVisibility="Auto"`, `VerticalScrollBarVisibility="Disabled"`, `VerticalAlignment="Top"`）内の 10 バンド `ItemsControl`（`MinWidth="480"`, `UniformGrid Rows="1"`）で各バンド（周波数ラベル行 `22px`・縦フェーダースライダー `-10`〜`+10 dB`・等幅 `Consolas` `11pt` 現在ゲイン値行 `20px`）を最小幅 `48px`／バンド以上で均等配置。スライダー高さ・`BandScaleLabels`・`ZeroDbGuideLineHost` は依存関係プロパティ `BandSliderHeight`（可変 `100`〜`240px`、狭幅横スクロールバー表示時は実高さ差分を自動差し引き）を共有するため、縦リサイズ時や横スクロールバー表示有無にかかわらず `0 dB` ガイド線・目盛り・スライダー中央の垂直位置を一致維持する。通常幅（表示領域 `>= 480px`）では横スクロールバーは非表示となり、狭幅時（例: 幅 `1000px` ＋ 左サイドバー固定 ＋ 右側情報パネル同時展開時）は自動表示される横スクロールバーで周波数ラベルの重複なく全 10 バンドを操作可能。
      - **カーブタブ**: `EqualizerCurveControl`（`MinHeight="140"`, 角丸 `6px`）に 10 バンド合成周波数特性カーブ・非アクティブスロットのゴーストカーブ・64 バンドスペクトラム背景重ね合わせを描画。
    - **Col 2（マスター音量列）**: `VOL` 見出し（`Margin="0,0,0,4"`）、`+` ボタン（`30×30px`）、縦スライダー（`0.0`〜`1.0`, 可変 `100`〜`250px`）、`-` ボタン（`30×30px`）を縦配置。
  - **Row 3（下部プリセットバー）**: 中央寄せの `WrapPanel`（`Margin="0,4,0,2"`）でプリセット `ComboBox`（`200×30px`）、`SAVE`（`64×30px`）・`NEW SAVE`（`84×30px`）・`RENAME`（`72×30px`）・`RESET`（`64×30px`）・`DELETE`（`68×30px`）・`IMPORT` / `EXPORT`（各 `68×30px`）・`AutoEQ`（`72×30px`）を横配置（狭幅時は自動折り返し）。
- **画面専用モーダルダイアログ**:
  - **`AutoEqImportDialog`**: リサイズ可能ウィンドウ（既定 `620×520px`, 最小 `520×440px`, `CenterOwner`）。プリセット名入力行＋`.txt ファイル読込...` ボタン、説明ヒント、等幅フォント（`Consolas`）の複数行プロファイル入力欄、インラインエラーバナー（初期 `Collapsed`）、変換プレビュー領域、右下 `キャンセル` / `取り込んで適用` ボタンの 6 行構成。
  - **`EqualizerAutoSwitchSettingsDialog`**: リサイズ可能ウィンドウ（既定 `640×520px`, 最小 `540×420px`, `CenterOwner`）。優先順位案内テキスト、3 タブ（`① スマートタグ`〔大文字・小文字区別 `StringComparer.Ordinal`〕 / `② 楽曲ジャンル` / `③ 出力デバイス`〔ともに大文字・小文字非区別〕）内の 2 列 `DataGrid`（対象キー読み取り専用列＋適用プリセット `ComboBox` 列 `Width="220"`）、右下 `キャンセル` / `保存` ボタンの 3 行構成。

## 4. 適用するデザインシステム要素

- **サーフェス区分**:
  - **透過対象サーフェス**: 上部ツールバー・スマート自動切替バー・PREAMP パネルの 3 セクションに `SurfacePanelBorderStyle`（`CornerRadius="8"`, `BorderThickness="1"`）を適用。
  - **不透明維持サーフェス**: プリセット `ComboBox`、各種ボタン、周波数カーブプロット領域（`PanelBackgroundBrush` / `BorderBrush`）、および専用モーダル 2 種（`WindowBackgroundBrush` / `PanelBackgroundBrush` / `ControlBackgroundBrush`）は不透明維持。専用モーダル 2 種（`AutoEqImportDialog` / `EqualizerAutoSwitchSettingsDialog`）の OS 標準タイトルバーは `WindowThemeHelper.EnableTitleBarTheme(this)` により現在の UI テーマ（`Dark` / `Light` / `System`）へ即時追従する。
- **主要カラートークン**:
  - `TextForegroundBrush`（主要テキスト・現在値）、`SecondaryTextForegroundBrush`（補足テキスト・`0.0 dB` 時帯域値・`0 dB` 基準ガイドライン・ゴーストカーブ）、`MutedTextForegroundBrush`（見出し・周波数ラベル・dB スケール端値・バイパス時カーブ）
  - `NeonCyanBrush`（アクティブ枠線・縦スライダー下側アクティブ充填・フェーダーノブ枠線および中央インジケーターバー・非 `0.0 dB` 帯域ゲイン値強調・カーブノード枠線）、`DarkNeonCyanBrush`（バイパス ON 背景・フェーダーノブホバー／ドラッグ強調・出力ピークメーター・周波数カーブ・自動切替適用プリセット強調）、`InverseTextForegroundBrush`（バイパス ON 文字・フェーダーノブドラッグ時インジケーター・選択中タブ／セグメント文字）
  - `ControlBackgroundBrush` / `ControlBackgroundHighlightBrush` / `BorderBrush` / `SliderThumbBrush`（スライダーインセットトラック・フェーダーノブ・ボタン・枠線）、`StateHoverOverlayBrush` / `StatePressedOverlayBrush`（`EqBypassToggleButtonStyle` 非選択時および共通ボタン内 `StateOverlay` のホバー・押下重ね掛け）
  - `DangerBrush` / `DangerSurfaceBrush` / `OverlayForegroundBrush`（`CLIP` 警告時のメーターおよびバッジ、`AutoEqImportDialog` のインラインエラーバナー）
- **共通コントロールスタイル・ローカルスタイル**:
  - 共通スタイル: `SurfacePanelBorderStyle`, `SegmentToggleButtonStyle`（A/B スロット・スライダー／カーブタブ）, `SecondaryButtonStyle`, `PrimaryButtonStyle`, `DestructiveButtonStyle`, `IconButtonStyle`（音量 `+` / `-`）, `NeonVerticalSliderStyle`（PREAMP・10 バンド・VOL の全縦スライダーへ統一適用。トラック行を `Height="*"` とし `MinHeight`〜`MaxHeight` の可変高さへ追従）, `NeonComboBoxStyle`, `StandardTextBoxStyle`（`AutoEqImportDialog`）
  - ローカルスタイル: `EqBypassToggleButtonStyle`（外枠 `Bd` 内 `StateOverlay`〔角丸 `3px`・`IsHitTestVisible="False"`〕と `MultiTrigger` により、非選択ホバー／押下は `StateHoverOverlayBrush` / `StatePressedOverlayBrush`、ON 状態は `DarkNeonCyanBrush` / `NeonCyanBrush` / `InverseTextForegroundBrush` 強調へ分離）、`EqualizerAutoSwitchSettingsDialog` 内 `TabItem` / `DataGridColumnHeader` スタイル。

## 5. 構成要素と状態表現

- **EQ バイパス連動とプリセット表示同期**: `IsEqualizerEnabled == false`（`BYPASS`）時は、スライダータブ全体の `Opacity` を `0.45` へ低下させ、カーブタブの周波数特性カーブを `BypassCurveBrush`（`MutedTextForegroundBrush`）へ切り替える。バイパス状態と現在の表示プリセット名（`DisplayPresetName`）はタイトルバー右上の EQ 状態チップ（ツールチップ）・下部ステータスバー・パンくずリスト・下部プリセット `ComboBox`（`PresetComboBox` および未保存時オーバーレイ `PresetCustomDisplayOverlay`）の 4 箇所でリアルタイム同期する。保存済みプリセット（組み込み・カスタム問わず）が選択され未保存編集がないとき（`HasUnsavedChanges == false`）はプリセット名（例: `EQ: ST_Custom_EQ`）、未選択またはバンドスライダー／プリアンプの手動変更等による未保存編集時（`HasUnsavedChanges == true`）は `Custom`（パンくずリストでは「カスタム」）を表示する。未保存編集状態でドロップダウンから同一プリセットを再選択した場合も保存済み設定へ即時再適用し、表示をプリセット名へ復帰させる。
- **出力ピークメーターと CLIP 警告**: `IsClipping == false` のときはメーターが `DarkNeonCyanBrush`、`CLIP` バッジが `ControlBackgroundBrush`（`Opacity="0.45"`, 文字 `MutedTextForegroundBrush`）。`IsClipping == true` でメーターとバッジ背景が `DangerBrush`（バッジ `Opacity="1.0"`, 文字 `OverlayForegroundBrush`）へ切り替わる。
- **SAVE / RENAME / DELETE ボタンの無効状態**: 組み込みプリセット選択時は `SavePresetCommand`・`RenamePresetCommand`・`DeletePresetCommand` がいずれも無効化され、共通スタイルにより `Opacity="0.45"` かつ `ToolTipService.ShowOnDisabled="True"` で無効理由（`SavePresetToolTip` / `RenamePresetToolTip` / `DeletePresetToolTip`）を表示する。
- **AutoEQ 取込ダイアログの状態**: 解析成功時のみ `取り込んで適用` ボタンを有効化し、プレビュー領域に検出形式・項目数・Preamp・10 バンド変換値を表示する。ファイルサイズ超過や読込・解析エラー時は `ErrorBannerBorder` を `Visible` 化してインライン表示し、プリセット名またはプロファイルテキストの再編集時に自動クリアする。
- **UIA アクセシビリティ（`AutomationProperties.Name`）**: バイパス切替・A/B スロット切替およびコピー・自動切替・自動切替ルール設定・プリアンプ・出力ピークメーター・`Auto Gain`・`Limiter`・表示タブ切替・スペクトラム重ね合わせ・10 バンド各スライダー（`31.25Hz バンドゲイン`〜`16kHz バンドゲイン`）・音量調整（`+` / スライダー / `-`）・プリセット選択および全プリセット操作ボタン（`SAVE` / `NEW SAVE` / `RENAME` / `RESET` / `DELETE` / `IMPORT` / `EXPORT` / `AutoEQ`）へ日本語の `AutomationProperties.Name` を設定し、UI Automation から操作名で一意に特定可能とする。
- **モードレスヘルプ表示（`HelpInfoButton`）**: イコライザー本体の `TopToolbarHelpButton`（バイパス切替・A/B 比較）・`AutoSwitchHelpButton`（スマート自動切替の優先順位）・`PreampHelpButton`（プリアンプ・ピークメーター・`Auto Gain`・`Limiter`）・`EqBandsHelpButton`（10 バンド EQ・カーブ重ね合わせ・フラット＋`Limiter` OFF 時またはバイパス時無加工）、および `EqualizerAutoSwitchSettingsDialog` の `AutoSwitchPriorityHelpButton`（競合時の優先順位）、`AutoEqImportDialog` の `AutoEqImportHelpButton`（対応形式・手順）を配置し、クリック開閉のモードレスポップアップで詳細を提示する。

## 6. インタラクション

- **スライダー・カーブ・A/B 比較・音量操作**:
  - 各バンドスライダー領域のダブルクリック（`OnBandSliderPreviewMouseLeftButtonDown`）またはカーブ制御ノードのダブルクリックで対象バンドを `0.0 dB` へリセットする。
  - バンドゲイン・プリアンプ・個別/全バンドフラットリセット・プリセット適用・バイパス／Auto Gain／リミッター切替は共通 `IUndoRedoService` 経由で Undo / Redo できる。同一バンドまたはプリアンプの連続調整は 1 履歴へ合算され、スマート自動切替による変更は履歴を汚染せず、実行時もステータスバー・パンくずリスト・カーブ表示・A/B スロット表示が即時同期する。
  - A/B 比較スロット（`A` / `B` ボタンおよび `A→B` / `B→A` コピーボタン）では 10 バンドゲイン・`PREAMP` 値に加えて選択中プリセット・基準 `PREAMP` 値・未保存編集状態もスロットごとに完全独立管理する（スロット B の初期プリセットは組み込み `Flat`）。スロット切替時は他スロットの設定を引き継がず対象スロット自身の状態（DSP・スライダー・`PREAMP`・プリセット表示）を復元し（スロット復帰時は `Auto Gain` 有効時でも保持 `PREAMP` 値を上書きしない）、`A→B` / `B→A` コピー時のみコピー元スロットの全状態を反対スロットへ複製する。
  - カーブタブでは制御ノードの上下ドラッグによるゲイン調整、ホバー時のバンド周波数・ゲイン表示、および再生中リアルタイム 64 バンドスペクトラムの背景重ね合わせ（表示状態は `UiSettings` へ保持）を提供する。
  - マスター音量は縦スライダーまたは `+` / `-` ボタン（`IncreaseVolumeCommand` / `DecreaseVolumeCommand`）で即時変更する。
- **プリセット・外部同期**:
  - `SAVE` で選択中カスタムプリセットへの現在の 10 バンドゲインおよび `PREAMP` 値の即時上書き保存、`NEW SAVE` で共通文字入力ダイアログ経由の新規カスタムプリセット追加保存（10 バンドゲイン＋`PREAMP` 値）、`RENAME` で共通文字入力ダイアログ経由の名称変更（保存済み `PREAMP` 値維持）、`RESET` でフラットリセット（全 10 バンド `0.0 dB` / `PREAMP 0.0 dB`）、`DELETE` で確認ダイアログ経由の削除、`IMPORT` / `EXPORT` で JSON 入出力、`AutoEQ` で `AutoEqImportDialog` を開く。保存済み `PREAMP` 値を持つカスタムプリセットを選択・適用した際は `Auto Gain` ON/OFF いずれでも保存済み `PREAMP` 値を優先復元し、その後の手動バンド変更時のみ `Auto Gain` が追従する（`PREAMP` 手動変更および `Auto Gain` ON 切替による乖離も未保存編集として検知し `SAVE` で保存可能）。完了通知は非ブロッキングトーストで表示する。適用中のカスタムプリセットを UI から削除した際は、スマート自動切替の次優先順位ルールへ遷移した場合を除き、一覧除去（ID・名称一致するカスタム項目を一括除去）に先立って `Presets` 内の組み込み `Flat` インスタンスへ選択参照を切り替え、除去後も参照一致を保証したうえで全 10 バンド `0.0 dB` / `PREAMP 0.0 dB`（RESET 状態）へ遷移し、`ComboBox` の空欄化を防ぎつつ削除ボタンを無効化・パンくず・ステータスバー・`ComboBox` 表示をすべて `Flat` へ揃える（前回使用プリセットも `Flat` で永続化）。
  - 画面外（タイトルバーメニュー・自動切替・MCP 連携）からのプリセット／パラメータ変更イベントを受信すると、スライダー・カーブ・バイパス・プリアンプ・リミッター表示を即時同期する。
  - 手動画面リフレッシュ（`ReloadPresetsPreservingStateAsync`）および MCP サーバからの IPC 自動同期（`sync_equalizer_presets` → `SyncPresetsFromRepositoryAsync`）時は、現在適用中の 10 バンドゲイン・プリアンプ・DSP 状態・カスタム調整値を上書きせずプリセット一覧（およびタイトルバーの EQ プリセットサブメニュー）を永続化リポジトリから最新化する。選択中のカスタムプリセットが外部から削除されていた場合はバンドゲインを維持したまま選択参照のみ解除し、削除ボタンを無効化する。なお `SyncPresetsFromRepositoryAsync` は一覧最新化後に `EqualizerPresetsCatalogChangedEvent`（`Synced`）を発行し、スマート自動切替有効時は即時再評価を連動させる。
  - AutoEQ 取込（`ImportAutoEqProfileTextAsync`）時はサービス層の適用・プリアンプ設定完了まで自己イベント受信を抑止して Auto Gain との一時競合を防止し、フォルダスキャン完了・ビュー切替（`CachedViewHost`）・一覧再読込（`LoadPresetsAsync` の再読込ガードおよび大文字・小文字非区別フォールバック）においても適用中のプリセット・全 10 バンド・プリアンプ値が予期せず `Flat` へ戻らず維持される。
