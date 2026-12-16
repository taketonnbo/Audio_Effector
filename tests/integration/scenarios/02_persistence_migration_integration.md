# 02. データ永続化・同時アクセス・マイグレーション結合シナリオ (`IT-PERSIST`)

JSON リポジトリの実ファイル永続化、プロセス間ファイルロック排他・原子的書き込み、ID 統一マイグレーション、およびデータ保存先移行を検証する結合シナリオを定義します。

参照原典:
- [00_プロジェクト憲法.md](../../../設計/原典/共通/00_プロジェクト憲法.md)（`CN-APP-009`, `CN-APP-INV-001`, `CN-APP-INV-004`）
- [01_ドメインルール.md](../../../設計/原典/共通/01_ドメインルール.md)（`CN-DOM-INV-001`, `CN-DOM-INV-002`, `CN-DOM-INV-008`, `CN-DOM-INV-009`）
- [03_楽曲ライブラリ管理.md](../../../設計/原典/機能要件/03_楽曲ライブラリ管理.md) / [04_プレイリスト管理.md](../../../設計/原典/機能要件/04_プレイリスト管理.md) / [08_スマートタグ・スマートミックス.md](../../../設計/原典/機能要件/08_スマートタグ・スマートミックス.md) / [09_リスニング統計.md](../../../設計/原典/機能要件/09_リスニング統計.md) / [10_設定・カスタマイズ.md](../../../設計/原典/機能要件/10_設定・カスタマイズ.md)

---

## 実装済みシナリオ

### `IT-PERSIST-001` 各 JSON リポジトリの実ファイル保存・復元・破損耐性結合
- **関連原典 ID**: `CN-APP-INV-004`, `CN-LIB-002`, `CN-PL-INV-006`, `CN-TAG-008`, `CN-STAT-010`, `CN-SET-INV-002`
- **検証観点**:
  - トラック・プレイリスト・お気に入り・タグ・リスニング統計・最近再生した曲・アプリ設定・UI 設定の各リポジトリが、分離一時ディレクトリ上で実ファイルへの保存・再読み込み・破損 JSON 時の安全フォールバックを満たすこと。
- **対応テストクラス**:
  - `AudioEffector.Infrastructure.Tests/Repository/JsonTrackRepositoryTests.cs` (`JsonTrackRepositoryTests`)
  - `AudioEffector.Infrastructure.Tests/Repository/JsonPlaylistRepositoryTests.cs` (`JsonPlaylistRepositoryTests`)
  - `AudioEffector.Infrastructure.Tests/Repository/JsonFavoriteRepositoryTests.cs` (`JsonFavoriteRepositoryTests`)
  - `AudioEffector.Infrastructure.Tests/Repository/JsonTagRepositoryTests.cs` (`JsonTagRepositoryTests`)
  - `AudioEffector.Infrastructure.Tests/Repository/JsonListeningStatsRepositoryTests.cs` (`JsonListeningStatsRepositoryTests`)
  - `AudioEffector.Infrastructure.Tests/Repository/JsonRecentTrackRepositoryTests.cs` (`JsonRecentTrackRepositoryTests`)
  - `AudioEffector.Infrastructure.Tests/Repository/JsonSettingsRepositoryTests.cs` (`JsonSettingsRepositoryTests`)
  - `AudioEffector.Tests/Presentation/Settings/UiSettingsServiceTests.cs` (`UiSettingsServiceTests`)
  - `AudioEffector.Tests/Presentation/Settings/SettingsSyncRunnerTests.cs` (`SettingsSyncRunnerTests`)

### `IT-PERSIST-002` ファイルロック排他・並行書き込み・DI 動的パス追従結合
- **関連原典 ID**: `CN-APP-009`, `CN-APP-INV-004`, `CN-SET-005`
- **検証観点**:
  - `JsonFileLockHelper` による排他制御と原子的書き込みで、複数スレッド／複数リポジトリインスタンスの並行アクセスでもファイル破損・ロストアップデートが起きないこと。
  - `IDataDirectoryProvider` 経由のカスタムディレクトリ変更に全 JSON リポジトリが動的追従すること。
- **対応テストクラス**:
  - `AudioEffector.Infrastructure.Tests/Repository/JsonFileLockHelperTests.cs` (`JsonFileLockHelperTests`)
  - `AudioEffector.Infrastructure.Tests/Repository/JsonRepositoryConcurrencyAndDiTests.cs` (`JsonRepositoryConcurrencyAndDiTests`)
  - `AudioEffector.Infrastructure.Tests/Repository/JsonRepositoryDynamicPathTests.cs` (`JsonRepositoryDynamicPathTests`)
  - `AudioEffector.Application.Tests/Common/DataDirectoryProviderTests.cs` (`DataDirectoryProviderTests`)

### `IT-PERSIST-003` プレイリスト永続化および楽曲 ID 統一マイグレーション結合
- **関連原典 ID**: `CN-DOM-INV-001`, `CN-DOM-INV-002`, `CN-PL-INV-002`, `CN-PL-INV-003`
- **検証観点**:
  - プレイリスト作成・変更・再読み込みの一連永続化と、旧パス参照データから `TrackId` 参照への統一マイグレーションが既存収録曲を破損せず完了すること。
