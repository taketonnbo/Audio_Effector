# ユースケース一覧 (Audio Effector)

本ディレクトリでは、Audio Effector の機能別ユースケース仕様書をまとめています。
各ユースケース仕様書では、実装済みのユーザー／外部クライアント操作シナリオと拡張構想ユースケースを区分し、アプリケーション層（`AudioEffector.Application/ApplicationServices/`）の公開 API との 1 対 1 対応関係を定義しています（#891〜#894 にて全サービスの 1 対 1 化を完了し、#895 にて厳密 1 対 1 機械検証を確立）。

## 機能別ユースケース仕様書一覧

| No | 機能カテゴリ | 概要 | 関連ファイル | 主な操作対象オブジェクト |
| :---: | :--- | :--- | :--- | :--- |
| **01** | [楽曲再生・再生制御](01_楽曲再生・再生制御.md) | 楽曲・アルバムの再生/一時停止/再開/停止/スキップ/シーク/音量・ミュート、2層再生キュー（予約キュー/アルバム残り曲・D&D並び替え・クリア）・履歴タブ管理、ミニプレイヤー（拡張構想: ギャップレス/クロスフェード、スリープタイマー） | [01_楽曲再生・再生制御.md](01_楽曲再生・再生制御.md) | `Track`（楽曲）, `PlayQueue`（再生キュー）, `PlayTrackRequest`, `SeekRequest` |
| **02** | [楽曲ライブラリ管理](02_楽曲ライブラリ管理.md) | 全曲一覧（4項目検索・5項目ソート）、アーティスト2ペイン探索、最近再生した曲（JSON永続化）、アルバム一覧（グリッド/リスト）・アルバム詳細画面・パンくずナビゲーション、お気に入り（`TrackId` 永続参照）、フォルダスキャン・クイックアクセス、コマンドパレット・楽曲プロパティ表示 | [02_楽曲ライブラリ管理.md](02_楽曲ライブラリ管理.md) | `Track`（楽曲）, `Album`（アルバム）, `FavoriteTrackEntry`, `RecentTrackEntry` |
| **03** | [プレイリスト管理](03_プレイリスト管理.md) | プレイリスト作成・リネーム・削除、2×2分割サムネイル、楽曲追加/除外、D&D曲順並び替え、検索・一括/シャッフル再生（拡張構想: スマートプレイリスト、M3U入出力） | [03_プレイリスト管理.md](03_プレイリスト管理.md) | `UserPlaylist`（プレイリスト）, `Track`（楽曲） |
| **04** | [イコライザー・エフェクト](04_イコライザー・エフェクト.md) | 10バンドEQ調整（スライダー/カーブ切替）、カスタムプリセット保存/削除/適用・JSON入出力・AutoEQ取込、バイパス/A-B比較、プリアンプ/Auto Gain/ソフトリミッター、スマート自動切替、64バンド対数スペクトラムアナライザ表示 | [04_イコライザー・エフェクト.md](04_イコライザー・エフェクト.md) | `EqualizerPreset`（エフェクトプリセット）, `AppSettings` |
| **05** | [機器転送・同期](05_機器転送・同期.md) | リムーバブルドライブ/MTP機器検出、接続・切断管理、機器内フォルダ探索、既定フォルダ管理、重複転送防止チェック、空き容量取得、トランスコード転送・種別別 `.lrc` 同梱転送、進捗/中止/結果サマリ、機器内コンテンツ削除管理・PC逆同期 | [05_機器転送・同期.md](05_機器転送・同期.md) | `Device`（外部機器）, `DeviceAlbum`, `DeviceTrack`, `Track`, `Album` |
| **06** | [設定・カスタマイズ](06_設定・カスタマイズ.md) | UIテーマ（Light/Dark/System）、タブ背景画像・ぼかし・UIレイアウト、自動起動（`IStartupManager`）、ミニプレイヤー挙動・デザイン、サンプルレート/排他/DoP/バッファ、ノーマライズ、シャッフル傾向、ショートカット割当て・競合検知、データ保存先移行・ログ管理、MCP起動モード・ステータス確認 | [06_設定・カスタマイズ.md](06_設定・カスタマイズ.md) | `AppSettings`（アプリ設定）, `UiSettings`（UI設定） |
| **07** | [歌詞表示・LRC自動生成](07_歌詞表示・LRC自動生成.md) | 同期/非同期歌詞の非同期読み込み・LRUキャッシュ管理、文字コード検査、歌詞テキストからの強制アライメント LRC 自動生成、音声直接文字起こしによる LRC 生成、ローカル音声認識モデル管理、既存 LRC 読み込み・編集・保存および即時反映 | [07_歌詞表示・LRC自動生成.md](07_歌詞表示・LRC自動生成.md) | `LyricsDocument`（歌詞）, `Track`（楽曲）, `LocalSpeechModelInfo` |
| **08** | [スマートタグ・スマートミックス](08_スマートタグ・スマートミックス.md) | 楽曲単体／アルバム一括でのスマートタグ付与・削除、タグ表記正規化・オートコンプリート候補取得、タグクラウド集計、AND/OR 条件フィルタリング、シャッフルスマートミックス生成・再生リスト名生成 | [08_スマートタグ・スマートミックス.md](08_スマートタグ・スマートミックス.md) | `TagName`（タグ）, `TagSummary`, `Track`（楽曲） |
| **09** | [リスニング統計・ライブラリ全体統計](09_リスニング統計・ライブラリ全体統計.md) | 再生完了イベントの記録・楽曲別統計・よく聴く曲ランキング（全体/アルバム別）、最近再生した曲の記録・取得・個別削除・全クリア、期間フィルタ／任意期間でのライブラリ全体リスニング統計集計、統計データ全リセット | [09_リスニング統計・ライブラリ全体統計.md](09_リスニング統計・ライブラリ全体統計.md) | `TrackListeningStat`, `TrackPlayRecord`, `RecentTrackEntry`, `LibraryStatsSummary` |
| **10** | [MCPサーバー連携](10_MCPサーバー連携.md) | AI クライアント・外部ツールからの MCP ツール経由での疎通/サーバ情報取得、アプリ起動、再生制御・キュー操作、ライブラリ検索・お気に入り操作、プレイリスト CRUD、イコライザー制御、スマートタグ・スマートミックス操作、リスニング統計・ライブラリ統計取得 | [10_MCPサーバー連携.md](10_MCPサーバー連携.md) | `Track`, `Album`, `UserPlaylist`, `EqualizerPreset`, `TrackListeningStat` |

