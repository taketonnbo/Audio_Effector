# MCPサーバー連携 機能仕様書

- **対応する原典（Canon）**: [MCPサーバー連携 原典](../../原典/機能要件/11_MCPサーバー連携.md)

## 1. 機能概要
外部の AI エージェントや MCP クライアントから Model Context Protocol（MCP）経由で Audio Effector のライブラリ検索・プレイリスト操作・スマートタグ・リスニング統計・イコライザー制御・デスクトップ本体起動および再生制御を安全に利用するための連携機能を提供する。

---

## 2. 提供機能

### 2.1 独立プロセス起動・`stdio` 通信・グレースフル終了 `[CN-MCP-001]` `[CN-MCP-INV-001]`
- **トランスポートと構成オプション**:
  - 独立コンソールプロセスとして起動し、標準入出力（`stdio`）上の JSON-RPC 2.0 通信で MCP Tools / Resources / Prompts を提供する（HTTP トランスポート指定時は未対応として標準エラー出力のうえ終了コード 2 で終了）。
  - CLI 引数（`--transport`, `--data-dir`, `--log-level`, `--wpf-app-path` 等）および環境変数（CLI 引数優先）で構成できる。不正引数が指定された場合は標準エラーへ案内を出力し終了コード 1 で終了する。
  - `stdin` の終了や終了シグナル受信時はログフラッシュ等のリソース解放を行って正常終了し、起動済みのデスクトップ本体は独立プロセスとして稼働を継続する。
- **`stdout` 汚染の完全防止**:
  - `stdio` 稼働中は `stdout` へ MCP JSON-RPC メッセージ以外のログや診断文字列を 1 バイトも出力せず、すべてのログを `stderr` および `%LocalAppData%\AudioEffector\logs\mcp-server.log` へ分離出力する。

### 2.2 2 系統の連携方式とセキュリティ隔離 `[CN-MCP-002]` `[CN-MCP-INV-003]` `[CN-MCP-INV-004]` `[CN-MCP-INV-006]` `[CN-MCP-INV-007]`
- **直接ストア連携（本体未起動でも利用可能）**:
  - 検索・プレイリスト CRUD・お気に入り（未起動時）・スマートタグ・リスニング統計・EQ プリセット一覧／保存／削除などの永続データ操作は、プロセス間ファイルロックとファイル鮮度検知付きで共有データストアへ直接読み書きし、デスクトップ本体との間で再起動なしに相互反映する。
- **ローカル Named Pipe IPC 連携（ライブ制御）**:
  - 再生制御・再生キュー操作・音量／ミュート／シーク・起動中お気に入り即時同期・リアルタイム EQ 適用などのライブ操作は、起動中デスクトップ本体のローカル Named Pipe IPC 経由で UI スレッドへディスパッチ実行し（接続 500 ms・コマンド 3,000 ms・サーバー側 5,000 ms のタイムアウトおよびデッドライン管理付き）、デスクトップ画面表示へ即時同期する。
  - デスクトップ本体が未起動の状態でライブ操作が呼ばれた場合は、バックグラウンド再生を行わず `WPF_APP_NOT_RUNNING` エラー（`launch_app` 案内付き）を返却する。
  - IPC 通信経路は同一 Windows ユーザーかつ同一セッションに限定して隔離し、他ユーザーやネットワーク外部からの接続を遮断する。
  - 読み取り専用ツールおよびリソースは本体の再生状態・再生キュー・ウィンドウ状態へ一切副作用を与えず、操作系ツールでもメイン画面／ミニプレイヤーのウィンドウモードを無断切替しない。

### 2.3 デスクトップ本体起動・多重起動防止・ステータス確認 `[CN-MCP-003]` `[CN-MCP-004]` `[CN-MCP-INV-005]`
- **本体起動（`launch_app`）と多重起動防止**:
  - 起動モード（`mini_player` / `normal`、省略時は設定画面の MCP 既定起動モード［既定 `mini_player`］を参照）と IPC 準備完了待機（`waitForReady`、既定 `true`、最大 10 秒）を指定して本体を起動できる。
  - セッション単位の排他調停と単一インスタンス保護により、複数クライアントからの同時起動要求でも多重起動を防止する。既に起動済みの場合は現在のウィンドウ状態（メイン画面／ミニプレイヤー）を維持したまま既存稼働応答を返す。
