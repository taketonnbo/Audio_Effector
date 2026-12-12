# MCPサーバ機能仕様書

## 1. 機能概要

本機能は、Audio Effector の楽曲ライブラリ管理・プレイリスト操作・イコライザー設定・アプリケーション設定・再生制御などの機能を、標準プロトコルである **MCP (Model Context Protocol)** を通じて外部の AI エージェントや MCP クライアント（Claude Desktop、VS Code、Antigravity 等）へ公開するための「MCP サーバ機能」です。

ユーザーは、普段利用している AI アシスタントに対して自然言語で指示を出すことで、「特定のジャンルやアーティストの楽曲をライブラリから検索する」「気分に合わせたプレイリストを自動作成する」「条件に合う曲を再生する」といった高度な連携体験を得ることができます。

本機能は以下のフェーズ構成で段階的に提供します。

| フェーズ | 提供内容 | 対応 Issue |
| :--- | :--- | :--- |
| **Phase 0（本設計）** | 要件定義・アーキテクチャ設計・共通規約の策定、および前提となる非 UI 層の依存分離 | #295, #298, #303 |
| **Phase 1（基盤構築）** | `stdio` トランスポート対応の MCP サーバ実行基盤と、接続確認用の最小ツール提供 | #296 |
| **Phase 2（機能拡張）** | 楽曲検索・再生制御・プレイリスト管理・イコライザー・設定参照などの MCP Tools / Resources を順次追加 | #301, #305, #306 等 |
| **Phase 3（HTTP 対応）** | 常駐型・Web/ローカル連携向けの HTTP（Streamable HTTP）トランスポート対応 | 将来起票予定 |

---

## 2. ユーザー向け提供機能

### 2.1 対応トランスポートと接続方式

- **ローカル標準接続（`stdio` トランスポート / Phase 1 先行提供）**:
  - MCP クライアントの設定ファイルに Audio Effector の MCP サーバ実行ファイルを登録するだけで、クライアントの起動に合わせて自動的に MCP サーバが立ち上がり、標準入出力を通じて安全に通信できます。
  - ポート番号の管理やネットワーク設定が不要なため、ローカル PC 上の AI ツールから手軽に利用開始できます。
- **将来的なネットワーク接続（`HTTP` トランスポート / Phase 3 予定）**:
  - 将来的に起動オプションを切り替えるだけで、HTTP（Streamable HTTP）経由の接続にも対応できる設計としています。
  - HTTP 利用時も、既定ではローカル PC 内（`127.0.0.1`）からの接続のみを受け付け、外部からの意図しないアクセスを防止します。

### 2.2 疎通確認・サーバ情報取得機能（Phase 1 提供）

MCP クライアントとの接続設定が正しく完了しているかを確認するため、Phase 1 では以下の基本ツールを提供します。

- **接続確認（`ping`）**:
  - MCP サーバが正常に応答できる状態かを即座に確認できます。任意メッセージのエコー応答に加え、サーバ名・バージョン・通信方式・現在時刻（UTC）が返却されます。
- **サーバ状態取得（`get_server_info`）**:
  - MCP サーバの稼働状態、参照しているデータフォルダ、ライブラリに登録されている楽曲件数、および Audio Effector デスクトップアプリ本体との連携状態を確認できます。

### 2.3 楽曲ライブラリ・プレイリスト検索機能（Phase 2 #305, #331 提供）

AI エージェントが Audio Effector の楽曲ライブラリやユーザー作成プレイリストから目的の楽曲・アルバム・プレイリストを探し出し、メタデータや再生対象となる ID・収録曲構成を取得するための検索ツールを提供します。

- **曲の検索（`search_tracks` / #305）**:
  - キーワード（タイトル・アーティスト・アルバムを対象とした大文字・小文字区別なしの部分一致）に加え、アーティスト・アルバム・ジャンル・お気に入り登録済みのみ、といった複合条件で楽曲を絞り込めます。
  - 検索結果は `limit`（既定 50 件・上限 200 件）および `offset`（既定 0）によるページネーションに対応しており、総件数（`totalCount`）と今回返却件数（`count`）を合わせて取得できます。
  - Audio Effector デスクトップアプリ本体が未起動の状態でも利用でき、デスクトップアプリ側で更新された最新のライブラリおよびお気に入り状態が再起動なしで反映されます。
  - **利用例**:
    - 「タイトルやアーティストに `Jazz` を含むお気に入りの曲を 10 件探して」
    - 「アルバム名に `Best` を含むロックジャンルの楽曲一覧を取得して」
- **アルバムの検索（`search_albums` / #331）**:
  - キーワード（アルバム名・アーティスト名を対象とした大文字・小文字区別なしの部分一致）に加え、アーティスト・収録楽曲ジャンル・リリース年でアルバム一覧を絞り込めます。
  - 各アルバムについて、決定論的な `id`（`AlbumId`）・アルバム名・アーティスト名・代表リリース年・収録曲数・総再生時間・ハイレゾ／ロスレス有無を返却し、`includeTracks: true` を指定すると収録トラック一覧も合わせて取得できます。
  - Audio Effector デスクトップアプリ本体が未起動の状態でも利用でき、後続のアルバム再生ツールへそのまま渡せる識別情報を取得できます。
  - **利用例**:
    - 「2024 年リリースのジャズ系アルバムを一覧で教えて」
    - 「アーティスト `Miles Trio` のアルバムと収録曲を確認して」
- **プレイリストの検索（`search_playlists` / #331）**:
  - キーワード（プレイリスト名を対象とした大文字・小文字区別なしの部分一致）およびページネーションでユーザー作成プレイリスト一覧を検索できます。
  - 各プレイリストについて `id`（GUID）・プレイリスト名・収録曲数・作成日時・更新日時を返却し、`includeTracks: true` を指定すると収録トラック一覧も順序通りに取得できます。
  - Audio Effector デスクトップアプリ本体が未起動の状態でも利用でき、デスクトップアプリ側で更新された最新プレイリストが再起動なしで反映されます。
  - **利用例**:
    - 「名前に `Drive` を含むプレイリストと収録曲を教えて」
    - 「作成済みのプレイリスト一覧をすべて表示して」