---

## ユースケース仕様書とアプリケーション層の対応関係記載規約

各ユースケース仕様書（`01_*.md` 〜 `10_*.md`）のユースケース一覧表には **「対応 ApplicationService / 公開API」** 列および **「関連実装ファイル」** 列を設け、以下のルールに従ってアプリケーション層の開かれた入出力との厳密な 1 対 1 対応関係を明記します（詳細規約は [アプリケーション層詳細設計書 Section 5](../../詳細設計/アーキテクチャ/アプリケーション層詳細設計書.md#5-ユースケース-1-対-1-対応の共通設計指針cldd-準拠規約) を参照）。

1. **アプリケーション層を経由するユースケース（1 UC = 1 public メソッド + 1 実装ファイル）**:
   - **「対応 ApplicationService / 公開API」列**: `AudioEffector.Application/ApplicationServices/` 配下のサービスクラス名と公開メソッド名をバッククォートで囲み、`` `ServiceName.MethodName(...)` `` 形式で **1 ユースケース（`UC-*` 行）につき 1 件のみ** 記載します（同一メソッドの複数 `UC-*` への重複記載・1 行への複数メソッド列挙は禁止）。
   - **「関連実装ファイル」列**: 対応する Application 層の実装ファイル（`AudioEffector.Application/ApplicationServices/...`）への Markdown 相対リンクを **1 件** 記載します。
   - 例: `` `AudioApplicationService.PlayTrackAsync(...)` `` / `[AudioApplicationService.cs](../../AudioEffector.Application/ApplicationServices/AudioApplicationService.cs)`
2. **プレゼンテーション層完結のユースケース**:
   - アプリケーション層を呼び出さず View / ViewModel（または `UiSettings` 等）のみで完結する操作は、`UI完結（Application層なし）` と明記し、「関連実装ファイル」列は `-`（または対象 UI/MCP ファイルを最小限 1 件）とします。
   - 例: `UC-PLY-10`（キューパネル開閉）、`UC-PLY-14`（ミニプレイヤー切替）、`UC-LIB-02`（グリッド/リスト切替）、`UC-SET-02`（UIテーマ切替）。
3. **他ユースケースの合成・横断参照**:
   - 既存の別ユースケースを呼び出す・組み合わせる導線や横断機能（`10_MCPサーバー連携.md` 等）では `` `ServiceName.MethodName` `` の二重定義を行わず、`参照: [UC-XXX-YY](...md)` 形式で既存 `UC-*` への参照リンクを記載します。
4. **未実装の拡張構想ユースケース**:
   - 現時点で未実装の拡張構想は `## 4. 拡張構想（未実装）` セクションへ分離し、`未実装（拡張構想）` と明記します。
5. **機械検証ゲート（`tools/check_usecase_app_mapping.py` / Gate 9）**:
   - [`tools/check_usecase_app_mapping.py`](../../../tools/check_usecase_app_mapping.py) により以下 6 観点の厳密 1 対 1 検証が自動実行されます（UI 完結行・`参照: [UC-...]` 行・`## 4. 拡張構想（未実装）` セクション・本 `index.md` は 1 対多／多対 1／実装ファイルチェック対象外）：
     - `STALE_SPEC_REFERENCE`: 仕様書内の `` `ServiceName.MethodName` `` が実ソース上に実在すること。
     - `UNDOCUMENTED_PUBLIC_METHOD`: `*ApplicationService.cs` および `DataDirectoryMigrationService.cs` / `EqualizerAutoSwitchService.cs` の全 public ユースケースメソッドが仕様書に網羅されていること。
     - `MULTIPLE_METHODS_PER_USECASE`: 1 つの実装済み `UC-*` 行に 2 つ以上の `ServiceName.MethodName` が記載されていないこと（1 対多禁止）。
     - `DUPLICATE_METHOD_ACROSS_USECASES`: 同一の `ServiceName.MethodName` が複数の実装済み `UC-*` 行へ重複記載されていないこと（多対 1 禁止）。
     - `MISSING_IMPLEMENTATION_FILE` / `MULTIPLE_IMPLEMENTATION_FILES` / `BROKEN_IMPLEMENTATION_FILE_LINK` / `IMPLEMENTATION_FILE_MISMATCH`: 実装済み `UC-*` 行（`ServiceName.MethodName` を持つ行）に `AudioEffector.Application/ApplicationServices/...` への Markdown 相対リンクが **1 件のみ** 記載され、ディレクトリ逸脱なく実在し、かつ該当サービスの実ファイルと一致すること。
     - `OVERLOADED_PUBLIC_METHOD`: ユースケース担当サービスクラス内に同名 public メソッドのオーバーロードが複数定義されていないこと。
   - `AudioEffector.Application/ApplicationServices/` 以外の `*Service` クラス（Infrastructure 層や Presentation 層の内部クラス等）に対して `` `ClassName.MethodName` `` 形式のバッククォート表記を使用しないでください。

---

## ユースケースからオブジェクトへの展開方針
これら全10機能カテゴリのユースケースから抽出されたコアオブジェクトの属性・アクション定義については、[設計/基本設計/主要オブジェクト/](../主要オブジェクト/index.md) 配下の各ドキュメントを参照してください。
