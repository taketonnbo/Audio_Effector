# オブジェクト抽出テーブル: 接続機器 (Device)

## 1. 基本情報
- **オブジェクト名**: 接続機器（外部デバイス）
- **英語名**: Device（実装クラス: `MainViewModel.DeviceViewModel`, `DeviceAlbum`, `DeviceTrack`, `DeviceAlbumItemViewModel`, `DeviceTrackItemViewModel`）
- **分類**: セカンダリオブジェクト / ターゲット（ロケーション）オブジェクト
- **責務**: PCに接続されたリムーバブルドライブ（USBメモリ、SDカード等）やMTPポータブルオーディオプレイヤーの内部フォルダ構造・転送済み楽曲を表現し、楽曲転送先・端末→PC取り込み元およびストレージ管理対象としての役割を担う。

## 2. コレクション / シングル構成

> [!IMPORTANT]
> **コレクション / シングル構成**:
> - **コレクション表示**:
>   - `DeviceSyncView.xaml` 上部の「CONNECTED DEVICE」コンボボックス（`DeviceBrowserViewModel.RemovableDrives`）。
> - **シングル表示**:
>   - `DeviceSyncView.xaml` の上部ペイン（選択機器の容量・接続種別ヘッダー、ディレクトリ・ファイル一覧 `DeviceDirectories`、パスナビゲーションバー `CurrentDevicePath`、既定フォルダ登録トグル）および下部ペイン（ライブラリ選択リスト・容量予測バー・転送進捗／キャンセル）。
>   - `DeviceManagerDialog.xaml`（選択機器内の転送済みアルバム `DeviceAlbums`（`DeviceAlbumItemViewModel`）および収録曲 `DeviceTrackItemViewModel` の一覧・削除・端末→PC 取り込みダイアログ）。

## 3. 属性（プロパティ）定義

接続機器・端末内コンテンツのモデル属性と、画面操作用の ViewModel 状態を分離して定義します。

### 3.1 モデル属性（接続機器・端末内アルバム／楽曲）

| 対象クラス | 主なプロパティ | 型 | 説明 |
| :--- | :--- | :--- | :--- |
| **`MainViewModel.DeviceViewModel`** | `Name`, `DeviceKey`, `Type` / `ConnectionTypeLabel` | `string` / `DeviceType` | デバイス表示名、既定転送先フォルダ記憶用の機器識別子、接続種別（`USB` / `MTP`） |
| **`MainViewModel.DeviceViewModel`** | `Drive`, `MtpDevice`, `RootPath` | `DriveInfo?` / `MediaDevice?` / `string` | ファイルシステムドライブまたは MTP デバイス実体とルートパス |
| **`MainViewModel.DeviceViewModel`** | `HasStorageInfo`, `TotalSpaceBytes`, `FreeSpaceBytes`, `UsedSpaceRatio`, `StorageSummaryText` | `bool` / `long` / `double` / `string` | ストレージ容量・空き容量・使用率バー値・サマリ表示（取得不可時はフォールバック） |
| **`DeviceAlbum`** ([DeviceAlbum.cs](../../../AudioEffector.Domain/Entities/DataTransfer/DeviceAlbum.cs)) | `Id` / `Path`, `Title`, `Artist`, `Tracks` | `DevicePath` / `string` / `IReadOnlyList<DeviceTrack>` | `Entity<DevicePath>` を継承する端末内アルバムの純粋ドメインエンティティ（`Path` は基底 `Id` へ委譲、`Title`/`Artist` 空文字時は `"Unknown Album"` / `"Unknown Artist"` 補完、同一性は `DevicePath` の大文字小文字非区別比較、`AddTrack` / `ReplaceTracks` で同一パス重複を排除） |
| **`DeviceTrack`** ([DeviceTrack.cs](../../../AudioEffector.Domain/Entities/DataTransfer/DeviceTrack.cs)) | `Id` / `Path`, `Title`, `Artist`, `Album`, `FileSizeBytes` | `DevicePath` / `string` / `long` | `Entity<DevicePath>` を継承する端末内楽曲の不変ドメインエンティティ（`Path` は基底 `Id` へ委譲、`Title` 空時は `path.FileName` 補完、`FileSizeBytes` 負値は `0` クランプ、同一性は `DevicePath` の大文字小文字非区別比較） |
| **`DeviceAlbumItemViewModel` / `DeviceTrackItemViewModel`** | `IsSelected`, `IsExpanded`, `Tracks` | `bool` / `ObservableCollection<DeviceTrackItemViewModel>` | `DeviceAlbum` / `DeviceTrack` の UI バインディング用ラッパー（`DeviceManagerDialog.xaml` で使用） |