- **プレイリストの自動作成（`create_playlist` / #335）**:
  - 指定したプレイリスト名および任意の初期楽曲一覧（`trackIds` または `filePaths`、複数指定時は `trackIds` → `filePaths` の順）から、新しいユーザー作成プレイリストを 1 回のツール呼び出しで作成・永続化できます。
  - 作成されたプレイリストは `TrackIds` 一本化形式でプロセス間ファイルロック付きで `playlists.json` へ安全に保存されるため、Audio Effector デスクトップアプリ本体が未起動の状態でも利用でき、作成直後から `search_playlists`（#331）・`play_playlist`（#330）および WPF 本体アプリからそのまま参照・再生できます（楽曲ファイル移動後も永続 `TrackId` により自動追従します）。
  - 同一楽曲が重複指定された場合は初出の順序を維持して 1 件のみ登録し、重複分を `skippedItems` として通知します。ライブラリに存在しないトラックが指定された場合は `NOT_FOUND` エラーで失敗させ、不完全なプレイリストが意図せず残ることを防ぎます。
  - **AI によるプレイリスト自動作成フロー例**:
    1. 「夜のドライブに合うジャズのお気に入り曲を探して」（`search_tracks(genre: "Jazz", isFavoriteOnly: true)` で候補トラックの `id` を取得）
    2. 「その曲で『Night Drive Jazz』というプレイリストを作って」（`create_playlist(name: "Night Drive Jazz", trackIds: [...])` で作成・永続化）
    3. 「作成したプレイリストをシャッフルで再生して」（必要に応じて `launch_app` 後に `play_playlist(playlistId: "...", shuffle: true)`）
- **プレイリストの自動編集（`add_tracks_to_playlist`, `remove_tracks_from_playlist`, `reorder_playlist_track`, `rename_playlist` / #336）**:
  - 既存のユーザー作成プレイリストに対して、複数楽曲の一括追加（`add_tracks_to_playlist`：`trackIds` または `filePaths` 指定、既存収録曲との重複は自動スキップして `skippedItems` へ返却）、楽曲削除（`remove_tracks_from_playlist`：0 始まりインデックス配列 `indices` または `trackIds` 指定、複数インデックス同時削除時もずれなく削除）、曲順の並び替え（`reorder_playlist_track`：`fromIndex` → `toIndex`）、および名称変更（`rename_playlist`）を実行できます。
  - いずれの操作も `PlaylistApplicationService` の正規非同期ユースケース API（`CreatePlaylistAsync` / `AddTracksAsync` / `RemoveTracksAsync` / `ReorderTrackAsync` / `RenamePlaylistAsync` / `DeletePlaylistAsync` / `SearchPlaylistsAsync` / `GetPlaylistTracksAsync`）およびプロセス間ファイルロック付き `JsonPlaylistRepository` を介して `playlists.json` へ原子的に永続化されるため、Audio Effector デスクトップアプリ本体が未起動の状態でも安全に利用できます（#837, #893）。
  - **利用例**:
    - 「ドライブ用プレイリストにこの 2 曲を追加して」（`add_tracks_to_playlist`）
    - 「プレイリストの 1 曲目と 3 曲目を削除して」（`remove_tracks_from_playlist`）
    - 「プレイリストの最後の曲を先頭に移動して」（`reorder_playlist_track`）
    - 「プレイリスト名を『深夜ドライブ Jazz』に変更して」（`rename_playlist`）
- **プレイリストの削除（`delete_playlist` / #337）**:
  - 指定したユーザー作成プレイリストを `playlistId`（GUID、優先）または一意に特定できる `playlistName`（大文字・小文字区別なし完全一致）で削除し、プロセス間ファイルロック付きで `playlists.json` へ永続化できます。Audio Effector デスクトップアプリ本体が未起動の状態でも利用できます。
  - **利用上の注意（誤削除防止）**:
    - 削除は元に戻せない破壊的操作であるため、事前に `search_playlists` で対象プレイリストの `id` を確認し、`playlistId` を指定して実行することを推奨します。
    - `playlistName` のみ指定した際に同名のプレイリストが複数存在する場合は、誤削除を防ぐため削除を実行せず `INVALID_PARAMETER` エラーで `playlistId` の指定を案内します。
  - **利用例**:
    - 「さっき作成したテスト用プレイリストを削除して」（事前に `search_playlists` で ID を確認 → `delete_playlist(playlistId: "...")`）
- **指定トラックのお気に入り登録／解除（`set_track_favorite` / #641）**:
  - `trackId`（GUID、優先）または `filePath`（音声ファイルの絶対パス）を指定して、対象楽曲をお気に入り登録（`isFavorite: true`、既定値）または解除（`isFavorite: false`）できます。
  - すでにお気に入り登録済みの楽曲に対して `isFavorite: true` を実行しても状態を反転させず、冪等に成功応答（`isFavorite: true`, `changed: false`）を返却します。
  - Audio Effector デスクトップアプリ本体が起動中（既定データディレクトリ使用時）は Named Pipe IPC 経由で永続化および WPF 画面（再生バー・ミニプレイヤー・お気に入り一覧・全曲一覧のハートアイコン等）へリアルタイム同期します。本体が未起動の状態でもプロセス間ファイルロック付きで `favorites.json` へ安全に永続化されます。
  - **利用例**:
    - 「さっき検索で見つけた曲をお気に入りに登録して」（`set_track_favorite(trackId: "...", isFavorite: true)`）
    - 「この曲をお気に入りから外して」（`set_track_favorite(trackId: "...", isFavorite: false)`）

### 2.4 アプリ起動機能（Phase 2 #316, #318 提供）

再生制御系ツール（#306 等）を利用する前提として、AI エージェントが Audio Effector デスクトップアプリ本体を柔軟な起動モードで立ち上げるための起動ツールを提供します。

