# オブジェクト抽出テーブル: エフェクトプリセット (EqualizerPreset)

## 1. 基本情報
- **オブジェクト名**: エフェクトプリセット（イコライザープリセット）
- **英語名**: EqualizerPreset
- **分類**: セカンダリオブジェクト / 設定オブジェクト
- **責務**: 10バンド周波数帯域（31.25Hz〜16kHz）のゲイン設定群を保持し、ユーザーが好みの音質に切り替え・カスタム保存できる実体。

## 2. コレクション / シングル構成

> [!IMPORTANT]
> **コレクション / シングル構成**:
> - **コレクション表示**: `EqualizerViewModel.Presets`
>   - プリセット選択用ドロップダウン（`ComboBox`）として一覧表示される（固定 GUID を持つ組み込み 9 プリセット：`Flat`, `Rock`, `Pop`, `Jazz`, `Classic`, `Club`, `Vocal`, `Treble Boost`, `Bass Boost` ＋ `presets.json` に永続化されたカスタムプリセット）。
> - **シングル表示**: `EqualizerView.xaml`
>   - メインコンテンツ領域（`ViewType.Equalizer`）として表示される。
>   - **2 タブ構成**: `Sliders` タブ（10バンド縦型ゲインスライダー：UI 操作範囲 `-10dB`〜`+10dB`）と `Frequency Curve` タブ（`EqualizerCurveControl` によるカーブノード編集・非アクティブスロット比較・スペクトラム重畳）を切り替え可能。
>   - **主要コントロール**: A/B スロット比較（切替・コピー）、EQ Bypass（`EQ ON` / `BYPASS`）、Preamp スライダー（`-12dB`〜`+12dB`）・出力ピークメーター・AutoGain・Limiter、AutoSwitch 状態表示および設定ダイアログ導線、マスターボリューム調整スライダー（`VOL`）。

## 3. 属性（プロパティ）定義

### 3.1 Domain 属性 ([EqualizerPreset.cs](../../../AudioEffector.Domain/Entities/EqualizerPreset.cs))

| プロパティ名 | 型 | 説明 | 表示箇所 |
| :--- | :--- | :--- | :---: |
| **Id** | `EqualizerPresetId` | プリセットを一意に識別する強型付け GUID 識別子（`Entity<EqualizerPresetId>` 基底クラスを継承。リネーム後も同一性を維持し、実型一致＋`Id` 基準で `Equals` / `GetHashCode` / `==` / `!=` を判定） | 内部ドメインモデル・永続化 DTO |
| **Name** | `string` | プリセット名称（例: `Flat`, `Rock`, `Pop`, ユーザー保存名。`Rename` メソッドで変更） | プリセット選択コンボボックス |
| **Bands** | `IReadOnlyList<FrequencyBand>` | 10バンドの周波数と `Gain` 値オブジェクトのリスト（`UpdateBandGain` メソッドで更新） | 10バンドスライダー / 周波数カーブ |
| **BandCount** | `int` | 周波数バンド数（`Bands.Count`） | 内部ドメインモデル |
| **IsCustom** | `bool` | ユーザーが作成・保存したカスタムプリセットかどうか | 削除可否判定（`CanDeleteSelectedPreset`）等 |

### 3.2 ドメイン不変条件・組み込みプリセット仕様
- **識別子・バンド不変条件**: `EqualizerPresetId` に空 GUID（`Guid.Empty`）を指定することは禁止（`ArgumentException`）。`Bands` は最低 1 バンド必須、`Rename` は空・空白のみの名称を禁止する。
- **ゲイン値範囲の使い分け**: ドメイン値オブジェクト `Gain`（[Gain.cs](../../../AudioEffector.Domain/ValueObjects/Gain.cs)）の許容範囲は `-12.0dB`〜`+12.0dB`（範囲外はクランプ）。一方、`EqualizerView.xaml` の各バンドスライダー操作範囲は `-10dB`〜`+10dB`、Preamp スライダーは `-12dB`〜`+12dB` として提供する。
- **標準 10 バンド中心周波数**: `STANDARD_10_BAND_FREQUENCIES`（`31.25`, `62.5`, `125`, `250`, `500`, `1000`, `2000`, `4000`, `8000`, `16000` Hz）。
- **組み込み 9 プリセット**: `EqualizerApplicationService.GetPresetsAsync` が固定 GUID を持つ 9 種の標準プリセット（`IsCustom = false`、削除不可）を提供する。