### 3.2 画面状態・転送設定 ([DeviceBrowserViewModel.cs](../../../AudioEffector/Presentation/ViewModels/DeviceBrowserViewModel.cs) / [DeviceManagerViewModel.cs](../../../AudioEffector/Presentation/ViewModels/DeviceManagerViewModel.cs))

| プロパティ名 | 型 | 説明 | 実装箇所 |
| :--- | :--- | :--- | :--- |
| **RemovableDrives / SelectedDevice / HasConnectedDevices** | `ObservableCollection<DeviceViewModel>` / `DeviceViewModel?` / `bool` | 検出済みデバイス一覧・選択中デバイス・接続有無 | `DeviceBrowserViewModel` |
| **CurrentDevicePath / DeviceDirectories** | `string` / `ObservableCollection<DirectoryItem>` | 機器内の現在閲覧中/転送先フォルダパスとサブフォルダ・ファイル一覧 | `DeviceBrowserViewModel` |
| **IsCurrentFolderDefault / CurrentDeviceDefaultFolderPath** | `bool` / `string` | 選択中機器の既定転送先フォルダ登録状態（`AppSettings.DeviceTransfer.DeviceDefaultTransferFolders` に永続化） | `DeviceBrowserViewModel` |
| **SelectedSizeSummaryText / IsInsufficientSpace** | `string` / `bool` | 選択楽曲の合計サイズ予測と空き容量不足判定 | `DeviceBrowserViewModel` |
| **IsTransferring / TransferProgress / IsCancelling** | `bool` / `double` / `bool` | 転送処理中フラグ・進捗率（`0`〜`100`%）・キャンセル要求状態 | `DeviceBrowserViewModel` |
| **DeviceAlbums / IsImporting / ImportProgress / IsCancellingImport** | `ObservableCollection<DeviceAlbumItemViewModel>` / `bool` / `double` | 端末内アルバム一覧および端末→PC 取り込み進捗・キャンセル状態 | `DeviceManagerViewModel` |
| **形式変換・`.lrc` 同梱転送設定** | `bool` / `LrcTransferOptions` | 転送時の MP4→M4A（`ConvertMp4ToM4a`）・FLAC→MP3（`ConvertFlacToMp3`）自動変換、および新規転送トラックへの種別別 `.lrc` 歌詞ファイル同梱設定 | `DeviceTransferSettings` (`AppSettings.DeviceTransfer`), `IAudioTranscodeService`, `DeviceBrowserViewModel.GetCurrentLrcTransferOptions` |

## 4. アクション（操作）定義

