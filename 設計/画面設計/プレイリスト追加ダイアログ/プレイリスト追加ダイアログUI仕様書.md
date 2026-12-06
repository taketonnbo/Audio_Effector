# プレイリスト追加ダイアログ UI仕様書

## 1. 概要 (Overview)

対象楽曲（単曲、アルバム全曲、または複数選択された `Track` 群。全曲一覧・アルバム・アーティスト・最近再生した曲・リスニング統計ビューの各コンテキストメニューから起動）を追加する `UserPlaylist` を選択するモーダルダイアログ。

## 2. 実装イメージ（モックアップ）

### 2.1 ASCIIモックアップ

```text
+---------------------------------------------------+
| プレイリストに追加 (Add to Playlist)         [X]  |
+---------------------------------------------------+
| 追加対象:                                         |
| "Midnight City" - M83                             |
|                                                   |
| 追加先のプレイリストを選択:                       |
| +-----------------------------------------------+ |
| | > [📋] Driving Beats                (32 曲)   | | <- 選択中
| |   [📋] Chillout Lounge              (45 曲)   | |
| |   [📋] Synthwave 80s                (28 曲)   | |
| |   [📋] Acoustic Favorites           (18 曲)   | |
| |   [📋] Night Drive                  (50 曲)   | |
| +-----------------------------------------------+ |
|                                                   |
| [+ 新規プレイリストを作成して追加...]             |
| [ 新しいプレイリスト名を入力...                 ] |
+---------------------------------------------------+
|               [ 追加 (ADD) ]  [ キャンセル (CANCEL) ]
+---------------------------------------------------+
```

> **構想要素に関する注記**: モックアップ内の各プレイリスト曲数表示およびダイアログ内インライン新規プレイリスト作成は拡張構想（関連Issue: #233, #242, #254）です。