- **アプリの起動（`launch_app`）**:
  - 起動モード（`mode`）として **`mini_player`（ミニプレイヤー起動）** または **`normal`（通常ウィンドウ起動、`StartMinimized` 設定が有効でも初回は通常画面で表示）** を指定して Audio Effector 本体を起動できます。
  - `mode` を省略した場合の既定起動モードは、Audio Effector の設定画面（「一般」→「起動設定」→「MCP 起動時の既定起動モード」、初期値: `mini_player`）から切り替え可能です（#318）。設定変更は MCP サーバを再起動せずに即時反映され、`mode` を明示指定した場合は設定値より引数の指定が優先されます。
  - 起動後、WPF 本体の Named Pipe IPC 待受が準備完了になるまで待機するかどうかを `waitForReady`（既定値: `true`）で制御できます。
  - Audio Effector 本体がすでに起動済みの場合は、多重起動を行わず、**現在のウィンドウ状態（メイン画面／ミニプレイヤー）をそのまま維持したうえで** `alreadyRunning: true` として正常応答を返します。
  - MCP クライアントや MCP サーバが終了した後も、起動された Audio Effector 本体（およびミニプレイヤー）は独立プロセスとして動作を継続します。
  - **利用例**:
    - 「Audio Effector をミニプレイヤーで起動して」
    - 「Audio Effector を通常画面で起動して」

### 2.5 楽曲・アルバム・プレイリスト再生・基本再生制御および再生状態・キュー操作機能（Phase 2 #306, #328, #329, #330, #333, #334, #638 提供）

AI エージェントが「曲の検索」（#305: `search_tracks`）や「アルバム・プレイリストの検索」（#331: `search_albums`, `search_playlists`）等で特定した楽曲・アルバム・プレイリストを、起動中の Audio Effector デスクトップアプリ本体で即座に再生開始したり、現在の再生状況の照会や一時停止・再開・停止・次曲・前曲・音量変更・ミュート切替・シークといった再生操作を行うための再生系ツールを提供します。

- **再生状態の取得（`get_playback_state` / #328, #638）**:
  - 起動中の Audio Effector デスクトップアプリ本体の現在の再生状態（`playing` / `paused` / `stopped`）、再生中または一時停止中のトラック情報、現在の再生位置・総再生時間、音量（`0.0`〜`1.0`）、ミュート状態（`isMuted`）、シャッフル／リピート状態、および予約キュー・アルバム残り曲キューの件数を読み取り専用で取得できます。
  - 停止中・トラック未選択時もエラーとせず、`playbackState: "stopped"`・`track: null` の正常応答を返却します。
  - 本ツールの呼び出しによって、WPF 本体の再生状態・再生位置・ウィンドウ状態（通常メイン画面／ミニプレイヤー）に一切の副作用は生じません。
  - **利用例**:
    - 「今 Audio Effector で何の曲を再生しているか教えて」
    - 「現在の音量とシャッフル・リピート設定、キューに残っている曲数を確認して」

- **再生キューの参照（`get_playback_queue` / #333）**:
  - 起動中の Audio Effector デスクトップアプリ本体の現在再生中トラック（`currentTrack`）、ユーザーが手動追加した予約キュー（`userQueue`）、およびアルバム／プレイリスト残り曲キュー（`albumQueue`）を区別し、それぞれの総件数と楽曲一覧を順序通りに読み取り専用で取得できます。
  - 各キューで返却する最大トラック件数は `limit`（既定 50 件、1〜200 件）で調整でき、総件数（`userQueueCount` / `albumQueueCount`）は常に全件数を返却します。キューが空の場合もエラーとせず空配列で正常応答します。
  - 本ツールの呼び出しによって、WPF 本体の再生状態・再生キュー・ウィンドウ状態（通常メイン画面／ミニプレイヤー）に一切の副作用は生じません。
  - **利用例**:
    - 「次にどの曲が流れる予定か再生キューを見せて」
    - 「予約キューとアルバム残り曲キューの内容を上位 10 件ずつ確認して」

- **再生キューの追加（`enqueue_tracks` / #334）**:
  - 起動中の Audio Effector デスクトップアプリ本体の現在再生中の楽曲やウィンドウ状態（通常メイン画面／ミニプレイヤー）を中断・変更することなく、指定した楽曲（`trackIds` / `filePaths`、単曲・複数曲）またはアルバム（`albumId`）を再生キューへ追加できます。
  - 追加位置は `position` パラメータで **`"next"`（次に再生：予約キュー先頭へ挿入）** または **`"last"`（最後に追加：アルバム残り曲と統合して予約キュー末尾へ追加、既定値）** を選択でき、既存の再生キュー画面（スライドパネル・ダイアログ等）へリアルタイムに同期反映されます。
  - **利用例**:
    - 「この曲を次に再生するようにキューへ予約して」
    - 「検索で見つかった 5 曲を再生キューの最後に追加して」
    - 「アルバム `Midnight Sessions` を次に再生へ追加して」

- **基本再生制御（トランスポート操作 / #329）**:
  - 起動中の Audio Effector デスクトップアプリ本体のウィンドウ状態（通常メイン画面／ミニプレイヤー）を維持したまま、画面上の再生バー・曲情報・再生キュー・ミニプレイヤー・スペクトラムアナライザ等とリアルタイムに同期して基本再生操作を実行できます。
  - **一時停止（`pause_playback`）**: 再生中の楽曲を一時停止します。すでに一時停止中の場合は状態を反転させず冪等に `paused` を返却します。完全停止中（トラック未ロード）の場合は対象トラックがない旨のエラーを返却します。
  - **再生再開（`resume_playback`）**: 一時停止中の楽曲を再開（待機中トラックやキューがある場合は再生開始）します。すでに再生中の場合は冪等に `playing` を返却します。再開対象のトラック・キューが存在しない場合は `play_track` 等での再生開始案内付きエラーを返却します。
  - **停止（`stop_playback`）**: 再生中・一時停止中の再生を停止して `stopped`（`track: null`）を返却します。すでに停止中の場合も冪等に `stopped` を返却します。
  - **次の曲（`next_track`）**: 予約キュー・アルバム残り曲キューの次の曲（またはリピート有効時は先頭曲）へ移動し、遷移後の再生状態と新トラック情報を返却します。次曲が存在せず末尾に到達した場合は停止状態（`stopped` / `track: null`）を返却します。
  - **前の曲（`previous_track`）**: 現在の再生位置が 3 秒超の場合は現在曲の先頭へ戻り、3 秒以内の場合は現在曲の先頭から再再生（先頭曲かつリピート有効時は末尾曲へ循環）します。完全停止中（トラック未選択）の場合は対象トラックがない旨のエラーを返却します。
  - **利用例**:
    - 「今流れている曲を一時停止して」
    - 「一時停止していた曲を再開して」
    - 「次の曲にスキップして」
    - 「この曲の頭に戻して（前の曲に戻って）」
    - 「再生を停止して」

