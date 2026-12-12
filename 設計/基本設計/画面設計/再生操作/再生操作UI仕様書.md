# 再生操作 UI仕様書

## 1. 概要 (Overview)

現在のTrackの再生、一時停止、曲送り、シーク、音量、お気に入り操作を提供する。

## 2. 実装イメージ（モックアップ）

### 2.1 ASCIIモックアップ

```text
【上部プレイヤーバー: 高さ60px (右パネル格納時)】
+--------------------------------------------------------------------------------------------------------------------+
| [Art] Current Track Title       [|<]  [ ▶ / || ]  [>|]   01:23 =============O================== 03:45              |
| (40)  Artist Name - Album       [🔀] Shuffle  [🔁] Repeat   🔊 =====O======  [★] [📋+]  [≡ キュー] [🗖 ミニ]          |
+--------------------------------------------------------------------------------------------------------------------+
  ^ アート+曲名+アーティスト        ^ 再生制御・モード切替             ^ シークバー (経過/総時間)  ^ 音量/アクション/展開

【右パネル内プレイヤー (右パネル展開時)】
+------------------------------------+
|          [ 大アルバムアート ]       |
|                                    |
| Current Track Title                |
| Artist Name — Album Name (2024)    |
|                                    |
| 01:23 ========O============ 03:45  |
|                                    |
|   [🔀]   [|<]   [  ▶  ]   [>|]   [🔁]|
|                (48x48)             |
|                                    |
| 🔊 =======O=======  [★] [📋+] [≡]  |
+------------------------------------+
```

> **構想要素に関する注記**: モックアップ内のメイン画面上音量スライダー、および上部バーの `[★]` `[📋+]` `[🗖 ミニ]` ボタンは拡張構想（関連Issue: #233）です。`MainWindow.xaml` では上部プレイヤー右端はミュート切替ボタンのみ（音量スライダーは `EqualizerView` および `SettingsDialog` に配置）、再生キュー開閉ボタンは中央操作列末尾に配置されます。