### 2.2 Figmaモックアップ
- [Figmaデザイン（準備中 / 別タスクにて作成予定）](#)

## 3. 画面配置とペインレイアウト

`400×480px`、`ResizeMode="NoResize"`、`WindowStartupLocation="CenterOwner"`（親ウィンドウ中央表示）。4行 `Grid` で、行0が対象曲案内ラベル（`Auto`）、行1がインクリメンタル検索ボックス（`Auto`）、行2がプレイリスト選択 `ListBox`＋Empty State（`*`）、行3が「`追加`」／「`キャンセル`」ボタン行（`Auto`）。

## 4. デザイントークンの適用

| トークン名 | カラー見本 (Preview) | カラーコード | 用途 |
| :--- | :---: | :--- | :--- |
| `WindowBackgroundBrush` | <span style="background-color:#161920;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #161920</span> | `#161920` | ダイアログ背景 |
| `ControlBackgroundBrush` | <span style="background-color:#232934;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #232934</span> | `#232934` | リスト・ボタン背景 |
| `ControlBackgroundHighlightBrush` | <span style="background-color:#2F3746;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #2F3746</span> | `#2F3746` | ボタンホバー背景 |
| `TextForegroundBrush` | <span style="background-color:#F0F4F8;color:#161920;padding:2px 8px;border-radius:3px;">■ #F0F4F8</span> | `#F0F4F8` | 主テキスト |
| `NeonCyanBrush` | <span style="background-color:#00FFFF;color:#161920;padding:2px 8px;border-radius:3px;">■ #00FFFF</span> | `#00FFFF` | 選択行強調・追加ボタンアクセント |

## 5. 構成要素と共通コントロール

- **完全日本語化 & 不透明維持原則 (#738)**: ウィンドウタイトル「`プレイリストに追加`」、単曲／複数曲対応の上部見出し（「`「{曲名}」を追加するプレイリストを選択:`」／「`「{曲名}」ほか {N-1} 曲を追加するプレイリストを選択:`」）、下部右寄せの「`追加`」（`PrimaryButtonStyle`）・「`キャンセル`」（`SecondaryButtonStyle`）をすべて日本語へ統一し、`WindowBackgroundBrush` / `PanelBackgroundBrush` / `ControlBackgroundBrush` / `BorderBrush` の不透明維持原則を遵守する（`SurfaceCard*` / `SurfacePanel*` トークン不使用）。
- **インクリメンタル検索ボックス**: `SearchBoxBorderStyle` + `SearchBoxTextBoxStyle` + クリアボタンを配置し、`SearchKeyword` により `FilteredPlaylists` をリアルタイム絞り込みする（絞り込みで選択中項目が外れた場合は `SelectedPlaylist = null` へ安全リセット）。
- **プレイリスト一覧 & Empty State**: 各行（`StandardListBoxItemStyle`）に 36×36 の 2×2 ミニサムネイル（0 曲時は `♪` フォールバック）・プレイリスト名・曲数（`{N} 曲`）を表示し、ダブルクリックでの即時確定にも対応する。プレイリスト 0 件時（「プレイリストがありません」）と検索ヒット 0 件時（「該当するプレイリストがありません」）で Empty State 案内を出し分ける。

## 6. アニメーションとインタラクション

- **確定 (`追加` / ダブルクリック)**:
  - プレイリスト未選択時は「`追加`」ボタン（`OkButton`）を無効化（`IsEnabled="{Binding CanAdd}"`）し、ツールチップ（`ToolTipService.ShowOnDisabled="True"`）で「追加先のプレイリストを選択してください」と案内する（未選択時の警告 `MessageBox` は廃止、#715）。
  - プレイリストを選択すると「`追加`」ボタンが即座に有効化され、押下または行ダブルクリックで `DialogResult = true` で閉じ、呼び出し元（`PlaylistViewModel`）が対象トラック群を追加する。
  - なお呼び出し元（`PlaylistViewModel`）の「プレイリストに追加」系コマンド（`AddSelectedToPlaylistCommand` / `ShowAddToPlaylistDialogCommand` / `ShowAddAlbumToPlaylistDialogCommand`）もトラック未選択時は `CanExecute = false` で事前ガードし、未選択警告 `MessageBox` を表示しない（#715）。
- **重複スキップと結果通知 (`PlaylistViewModel`)**:
  - 対象プレイリスト内に同一 `TrackId` の楽曲が既に存在する場合は `PlaylistApplicationService.AddTracksPreservingOrder` で重複登録をスキップし、`PlaylistApplicationService.SavePlaylistAsync` で単一保存する（`PlaylistViewModel` 側の再生経路は `AudioApplicationService.PlayCollectionAsync` へ集約されており、非 DI フォールバック経路では `AudioApplicationServiceFactory.CreateForAudioService` 経由で解決しつつ、本ダイアログの追加・永続化責務とは分離されている、#837, #891）。
  - 追加完了時はモーダル `MessageBox` を出さず、非ブロッキングの日本語トースト通知（`IToastService`: 1 曲／複数曲の新規追加成功時は `ShowSuccess`、既存 `TrackId` 重複のみで追加 0 件時は `ShowInfo`）を発行し、対象トラックの `IsSelected` フラグリセット、2×2サムネイル更新、現在表示中プレイリストへの即時反映、および `playlists.json`（`TrackIds` 一本化形式、#809）保存を実行する（#714）。保存失敗時は共通カスタムダイアログ（`IDialogService` / `CommonMessageDialog`）で日本語の警告通知を表示する。
- **取消 (`キャンセル`)**: 「`キャンセル`」押下またはウィンドウを閉じると追加をキャンセルする。

## 7. パフォーマンス最適化要件

ListBoxがスクロールを所有する。Recycling／Pixelなどの4条件は明示指定しない。固定数の操作要素に動的エフェクトは使わない。

共通要件は[共通パフォーマンス設計方針](../../詳細設計/速度改善/00_共通パフォーマンス設計方針.md)および[UI スレッド・非同期制御・コレクション更新最適化詳細設計書](../../詳細設計/速度改善/03_UIスレッド・非同期制御・コレクション更新最適化.md)に従う。プレイリスト一覧が未ロードの状態でダイアログが開かれる場合は、`ShowAddTracksDialog` 冒頭の `EnsurePlaylistsLoaded()` により確実にロード済み状態を保証する（#510）。多数の項目の標準指定は `IsVirtualizing=True / VirtualizationMode=Recycling / ScrollUnit=Pixel / CanContentScroll=True`。上記の個別構成と区別して適用範囲を判断する。

## 8. 関連Issue・仕様書

- [PlaylistSelectionDialog.xaml](../../../AudioEffector/Presentation/Views/PlaylistSelectionDialog.xaml)
- [ユースケース](../../ユースケース/03_プレイリスト管理.md)
- [主要オブジェクト一覧](../../主要オブジェクト/index.md)
- [デザイントークン](../../デザインシステム/01_デザイントークン仕様書.md)・[共通コントロール](../../デザインシステム/02_共通コントロールスタイル仕様書.md)
- [コードビハインド](../../../AudioEffector/Presentation/Views/PlaylistSelectionDialog.xaml.cs)
- [PlaylistViewModel](../../../AudioEffector/Presentation/ViewModels/PlaylistViewModel.cs)（#666 での背景プロパティ整理および #725 での `InputBox` の `IDialogService.ShowInput` 統合後も本ダイアログ連携・重複スキップ仕様に変更なし）
- テーマトークン同期（#746）: `PlaylistSelectionDialog.xaml` の選択背景・ホバー背景・ADD ボタン色直書きを `NeonCyanBrush` / `InverseTextForegroundBrush` / `ControlBackgroundHighlightBrush` へ統一。
- 共通スタイル同期（#750）: `PlaylistSelectionDialog.xaml` のインラインボタンを `PrimaryButtonStyle` / `SecondaryButtonStyle` へ統一。
- 共通スタイル同期（#752）: `PlaylistSelectionDialog.xaml` のプレイリスト一覧行コンテナを `StandardListBoxItemStyle`（角丸 4・非選択時ホバー・フォーカス対応）へ統一。
- 責務分離同期（#735）: `PlaylistViewModel` からお気に入り画面共用分岐を分離（本ダイアログ連携仕様への影響なし）。
- 2ペイン刷新同期（#736）: `PlaylistViewModel` の 2 ペイン検索・ソート・表示行対応を反映（本ダイアログ連携仕様への影響なし）。
- D&D曲順並び替え同期（#737）: `PlaylistViewModel.ReorderTrackAsync` 追加に伴う本ダイアログ連携仕様への影響なし。
- ダイアログ日本語化・操作性改善（#738）: タイトル・見出し（単曲／複数曲対応）・ボタンを完全日本語化し、36×36 2×2 サムネイル・曲数表示・`SearchBox*` インクリメンタル検索・Empty State・ダブルクリック確定を追加（不透明維持原則を `ThemeResourceTests` で自動ガード）。
- 参照キー統一同期（#810）: `PlaylistViewModel` のお気に入り状態適用を `TrackId` ベースへ統一（本ダイアログ連携仕様への影響なし）。
- エンティティカプセル化同期（#819）: `PlaylistViewModel` のプレイリスト更新・ロールバックを `UserPlaylist` ドメインメソッド経由へ統一（UI 仕様への変更なし）。

- エンティティ UI 関心事分離同期（#811）: `PlaylistSelectionDialog` の一覧および選択バインディングを `PlaylistItemViewModel`（`FilteredPlaylists` / `SelectedPlaylistItem`）へ移行し、4 分割サムネイル表示を Presentation 層 ViewModel から供給（画面レイアウト・操作仕様に変更なし）。
- 内部型同期（#864）: イベント定義の `AudioEffector.Application.Events`（`IApplicationEvent`）移設に伴い `PlaylistViewModel` のイベント参照を更新（UI 仕様への変更なし）。