- **音量変更・ミュート切替・再生位置シーク（#638）**:
  - 起動中の Audio Effector デスクトップアプリ本体のウィンドウ状態（通常メイン画面／ミニプレイヤー）を維持したまま、音声出力および WPF 画面上の音量スライダー・ミュートボタン・再生バー・再生位置表示とリアルタイムに同期して操作できます。
  - **音量変更（`set_volume`）**: 絶対値（`volume`: `0.0`〜`1.0`）または現在音量からの相対増減値（`delta`: `-1.0`〜`+1.0`、結果は `0.0`〜`1.0` にクランプ）で音量を変更します。ミュート中に 0 より大きい音量を設定した場合はミュートを自動解除して同期します。
  - **ミュート切替（`toggle_mute`）**: `muted` を明示指定した場合はその状態へ冪等に設定し、省略した場合は現在のミュート状態を反転します。ミュート解除時はミュート前の音量を復元します。
  - **再生位置シーク（`seek_playback`）**: 秒数指定（`positionSeconds`）、割合指定（`percentage`: `0.0`〜`1.0`）、または現在位置からの相対秒数指定（`offsetSeconds`: 正負可）のいずれか 1 つで再生位置をシークします（曲の範囲外は `0`〜総再生時間にクランプ）。完全停止中（アクティブトラックなし）の場合は対象トラックがない旨のエラーを返却します。
  - **利用例**:
    - 「音量を 30% に下げて」（`set_volume(volume: 0.3)`）
    - 「今の音量より 10% 上げて」（`set_volume(delta: 0.1)`）
    - 「ちょっとミュートして / ミュート解除して」（`toggle_mute(muted: true)` / `toggle_mute()`）
    - 「1 分 20 秒のサビから聴きたい」（`seek_playback(positionSeconds: 80)`）
    - 「30 秒戻して」（`seek_playback(offsetSeconds: -30)`）

- **再生中トラックのお気に入り登録／解除（`favorite_current_track` / #641）**:
  - 起動中の Audio Effector デスクトップアプリ本体で現在再生中または一時停止中の楽曲をワンステップでお気に入り登録（`isFavorite: true`、既定値）または解除（`isFavorite: false`）できます。
  - すでに期待する状態（例: お気に入り登録済みの曲へ `isFavorite: true`）の場合は状態を反転させず冪等に成功応答（`changed: false`）を返却します。
  - 起動済み本体のウィンドウ状態（通常メイン画面／ミニプレイヤー）および再生状態を変更することなく、再生バー・ミニプレイヤー・お気に入り一覧・全曲一覧のハートアイコン等へリアルタイム反映されます。完全停止中（アクティブトラックなし）の場合は対象トラックがない旨のエラーを返却します。
  - **利用例**:
    - 「今流れている曲をお気に入りに登録して」（`favorite_current_track()`）
    - 「今聴いている曲をお気に入りから外して」（`favorite_current_track(isFavorite: false)`）

- **曲の再生（`play_track` / #306）**:
  - 再生対象として **`trackId`（トラックの GUID）** または **`filePath`（音声ファイルの絶対パス）** のいずれか（少なくとも一方必須、両方指定時は `trackId` 優先）を指定して再生を開始できます。
  - Audio Effector デスクトップアプリ本体が起動済みの場合、**現在のウィンドウ状態（通常メイン画面／ミニプレイヤー）を変更せず維持したまま**、再生バー・再生中曲情報・再生キュー・ミニプレイヤー・スペクトラムアナライザ等の画面表示をリアルタイムに完全同期させて再生を開始します。
- **アルバムの再生（`play_album` / #330）**:
  - **`albumId`（決定論的 `AlbumId` の GUID）** または **`albumName`（大文字・小文字区別なし、必要に応じて `artist` で同名アルバムを絞り込み）** を指定して、アルバム全体の再生および残り曲のキュー展開を開始できます。
  - 途中曲から開始したい場合は `startTrackId` または 0 始まりの `startTrackIndex`（`startTrackId` 優先）を指定できます。
  - `shuffle`（シャッフル再生）・`repeat`（リピート再生）を任意指定でき、省略時は Audio Effector 本体の現在の設定を維持します。`shuffle: true` かつ開始曲未指定時はアルバム内からランダムに開始曲を選出し、残りの曲をシャッフル順でキューへ展開します。変更されたシャッフル／リピート状態は WPF 画面上のボタン表示にもリアルタイム同期されます。
  - **利用例**:
    - 「アルバム `Midnight Sessions` をシャッフル＆リピートで流して」
    - 「`search_albums` で見つけたアルバムの 3 曲目から再生して」
- **プレイリストの再生（`play_playlist` / #330）**:
  - **`playlistId`（GUID）** または **`playlistName`（大文字・小文字区別なし）** を指定して、ユーザー作成プレイリストの収録順（またはシャッフル順）での再生およびキュー展開を開始できます。
  - `startTrackId` / `startTrackIndex` による途中曲開始、および `shuffle` / `repeat` の切り替えに対応し、欠損した音声ファイルは自動的にスキップして再生可能な楽曲のみで連続再生します。
  - **利用例**:
    - 「ドライブ用プレイリストをシャッフル再生して」
    - 「`search_playlists` で取得したプレイリストを最初からリピート再生して」
- **未起動時の振る舞い（共通）**:
  - Audio Effector デスクトップアプリ本体が未起動の状態で呼び出した場合は、意図しないバックグラウンド再生や多重起動を行わず、エラーコード `WPF_APP_NOT_RUNNING` とともに **`launch_app` ツールでの事前起動を案内するメッセージ** を返却します。
  - **利用例（検索 / `launch_app` との連携フロー）**:
    1. 「Jazz のお気に入りの曲やアルバムを探して」（`search_tracks` / `search_albums` / `search_playlists` で ID を取得）
    2. 「Audio Effector をミニプレイヤーで起動して」（未起動時のみ `launch_app(mode: "mini_player")`）
    3. 「そのアルバムをシャッフルで再生して」（`play_album(albumId: "...", shuffle: true)`）

### 2.6 イコライザー・プリセット制御機能（Phase 2 #637 提供）

