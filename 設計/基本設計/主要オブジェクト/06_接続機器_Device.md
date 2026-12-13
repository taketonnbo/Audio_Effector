# 主要オブジェクト仕様書: 接続機器 (Device)

- **対応する原典（Canon）**: [ドメインルール 原典](../../原典/共通/01_ドメインルール.md)
- **正本実装**: `AudioEffector.Domain/Entities/DataTransfer/DeviceAlbum.cs` / `DeviceTrack.cs` / `AudioEffector.Domain/ValueObjects/DevicePath.cs`（接続機器記述子: `AudioEffector.Application/Common/ConnectedDeviceDescriptor.cs`）

## 1. 基本情報（ドメイン責務）

- **オブジェクト名**: 接続機器（外部デバイスおよび端末内アルバム・楽曲）
- **英語名**: `Device` / `DeviceAlbum` / `DeviceTrack`
- **分類**: エンティティ群（`DeviceAlbum`・`DeviceTrack` は `Entity<DevicePath>` 継承）および接続セッション内記述モデル（`ConnectedDeviceDescriptor`・非永続化）
- **責務**: USB マスストレージ（リムーバブルドライブ）または MTP 接続された外部オーディオ機器の識別・接続方式・ストレージ容量（`ConnectedDeviceDescriptor`）、および機器内に格納されたアルバムフォルダ（`DeviceAlbum`）と楽曲ファイル（`DeviceTrack`）の構造・同一性・重複排除の不変条件を表現する。

## 2. 主要属性の定義

### 2.1 `DeviceAlbum` エンティティ属性

| 属性名 | 型 | 意味・不変制約 |
| :--- | :--- | :--- |
| **Id** / **Path** | `DevicePath` | 機器上のアルバムフォルダパスを表す識別子（`Path` は基底 `Entity<DevicePath>.Id` へ委譲）。大文字・小文字非区別で実型一致＋`Id` による同一性判定を行う（`[CN-DOM-INV-001]`）。 |
| **FolderPaths** | `IReadOnlyList<DevicePath>` | アルバムに紐づく機器上の全フォルダパス一覧（読み取り専用）。初期生成時に `Path` を保持し、`Various Artists` 統合時は複数アーティスト配下の同名アルバムフォルダ群を重複排除して保持する。 |
| **Title** | `string` | アルバムタイトル。空・空白時は `"Unknown Album"` へ補完し、前後空白をトリムする。 |
| **Artist** | `string` | アルバムアーティスト名。空・空白時は `"Unknown Artist"` へ補完し、前後空白をトリムする。 |
| **Tracks** | `IReadOnlyList<DeviceTrack>` | 収録デバイストラック一覧（読み取り専用）。同一 `DevicePath`（大文字・小文字非区別）のトラック重複保持を禁止する（先勝ち、`[CN-DOM-INV-006]`）。 |
| **AreTracksLoaded** | `bool` | 収録楽曲がデバイスから読み込み済みかどうかを示す状態フラグ（遅延読み込み初期生成時は `false`、`MarkTracksLoaded` / `ReplaceTracks` 実行後に `true`）。 |

### 2.2 `DeviceTrack` エンティティ属性

| 属性名 | 型 | 意味・不変制約 |
| :--- | :--- | :--- |
| **Id** / **Path** | `DevicePath` | 機器上の楽曲ファイルパスを表す識別子（`Path` は基底 `Entity<DevicePath>.Id` へ委譲、不変）。大文字・小文字非区別で同一性判定を行う（`[CN-DOM-INV-001]`）。 |
| **Title** | `string` | 楽曲タイトル（不変）。空・空白時は `Path.FileName` へ補完し、前後空白をトリムする。 |
| **Artist** | `string` | アーティスト名（不変）。空・空白時は `"Unknown Artist"` へ補完し、前後空白をトリムする。 |
| **Album** | `string` | アルバム名（不変）。空・空白時は `"Unknown Album"` へ補完し、前後空白をトリムする。 |
| **FileSizeBytes** | `long` | 機器内ファイルサイズ（バイト、不変）。負値は `0` へクランプする。 |

### 2.3 接続機器記述子・値オブジェクト属性（`ConnectedDeviceDescriptor` / `DevicePath`）

| 属性名 | 型 | 意味・不変制約 |
| :--- | :--- | :--- |
| **DeviceKey** | `string` | 既定転送先フォルダ記憶に用いる機器識別子（`null` 指定時は空文字）。 |
| **Name** | `string` | 接続機器の表示名（`null` 指定時は空文字）。 |
| **Kind** | `ConnectedDeviceKind` | 機器の接続方式（`FileSystem`: USB マスストレージ等 / `Mtp`: MTP ポータブルオーディオ機器）。 |
| **RootPath** | `string` | 機器のルートパス（`null` 指定時は空文字）。 |
| **StorageSpace** | `DeviceStorageSpace` | 容量取得成否（`HasInfo`）・総容量（`TotalBytes`）・空き容量（`FreeBytes`）を保持する不変値（取得不可時は `DeviceStorageSpace.Empty`）。 |
| **DevicePath.Value** | `string` | 機器上の正規化パス文字列。`DevicePath.Create` は空・空白のみを禁止（`ArgumentException`）し前後空白をトリムする。大文字・小文字非区別で等価性・ハッシュ・順序比較を判定する。 |

## 3. アクション（操作）定義

| アクション名 | 動詞 | 状態変化・結果 |
| :--- | :--- | :--- |
| **アーティスト名更新（`DeviceAlbum.UpdateArtist`）** | Update Artist | 複数フォルダ統合時などに `Artist` を更新する（空・空白時は `"Unknown Artist"` へ補完、前後空白トリム）。 |
| **関連フォルダパス追加（`DeviceAlbum.AddFolderPath`）** | Add Folder Path | 空の `DevicePath` を拒否（`ArgumentException`）し、未登録のフォルダパスのみ `FolderPaths` 末尾へ追加する。 |
| **楽曲読み込み完了マーク（`DeviceAlbum.MarkTracksLoaded`）** | Mark Tracks Loaded | `AreTracksLoaded` を `true` に設定する（空フォルダ展開時の 0 曲確定を含む）。 |
| **デバイストラック追加（`DeviceAlbum.AddTrack` / `AddTracks`）** | Add Track | `null` を拒否し、同一 `DevicePath` のトラックが未収録の場合のみ `Tracks` 末尾へ追加する（`[CN-DOM-INV-006]`）。 |
| **デバイストラック除外（`DeviceAlbum.RemoveTrack`）** | Remove Track | 指定 `DeviceTrack` を `Tracks` から除外し、成否を返す（`null` 禁止）。 |
| **デバイストラック一括置換（`DeviceAlbum.ReplaceTracks`）** | Replace Tracks | `Tracks` を指定一覧で順序付き置換し `AreTracksLoaded = true` とする。`null` 要素を拒否し、同一 `DevicePath` の重複は先勝ちで除外する（`[CN-DOM-INV-006]`）。 |
| **デバイスパス生成（`DevicePath.Create` / `TryCreate` / `FromNullable`）** | Create Path | 文字列を前後空白トリムして `DevicePath` を生成する（`Create` は空・空白を `ArgumentException` で拒否、`TryCreate` は `null`、`FromNullable` は `Empty` を返す）。 |