- **疎通確認と稼働ステータス可視化**:
  - 接続確認ツール `ping`（サーバー名・バージョン〔`0.1.0` 体系〕・通信方式・エコー・UTC 時刻）およびサーバー情報取得ツール `get_server_info`（データ保存先・登録曲数・本体 IPC 接続状態 `wpfIpcStatus`）を提供する。`wpfIpcStatus` は Named Pipe IPC プローブにより実疎通を確認し、接続可能時は `"connected"`、未接続・未起動・疎通エラー時は `"disconnected"`（IPC プローブ未構成時のみ `"not_configured"`）を返却する。
  - デスクトップ本体側には MCP サーバーステータスダイアログを備え、IPC 待受状態・接続パイプ名（コピー可）・既定起動モード・データ保存先・最新状態更新を確認できる。

### 2.4 再生制御・キュー・音量・シークツール `[CN-MCP-005]`
- 起動中デスクトップ本体に対し、以下の 15 ツールを各機能領域の規則に従って提供する。
  - **参照（2）**: `get_playback_state`（再生状態・現在曲・位置・音量・ミュート・シャッフル/リピート・キュー件数）、`get_playback_queue`（現在曲・予約キュー・アルバム残り曲一覧、既定 50 件・上限 200 件）
  - **再生開始（3）**: `play_track`（楽曲 ID / パス指定）、`play_album`（アルバム ID / 名称、途中開始・シャッフル・リピート指定可）、`play_playlist`（プレイリスト ID / 名称、欠損ファイル除外・途中開始・シャッフル・リピート指定可）
  - **トランスポート（5）**: `pause_playback`, `resume_playback`, `stop_playback`, `next_track`, `previous_track`
  - **キュー追加（1）**: `enqueue_tracks`（単曲・複数曲・アルバム単位、`next`［先頭］または `last`［末尾、既定］）
  - **音量・シーク・お気に入り（4）**: `set_volume`（絶対値または相対増減）、`toggle_mute`（明示指定または反転）、`seek_playback`（秒数・割合・相対秒数）、`favorite_current_track`（現在曲のお気に入り冪等登録／解除）

### 2.5 ライブラリ・プレイリスト・お気に入りツール `[CN-MCP-006]`
- 以下の 10 ツールを各機能領域の規則に従って提供する（`set_track_favorite` は本体起動中なら IPC 経由で画面即時同期、未起動時は共有ストアへ直接保存）。
  - **ライブラリ・お気に入り（3）**: `search_tracks`（キーワード・アーティスト・アルバム・ジャンル・お気に入り限定・ページネーション）、`search_albums`（キーワード・アーティスト・ジャンル・リリース年・収録曲同梱可否・ページネーション）、`set_track_favorite`（冪等登録／解除）
  - **プレイリスト（7）**: `search_playlists`（キーワード・収録曲同梱可否・ページネーション）、`create_playlist`, `add_tracks_to_playlist`, `remove_tracks_from_playlist`, `reorder_playlist_track`, `rename_playlist`, `delete_playlist`（`create_playlist` / `rename_playlist` のプレイリスト名は前後空白除去後 1〜100 文字に統一。名称指定時に同名複数ある場合は誤削除防止のためエラーで ID 指定を案内。更新・削除 6 ツールは共有ストア永続化後、既定データディレクトリ使用中かつ本体起動中であれば Named Pipe IPC 経由で WPF プレイリスト画面を自動同期し、未起動時・カスタム `--data-dir` 指定時はオフライン永続化を維持）