AI アシスタントから自然言語で「ジャズに合うプリセットへ切り替えて」「深夜作業用に高音を抑えて低音を少し持ち上げたプリセットを作成して適用して」といった音響チューニング体験を実現するため、10 バンドイコライザーおよびプリセット制御用の 6 ツールを提供します。

- **プリセット一覧取得（`list_equalizer_presets`）**:
  - 利用可能な組み込みプリセット（9 種: Flat, Rock, Pop, Jazz, Classic, Club, Vocal, Treble Boost, Bass Boost）およびユーザーが保存したカスタムプリセット一覧と、各プリセットの 10 バンド周波数（31.25Hz〜16kHz）・ゲイン（dB）を取得できます。
  - Audio Effector デスクトップアプリ本体が未起動の状態でも利用でき、`presets.json` の最新状態が反映されます。
- **現在のイコライザー状態取得（`get_equalizer_state`）**:
  - 起動中の Audio Effector 本体の現在適用中プリセット名・カスタム判定・10 バンド周波数およびゲイン・有効／バイパス状態・プリアンプ値（dB）・ソフトリミッター有効状態を読み取り専用で取得できます。
- **プリセットのリアルタイム適用（`apply_equalizer_preset`）**:
  - 指定したプリセット名（大文字・小文字区別なし完全一致）を起動中の Audio Effector 本体へリアルタイム適用します。現在の再生やウィンドウ状態（通常メイン画面／ミニプレイヤー）を中断・変更せず、オーディオ出力とイコライザー画面のスライダー・カーブ表示へ即時同期します。
- **バンドゲイン・バイパス・プリアンプ・リミッター調整（`set_equalizer_bands`）**:
  - 全 10 バンドゲイン配列（`-12.0`〜`+12.0` dB）または単一バンド指定（`bandIndex` 0〜9 ＋ `bandGainDb`）、および任意のバイパス（`enabled`）・プリアンプ（`preampDb`: `-12.0`〜`+12.0` dB）・ソフトリミッター（`limiterEnabled`）をリアルタイム適用できます。
- **カスタムプリセット保存（`save_equalizer_preset`）**:
  - 指定したプリセット名と 10 バンドゲインをカスタムプリセットとしてプロセス間ファイルロック付きで `presets.json` へ保存します（WPF 本体未起動でも利用可能）。組み込みプリセットの上書きは防止され、既存カスタムプリセットと同名の場合は上書き更新します。
- **カスタムプリセット削除（`delete_equalizer_preset`）**:
  - 指定したカスタムプリセットをプロセス間ファイルロック付きで `presets.json` から削除します（WPF 本体未起動でも利用可能）。組み込みプリセットの誤削除は防止されます。
- **利用例**:
  - 「利用できるイコライザープリセットを教えて」（`list_equalizer_presets`）
  - 「ジャズに合うプリセットを適用して」（`apply_equalizer_preset(presetName: "Jazz")`）
  - 「深夜作業用に低音を少し上げて高音を抑えた『Late Night』プリセットを保存して適用して」（`save_equalizer_preset` → `apply_equalizer_preset`）
  - 「イコライザーを一時的にバイパスして」（`set_equalizer_bands(enabled: false)`）

### 2.7 スマートタグ管理・スマートミックス生成機能（Phase 2 #639 提供）

AI アシスタントが楽曲の雰囲気や用途に応じてカスタムタグを分類・整理し、タグ条件から即座にスマートミックスを生成・プレイリスト化できるよう、スマートタグ管理用の 5 ツールを提供します。全 5 ツールともプロセス間ファイルロック付きで `TrackTags.json`（および任意保存時の `playlists.json`）へ安全にアクセスするため、Audio Effector デスクトップアプリ本体が未起動の状態でも利用できます。

- **タグクラウド取得（`list_tags`）**:
  - ライブラリ全体を対象としたスマートタグの集計一覧（タグ名・紐づき曲数）を使用件数降順で取得できます（`limit` で上位件数の絞り込み可）。
- **楽曲タグ取得（`get_track_tags`）**:
  - `trackId`（GUID、優先）または `filePath` を指定して、対象楽曲に付与されているスマートタグ一覧を取得できます。
- **複数楽曲へのタグ一括付与（`add_tags_to_tracks`）**:
  - 複数楽曲（`trackIds` / `filePaths`）に対して複数タグ（`tags`）を一括付与します。タグの正規化ルール（前後空白トリム・先頭 `#` / `＃` 除去・既存タグの大文字小文字表記統一）は WPF 本体と完全に一致し、すでに付与済みのタグは重複登録せず `skippedCount` として集計します。
- **複数楽曲からのタグ一括削除（`remove_tags_from_tracks`）**:
  - 複数楽曲（`trackIds` / `filePaths`）から指定タグ（`tags`）を一括削除します。未付与のタグはエラーとせず `skippedCount` として集計します。
- **スマートミックス生成（`generate_smart_mix`）**:
  - `includeTags`（必須）、`excludeTags`（任意・いずれか一致で除外）、`matchMode`（`all`: AND / `any`: OR、既定 `all`）、`maxTracks`（既定 30・上限 200）の条件に一致する楽曲をシャッフル抽出します。
  - `saveAsPlaylist: true` を指定すると（一致 1 件以上の場合）、指定名または自動提案名（例: `#ドライブ & #アップテンポ`）でユーザープレイリストとして永続化でき、返却される `savedPlaylistId` や `tracks[].id` はそのまま `play_playlist` や `enqueue_tracks` へ渡せます。
- **利用例**:
  - 「今ライブラリに登録されているスマートタグを多い順に 20 件教えて」（`list_tags(limit: 20)`）
  - 「このアルバムの落ち着いた曲に `#チル` と `#夜作業` タグを付けて」（`add_tags_to_tracks`）
  - 「`#ドライブ` かつ `#アップテンポ`（ただし `#バラード` は除外）で 20 曲のスマートミックスを作ってプレイリスト保存して」（`generate_smart_mix(includeTags: ["ドライブ", "アップテンポ"], excludeTags: ["バラード"], matchMode: "all", maxTracks: 20, saveAsPlaylist: true)`）

### 2.8 リスニング統計・ライブラリ統計機能（Phase 2 #640 提供）