### 2.2 Figmaモックアップ
- [Figmaデザイン（準備中 / 別タスクにて作成予定）](#)

## 3. 画面配置とペインレイアウト

右パネルを閉じた状態（`IsRightPanelOpen = False`）では、本文最上部に高さ `60px` のコンパクトプレイヤーを表示する（左列: 40×40アート＋曲名・アーティスト名、中央列: 再生制御・シークバー・キュー開閉ボタン、右列: ミュートボタン）。右パネルを開くと上部プレイヤーを高さ `0px` へ格納し、右パネル内のPlayer Pod（最大化時）または上部コンパクトプレイヤー（最小化時）を使用する。

## 4. デザイントークンの適用

| トークン名 | カラー見本 (Preview) | カラーコード | 用途 |
| :--- | :---: | :--- | :--- |
| `PanelBackgroundBrush` | <span style="background-color:#1B2028;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #1B2028</span> | `#1B2028` | 上部プレイヤーバー背景 |
| `MetallicCardBackgroundBrush` | <span style="background-color:#202734;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #2C3545..#161A22</span> | グラデーション | 右パネル Player Pod 背景 |
| `TextForegroundBrush` | <span style="background-color:#F0F4F8;color:#161920;padding:2px 8px;border-radius:3px;">■ #F0F4F8</span> | `#F0F4F8` | 曲名テキスト |
| `SecondaryTextForegroundBrush` | <span style="background-color:#A0AEC0;color:#161920;padding:2px 8px;border-radius:3px;">■ #A0AEC0</span> | `#A0AEC0` | アーティスト名 |
| `MutedTextForegroundBrush` | <span style="background-color:#718096;color:#161920;padding:2px 8px;border-radius:3px;">■ #718096</span> | `#718096` | 経過・総再生時間、非アクティブボタン |
| `NeonCyanBrush` | <span style="background-color:#00FFFF;color:#161920;padding:2px 8px;border-radius:3px;">■ #00FFFF</span> | `#00FFFF` | 再生ボタン・シークバー・有効トグル強調 |

上部の曲名 `14pt / SemiBold`、アーティスト `12pt`（いずれも `MarqueeTextBlock` でホバー連動ループスクロールに対応）。シークバーは `NeonSliderStyle`（操作高さ `MinHeight="18"`・`Cursor="Hand"`・透明背景の拡大ヒット領域を持ち、視覚的なレール高は `4px`、つまみヒット領域は `16×16px`・視覚サイズは通常 `10px`／ホバー・ドラッグ時 `12px` 拡大、`DropShadowEffect` / `BlurEffect` 不使用）。最大化右パネルのPlayer Pod再生ボタンは `48×48px`、コンパクト時は `30×30px`。

## 5. 構成要素と共通コントロール

- 曲情報は `CurrentTrack`（`Title`, `Artist`）と `NowPlayingImage` を表示する。
- 操作ボタン群はシャッフル（`IsShuffleEnabled`）、前の曲、再生/一時停止（`IsPlaying` に応じて `▶` / `⏸` アイコン切替）、次の曲、リピート（`IsAlbumRepeat`：全曲リピート ON / OFF の2値トグル）、再生キュー開閉（`TogglePlayQueuePanelCommand`）を備える。
- 右パネル側（大サイズ・コンパクトサイズ両方）にはさらにプレイリスト追加（`+`）および星型お気に入りトグルボタン（`ToolTip="お気に入り切り替え"`、登録済み時 `NeonCyanBrush`・未登録時 `MutedTextForegroundBrush`、#734）を配置し、上部プレイヤーバー右端にはミュート切替ボタン（`ToggleMuteCommand`、`IAudioService.IsMuted` / `MutedChanged` と双方向同期しミュート前音量を復元）を配置する。

## 6. アニメーションとインタラクション

- `TogglePlayPauseCommand`（`TogglePlayPauseAsync`）, `PreviousCommand`（`PreviousTrackAsync`）, `NextCommand`（`NextTrackAsync`）, `StopCommand`（`StopAsync`）, `ToggleShuffleCommand`（`SetShuffleEnabled`）, `ToggleRepeatCommand`（`SetRepeatEnabled`）, `ToggleMuteCommand`（`SetMuteAsync`）, 音量・シーク操作（`SetVolumeAsync` / `SeekAsync(SeekRequest)`）などの再生・キュー制御コマンドは `AudioApplicationService` の単一公開メソッド経由で実行する（高頻度な経過時間参照・ドラッグ中の `PauseForSeek`/`ResumeAfterSeek` プレビュー制御および状態変更イベント購読は `IAudioService` を利用、#891）。
- **シーク制御**: `500ms` 周期の進捗タイマー更新中および `IAudioService.PositionChanged` イベントによる外部シーク（MCP 連携等）の即時同期中は内部更新フラグ（`_isUpdatingProgressInternally`）で逆シーク発火を防止する。ユーザーのスライダードラッグ中は `_isDraggingProgress` フラグを立てて実シークを連打せず経過時間表示（`CurrentTimeDisplay`）のみリアルタイムプレビュー更新（タイマーによる上書きを抑止）し、ドラッグ完了時に最終位置へ 1 回だけ確定シークしてから再生を再開する（ウィンドウ終了・切替時はシーク確定せずドラッグ状態のみ安全解除）。また、全 3 箇所のシークバー（上部プレイヤーバー・Now Playing・右下コンパクトプレイヤー）ではつまみドラッグを経由しないトラック直接クリック操作も `PreviewMouseLeftButtonDown` / `PreviewMouseLeftButtonUp` で検知して確実にシークを実行する（ドラッグ状態との排他制御およびマウスキャプチャ喪失・ウィンドウ終了時の状態リセットを実施）。
- **音量・ミュート・ショートカット・メディアキー制御**:
  - 音量は `0.0`〜`1.0` の範囲で `AppSettings.Playback.Volume` に永続化され、ショートカットキー（`IncreaseVolumeCommand` / `DecreaseVolumeCommand`）により `±5%`（`0.05`）刻みで増減できる。また、`IAudioService.VolumeChanged` / `MutedChanged` イベント経由で MCP 連携等の外部操作とも無限ループなく双方向リアルタイム同期する（ミュート中に 0 超の音量を設定した場合は自動的にミュート解除）。
  - ハードウェアメディアキー（`F4` 再生/一時停止、停止、次/前トラック）は `Key.Media*` および Win32 `WM_APPCOMMAND` の双方に標準対応し、両方送出される環境では二重発火を抑止する（同一メディアキーを別機能へ明示割り当てしている場合はユーザー設定を優先）。なお、ハードウェアのミュート・音量上げ/下げキーは OS のシステムオーディオ操作に委譲（システムミュートとアプリミュートの不一致防止）し、アプリ側独立ボリュームおよびミュートは画面ボタン・スライダーおよびカスタムショートカット（`MuteShortcut` / `VolumeUpShortcut` / `VolumeDownShortcut`）で操作する。
  - カスタムショートカットは `PreviewKeyDown`（トンネリング）で判定し、ボタン・リスト等へのフォーカス時でも確実に発火させる。編集可能な `TextBox` フォーカス中は修飾キーなし／`Shift` のみの入力・`Space`・矢印キーの発火をスキップして文字入力を保護する（ハードウェアメディアキーはテキスト入力中も有効）。

## 7. パフォーマンス最適化要件

- 固定数のプレイヤーコントロールで構成されるためUI仮想化は対象外。
- 時間・進捗・再生状態は `PlayerControlViewModel`（500msタイマーおよびイベント通知）で更新し、スペクトラムアナライザは分離された `SpectrumAnalyzerViewModel`（#774）が表示中かつ再生中（非最小化時）のみ 30fps タイマーでオンデマンド（Pull 型）更新する。シークバー等の動的更新要素には `DropShadowEffect` / `BlurEffect` を適用しない。

## 8. 関連Issue・仕様書

- [MainWindow.xaml](../../../../AudioEffector/Presentation/Views/MainWindow.xaml)
- [ユースケース](../../ユースケース/01_楽曲再生・再生制御.md)
- [主要オブジェクト一覧](../../主要オブジェクト/index.md)
- [デザイントークン](../../デザインシステム/01_デザイントークン仕様書.md)・[共通コントロール](../../デザインシステム/02_共通コントロールスタイル仕様書.md)
- [右側アルバム情報表示サイズ切り替え機能UI仕様書](../右側アルバム情報表示サイズ切り替え機能/右側アルバム情報表示サイズ切り替え機能UI仕様書.md)
- [リアルタイム音声コールバック軽量化 詳細設計書](../../../詳細設計/非機能設計/04_リアルタイム音声コールバック軽量化.md)
- [コードビハインド](../../../../AudioEffector/Presentation/Views/MainWindow.xaml.cs)
- [MainViewModel](../../../../AudioEffector/Presentation/ViewModels/MainViewModel.cs)（DSD `.dsf` / `.dff` 再生および埋め込みカバーアート表示対応、#542）
- [再生キュースライドパネルUI仕様書](../再生キュースライドパネル/再生キュースライドパネルUI仕様書.md)（.NET 10 移行に伴う再生キュー D&D 互換対応、#622／「次に再生」「再生キューに追加」実行時の情報トースト通知追加、#714／再生キュー全クリア操作の破壊的確認ダイアログ追加、#724／未定義 `ControlBorderBrush` の `BorderBrush` 統一に伴う再生操作 UI 影響なし確認、#745）
- [スペクトラムアナライザUI仕様書](../スペクトラムアナライザ/スペクトラムアナライザUI仕様書.md)（#774 にて `SpectrumAnalyzerViewModel` へ責務分離し、`PlayerControlViewModel` からは再生状態変化・トラック切替時のリセット通知のみを疎結合連携）
- [ショートカット入力UI仕様書](../ショートカット入力/ショートカット入力UI仕様書.md)（`ShortcutInputBox` の重複・競合警告インライン表示化に伴う再生操作 UI 影響なし確認、#715）
- [デザイントークン仕様書](../../デザインシステム/01_デザイントークン仕様書.md)（`MainWindow.xaml` 再生操作ボタン・バッジ・アイコンのテーマトークン統一、#746）
- 共通スタイル同期（#749）: PlayQueueSidePanel.xaml のヘッダ・タブバーへ SurfacePanelBorderStyle を適用（再生操作仕様への変更なし）。
- 共通スタイル同期（#751）: ShortcutInputBox.xaml の共通入力スタイル（StandardTextBoxStyle）統一およびフォーカス背景トークン化を反映。
- アイコン統一（#734）: 右パネル大サイズ・コンパクトサイズのお気に入りボタンをハート型＋`FavoriteAccentBrush` から星型ベクター `Path`＋`NeonCyanBrush`／日本語 `ToolTip="お気に入り切り替え"` へ統一。
- エンティティカプセル化同期（#819）: `PlayerControlViewModel` の再生状態更新を `Track.SetPlaying` ドメインメソッド経由へ統一（UI 仕様への変更なし）。

- レイヤー境界分離同期（#820）: `PlayerControlViewModel` / `NowPlayingViewModel` のアートワーク抽出を `IMetadataExtractor` / `IAlbumArtLoader` ポート経由へ移譲（UI 仕様への変更なし）。
- UI設定分離同期（#815）: ショートカット設定およびスペクトラム UI 設定の参照先を Presentation 層 `AudioEffector.Presentation.Settings`（`UiSettings` / `IUiSettingsService`）へ分離（UI 仕様への変更なし）。

- エンティティ UI 関心事分離同期（#811）: `PlayerControlViewModel` / `NowPlayingViewModel` / `StatusBarViewModel` の再生状態通知・音質表示整形を `TrackItemViewModel` / `TrackDisplayFormatter` へ移行（再生操作 UI 仕様に変更なし）。
- 内部型同期（#864）: イベント定義の `AudioEffector.Application.Events`（`IApplicationEvent`）移設に伴い `PlayerControlViewModel` / `NowPlayingViewModel` のイベント参照を更新（UI 仕様への変更なし）。
- 内部型同期（#866）: PlaybackState / RepeatMode 等の AudioEffector.Domain.Enums 集約に伴い PlayerControlViewModel の参照を更新（UI 仕様への変更なし）。
- 1 対 1 リファクタリング同期（#894）: `ISettingsService` の非同期単一公開統一に伴い、`PlayerControlViewModel` の設定参照・永続化を `SettingsSyncRunner` 経由の `LoadSettingsAsync` / `UpdateSettingsAsync` へ追従（UI 仕様への変更なし）。
