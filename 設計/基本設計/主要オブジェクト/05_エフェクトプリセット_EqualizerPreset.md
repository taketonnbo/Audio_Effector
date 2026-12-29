# 主要オブジェクト仕様書: エフェクトプリセット (EqualizerPreset)

- **対応する原典（Canon）**: [ドメインルール 原典](../../原典/共通/01_ドメインルール.md)
- **正本実装**: `AudioEffector.Domain/Entities/EqualizerPreset.cs`（関連値オブジェクト: `EqualizerPresetId.cs`, `FrequencyBand.cs`, `Gain.cs`）

## 1. 基本情報（ドメイン責務）

- **オブジェクト名**: エフェクトプリセット（イコライザープリセット）
- **英語名**: `EqualizerPreset`
- **分類**: 集約ルート / エンティティ（`Entity<EqualizerPresetId>` 継承）
- **責務**: 標準 10 バンド中心周波数（`31.25`, `62.5`, `125`, `250`, `500`, `1000`, `2000`, `4000`, `8000`, `16000` Hz）を中心とする `FrequencyBand` 群とゲイン値（`Gain`）、組み込み／カスタム区分、およびカスタムプリセットに紐づく任意のプリアンプゲイン（`PreampDb`）を保持し、識別子非空・最低 1 バンド必須・ゲインおよびプリアンプ許容範囲の不変条件を保護する。

## 2. 主要属性の定義

### 2.1 `EqualizerPreset` エンティティ属性

| 属性名 | 型 | 意味・不変制約 |
| :--- | :--- | :--- |
| **Id** | `EqualizerPresetId` | プリセットの一意識別子（`Entity<EqualizerPresetId>` 基底。実型一致＋`Id` 等価で同一性判定、空 GUID 禁止、`ArgumentException`、`[CN-DOM-INV-001]`）。リネーム後も同一性を維持する。 |
| **Name** | `string` | プリセット名称。コンストラクタでは空・空白時に `"Flat"` へ補完、`Rename` では組み込みプリセット（`IsCustom == false`）を禁止（`InvalidOperationException`）・空・空白のみを禁止（`ArgumentException`）し前後空白をトリムする。 |
| **Bands** | `IReadOnlyList<FrequencyBand>` | 周波数バンド設定一覧（読み取り専用）。最低 1 バンド必須（0 件は `ArgumentException`）。標準 10 バンド中心周波数は `STANDARD_10_BAND_FREQUENCIES` で定義する。 |
| **BandCount** | `int` | 周波数バンド数（`Bands.Count` の導出値）。 |
| **IsCustom** | `bool` | ユーザー作成のカスタムプリセットかどうか（不変。組み込みプリセットは `false` で削除不可、ユーザー作成分は `true`）。 |
| **PreampDb** | `float?` | カスタムプリセットに紐づく保存済みプリアンプゲイン（dB）。カスタムプリセットかつ指定時は `EqualizerSettings.NormalizePreampDb` により `-12.0`〜`+12.0 dB`（`NaN`・無限大は `0.0 dB`）へ正規化保持する。組み込みプリセット（`IsCustom == false`）または未設定・旧データ互換時は `null`。 |

### 2.2 関連値オブジェクト属性（`FrequencyBand` / `Gain`）

| 属性名 | 型 | 意味・不変制約 |
| :--- | :--- | :--- |
| **FrequencyBand.CenterFrequency** | `float` | 中心周波数（Hz）。`0` 以下は禁止（`ArgumentOutOfRangeException`）。 |
| **FrequencyBand.Gain** | `Gain` | 当該バンドのゲイン値オブジェクト。 |
| **FrequencyBand.Bandwidth** | `float` | 帯域幅（オクターブまたは Q 値）。`0` 以下指定時は既定値 `1.0f` へフォールバックする。 |
| **Gain.Value** | `float` | ゲイン値（dB）。許容範囲は `-12.0f`〜`+12.0f dB`（`MIN_GAIN_DB`〜`MAX_GAIN_DB`、既定 `0.0f`）。範囲外入力は `Math.Clamp` で許容範囲へクランプする（`[CN-DOM-INV-007]`）。 |

## 3. アクション（操作）定義

| アクション名 | 動詞 | 状態変化・結果 |
| :--- | :--- | :--- |
| **フラットプリセット生成（`CreateFlat`）** | Create Flat | 標準 10 バンドすべて `Gain.Zero`（`0.0 dB`）・`IsCustom = false` のプリセットを生成する（`id` 省略時は新規採番）。 |
| **10 バンドプリセット生成（`Create10Band`）** | Create | 10 要素の dB 配列（要素数不一致時は `ArgumentException`）と任意の `preampDb`（カスタム時のみ `-12.0`〜`+12.0 dB` 正規化保持）から各バンドを `Gain.FromDecibels` で生成し、`EqualizerPreset` を構築する。 |
| **名称変更（`Rename`）** | Rename | 組み込みプリセット（`IsCustom == false`）を拒否（`InvalidOperationException`）し、空・空白のみの名称を拒否（`ArgumentException`）したうえで、前後空白トリム済みの新しい名称へ更新する（`Id` は不変）。 |
| **バンドゲイン更新（`UpdateBandGain`）** | Update Band | `bandIndex`（`0..BandCount-1`、範囲外は `ArgumentOutOfRangeException`）の `FrequencyBand` を `WithGain(newGain)` による新しい不変値オブジェクトへ置換する。 |
| **線形ゲイン変換（`Gain.ToLinearGain`）** | Calculate | dB 値から線形増幅率（`10^(Value / 20)`）を算出する（状態変更なし）。 |
