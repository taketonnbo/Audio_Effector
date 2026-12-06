# ユースケース仕様書: MCPサーバー連携機能

## 1. 概要
AI クライアントや外部ツールが Model Context Protocol（MCP）経由で Audio Effector の楽曲ライブラリ・再生制御・プレイリスト・イコライザー・スマートタグ・リスニング統計へ安全にアクセス・操作するためのユースケース群です。MCP サーバー（`AudioEffector.McpServer`）は既存の業務 `ApplicationService` を横断呼び出しして永続データおよび起動中 WPF 本体（Named Pipe IPC 経由）を操作します。詳細は [MCPサーバ機能仕様書](../機能仕様/MCPサーバ機能仕様書.md) および [MCPサーバ詳細設計書](../詳細設計/MCPサーバ詳細設計書.md) を参照してください。

## 2. アクター
- AI クライアント / 外部 MCP ツール
- 一般ユーザー（ステータス確認・起動モード設定）

## 3. ユースケース一覧（実装済み）

| ID | ユースケース名 | 概要 | トリガー / 操作 | 状態 | 関連オブジェクト | 対応 ApplicationService / 公開API | 関連実装ファイル |
| :--- | :--- | :--- | :--- | :---: | :--- | :--- | :--- |
| **UC-MCP-01** | MCP サーバー疎通確認・サーバー情報を取得する | サーバーの生存確認（エコー応答）およびバージョン・データディレクトリ・登録楽曲数・稼働状況などのメタ情報を取得する | MCP ツール `ping` / `get_server_info` 呼び出し | 実装済み | - | UI完結（Application層なし） | [SystemTools.cs](../../AudioEffector.McpServer/Tools/SystemTools.cs) |
| **UC-MCP-02** | Audio Effector 本体を起動する | 設定された MCP 既定起動モード（または指定モード `normal` / `mini_player`）で Audio Effector WPF 本体を起動し、必要に応じて Named Pipe IPC の準備完了まで待機する | MCP ツール `launch_app` 呼び出し | 実装済み | システム運用設定 (`SystemAppSettings`) | 参照: [UC-SET-13](06_設定・カスタマイズ.md) | [AppTools.cs](../../AudioEffector.McpServer/Tools/AppTools.cs) |
| **UC-MCP-03** | MCP 経由で再生状態取得・再生制御・キュー操作を行う | 現在の再生状態・再生キュー取得、楽曲/アルバム/プレイリストの再生、再生キューへの追加、一時停止・再開・停止・次曲/前曲スキップ・シーク・音量変更・ミュート切替、および再生中楽曲のお気に入り登録を実行する | MCP ツール `get_playback_state` / `get_playback_queue` / `enqueue_tracks` / `play_track` / `play_album` / `play_playlist` / `pause_playback` / `resume_playback` / `stop_playback` / `next_track` / `previous_track` / `set_volume` / `toggle_mute` / `seek_playback` / `favorite_current_track` 呼び出し | 実装済み | 楽曲 (`Track`), アルバム (`Album`), プレイリスト (`UserPlaylist`), 再生キュー (`PlayQueue`) | 参照: [UC-PLY-01](01_楽曲再生・再生制御.md), [UC-PLY-02](01_楽曲再生・再生制御.md), [UC-PLY-03](01_楽曲再生・再生制御.md), [UC-PLY-04](01_楽曲再生・再生制御.md), [UC-PLY-05](01_楽曲再生・再生制御.md), [UC-PLY-06](01_楽曲再生・再生制御.md), [UC-PLY-07](01_楽曲再生・再生制御.md), [UC-PLY-11](01_楽曲再生・再生制御.md), [UC-LIB-07](02_楽曲ライブラリ管理.md) | [PlaybackTools.cs](../../AudioEffector.McpServer/Tools/PlaybackTools.cs) |
| **UC-MCP-04** | MCP 経由で楽曲・アルバムを検索しお気に入りを設定する | キーワード・条件指定による楽曲検索・アルバム検索および指定楽曲のお気に入り状態設定を実行する（起動中 WPF 本体へ IPC 同期対応） | MCP ツール `search_tracks` / `search_albums` / `set_track_favorite` 呼び出し | 実装済み | 楽曲 (`Track`), アルバム (`Album`), `FavoriteTrackEntry` | 参照: [UC-LIB-13](02_楽曲ライブラリ管理.md), [UC-LIB-07](02_楽曲ライブラリ管理.md) | [LibraryTools.cs](../../AudioEffector.McpServer/Tools/LibraryTools.cs) |
| **UC-MCP-05** | MCP 経由でプレイリストを検索・作成・編集・削除する | プレイリストの検索、新規作成、楽曲の追加・除外・曲順並び替え、リネーム、削除を実行する | MCP ツール `search_playlists` / `create_playlist` / `add_tracks_to_playlist` / `remove_tracks_from_playlist` / `reorder_playlist_track` / `rename_playlist` / `delete_playlist` 呼び出し | 実装済み | プレイリスト (`UserPlaylist`), 楽曲 (`Track`) | 参照: [UC-PL-01](03_プレイリスト管理.md), [UC-PL-02](03_プレイリスト管理.md), [UC-PL-05](03_プレイリスト管理.md), [UC-PL-06](03_プレイリスト管理.md), [UC-PL-07](03_プレイリスト管理.md), [UC-PL-08](03_プレイリスト管理.md), [UC-PL-13](03_プレイリスト管理.md) | [PlaylistTools.cs](../../AudioEffector.McpServer/Tools/PlaylistTools.cs) |
| **UC-MCP-06** | MCP 経由でイコライザー状態確認・プリセット適用・バンド調整・保存削除を行う | EQ プリセット一覧・現在状態の取得、プリセット適用、10バンドゲイン・バイパス・プリアンプ・リミッターの設定、カスタムプリセットの保存および削除を実行する | MCP ツール `list_equalizer_presets` / `get_equalizer_state` / `apply_equalizer_preset` / `set_equalizer_bands` / `save_equalizer_preset` / `delete_equalizer_preset` 呼び出し | 実装済み | `EqualizerPreset`, `AppSettings` | 参照: [UC-EQ-01](04_イコライザー・エフェクト.md), [UC-EQ-02](04_イコライザー・エフェクト.md), [UC-EQ-03](04_イコライザー・エフェクト.md), [UC-EQ-04](04_イコライザー・エフェクト.md), [UC-EQ-05](04_イコライザー・エフェクト.md), [UC-EQ-08](04_イコライザー・エフェクト.md), [UC-EQ-09](04_イコライザー・エフェクト.md), [UC-EQ-13](04_イコライザー・エフェクト.md) | [EqualizerTools.cs](../../AudioEffector.McpServer/Tools/EqualizerTools.cs) |
| **UC-MCP-07** | MCP 経由でスマートタグ管理・スマートミックス生成を行う | タグ一覧・楽曲タグ取得、複数楽曲へのタグ付与・削除、およびタグ条件（AND/OR）によるシャッフルスマートミックス生成（任意でプレイリスト保存）を実行する | MCP ツール `list_tags` / `get_track_tags` / `add_tags_to_tracks` / `remove_tags_from_tracks` / `generate_smart_mix` 呼び出し | 実装済み | `TagName`, `TagSummary`, `UserPlaylist` | 参照: [UC-TAG-01](08_スマートタグ・スマートミックス.md), [UC-TAG-02](08_スマートタグ・スマートミックス.md), [UC-TAG-03](08_スマートタグ・スマートミックス.md), [UC-TAG-04](08_スマートタグ・スマートミックス.md), [UC-TAG-05](08_スマートタグ・スマートミックス.md), [UC-TAG-06](08_スマートタグ・スマートミックス.md), [UC-PL-01](03_プレイリスト管理.md) | [SmartTagTools.cs](../../AudioEffector.McpServer/Tools/SmartTagTools.cs) |
| **UC-MCP-08** | MCP 経由でリスニング統計・ライブラリ全体統計を取得する | 楽曲別のリスニング統計、全体／アルバム別のよく聴く曲ランキング、および期間プリセット／任意期間によるライブラリ全体統計サマリを取得する | MCP ツール `get_listening_stats` / `get_top_played_tracks` / `get_library_stats` 呼び出し | 実装済み | `TrackListeningStat`, `ListeningStatsSnapshot`, `LibraryStatsSummary` | 参照: [UC-STAT-03](09_リスニング統計・ライブラリ全体統計.md), [UC-STAT-04](09_リスニング統計・ライブラリ全体統計.md) | [StatsTools.cs](../../AudioEffector.McpServer/Tools/StatsTools.cs) |
| **UC-MCP-09** | WPF 本体から MCP サーバー稼働ステータスを確認する | Named Pipe IPC サーバーの稼働状態（稼働中／停止中）・IPC パイプ名・MCP 連携設定サマリを確認し、パイプ名のコピーや最新状態への更新を行う | タイトルバー／メニューからの `McpServerStatusDialog` 表示 | 実装済み | `McpServerStatusSnapshot` | UI完結（Application層なし） | [McpServerStatusDialog.xaml](../../AudioEffector/Presentation/Views/McpServerStatusDialog.xaml) |

## 4. 外部インターフェース構成（MCP Tools / IPC）
- **MCP ツール群 (`AudioEffector.McpServer/Tools/`)**:
  - `SystemTools`（2 ツール）、`AppTools`（1 ツール）、`PlaybackTools`（15 ツール）、`LibraryTools`（3 ツール）、`PlaylistTools`（7 ツール）、`EqualizerTools`（6 ツール）、`SmartTagTools`（5 ツール）、`StatsTools`（3 ツール）の計 42 ツールを提供し、業務ロジックは `AudioEffector.Application` の各 `ApplicationService` へ委譲する。
- **ステータス確認 UI**:
  - `McpServerStatusDialog` により WPF 本体側から Named Pipe IPC の待受状態を確認可能。