AI アシスタントがユーザーの再生履歴やライブラリ構成を分析し、傾向レポートの作成や好みに合わせたプレイリスト提案・楽曲レコメンドを行えるよう、読み取り専用の統計取得ツール 3 種を提供します。全ツールとも `ListeningStats.json`・`tracks.json`・`favorites.json` をプロセス間ファイルロックおよびファイル鮮度検知付きで参照するため、Audio Effector デスクトップアプリ本体が未起動の状態でも利用でき、デスクトップアプリ側で再生履歴が更新された直後でも MCP サーバを再起動せずに最新の統計データを参照できます。

- **リスニング統計取得（`get_listening_stats`）**:
  - `trackId`（GUID、優先）または `filePath` を指定すると、対象トラックの累計再生回数・累計再生時間・最終再生日時を取得できます（ライブラリ登録済みで未再生のトラックも 0 件の正常応答を返却）。
  - 両方を省略すると、ライブラリ全体のリスニング統計サマリ（総再生回数・累計再生時間・再生履歴あり曲数・再生イベント件数・最終再生日時・直近再生トラック概要最大 10 件）を返却します。
- **よく聴く曲ランキング取得（`get_top_played_tracks`）**:
  - 累計再生回数降順でよく聴く曲ランキングを取得できます（`limit`: 既定 20 件・上限 100 件）。
  - 任意で `albumId`（GUID）を指定すると、該当アルバム内に絞り込んだよく聴く曲ランキングを取得できます。
  - 各アイテムに `trackId` を含むため、そのまま `play_track` / `enqueue_tracks` / `create_playlist` へ連携できます。
- **ライブラリ全体統計取得（`get_library_stats`）**:
  - ライブラリ全体の構成（総曲数・総アルバム数・総アーティスト数・お気に入り曲数・総再生時間・ジャンル分布・ハイレゾ／ロスレス音質分布・フォーマット分布）と、指定期間（`range`: `all` / `7d` / `30d` / `90d` / `365d` / `this_week` / `this_month` / `this_year`、既定 `all`）のリスニング統計サマリ・トップ曲／アーティスト／アルバム・ピーク時間帯／曜日を返却します。
- **利用例**:
  - 「最近よく聴いている曲 TOP 20 を教えて」（`get_top_played_tracks(limit: 20)`）
  - 「ライブラリ全体のジャンル内訳とハイレゾ比率、直近 30 日間のリスニング傾向を分析して」（`get_library_stats(range: "30d")`）
  - 「よく聴くアーティストの中でまだ再生回数が少ない曲を探してプレイリストを作って」（`get_library_stats` → `search_tracks` → `get_listening_stats` → `create_playlist`）

### 2.9 MCP Resources / Prompts 機能（Phase 2 #642 提供）

ツール呼び出し（`tools/call`）に加えて、MCP クライアントが読み取り専用コンテキストを直接参照できる **MCP Resources（`resources/list`, `resources/read`）** および代表的な AI 連携ユースケースを 1 クリック／コマンドで起動できる **MCP Prompts（`prompts/list`, `prompts/get`）** を提供します。いずれもトランスポート非依存（`stdio` / 将来 `HTTP` 両対応）であり、Audio Effector デスクトップアプリ本体が未起動の状態でもクラッシュせず安全に利用できます。

- **提供 MCP Resources（読み取り専用・`application/json`）**:
  - **`audioeffector://playback/now-playing`（現在の再生状態）**: 起動中の Audio Effector の現在の再生状態・再生中トラック・再生位置・音量・ミュート状態・キュー件数を返却します。WPF 本体が未起動の場合はエラー終了させず `{ "appRunning": false, "playbackState": "stopped", "track": null }` の安全なスナップショットを返却します。
  - **`audioeffector://library/summary`（ライブラリ概要）**: 総曲数・総アルバム数・アーティスト数・お気に入り曲数・総再生時間・ハイレゾ／ロスレス曲数・主要ジャンル一覧（上位 10 件）・累計再生概要を返却します（WPF 本体未起動でも利用可能）。
  - **`audioeffector://tags/cloud`（スマートタグクラウド）**: ライブラリ全体に登録されているスマートタグ一覧と使用件数を使用件数降順で返却します（WPF 本体未起動でも利用可能）。
  - **`audioeffector://playlists/list`（プレイリスト一覧）**: ユーザー作成プレイリスト一覧（ID・名称・収録曲数・作成日時・更新日時）を更新日時降順で返却します（WPF 本体未起動でも利用可能）。
- **提供 MCP Prompts（定型ワークフロープロンプト）**:
  - **`create_mood_playlist`（気分に合うプレイリスト作成）**: 気分・シーン（`mood`、必須）と目標曲数（`trackCount`、任意・既定 `"15"`）を受け取り、ライブラリ／タグ探索 → 候補選定 → `create_playlist` → 必要に応じた `launch_app`・`play_playlist` へ繋げる構造化プロンプトを生成します。
  - **`analyze_listening_habits`（リスニング傾向レポート作成）**: 任意観点（`focus`、例: `"隠れた名曲の発掘"`, `"ジャンル偏り分析"`）を受け取り、`audioeffector://library/summary` や統計ツールを参照した聴取傾向レポートとおすすめプレイリスト案の提示へ導くプロンプトを生成します。
  - **`tune_equalizer_for_current_track`（再生中トラック向け EQ 調整）**: 任意の音質希望（`preference`、例: `"低音重視"`, `"ボーカル明瞭"`, `"深夜リスニング"`）を受け取り、`audioeffector://playback/now-playing` で再生中トラックを確認のうえ、最適な 10 バンドイコライザー設定の提案・適用へ導くプロンプトを生成します。
- **利用例**:
  - クライアントから `audioeffector://library/summary` をコンテキスト添付したうえで「自分のライブラリの特徴を教えて」と質問する
  - MCP クライアントのプロンプトメニューから `create_mood_playlist`（`mood: "夜のドライブ"`, `trackCount: "15"`）を選択して自動選曲・プレイリスト作成を実行する
  - `tune_equalizer_for_current_track`（`preference: "深夜リスニング"`）を呼び出して再生中トラック向け EQ 設定を提案・適用する

### 2.10 段階的に拡張される連携機能カテゴリ（Phase 2 以降）

Phase 2 では、共通の入出力規約のもとで以下の機能カテゴリを MCP ツール／リソース／プロンプトとして順次拡充していきます（個別ツールの詳細は各機能 Issue の実装時に本仕様書へ随時追記します）。

