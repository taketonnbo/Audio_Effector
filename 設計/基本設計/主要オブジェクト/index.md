# 主要オブジェクト一覧とモデリング

- **対応する原典（Canon）**: [ドメインルール 原典](../../原典/共通/01_ドメインルール.md)

本ディレクトリでは、Audio Effector の純粋ドメインモデル（集約ルート・エンティティ・値オブジェクト・セッション内ランタイム概念）の責務・主要属性・不変制約・ドメイン操作を As-Is で定義します。

---

## 1. 主要オブジェクト一覧

| オブジェクト名 | 英語名 | DDD 分類 | ドメイン責務の要約 | 正本実装 | 詳細仕様 |
| :--- | :--- | :--- | :--- | :--- | :---: |
| **楽曲** | `Track` | 集約ルート / エンティティ | ローカル音声ファイル 1 件の最小単位。メタデータ・音質・利用可能状態・お気に入り・カスタムタグ（`TagName`）を保持する。 | `AudioEffector.Domain/Entities/Track.cs` | [01_楽曲_Track.md](01_楽曲_Track.md) |
| **アルバム** | `Album` | エンティティ / 導出コンテナ | 利用可能な `Track` 群から作品単位（アルバム名＋アルバムアーティスト）で導出される作品コンテナ。 | `AudioEffector.Domain/Entities/Album.cs` | [02_アルバム_Album.md](02_アルバム_Album.md) |
| **プレイリスト** | `UserPlaylist` | 集約ルート / エンティティ | ユーザー定義の順序付き楽曲コレクション（`TrackId` 列・名称・作成／更新日時）を独立集約として管理する。 | `AudioEffector.Domain/Entities/UserPlaylist.cs` | [03_プレイリスト_UserPlaylist.md](03_プレイリスト_UserPlaylist.md) |
| **再生キュー** | `PlayQueue` | ランタイムコンテナ（セッション内） | 現在再生曲を除く 2 層未再生キュー（`UserQueue` ＋ `AlbumQueue`）とセッション再生履歴をインメモリ管理する。 | `AudioEffector.Application/ApplicationServices/IAudioService.cs` | [04_再生キュー_PlayQueue.md](04_再生キュー_PlayQueue.md) |
| **エフェクトプリセット** | `EqualizerPreset` | 集約ルート / エンティティ | 名称・標準 10 バンド `FrequencyBand`（`Gain`）・組み込み／カスタム区分を持つイコライザー設定。 | `AudioEffector.Domain/Entities/EqualizerPreset.cs` | [05_エフェクトプリセット_EqualizerPreset.md](05_エフェクトプリセット_EqualizerPreset.md) |
| **接続機器** | `Device` / `DeviceAlbum` / `DeviceTrack` | エンティティ群 / セッション記述子 | USB / MTP 接続された外部オーディオ機器とその内部アルバム・楽曲構造をセッション内で表現する。 | `AudioEffector.Domain/Entities/DataTransfer/DeviceAlbum.cs` / `DeviceTrack.cs` | [06_接続機器_Device.md](06_接続機器_Device.md) |
| **リスニング統計** | `TrackListeningStat` | 独立集約ルート / エンティティ | 楽曲と `TrackId` で 1 対 1 に紐づき、累計統計・最近再生日時・日時別再生記録（`TrackPlayRecord`）を管理する。 | `AudioEffector.Domain/Entities/TrackListeningStat.cs` | [07_リスニング統計_TrackListeningStat.md](07_リスニング統計_TrackListeningStat.md) |
| **アプリ設定** | `AppSettings` | 不変設定ルートモデル | 音楽ドメイン設定のみを 5 つの不変設定 VO として束ね、範囲検証と不変更新 API を提供する。 | `AudioEffector.Domain/Entities/AppSettings.cs` | [08_アプリ設定_AppSettings.md](08_アプリ設定_AppSettings.md) |
| **歌詞ドキュメント** | `LyricsDocument` | 不変値オブジェクト | 歌詞行（`LyricLine`）・LRC メタデータ・補正値・取得元／生成元種別を保持し、現在行探索・シーク位置算出を行う。 | `AudioEffector.Domain/ValueObjects/LyricsDocument.cs` | [09_歌詞ドキュメント_LyricsDocument.md](09_歌詞ドキュメント_LyricsDocument.md) |