## 4. アクション（操作）定義

| アクション名 | 動詞 | トリガー / 操作 | 影響・結果 | 状態 | 関連コマンド / 実装 |
| :--- | :--- | :--- | :--- | :---: | :--- |
| **プリセット選択** | Apply | プリセットコンボボックスから項目選択 | DSPエンジンへの10バンドゲイン即時適用と `AppSettings.Equalizer.LastUsedEffectPreset` への保存 | 実装済み | `SelectedPreset` セッター / `SelectPresetCommand` ([EqualizerViewModel.cs](../../../AudioEffector/Presentation/ViewModels/EqualizerViewModel.cs)) |
| **ゲイン調整・個別リセット** | Adjust / Reset Band | `Sliders` タブの縦型スライダーまたは `Frequency Curve` タブのカーブノード操作、バンド領域のダブルクリック | 指定周波数のゲインをリアルタイム変更。ダブルクリックで対象バンドを `0.0 dB` へリセット | 実装済み | `BandViewModel.Gain`, `BandViewModel.ResetGainCommand` ([BandViewModel.cs](../../../AudioEffector/Presentation/ViewModels/BandViewModel.cs)) |
| **表示タブ切替** | Switch Tab | `Sliders` / `Frequency Curve` タブボタン押下 | スライダー編集と周波数カーブ編集を切り替え | 実装済み | `SelectTabCommand` |
| **EQ バイパス切替** | Toggle Bypass | Bypass トグルボタン押下 | EQ 処理の有効/バイパスを即時切替（`EQ ON` / `BYPASS`） | 実装済み | `ToggleBypassCommand` |
| **A/B スロット比較・コピー** | Compare / Copy Slot | スロット `A` / `B` 切替ボタン、コピーボタン押下 | 2 系統の EQ 設定を瞬時に聞き比べ、片方から他方へ設定をコピー | 実装済み | `SelectSlotCommand`, `CopySlotCommand` |
| **Preamp / AutoGain / Limiter** | Control Headroom | Preamp スライダー、`Auto Gain` / `Limiter` チェックボックス操作 | プリアンプ補正・最大正ゲインに応じた自動減衰・出力クリップ防止リミッターを制御 | 実装済み | `PreampDb`, `IsAutoGainEnabled`, `IsLimiterEnabled` |
| **AutoSwitch 設定** | AutoSwitch | 自動切替トグルおよび設定ボタン押下 | 出力デバイスや楽曲コンテキストに応じたプリセット自動切替ルールを設定（`EqualizerAutoSwitchSettingsDialog`） | 実装済み | `IsAutoSwitchEnabled`, `OpenAutoSwitchSettingsCommand` |
| **プリセット保存** | Save | `"SAVE"` ボタン押下 | `InputBox`（既定名 `"User Preset MM-dd HH:mm"`）で名称を入力し `presets.json` へ保存（同名カスタムは上書き） | 実装済み | `SavePresetCommand` |
| **プリセット削除** | Delete | `"DELETE"` ボタン押下 | 組み込みプリセットは削除不可、カスタムプリセットは確認ダイアログのうえ削除 | 実装済み | `DeletePresetCommand` |
| **フラットリセット** | Reset | `"RESET"` ボタン押下 | 全バンドのゲインを `0dB` に初期化 | 実装済み | `ResetPresetCommand` |
| **JSON エクスポート／インポート** | Export / Import | `"EXPORT"` / `"IMPORT"` ボタン押下 | プリセット（10バンドゲイン＋任意プリアンプ）を JSON 形式で外部ファイルへ書き出し・読み込み（同名衝突時は連番リネーム） | 実装済み | `ExportPresetCommand`, `ImportPresetsCommand`, `EqualizerPresetTransferService` |
| **AutoEQ 取込** | Import AutoEQ | `"AutoEQ"` ボタン押下（`AutoEqImportDialog`） | Equalizer APO（ParametricEQ / GraphicEQ 形式）を標準 10 バンド＋プリアンプへ変換・プレビューし、カスタム保存＆即時適用 | 実装済み | `ImportAutoEqCommand`, `AutoEqProfileParser` |

## 5. 拡張設計指針
- **モードレスなイコライザーアクセス**: メイン画面の切り替えなしで再生中に素早くプリセットやゲインを調整できるポップアップ/ドロワー導線の検討。