| 機能カテゴリ | ユーザーに提供される体験・ユースケース例 | 主な関連 Issue |
| :--- | :--- | :--- |
| **アプリ起動・ライフサイクル** | Audio Effector 本体を通常起動またはミニプレイヤー起動し、起動済み時は既存状態を維持する（`launch_app` 実装済み・省略時既定モードは設定画面から切替可能） | #316（アプリの起動）, #318（既定起動モード設定） |
| **楽曲ライブラリ参照・検索・お気に入り** | 曲名・アーティスト・アルバム・ジャンル・リリース年・お気に入り条件でライブラリを検索し、条件に合う楽曲一覧やアルバム一覧を取得する（`search_tracks`, `search_albums` 実装済み）。任意楽曲のお気に入り登録・解除（`set_track_favorite` 実装済み）も本体未起動時から利用可能 | #305（曲の検索）, #331（アルバム・プレイリスト検索）, #641（お気に入り登録・解除） |
| **プレイリスト管理** | 既存プレイリストの一覧・内容を検索・確認し（`search_playlists` 実装済み）、AI が選んだ楽曲で新しいプレイリストを自動作成・永続化し（`create_playlist` 実装済み）、既存プレイリストの楽曲追加・削除・曲順並び替え・名称変更を行い（`add_tracks_to_playlist`, `remove_tracks_from_playlist`, `reorder_playlist_track`, `rename_playlist` 実装済み）、不要になったプレイリストを安全に削除する（`delete_playlist` 実装済み） | #331（アルバム・プレイリスト検索）, #335（プレイリスト自動作成）, #336（プレイリスト自動編集）, #337（プレイリスト削除） |
| **スマートタグ・スマートミックス** | ライブラリ全体のタグクラウド参照（`list_tags` 実装済み）、楽曲別タグ参照（`get_track_tags` 実装済み）、複数曲への一括タグ付与・削除（`add_tags_to_tracks`, `remove_tags_from_tracks` 実装済み）、および AND/OR/除外タグ条件からのスマートミックス生成・プレイリスト保存（`generate_smart_mix` 実装済み）を実行する | #639（スマートタグ管理・スマートミックス生成） |
| **リスニング統計・ライブラリ統計** | 全体／特定トラックのリスニング統計参照（`get_listening_stats` 実装済み）、全体／アルバム別のよく聴く曲ランキング取得（`get_top_played_tracks` 実装済み）、およびライブラリ構成・ジャンル分布・音質分布・期間別統計の取得（`get_library_stats` 実装済み）を実行する | #640（リスニング統計・ライブラリ統計） |
| **イコライザー・プリセット** | 組み込み・カスタムプリセット一覧の参照（`list_equalizer_presets` 実装済み）、カスタムプリセットの保存・削除（`save_equalizer_preset`, `delete_equalizer_preset` 実装済み）、および起動中本体への現在状態参照・プリセット適用・バンド／バイパス／プリアンプ／リミッター調整（`get_equalizer_state`, `apply_equalizer_preset`, `set_equalizer_bands` 実装済み）を実行する | #637（イコライザー・プリセット制御） |
| **MCP Resources / Prompts** | 現在再生状態・ライブラリ概要・タグクラウド・プレイリスト一覧の読み取り専用 JSON リソース公開（`audioeffector://*` 4 種実装済み）および定型ワークフロープロンプト（`create_mood_playlist`, `analyze_listening_habits`, `tune_equalizer_for_current_track` 実装済み）を提供する | #642（MCP Resources / Prompts 導入） |
| **アプリケーション設定** | 監視フォルダや表示設定などの現在値を確認・調整する（`launch_app` 省略時の起動モード参照は `ISettingsService.LoadSystemSettingsAsync` を使用、#894） | Phase 2 順次追加 |
| **再生制御・再生キュー連携** | 現在の再生状態・再生中トラック・位置・音量・ミュート状態・キュー件数（`get_playback_state` 実装済み）および再生キュー内容（`get_playback_queue` 実装済み）を照会し、検索した楽曲・アルバム・プレイリストの再生開始（`play_track`, `play_album`, `play_playlist` 実装済み）、再生キューへの追加（`enqueue_tracks` 実装済み）、基本再生制御（`pause_playback`, `resume_playback`, `stop_playback`, `next_track`, `previous_track` 実装済み）、音量変更・ミュート切替・再生位置シーク（`set_volume`, `toggle_mute`, `seek_playback` 実装済み）、および再生中トラックのお気に入り登録・解除（`favorite_current_track` 実装済み）を実行する | #306（曲の再生）, #328（再生状態の取得）, #329（基本再生制御）, #330（アルバム・プレイリスト再生）, #333（再生キューの参照）, #334（再生キューの追加）, #638（音量・ミュート・シーク）, #641（お気に入り登録・解除）ほか |

### 2.11 Audio Effector デスクトップアプリ本体との共存動作

