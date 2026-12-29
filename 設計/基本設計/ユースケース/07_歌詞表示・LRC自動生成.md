# ユースケース仕様書: 歌詞表示・LRC自動生成機能

- **対応する原典（Canon）**: [歌詞表示・LRC 自動生成 原典](../../原典/機能要件/07_歌詞表示・LRC自動生成.md)

## 1. 概要
再生中楽曲の同期歌詞（`.lrc`）および埋め込み歌詞の非同期読み込み・キャッシュ管理・リアルタイム同期表示・クリックシークに加え、完全ローカルの音声認識モデルを用いた LRC 自動生成（歌詞テキストからの強制アライメントおよび音声直接文字起こし）、モデル管理、既存 `.lrc` の編集・保存と即時反映を行うためのユースケース群です。

## 2. ユースケース一覧

| ID | 原典 ID | ユースケース名 | 概要 | 主なトリガー | 関連オブジェクト | 対応 ApplicationService / 公開 API |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **UC-LRC-01** | `CN-LYR-001`, `CN-LYR-002`, `CN-LYR-003`, `CN-LYR-004`, `CN-LYR-005`, `CN-LYR-006` | 楽曲の歌詞を読み込み・キャッシュ参照して表示する | 選択・再生中楽曲に対応する外部 `.lrc` または音声埋め込み歌詞を LRU メモリキャッシュ参照／強制再読込付きで非同期読み込みし、同期歌詞ハイライト・自動スクロール・行クリックシーク（[UC-PLY-06](01_楽曲再生・再生制御.md)）を提供する | 右側タブの「歌詞表示ボタン」押下、または再生楽曲の切替 | 楽曲 (`Track`), 歌詞 (`LyricsDocument`) | `LyricsApplicationService.LoadForTrackAsync(...)` |
| **UC-LRC-02** | `CN-LYR-006`, `CN-LYR-010` | 歌詞キャッシュを無効化して最新化する | `.lrc` ファイルの保存・外部編集時に該当楽曲の歌詞キャッシュを破棄して更新通知（`LyricsUpdated` / `LyricsUpdatedEvent`）を非同期発行する | LRC 保存完了時、再読込操作時、または外部変更検知時 | 歌詞 (`LyricsDocument`) | `LyricsApplicationService.InvalidateCacheAsync(...)` |
| **UC-LRC-03** | `CN-LYR-009` | LRC 自動生成画面を開き既存 LRC を読み込む | `LrcGenerationHelper` による既定パス解決・存在判定のうえ、対象楽曲の既存 `.lrc` ファイルを非同期読み込みして編集・プレビュー可能にする | 右側タブ下部拡張領域（`RightPanelLrcGeneratorHost` / `LrcGeneratorView`）をタイトルバー（表示 → LRC エディタ / ツール → LRC 自動生成エディタを開く）または再生中アート・楽曲コンテキストメニュー「歌詞を編集（LRCエディタ）」から開き対象楽曲を選択 | 楽曲 (`Track`), 歌詞 (`LyricsDocument`) | `LrcGenerationApplicationService.LoadExistingLrcAsync(...)` |
| **UC-LRC-04** | `CN-LYR-008` | 入力歌詞テキストの文字コードを検査する | 外部 `.txt` 等から読み込んだ歌詞テキストの文字コード（UTF-8 / Shift-JIS 等）を事前検査し、非 UTF-8 ファイルの場合はユーザーへ確認を促す | 歌詞テキストファイルの読み込み／ドロップ操作 | 歌詞 (`LyricsDocument`) | `LrcGenerationApplicationService.InspectLyricsTextAsync(...)` |
| **UC-LRC-05** | `CN-LYR-007`, `CN-LYR-008`, `CN-LYR-012` | 歌詞テキストと音声から強制アライメントで LRC を自動生成する | 入力された歌詞テキストと音声ファイルを強制アライメント処理し、タイムスタンプ付き LRC ドキュメントを生成する（オフセット調整・キャンセル・進捗表示・日本語エラー正規化対応） | 「テキストから LRC を生成」ボタン押下 | 楽曲 (`Track`), 歌詞 (`LyricsDocument`) | `LrcGenerationApplicationService.GenerateLrcAsync(...)` |
| **UC-LRC-06** | `CN-LYR-007`, `CN-LYR-008`, `CN-LYR-012` | 音声から直接文字起こしして LRC を自動生成する | ローカル音声認識モデル（Whisper 等）を用いて楽曲音声から直接テキスト＋タイムスタンプを文字起こしし、LRC ドキュメントを生成する | 「音声から文字起こし生成」ボタン押下 | 楽曲 (`Track`), 歌詞 (`LyricsDocument`), `LocalSpeechModelInfo` | `LrcGenerationApplicationService.TranscribeAudioToLrcAsync(...)` |
| **UC-LRC-07** | `CN-LYR-011` | 対応ローカル音声認識モデル一覧を取得する | LRC 自動生成・文字起こしで利用可能なローカル音声認識モデルの一覧と状態情報を取得する | LRC 自動生成画面の初期化およびモデル一覧表示時 | `LocalSpeechModelInfo` | `LrcGenerationApplicationService.GetSupportedModels()` |
| **UC-LRC-08** | `CN-LYR-009`, `CN-LYR-010` | 生成・編集した LRC を保存し歌詞表示へ即時反映する | プレビュー・微調整した `LyricsDocument` を `LrcGenerationHelper.FormatDocument` で整形し、指定パスへ原子的保存したうえで `LyricsApplicationService` のキャッシュを即時無効化して歌詞パネルへ反映する | プレビュー確認および「LRC を保存」ボタン押下 | 歌詞 (`LyricsDocument`), 楽曲 (`Track`) | `LrcGenerationApplicationService.SaveLrcAsync(...)` |
| **UC-LRC-09** | `CN-LYR-011` | 現在選択中のローカル音声認識モデル状態を取得する | 現在アクティブなローカル音声認識モデルの情報・ダウンロード済み状態・カスタムパス状態を取得する | LRC 自動生成画面の表示およびモデル切替後の状態更新時 | `LocalSpeechModelInfo` | `LrcGenerationApplicationService.GetActiveModelInfo()` |
| **UC-LRC-10** | `CN-LYR-011` | 使用するローカル音声認識モデルを切り替える | 定義済みプリセットのローカル音声認識モデル（Tiny / Base / Small 等）を選択・アクティブ化する | LRC 自動生成画面のモデル選択コンボボックス操作 | `LocalSpeechModelInfo` | `LrcGenerationApplicationService.SelectModel(...)` |
| **UC-LRC-11** | `CN-LYR-011` | ローカルカスタム音声認識モデルパスを指定する | ユーザーがローカル環境に配置した GGML / Whisper 互換モデルファイルパスをアクティブモデルとして指定する | LRC 自動生成画面のカスタムモデルファイル参照操作 | `LocalSpeechModelInfo` | `LrcGenerationApplicationService.SetCustomModelPath(...)` |
| **UC-LRC-12** | `CN-LYR-011` | ローカル音声認識モデルをダウンロードする | 指定されたローカル音声認識モデルをオンラインからダウンロードし、進捗通知・キャンセル付きで配置する | LRC 自動生成画面のモデルダウンロードボタン押下 | `LocalSpeechModelInfo` | `LrcGenerationApplicationService.DownloadModelAsync(...)` |