### 2.6 イコライザー・スマートタグ・リスニング統計ツール `[CN-MCP-007]`
- 以下の 14 ツールを各機能領域の規則に従って提供する。
  - **イコライザー（6）**: `list_equalizer_presets`（各カスタムプリセットの保存済み `preampDb` 含む）, `get_equalizer_state`, `apply_equalizer_preset`（保存済み `PreampDb` を持つカスタムプリセット適用時はプリアンプも即時反映）, `set_equalizer_bands`（10 バンド一括または単一バンド・バイパス・プリアンプ・リミッター）、`save_equalizer_preset`（10 バンドゲインおよび任意 `preampDb`〔`-12.0`〜`+12.0 dB`〕を保存）, `delete_equalizer_preset`（組み込み 9 プリセットの上書き・削除禁止。保存・削除 2 ツールは `presets.json` 永続化後、既定データディレクトリ使用中かつ本体起動中であれば Named Pipe IPC 経由で現在適用中の DSP 状態を破壊せずに WPF のプリセット一覧を自動同期し、未起動時・カスタム `--data-dir` 指定時はオフライン永続化を維持）
  - **スマートタグ・スマートミックス（5）**: `list_tags`, `get_track_tags`, `add_tags_to_tracks`, `remove_tags_from_tracks`, `generate_smart_mix`（タグ名は大文字・小文字を区別して独立管理し、前後空白・先頭 `#` / `＃` 除去後の完全一致のみ重複排除。アプリケーション層の拡張スマートミックス生成へ委譲し、必須タグ・除外タグ・AND/OR・上限 1〜200［既定 30］・任意プレイリスト保存〔名称 1〜100 文字、自動生成名超過時は 100 文字へ切り詰め〕を実行。`add_tags_to_tracks` / `remove_tags_from_tracks` で実際にタグ変更が発生した際および `generate_smart_mix` の `saveAsPlaylist: true` 保存時は、既定データディレクトリ使用中かつ本体起動中であれば Named Pipe IPC 経由で WPF 画面を自動同期し、未起動時・カスタム `--data-dir` 指定時はオフライン永続化を維持）
  - **リスニング統計（3）**: `get_listening_stats`（特定曲または全体サマリ）、`get_top_played_tracks`（全体またはアルバム限定、既定 20・上限 100）、`get_library_stats`（ライブラリ構成統計＋日平均再生時間 KPI・累計再生時間降順の期間別 TOP N ランキングを含む期間別リスニング統計）

### 2.7 読み取り専用リソース・定型プロンプト・統一応答契約 `[CN-MCP-008]` `[CN-MCP-009]` `[CN-MCP-INV-002]`
- **MCP Resources（全 4 種・`application/json`）**:
  - `audioeffector://playback/now-playing`: 現在再生中情報（本体未起動時もエラー終了せず停止スナップショットを返却）
  - `audioeffector://library/summary`: ライブラリ構成と累計再生概要
  - `audioeffector://tags/cloud`: 使用件数降順のスマートタグ一覧
  - `audioeffector://playlists/list`: ユーザープレイリスト一覧
- **MCP Prompts（全 3 種）**:
  - `create_mood_playlist`（気分・目標曲数からプレイリスト作成へ導く）
  - `analyze_listening_habits`（聴取傾向レポートとプレイリスト提案へ導く）
  - `tune_equalizer_for_current_track`（再生中楽曲向け 10 バンド EQ 調整へ導く）
- **統一応答契約・標準エラーコード・機密非露出**:
  - すべてのツール応答を成功（`{"ok": true, "data": ...}`）／失敗（`{"ok": false, "error": {"code": ..., "message": ..., "details": ...}}`）の統一 JSON エンベロープ形式で返却する。
  - エラーは 8 種の標準エラーコード（`INVALID_PARAMETER`, `NOT_FOUND`, `FILE_NOT_FOUND`, `WPF_APP_NOT_RUNNING`, `IPC_CONNECTION_FAILED`, `CONFLICT_LOCK_TIMEOUT`, `OPERATION_CANCELLED`, `INTERNAL_ERROR`）へ正規化し、スタックトレース・内部例外詳細・機密パスを応答へ一切露出させない。