---

## 2. ドメイン概念関係図

主要エンティティ・値オブジェクト・セッション内ランタイム概念の依存および参照関係を示します。

```mermaid
flowchart LR
    Album["Album (導出コンテナ)"] -->|"1..* 内包"| Track["Track (楽曲エンティティ)"]
    Track -->|"0..* 保持"| TagName["TagName (値オブジェクト)"]
    Favorite["FavoriteTrackEntry (値オブジェクト)"] -.->|"TrackId 参照"| Track
    Playlist["UserPlaylist (プレイリスト集約)"] -.->|"0..* 順序付き TrackId 参照"| Track
    PlayQueue["PlayQueue (ランタイムキュー)"] -.->|"UserQueue / AlbumQueue / 履歴"| Track
    ListeningStat["TrackListeningStat (統計集約)"] -.->|"1:1 TrackId 参照"| Track
    PlayRecord["TrackPlayRecord (再生記録 VO)"] -.->|"0..* TrackId 参照"| Track
    Lyrics["LyricsDocument (歌詞 VO)"] -->|"0..* 保持"| LyricLine["LyricLine (歌詞行 VO)"]
    Lyrics -.->|"0..1 楽曲歌詞"| Track
    Device["Device (接続機器記述子)"] -->|"0..* 保持"| DeviceAlbum["DeviceAlbum (端末アルバム)"]
    DeviceAlbum -->|"0..* 内包"| DeviceTrack["DeviceTrack (端末楽曲)"]
    AppSettings["AppSettings (ドメイン設定ルート)"] -.->|"プリセット名参照"| EqPreset["EqualizerPreset (EQ プリセット)"]
```

---

## 3. 純粋ドメインモデルの共通原則

- **同一性判定基盤（`Entity<TId>`）**: 識別子を持つ全エンティティ（`Track`, `Album`, `UserPlaylist`, `EqualizerPreset`, `TrackListeningStat`, `DeviceAlbum`, `DeviceTrack`）は `Entity<TId>` を継承し、実型一致および `Id` の等価性で同一性を判定する。GUID ベースの強型付け識別子（`TrackId`, `AlbumId`, `PlaylistId`, `EqualizerPresetId`）は空 GUID を禁止する（`[CN-DOM-INV-001]`）。
- **楽曲 ID による疎結合参照**: お気に入り（`FavoriteTrackEntry`）・プレイリスト（`UserPlaylist`）・リスニング統計（`TrackListeningStat` / `TrackPlayRecord` / `RecentTrackEntry`）はファイルパスではなく `TrackId` で `Track` を参照し、ファイル移動・リネーム後も関連データを保持する（`[CN-DOM-INV-002]`）。
- **単一基準の音声形式・音質判定**: 対応音声形式 14 拡張子（`AudioPath.SupportedExtensions`、`[CN-DOM-INV-003]`）およびハイレゾ／ロスレス判定（`AudioQualityClassifier`、`[CN-DOM-INV-004]`）をドメイン層で一元定義する。
- **不変値オブジェクトと範囲正規化**: 値オブジェクトおよび設定モデルは不変型として設計し、数値・範囲入力（音量・ゲイン・シャッフル係数・オフセット等）はクランプまたは安全既定値へ正規化する（`[CN-DOM-INV-007]`）。
- **純粋ドメイン境界の厳守**: Domain 層は UI フレームワーク型・画面表示状態・永続化実装詳細・システム運用設定・UI 外観設定を一切持たず、純粋な音楽ドメインルールのみを表現する（`[CN-DOM-INV-009]`）。