- **最新ライブラリ・設定の共有**:
  - Audio Effector デスクトップアプリ本体と MCP サーバは、同じユーザーデータ領域（`%APPDATA%\AudioEffector\`）を参照します。
  - デスクトップアプリ側で新しく楽曲フォルダをスキャンしたりプレイリストを編集した場合でも、MCP サーバを再起動せずに最新のデータへアクセスできます。
  - 双方から同時にデータへアクセスしても、ファイルが破損しないよう安全な排他制御が行われます。
- **再生操作時の振る舞い**:
  - 楽曲の検索やプレイリスト・設定の確認は、Audio Effector デスクトップアプリ本体を起動していない状態でも利用できます。
  - 再生開始や一時停止などのリアルタイム再生操作は、起動中の Audio Effector デスクトップアプリ本体と連携して実行されるため、アプリ画面上の再生バー・ミニプレイヤー・スペクトラムアナライザ・再生キューと完全に同期します。
  - デスクトップアプリ本体が起動していない状態で再生操作を実行した場合は、意図しないバックグラウンド再生を防ぐため、「Audio Effector 本体を起動してから再試行してください」といった分かりやすい案内メッセージを返します。

### 2.12 分かりやすいエラー通知と安全なログ出力

- **一貫したエラー案内**:
  - 指定したパラメータに誤りがある場合、対象の楽曲やファイルが見つからない場合、あるいはデスクトップアプリ本体が未起動の場合などに、原因と対処法が分かる構造化エラーメッセージを返却します。
  - これにより、AI エージェントが状況を正確に判断し、ユーザーへ適切な提案やリトライを行えます。
- **通信を妨げない診断ログ**:
  - 動作状況やトラブル調査用のログは、MCP の通信経路を妨げない専用の出力先（標準エラー出力および MCP サーバ専用ログファイル）へ記録されます。

---

## 3. 利用手順（想定ワークフロー）

1. **MCP クライアントへの登録**:
   - 利用する MCP クライアント（Claude Desktop、VS Code、Antigravity 等）の設定ファイルに、Audio Effector MCP サーバの起動コマンドを登録します。
   - 設定イメージ（`stdio` モード）：
     ```json
     {
       "mcpServers": {
         "audio-effector": {
           "command": "C:\\Path\\To\\AudioEffector.McpServer.exe",
           "args": ["--transport", "stdio"]
         }
       }
     }
     ```
2. **接続と疎通確認**:
   - MCP クライアントを起動（または設定を再読み込み）し、AI アシスタントへ「Audio Effector MCP サーバの疎通確認をして」と依頼します。
   - `ping` / `get_server_info` が成功し、バージョンや登録トラック数が返却されることを確認します。
3. **自然言語でのライブラリ活用・操作（Phase 2 以降）**:
   - 例：「ロックジャンルの曲を検索して」「お気に入りの曲からドライブ向けプレイリストを作って」「この曲を再生して」のように自然言語で指示を出します。
   - 再生操作を行う場合は、あらかじめ Audio Effector デスクトップアプリ本体を起動しておきます。
4. **利用終了**:
   - MCP クライアントを終了すると、MCP サーバプロセスも自動的に安全な終了処理（リソース解放）を行って終了します。

---

## 4. 関連ドキュメント・Issue

- **詳細設計書**: [MCPサーバ詳細設計書](../../詳細設計/機能別/MCPサーバ詳細設計書.md)
- **ユースケース仕様書**: [10_MCPサーバー連携.md](../ユースケース/10_MCPサーバー連携.md)
- **アーキテクチャ設計**: [アーキテクチャ全体設計書](../../詳細設計/アーキテクチャ/アーキテクチャ全体設計書.md)
- **関連 Issue**:
  - 親 Epic: [#294](https://github.com/taketonnbo/Audio_Effector/issues/294)（C# による MCP サーバ機能の追加）
  - Phase 0（設計）: [#295](https://github.com/taketonnbo/Audio_Effector/issues/295), [#298](https://github.com/taketonnbo/Audio_Effector/issues/298), [#303](https://github.com/taketonnbo/Audio_Effector/issues/303)
  - Phase 1（基盤実装）: [#296](https://github.com/taketonnbo/Audio_Effector/issues/296)
  - Phase 2（機能拡張）: [#301](https://github.com/taketonnbo/Audio_Effector/issues/301), [#305](https://github.com/taketonnbo/Audio_Effector/issues/305), [#306](https://github.com/taketonnbo/Audio_Effector/issues/306), [#316](https://github.com/taketonnbo/Audio_Effector/issues/316), [#318](https://github.com/taketonnbo/Audio_Effector/issues/318), [#328](https://github.com/taketonnbo/Audio_Effector/issues/328), [#329](https://github.com/taketonnbo/Audio_Effector/issues/329), [#330](https://github.com/taketonnbo/Audio_Effector/issues/330), [#331](https://github.com/taketonnbo/Audio_Effector/issues/331), [#333](https://github.com/taketonnbo/Audio_Effector/issues/333), [#334](https://github.com/taketonnbo/Audio_Effector/issues/334), [#335](https://github.com/taketonnbo/Audio_Effector/issues/335), [#336](https://github.com/taketonnbo/Audio_Effector/issues/336), [#337](https://github.com/taketonnbo/Audio_Effector/issues/337), [#637](https://github.com/taketonnbo/Audio_Effector/issues/637), [#638](https://github.com/taketonnbo/Audio_Effector/issues/638), [#639](https://github.com/taketonnbo/Audio_Effector/issues/639), [#640](https://github.com/taketonnbo/Audio_Effector/issues/640), [#641](https://github.com/taketonnbo/Audio_Effector/issues/641), [#642](https://github.com/taketonnbo/Audio_Effector/issues/642), [#810](https://github.com/taketonnbo/Audio_Effector/issues/810)（お気に入り・スマートタグ・リスニング統計・再生履歴の内部参照キーを `TrackId` へ統一。MCP ツールの入出力契約は維持）, [#814](https://github.com/taketonnbo/Audio_Effector/issues/814)（統計モデルからの比率プロパティ分離に伴う `StatsTools` 側での比率算出適合。MCP ツールの入出力契約に変更なし）, [#818](https://github.com/taketonnbo/Audio_Effector/issues/818)（`Track.FilePath` の `AudioPath` 値オブジェクト統一に伴う内部参照の型適合。MCP ツールの入出力契約に変更なし）

- **エンティティ UI 関心事分離同期（#811）**: `Track.DurationString` のドメイン層廃止に伴い、`PlaybackIpcCommandHandler`・`LibraryDtos`・`PlaybackDtos` 側で `Track.Duration` から直接フォーマットする形へ適合（MCP ツール・リソースの入出力契約に変更なし）。
- 内部型同期（#866, #871）: ドメイン列挙型（`PlaybackState` / `StatsPeriodFilter` / `TagMatchMode` 等）を `AudioEffector.Domain.Enums` へ集約し、システム運用設定（`SystemAppSettings` / `McpLaunchMode`）を `AudioEffector.Application.Settings` へ分離したことに伴い、IPC・MCP ツール／リソースの参照を追従（機能仕様・入出力契約への変更なし）。
- 内部型同期（#868, #870）: `ReadModels`（`ListeningStatsSnapshot` / `LibraryStatsSnapshot` / `Ranked*Stat` / `TagSummary` 等）および `ValueObjects`（`StatsDateRange` / `FavoriteTrackEntry` / `TrackPlayRecord` 等）へのモデル整理に伴い MCP ツール／リソース・DTO の参照を追従（入出力契約への変更なし）。