| アクション名 | 動詞 | トリガー / 操作 | 影響・結果 | 状態 | 関連コマンド / 実装 |
| :--- | :--- | :--- | :--- | :---: | :--- |
| **機器検出・更新** | Refresh | `ViewType.DeviceSync` への画面切替、または更新ボタン押下 | リムーバブルドライブおよび MTP 機器を検出し `RemovableDrives` を更新 | 実装済み | `RefreshDrives` / `RefreshDrivesCommand` ([DeviceBrowserViewModel.cs](../../../AudioEffector/Presentation/ViewModels/DeviceBrowserViewModel.cs)) |
| **機器選択・全階層重複スキャン** | Select / Scan | コンボボックスで対象機器を選択 | ルートまたは登録済み既定フォルダを開き、全サブ階層をスキャンして `AlbumItemViewModel.IsOnDevice` / `TrackItemViewModel.IsOnDevice`（曲単位グレーアウト・アルバム全曲転送済み判定）を更新 | 実装済み | `SelectedDevice` セッター |
| **フォルダ移動・再読込** | Browse | フォルダ項目のダブルクリック、上部「`..`」（親階層へ）ボタン、「`↻`」ボタン | 選択フォルダへの移動・再読込と重複転送状態（`AlbumItemViewModel.IsOnDevice` / `TrackItemViewModel.IsOnDevice`）の再判定 | 実装済み | `NavigateDirectoryCommand`, `NavigateUpCommand`, `RefreshDirectoryCommand` |
| **既定転送先フォルダ記憶** | Set Default Folder | ナビゲーションバーの既定フォルダ切替ボタン（`☆ 既定` / `★ 既定`） | 機器（`DeviceKey`）ごとの既定転送先フォルダを `AppSettings.DeviceTransfer.DeviceDefaultTransferFolders` へ登録・解除 | 実装済み | `ToggleDefaultFolderCommand`, `SetDefaultFolderCommand`, `ClearDefaultFolderCommand` |
| **アルバム/楽曲転送（変換・`.lrc` 同梱）** | Transfer | 下部リストで未転送アルバム/曲を選択し「`TRANSFER SELECTED`」ボタン押下 | 容量予測・確認ダイアログのうえ `<CurrentDevicePath>\<Artist>\<Album>\<FileName>` へ転送（重複スキップ、設定に応じた MP4→M4A / FLAC→MP3 変換、新規転送曲への種別別 `.lrc` 歌詞ファイル同梱、1曲単位エラーハンドリング） | 実装済み | `TransferSelectedCommand` ([DeviceBrowserViewModel.cs](../../../AudioEffector/Presentation/ViewModels/DeviceBrowserViewModel.cs)), `TransferTracksCommand` ([DeviceSyncViewModel.cs](../../../AudioEffector/Presentation/ViewModels/DeviceSyncViewModel.cs)) |
| **転送キャンセル** | Cancel Transfer | 転送進捗バー横のキャンセルボタン押下 | 進行中の転送を安全に中断し、結果サマリを表示 | 実装済み | `CancelTransferCommand` |
| **機器管理を開く** | Manage | 「`⚙ Manage`」ボタン押下 | `DeviceManagerDialog` を開きデバイス内のアルバム・楽曲一覧を表示（閉じた後に転送画面を再同期） | 実装済み | `ShowDeviceManagerCommand` |
| **端末→PC 取り込み・キャンセル** | Import from Device | `DeviceManagerDialog` 内のアルバム/曲取り込みボタン、またはキャンセルボタン押下 | デバイス上のアルバムまたは楽曲を PC 側フォルダへ取り込み（進捗表示・キャンセル対応） | 実装済み | `ImportAlbumCommand`, `ImportTrackCommand`, `CancelImportCommand` ([DeviceManagerViewModel.cs](../../../AudioEffector/Presentation/ViewModels/DeviceManagerViewModel.cs)) |
| **端末内アルバム/曲の削除** | Delete on Device | `DeviceManagerDialog` 内のアルバム削除または曲削除ボタン押下 | デバイス上の実ファイルを削除（アルバム内最後の1曲削除時は空フォルダも自動削除） | 実装済み | `DeleteAlbumCommand`, `DeleteTrackCommand` ([DeviceManagerViewModel.cs](../../../AudioEffector/Presentation/ViewModels/DeviceManagerViewModel.cs)) |

## 5. 拡張設計指針
- **対象ドライブのフィルタ拡充**: 常時接続している外付けドライブ等を転送先候補から除外できる設定の検討。
