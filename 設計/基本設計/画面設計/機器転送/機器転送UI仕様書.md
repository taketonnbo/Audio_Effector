# 機器転送 UI仕様書

## 1. 概要 (Overview)

接続機器の転送先を選び、PC側のAlbum／Trackをコピーする。対象はDevice、Album、Track。

## 2. 実装イメージ（モックアップ）

### 2.1 ASCIIモックアップ

```text
【通常状態 (転送対象選択時)】
+--------------------------------------------------------------------------------------------------------------------+
| 接続機器: [ WALKMAN NW-A100 (E:\) ▼ ]   空き容量: [======--------] 24.5 GB / 64.0 GB      [⚙ ストレージ管理]       |
+--------------------------------------------------------------------------------------------------------------------+
| [機器側エクスプローラー] パス: E:\Music\                                            [.. 上へ] [↻ 更新]             |
| +----------------------------------------------------------------------------------------------------------------+ |
| | [📁] Hi-Res       [📁] Pop & Rock    [📁] Soundtracks   [📁] Unsorted                                          | |
| +----------------------------------------------------------------------------------------------------------------+ |
|=================================== 分割スプリッター (上下ドラッグでリサイズ) =====================================|
| [PC側ライブラリから転送するアルバム / 楽曲を選択]                    選択中: 3 アルバム, 38 曲 (2.1 GB / 空き十分) |
| +----------------------------------------------------------------------------------------------------------------+ |
| | [✓] [Art 40] Random Access Memories - Daft Punk (13曲, 680MB)                               [v 収録曲を展開]   | |
| | [✓] [Art 40] Starboy - The Weeknd (18曲, 420MB)                                             [v 収録曲を展開]   | |
| | [ ] [Art 40] Currents - Tame Impala (13曲, 510MB)                                           [v 収録曲を展開]   | |
| | [✓] [Art 40] Hurry Up, We're Dreaming - M83 (7曲選択 / 22曲中, 310MB)                       [^ 収録曲を閉じる] | |
| |     |-- [✓] 01. Intro (05:22)        |-- [✓] 02. Midnight City (04:03)    |-- [ ] 03. Reunion (03:55)          | |
| +----------------------------------------------------------------------------------------------------------------+ |
| [ ▶ 選択した楽曲を機器へ転送 (38曲 / 2.1 GB) ]                                                                    |
+--------------------------------------------------------------------------------------------------------------------+

【転送実行中 (Transferring)】
+--------------------------------------------------------------------------------------------------------------------+
| 転送中: 14 / 38 曲 (42%) - "Midnight City.flac" をコピーしています...                                              |
| [====================================------------------------------------------------] 42% (残り時間: 約1分20秒)  |
|                                                                                                  [✕ 転送を中止]    |
+--------------------------------------------------------------------------------------------------------------------+
```

> **構想要素に関する注記**: モックアップ内の残り時間推定は拡張構想です。接続種別・空き容量バー・選択サマリ・再検出ボタン・未接続時案内表示・形式変換転送（#96, #97）・転送前確認/警告ダイアログ（#386）・転送中詳細進捗パネル（プログレスバー・件数・処理中ファイル名・フェーズ・`✕ 転送を中止` ボタン）・転送結果サマリダイアログ（#387）・および「`⚙ Manage`」ダイアログからの PC 逆転送インポート機能（#388）は実装済みです。

