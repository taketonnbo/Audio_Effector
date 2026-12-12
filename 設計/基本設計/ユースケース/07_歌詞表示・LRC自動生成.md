# ユースケース仕様書: 歌詞表示・LRC自動生成機能

## 1. 概要
再生中楽曲の同期歌詞（`.lrc`）および埋め込み歌詞の非同期読み込み・キャッシュ管理・リアルタイム同期表示に加え、歌詞テキストの事前文字コード検査・音声波形との強制アライメントによる LRC 自動生成、ローカル音声認識モデルを用いた音声からの直接文字起こし LRC 生成、既存 `.lrc` の読み込み・編集・フォーマット・保存および歌詞パネルへの即時反映を行うためのユースケース群です。関連する機能・画面仕様の詳細は [歌詞表示機能仕様書](../機能仕様/歌詞表示機能.md) および [LRC自動生成機能仕様書](../機能仕様/LRC自動生成.md) を参照してください。

## 2. アクター
- 一般ユーザー

## 3. ユースケース一覧（実装済み）

| ID | ユースケース名 | 概要 | トリガー / 操作 | 状態 | 関連オブジェクト | 対応 ApplicationService / 公開API | 関連実装ファイル |
| :--- | :--- | :--- | :--- | :---: | :--- | :--- | :--- |
| **UC-LRC-01** | 楽曲の歌詞を読み込み・キャッシュ参照して表示する | 選択・再生中楽曲に対応する外部 `.lrc` または音声埋め込み歌詞を LRU メモリキャッシュ参照／強制再読込付きで非同期読み込みし、同期歌詞ハイライト・自動スクロール・行クリックシーク（[UC-PLY-06](01_楽曲再生・再生制御.md)）を提供する | 右側タブの「歌詞表示ボタン」押下、または再生楽曲の切替 | 実装済み | 楽曲 (`Track`), 歌詞 (`LyricsDocument`) | `LyricsApplicationService.LoadForTrackAsync(...)` | [LyricsApplicationService.cs](../../../AudioEffector.Application/ApplicationServices/LyricsApplicationService.cs) |
| **UC-LRC-02** | 歌詞キャッシュを無効化して最新化する | `.lrc` ファイルの保存・外部編集時に該当楽曲の歌詞キャッシュを破棄して更新通知（`LyricsUpdated` / `LyricsUpdatedEvent`）を非同期発行する | LRC 保存完了時、再読込操作時、または外部変更検知時 | 実装済み | 歌詞 (`LyricsDocument`) | `LyricsApplicationService.InvalidateCacheAsync(...)` | [LyricsApplicationService.cs](../../../AudioEffector.Application/ApplicationServices/LyricsApplicationService.cs) |
| **UC-LRC-03** | LRC 自動生成画面を開き既存 LRC を読み込む | `LrcGenerationHelper` による既定パス解決・存在判定のうえ、対象楽曲の既存 `.lrc` ファイルを非同期読み込みして編集・プレビュー可能にする | 左サイドバーまたは楽曲メニューから「LRC作成」(`LrcGeneratorView`) を開き対象楽曲を選択 | 実装済み | 楽曲 (`Track`), 歌詞 (`LyricsDocument`) | `LrcGenerationApplicationService.LoadExistingLrcAsync(...)` | [LrcGenerationApplicationService.cs](../../../AudioEffector.Application/ApplicationServices/LrcGenerationApplicationService.cs) |
| **UC-LRC-04** | 入力歌詞テキストの文字コードを検査する | 外部 `.txt` 等から読み込んだ歌詞テキストの文字コード（UTF-8 / Shift-JIS 等）を事前検査し、非 UTF-8 ファイルの場合はユーザーへ確認を促す | 歌詞テキストファイルの読み込み／ドロップ操作 | 実装済み | 歌詞 (`LyricsDocument`) | `LrcGenerationApplicationService.InspectLyricsTextAsync(...)` | [LrcGenerationApplicationService.cs](../../../AudioEffector.Application/ApplicationServices/LrcGenerationApplicationService.cs) |
| **UC-LRC-05** | 歌詞テキストと音声から強制アライメントで LRC を自動生成する | 入力された歌詞テキストと音声ファイルを強制アライメント処理し、タイムスタンプ付き LRC ドキュメントを生成する（オフセット調整・キャンセル・進捗表示・日本語エラー正規化対応） | 「テキストから LRC を生成」ボタン押下 | 実装済み | 楽曲 (`Track`), 歌詞 (`LyricsDocument`) | `LrcGenerationApplicationService.GenerateLrcAsync(...)` | [LrcGenerationApplicationService.cs](../../../AudioEffector.Application/ApplicationServices/LrcGenerationApplicationService.cs) |
| **UC-LRC-06** | 音声から直接文字起こしして LRC を自動生成する | ローカル音声認識モデル（Whisper 等）を用いて楽曲音声から直接テキスト＋タイムスタンプを文字起こしし、LRC ドキュメントを生成する | 「音声から文字起こし生成」ボタン押下 | 実装済み | 楽曲 (`Track`), 歌詞 (`LyricsDocument`), `LocalSpeechModelInfo` | `LrcGenerationApplicationService.TranscribeAudioToLrcAsync(...)` | [LrcGenerationApplicationService.cs](../../../AudioEffector.Application/ApplicationServices/LrcGenerationApplicationService.cs) |
| **UC-LRC-07** | 対応ローカル音声認識モデル一覧を取得する | LRC 自動生成・文字起こしで利用可能なローカル音声認識モデルの一覧と状態情報を取得する | LRC 自動生成画面の初期化およびモデル一覧表示時 | 実装済み | `LocalSpeechModelInfo` | `LrcGenerationApplicationService.GetSupportedModels()` | [LrcGenerationApplicationService.cs](../../../AudioEffector.Application/ApplicationServices/LrcGenerationApplicationService.cs) |
| **UC-LRC-08** | 生成・編集した LRC を保存し歌詞表示へ即時反映する | プレビュー・微調整した `LyricsDocument` を `LrcGenerationHelper.FormatDocument` で整形し、指定パスへ原子的保存したうえで `LyricsApplicationService` のキャッシュを即時無効化して歌詞パネルへ反映する | プレビュー確認および「LRC を保存」ボタン押下 | 実装済み | 歌詞 (`LyricsDocument`), 楽曲 (`Track`) | `LrcGenerationApplicationService.SaveLrcAsync(...)` | [LrcGenerationApplicationService.cs](../../../AudioEffector.Application/ApplicationServices/LrcGenerationApplicationService.cs) |
| **UC-LRC-09** | 現在選択中のローカル音声認識モデル状態を取得する | 現在アクティブなローカル音声認識モデルの情報・ダウンロード済み状態・カスタムパス状態を取得する | LRC 自動生成画面の表示およびモデル切替後の状態更新時 | 実装済み | `LocalSpeechModelInfo` | `LrcGenerationApplicationService.GetActiveModelInfo()` | [LrcGenerationApplicationService.cs](../../../AudioEffector.Application/ApplicationServices/LrcGenerationApplicationService.cs) |
| **UC-LRC-10** | 使用するローカル音声認識モデルを切り替える | 定義済みプリセットのローカル音声認識モデル（Tiny / Base / Small 等）を選択・アクティブ化する | LRC 自動生成画面のモデル選択コンボボックス操作 | 実装済み | `LocalSpeechModelInfo` | `LrcGenerationApplicationService.SelectModel(...)` | [LrcGenerationApplicationService.cs](../../../AudioEffector.Application/ApplicationServices/LrcGenerationApplicationService.cs) |
| **UC-LRC-11** | ローカルカスタム音声認識モデルパスを指定する | ユーザーがローカル環境に配置した GGML/Whisper 互換モデルファイルパスをアクティブモデルとして指定する | LRC 自動生成画面のカスタムモデルファイル参照操作 | 実装済み | `LocalSpeechModelInfo` | `LrcGenerationApplicationService.SetCustomModelPath(...)` | [LrcGenerationApplicationService.cs](../../../AudioEffector.Application/ApplicationServices/LrcGenerationApplicationService.cs) |
| **UC-LRC-12** | ローカル音声認識モデルをダウンロードする | 指定されたローカル音声認識モデルをオンラインからダウンロードし、進捗通知・キャンセル付きで配置する | LRC 自動生成画面のモデルダウンロードボタン押下 | 実装済み | `LocalSpeechModelInfo` | `LrcGenerationApplicationService.DownloadModelAsync(...)` | [LrcGenerationApplicationService.cs](../../../AudioEffector.Application/ApplicationServices/LrcGenerationApplicationService.cs) |

## 4. オブジェクト構成（コレクション / シングル）
- **歌詞 (`LyricsDocument`)**:
  - **表示**: 右側タブ下部拡張パネル（`LyricsView`）での同期スクロール表示、および `LrcGeneratorView` でのタイムスタンプ付きプレビュー・編集表示。
- **音声認識モデル (`LocalSpeechModelInfo`)**:
  - **管理**: `LrcGeneratorView` 内のモデル選択・ダウンロード・カスタムパス指定 UI。