- **対応テストクラス**:
  - `AudioEffector.Infrastructure.Tests/Repository/PlaylistPersistenceIntegrationTests.cs` (`PlaylistPersistenceIntegrationTests`)
  - `AudioEffector.Infrastructure.Tests/Repository/TrackIdUnificationPersistenceTests.cs` (`TrackIdUnificationPersistenceTests`)

### `IT-PERSIST-004` データ保存先ディレクトリ移行・ロールバック結合
- **関連原典 ID**: `CN-SET-005`, `CN-SET-INV-001`, `CN-SET-INV-004`
- **検証観点**:
  - 管理対象データファイル一式の新保存先へのコピー・検証、設定ファイル本体の既定ディレクトリ残留、およびコピー失敗時のロールバック動作。
- **対応テストクラス**:
  - `AudioEffector.Application.Tests/ApplicationServices/DataDirectoryMigrationServiceTests.cs` (`DataDirectoryMigrationServiceTests`)
  - `AudioEffector.Application.Tests/ApplicationServices/SettingsApplicationServiceTests.cs` (`SettingsApplicationServiceTests`)

### `IT-PERSIST-005` ライブラリ実スキャン・メタデータ抽出・ハッシュ計算・アートワークキャッシュ結合
- **関連原典 ID**: `CN-LIB-001`, `CN-LIB-004`, `CN-LIB-006`, `CN-LIB-INV-001`, `CN-LIB-INV-002`
- **検証観点**:
  - 実ファイルシステム上の音声ファイル探索・TagLib メタデータ抽出・高速コンテンツハッシュ計算・アルバムアートディスクキャッシュ・背景画像読込が既存音声ファイル実体を一切改変せず成立すること。
- **対応テストクラス**:
  - `AudioEffector.Application.Tests/ApplicationServices/LibraryApplicationServiceTests.cs` (`LibraryApplicationServiceTests`)
  - `AudioEffector.Infrastructure.Tests/Library/AlbumArtDiskCacheTests.cs` (`AlbumArtDiskCacheTests`)
  - `AudioEffector.Infrastructure.Tests/Library/AlbumArtLoaderTests.cs` (`AlbumArtLoaderTests`)
  - `AudioEffector.Infrastructure.Tests/Library/FastAudioContentHashCalculatorTests.cs` (`FastAudioContentHashCalculatorTests`)
  - `AudioEffector.Infrastructure.Tests/Library/TagLibMetadataExtractorTests.cs` (`TagLibMetadataExtractorTests`)
  - `AudioEffector.Tests/Presentation/ViewModels/TabBackgroundImageLoaderTests.cs` (`TabBackgroundImageLoaderTests`)

### `IT-PERSIST-006` EQ プリセット入出力・ログ設定ファイル・バインディングエラーログ I/O 結合
- **関連原典 ID**: `CN-EQ-010`, `CN-SET-006`, `CN-APP-005`
- **検証観点**:
  - EQ プリセット JSON のエクスポート／インポート、ログ構成ファイルの読み込み・切替、およびバインディングエラーログの実ファイル書き出しとローテーション。
- **対応テストクラス**:
  - `AudioEffector.Application.Tests/ApplicationServices/EqualizerApplicationServiceTests.cs` (`EqualizerApplicationServiceTests`)
  - `AudioEffector.Infrastructure.Tests/Logging/LogConfigurationManagerTests.cs` (`LogConfigurationManagerTests`)
  - `AudioEffector.Tests/Presentation/Diagnostics/BindingErrorDebugListenerTests.cs` (`BindingErrorDebugListenerTests`)

---

## 未カバー結合ギャップ（#1072 対象）

### `IT-PERSIST-007` ライブラリ・プレイリスト・お気に入り・スマートタグの横断永続化および再スキャン復帰結合
- **ステータス**: 未カバー（#1072 対象）
- **関連原典 ID**: `CN-LIB-004`, `CN-LIB-005`, `CN-PL-INV-002`, `CN-TAG-008`, `CN-DOM-INV-002`
- **ギャップ内容**: 実 `JsonTrackRepository`・`JsonPlaylistRepository`・`JsonFavoriteRepository`・`JsonTagRepository` を同一データディレクトリ上で結合し、楽曲登録 → プレイリスト追加・お気に入り登録・スマートタグ付与 → 音声ファイル移動／オフライン化 → 再スキャン復帰の一連フローで、`TrackId` 紐づけが全ストア横断で維持・復元されることを検証する結合テストが未整備。

### `IT-PERSIST-008` 本体プロセス（WPF リポジトリ）⇔ MCP サーバー（別リポジトリインスタンス）間の横断同時更新・整合性結合
- **ステータス**: 未カバー（#1072 対象）
- **関連原典 ID**: `CN-APP-001`, `CN-APP-009`, `CN-APP-INV-004`, `CN-MCP-002`
- **ギャップ内容**: 同一 `dataDirectory` を共有する 2 系統の独立リポジトリ群（WPF 本体側・MCP サーバー側）から、プレイリスト・お気に入り・スマートタグ・EQ カスタムプリセットを交互・並行に更新した際に、破損やキャッシュ陳腐化なく最新状態が相互に観測できることを横断検証する結合テストが未整備。