### 2.2 Figmaモックアップ
- [Figmaデザイン（準備中 / 別タスクにて作成予定）](#)

## 3. 画面配置とペインレイアウト

`CurrentViewType = DeviceSync`、`DataContext` は `MainViewModel.DeviceBrowser`（`DeviceBrowserViewModel`：UI 状態・コマンド・ダイアログ表示を担い、機器検出・接続・階層探索・重複判定・容量取得・既定フォルダ管理・転送実行ユースケースは `DataTransferApplicationService` へ委譲し、パス判定・事前チェック算出・設定オプション解決・クライアント生成は `DevicePathHelper` / `TransferPrecheckEvaluator` / `DeviceTransferOptionsHelper` / `DeviceStorageClientFactory` を利用、#892）。行0が機器側エクスプローラー `1*`、行1が高さ `5px` の `GridSplitter` `Auto`、行2がPC側アルバム/楽曲選択一覧 `1*`、行3が下部進捗テキストおよび転送開始ボタン `Auto` の4行構成。上下の領域配分を `GridSplitter` のドラッグで調整できる。

## 4. デザイントークンの適用

| トークン名 | カラー見本 (Preview) | カラーコード | 用途 |
| :--- | :---: | :--- | :--- |
| `ControlBackgroundBrush` | <span style="background-color:#232934;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #232934</span> | `#232934` | 入力・カード・リスト背景 |
| `TextForegroundBrush` | <span style="background-color:#F0F4F8;color:#161920;padding:2px 8px;border-radius:3px;">■ #F0F4F8</span> | `#F0F4F8` | 主テキスト |
| `SecondaryTextForegroundBrush` | <span style="background-color:#A0AEC0;color:#161920;padding:2px 8px;border-radius:3px;">■ #A0AEC0</span> | `#A0AEC0` | アーティスト名・パス表示 |
| `NeonCyanBrush` | <span style="background-color:#00FFFF;color:#161920;padding:2px 8px;border-radius:3px;">■ #00FFFF</span> | `#00FFFF` | 見出し・転送ボタンアクセント |

機器 `ComboBox` と `"⚙ Manage"` ボタンは高さ `30px`、上へ（`..`）／更新（`↻`）ボタンは `30×25px`、転送ボタンは高さ `50px`。アルバム行アートは `40×40px`、名称 `14pt`、アーティスト `11pt`。

## 5. 構成要素と共通コントロール

- **上部（機器側エクスプローラー）**: `"CONNECTED DEVICE"` 見出し、接続機器 `ComboBox`（リムーバブルドライブおよびMTPデバイス両対応）、`"↻ 機器を再検出"` ボタン（`RefreshDrivesCommand`）、`"⚙ Manage"` ボタン、接続機器詳細ヘッダーバー（接続種別バッジ `USB`/`MTP`・使用率プログレスバー `UsedSpaceRatio`・空き/総容量テキスト `StorageSummaryText`）、親フォルダへ移動 `".."`、現在パス `CurrentDevicePath`、既定転送先フォルダ登録／解除トグルボタン `"☆ 既定"` / `"★ 既定"`（`ToggleDefaultFolderCommand`・登録済みフォルダ表示中は `NeonCyanBrush` ハイライト）、再読込 `"↻"`、フォールバック通知テキスト（`DefaultFolderStatusMessage`）、および `DeviceDirectories`（サブフォルダ `📁` とファイル `📄` の一覧）を表示する。機器未接続時（`HasConnectedDevices == False`）はフォルダ一覧の代わりに未接続案内と再検出ボタンのエンプティ状態を表示する。
- **下部（PC側選択リスト）**: `"SELECT ALBUMS / TRACKS TO TRANSFER"` 見出し、右側の選択サマリ表示（`SelectedSizeSummaryText`: 選択アルバム数・曲数・合計サイズ・空き十分／容量不足の警告色表示）、`Albums` の `Expander` と `CheckBox`（展開時は配下 `Tracks` の `CheckBox`）。
- **重複防止とロック・詳細進捗と結果サマリ**: 選択中フォルダ（`CurrentDevicePath`）配下の既存音声ファイルを非同期で一括インデックス化し（ルート直下での全階層再帰走査は回避しつつ代表アーティスト新配置および曲別アーティスト旧配置・旧禁止文字除去配置・旧末尾ピリオド保持配置の既知転送先候補フォルダのみ照合）、フォルダ名のファイル名禁止文字（`/`, `\`, `:`, `*`, `?`, `"`, `<`, `>`, `|` および制御文字）を `_`（アンダースコア）へ置換し末尾ピリオド・空白を除去する保存時と同一規則で正規化した相対パス（`<Artist>\<Album>\<拡張子除去ファイル名>`。`<Artist>` は PC ライブラリで解決したアルバムの代表アーティスト、旧配置の曲別アーティスト配下・旧禁止文字除去配置・旧末尾ピリオド保持配置・直下フラット配置含む）ベースで別アルバム間の同名衝突を防ぎつつ曲単位の `TrackItemViewModel.IsOnDevice` を判定する。新配置・旧配置の既転送曲は曲単位で `CheckBox` が無効化・曲名が半透明（`Opacity="0.5"`）でグレーアウトされ、アルバム選択 ON 時も未転送曲のみ自動選択される。全曲転送済みのアルバムは `Album.IsOnDevice = True` に自動連動し、アルバムの `CheckBox`・タイトル表示も非活性・グレーアウトされる（デバイス未選択・切断時は自動リセット、転送実行時にも既転送曲は除外される）。転送中（`IsTransferring = True`）はナビゲーション・選択・転送ボタンをロックし、ボタン文言を `"TRANSFERRING..."` に切り替えるとともに、詳細進捗パネル（`ProgressBar` 0〜100% `Mode=OneWay`、件数・パーセント `TransferProgressCountText`、処理中ファイル名 `CurrentTransferFileName`、フェーズテキスト `TransferPhaseText`、および `✕ 転送を中止` ボタン `CancelTransferCommand`）を表示する。転送完了・キャンセル・中断時は再走査による選択状態・非活性状態の反映完了後に操作ロックを解除し、**失敗・スキップ 0 件かつキャンセル／中断なしの完全成功時はモーダルを出さず非ブロッキングの成功トースト通知（`IToastService.ShowSuccess`）のみで完了を案内**し、失敗・スキップあり、またはキャンセル・回復不能エラー中断時のみテーマ準拠の結果サマリダイアログ（`TransferResultDialog`：成功／スキップ／失敗件数および失敗曲一覧）を表示する（#714）。また、外部機器の検出時（情報トースト）、機器転送画面表示中の切断による自動退避時（警告トースト）、および他画面での切断時（情報トースト）にもトースト通知を発行する。

## 6. アニメーションとインタラクション

- 画面遷移時（`ViewType.DeviceSync`）に自動で `RefreshDrives()` を実行し、スペクトラムアナライザを非表示（`IsSpectrumVisible = false`）に格納する。
- 機器内フォルダ（`📁`）のダブルクリックで下位階層へ移動、`".."` ボタンは `NavigateUpCommand`、`"↻"` ボタンは `RefreshDirectoryCommand`、`"⚙ Manage"` ボタンは `OpenDeviceManagerCommand`（`DeviceManagerDialog` 表示）を実行する。
- **転送ボタンの事前ガードとインラインヒント（#715）**: 接続機器未選択・ドライブ外パス指定・MTP デバイス未接続・転送対象トラック未選択時は `TransferSelectedCommand` の `CanExecute` を `false` として `"TRANSFER SELECTED"` ボタン（`TransferSelectedButton`）を無効化し、ボタン直上のインラインヒント（`TransferDisabledHintTextBlock`）およびボタンのツールチップ（`ToolTipService.ShowOnDisabled="True"`）で理由を案内する（事前チェック用の警告 `MessageBox` は廃止）。
- アルバム/楽曲にチェックを入れて `"TRANSFER SELECTED"`（`TransferSelectedCommand`）を押下すると、転送開始前に空き容量不足および音声フォーマット自動変換対象の有無をチェックする。いずれかに該当する場合はテーマ準拠の確認・警告ダイアログ（`TransferConfirmationDialog`）を 1 回だけ表示し（両方該当時は 1 ダイアログへ統合表示、容量不足時は安全側としてキャンセルを既定ボタン）、ユーザーが「転送を開始」／「そのまま転送を開始」を選択した場合のみ転送を開始する（該当しない通常転送ではダイアログを省略して即座に開始する）。設定で変換オプションが有効な場合、`.mp4` は `.m4a` へ、`.flac` は `.mp3` へ自動変換して転送し一時ファイルを自動削除する。また、設定画面の「データ管理・その他」→「機器転送設定」で有効な種別の同階層・同名 `.lrc` が存在する場合は、変換後音声ファイルと同名ベースで同一フォルダへ同梱転送される [#442]。なお `.lrc` は曲単位重複判定の対象外とする。転送中にメインウィンドウを閉じようとした場合は共通カスタムダイアログ（`IDialogService` / `CommonMessageDialog`、安全側「いいえ」既定）で中断確認を表示する。接続エラー・フォルダ読込エラー・転送失敗エラー等の通知も `IDialogService` 経由で日本語表示する。

## 7. パフォーマンス最適化要件

PC側アルバム一覧 `ListBox` には `VirtualizingStackPanel.IsVirtualizing="True"` および `VirtualizationMode="Recycling"` を指定する（機器ディレクトリ一覧および展開トラック `ItemsControl` は標準描画）。また、`DeviceBrowserViewModel` は `Albums.CollectionChanged`（`BulkObservableCollection<T>` による `Reset` 含む）および選択状態変更時のサマリ再計算を `DispatcherPriority.Background` でコアレッシングし、`UpdateSelectionSummary()` はコレクション複製を排除した 1 パス走査で実行することで大量アルバム読み込み時の $O(A \times T)$ 重複集計を防止する（詳細: [03_UIスレッド・非同期制御・コレクション更新最適化.md](../../../詳細設計/非機能設計/03_UIスレッド・非同期制御・コレクション更新最適化.md)）。

## 8. 関連Issue・仕様書

- [DeviceSyncView.xaml](../../../../AudioEffector/Presentation/Views/DeviceSyncView.xaml)
- [ユースケース](../../ユースケース/05_機器転送・同期.md)
- [主要オブジェクト一覧](../../主要オブジェクト/index.md)
- [デザイントークン](../../デザインシステム/01_デザイントークン仕様書.md)・[共通コントロール](../../デザインシステム/02_共通コントロールスタイル仕様書.md)
- [機器ストレージ管理UI仕様書](../機器ストレージ管理/機器ストレージ管理UI仕様書.md)
- [コードビハインド](../../../../AudioEffector/Presentation/Views/DeviceSyncView.xaml.cs)
- [DeviceBrowserViewModel](../../../../AudioEffector/Presentation/ViewModels/DeviceBrowserViewModel.cs)（対応拡張子定義を `AudioPath.SupportedExtensions` へ一元化、#562）
- テーマトークン同期（#746）: `DeviceSyncView.xaml` の ComboBox・GridSplitter・フォルダアイコン・容量不足警告・転送ボタン色直書きを `ControlBackgroundBrush` / `BorderBrush` / `HiResBadgeBrush` / `DangerBrush` / `NeonCyanBrush` / `InverseTextForegroundBrush` 等へ統一。
- 共通スタイル同期（#749）: DeviceSyncView.xaml のエンプティ状態カード・進捗パネルへ SurfaceCardBorderStyle（角丸 8px 統一）を適用。
- 共通スタイル同期（#750）: `DeviceSyncView.xaml` のインラインボタンを `PrimaryButtonStyle` / `SecondaryButtonStyle` へ統一。
- 共通スタイル同期（#751）: DeviceSyncView.xaml の接続機器選択 ComboBox からローカルスタイル・インライン色指定を撤去し NeonComboBoxStyle へ統一。
- 共通スタイル同期（#752）: `DeviceSyncView.xaml` の接続種別バッジを `StatusBadgeBorderStyle`、フォルダ一覧行を `StandardListBoxItemStyle` へ統一。
- 内部型同期（#818）: `Track.FilePath` の `AudioPath` 値オブジェクト統一に伴い `DeviceBrowserViewModel` のファイル名・パス取得を適合（UI 仕様への変更なし）。

- レイヤー境界分離同期（#820）: `DeviceBrowserViewModel` の直接ファイルシステム操作を `IFileSystemService` ポート経由へ移譲（UI 仕様への変更なし）。
- ドメイン純粋化同期（#813）: `DeviceAlbum` / `DeviceTrack` の WPF バインディング依存分離に伴い、`DeviceSyncViewModel` の一覧保持を `DeviceAlbumItemViewModel` / `DeviceTrackItemViewModel` へ移行（UI 仕様への変更なし）。

- エンティティ UI 関心事分離同期（#811）: `DeviceSyncView.xaml` の PC ライブラリ一覧バインディングを `AlbumItemViewModel` / `TrackItemViewModel`（`LibraryViewModel.AlbumItems` 共有参照）へ移行し、選択連動・転送済みグレーアウトを Presentation 層で管理（画面レイアウト・操作仕様に変更なし）。
