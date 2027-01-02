# 歌詞表示・LRC 自動生成 詳細設計書

- **対応する原典（Canon）**: [歌詞表示・LRC自動生成 原典](../../原典/機能要件/07_歌詞表示・LRC自動生成.md)

## 1. 概要

外部 `.lrc` および音声埋め込み歌詞の非同期探索・LRU キャッシュ・再生位置リアルタイム同期・行クリックシーク機能と、完全ローカル・オフラインの Whisper 音声認識エンジン＋動的計画法（DP）強制アライメントによる 2 モード LRC 自動生成・文字コード承諾変換・既存 `.lrc` 手動編集・原子的保存の内部設計を定義します。

---

## 2. コンポーネント構成と責務

### 2.1 コンポーネント依存フローチャート

```mermaid
flowchart LR
    Views["LyricsView / LrcGeneratorView (Presentation)"] --> VMs["LyricsViewModel / LrcGeneratorViewModel"]
    VMs --> Apps["LyricsApplicationService /<br/>LrcGenerationApplicationService (Application)"]
    Apps --> Domain["LyricsDocument / LyricLine /<br/>LyricsForcedAligner (Domain)"]
    Apps --> Ports["ILyricsProvider / ILrcParser / IAudioAlignmentEngine /<br/>ITextEncodingService / ILocalSpeechModelManager"]
    Infra["LocalLyricsProvider / LrcParser / WhisperLocalAlignmentEngine /<br/>AudioPcmDecoder / TextEncodingService / WhisperModelManager (Infrastructure)"] -.実装.-> Ports
```

### 2.2 主要クラス・インターフェースの責務

| 型名 | レイヤー | 責務 |
| :--- | :--- | :--- |
| `LyricsViewModel` | Presentation | 再生位置同期（表示・再生中 100ms 間隔）、複数行アクティブハイライト、手動スクロール一時停止（5 秒自動復帰）、行クリックシーク、世代管理による古い読込結果破棄 |
| `LrcGeneratorViewModel` | Presentation | 初回著作権ガイドライン承諾ガード、既存 `.lrc` 自動読込・手動編集、独立ローカル Undo / Redo 履歴（`LocalUndoRedoService`・世代ガード・未保存スナップショット追従）、2 モード生成・進捗／キャンセル制御、デフォルト／全体オフセット微調整、上書き確認付き保存 |
| `LyricsApplicationService` | Application | 歌詞の非同期取得、最大 64 件の $O(1)$ LRU メモリキャッシュ（`_cacheVersion` 汚染防止）、保存・再読込時の `InvalidateCacheAsync` と `LyricsUpdatedEvent` 配信 |
| `LrcGenerationApplicationService` | Application | テキスト文字コード事前検査、テキスト強制アライメント生成、音声直接文字起こし生成、既存 `.lrc` 読込、原子的保存＋歌詞表示キャッシュ即時更新、モデル管理、日本語エラー変換 |
| `LyricsDocument` / `LyricsForcedAligner` | Domain | 同期／非同期歌詞値オブジェクト（`LyricsSourceType`, `LrcOriginType`）および DP による単調非減少強制アライメント計算 |
| `LocalLyricsProvider` / `LrcParser` | Infrastructure | 外部 `.lrc`（UTF-8 優先→CP932 フォールバック）→ 埋め込み歌詞タグ（TagLib）の探索、標準 LRC タイムタグ・複数タグ展開・`[offset:]`・`[re:]` 解析および整形 |
| `WhisperLocalAlignmentEngine` / `AudioPcmDecoder` / `WhisperModelManager` / `TextEncodingService` | Infrastructure | 全対応音声（DSD 含む）の 16kHz モノラル PCM デコード、ローカル Whisper 推論、標準モデル（`tiny`/`base`/`small`）管理、文字コード判定・非破壊メモリ変換・原子的 UTF-8（BOM なし）保存 |

---

## 3. 主要処理シーケンス・スレッド制御

### 3.1 LRC 自動生成・保存・歌詞表示即時反映シーケンス

```mermaid
sequenceDiagram
    actor User
    participant GenVM as LrcGeneratorViewModel
    participant GenApp as LrcGenerationApplicationService
    participant LyrApp as LyricsApplicationService
    participant Engine as WhisperLocalAlignmentEngine
    participant FS as FileSystem

    User->>GenVM: 生成実行 (テキスト強制アライメント / 音声文字起こし)
    Note over GenVM: UI スレッド: ガイドライン承諾・非 UTF-8 承諾確認
    GenVM->>GenApp: GenerateLrcAsync / TranscribeAudioToLrcAsync
    Note over GenApp,Engine: バックグラウンドスレッド (再生スレッド非阻害・CancellationToken 伝播)
    GenApp->>Engine: GenerateAsync(request, progress, ct)
    Engine->>FS: 音声 16kHz Mono デコード → ローカル Whisper 推論 → DP アライメント
    Engine-->>GenApp: AlignmentResult
    GenApp-->>GenVM: Result<AlignmentResult> (デフォルトオフセット適用・プレビュー表示)

    User->>GenVM: 微調整後に保存実行 (既存時は上書き承諾)
    GenVM->>GenApp: SaveLrcAsync(track, document, overwrite)
    GenApp->>FS: UTF-8 (BOM なし) 一時ファイル書出 → 原子的置換 (.lrc)
    GenApp->>LyrApp: InvalidateCacheAsync(track.FilePath, savedDocument)
    Note over LyrApp: LyricsUpdatedEvent 発行（LyricsViewModel が購読し表示へ即時反映）
    GenApp-->>GenVM: Result<string> (保存先パス返却)
```

### 3.2 スレッド境界・排他制御・ライフサイクル

- **世代管理とキャッシュ汚染防止**: `LyricsViewModel` は曲切替・再読込ごとに先行 `CancellationTokenSource` をキャンセルして世代番号を照合する。`LyricsApplicationService` も `_cacheVersion` を保持し、非同期読み込み中に `InvalidateCacheAsync` が割り込んだ場合は古い読込結果をキャッシュへ書き戻さない。
- **再生非阻害・キャンセル安全**: LRC 生成（デコード・Whisper 推論・DP アライメント）およびモデルダウンロードはバックグラウンドスレッドで実行し、再生処理を一切阻害しない。モデルダウンロードの中断時は一時ファイルを自動削除する。
- **非破壊保証**: 入力元の `.txt` ファイル（非 UTF-8 承諾変換はメモリ上のみ）および音声ファイル本体は一切書き換えない。
- **LRC ローカル履歴分離とルーティング**: `LrcGeneratorViewModel` はグローバル履歴から独立した `UndoRedoService`（`LocalUndoRedoService`）と `_documentGeneration` を保持し、別曲切替・既存 `.lrc` 読込・生成完了・結果クリア・破棄時にローカル履歴のみクリアする。`MainViewModel.UpdateRightExtensionActiveViewStates()` が `IsLrcGeneratorViewVisible` 連動で `SetActiveUndoRedoScopeProvider` を切り替え、LRC 編集画面表示中のみローカル履歴を操作対象とする。個別行編集・全体オフセット調整（`MergeKey = "lrc-offset"` 合算）／リセットの Undo / Redo 時は `_savedLrcTextSnapshot` との比較で `HasUnsavedEdits` を追従更新し、`[re:]`（`OriginType` / `Generator`）を維持する。

---

## 4. アルゴリズム・データ契約

### 4.1 アルゴリズム・計算ロジック

- **LRC 解析・オフセット・複数行アクティブ判定（`LrcParser` / `LyricsViewModel`）**:
  - タイムタグ `[m:ss]` / `[mm:ss.x〜xxx]`（1 行複数タグは展開）を解釈し、タイムスタンプ昇順（同一時刻は記載順維持）で整列する。
  - `[offset:±ms]` は正で表示を早め負で遅らせ、補正結果が負値なら `00:00.00` へクランプする。有効タイムタグ 0 件は非同期歌詞とする。
  - 再生位置 $t$ に対し $t_i \le t$ を満たす最大タイムスタンプ群（同一時刻複数行含む）をアクティブとし、先頭行より前および間奏空行（テキスト空）の区間ではアクティブ行を解除する。
- **DP 強制アライメント（`LyricsForcedAligner`）**:
  - Whisper が抽出した発話セグメント列（`AlignmentSegment`）と元テキスト行群に対し、文字列類似度（アンカー最小閾値 `0.25`）とスキップペナルティ（行 `-0.05` / セグメント `-0.02`）を用いた動的計画法で最適アンカー対応を求め、未対応行を前後アンカー間で線形補間することで単調非減少タイムスタンプを付与する。有効発話セグメントが 0 件の無音・インスト楽曲は `LyricsDocument.Empty` を返し空 `.lrc` を生成しない。
- **例外の日本語翻訳（`LrcGenerationErrorMessageResolver` / `LrcInfrastructureExceptionTranslator`）**:
  - ネイティブライブラリ欠損・モデル破損・ファイル障害・タイムアウト等を原因＋対処案付き日本語メッセージへ変換し、ユーザーキャンセルのみ `OperationCanceledException` として伝播する。

### 4.2 永続化・外部 I/F 契約

- **`.lrc` ファイル保存契約**:
  - 保存先: 対象音声ファイルと同階層・同ファイル名ベース（拡張子 `.lrc`）、文字コード **UTF-8（BOM なし）**、一時ファイル経由の原子的置換（`TextEncodingService.SaveLrcFileAsync`）。既存ファイルは `overwrite == true`（ユーザー明示承諾）なしに上書きしない。
  - メタデータヘッダ例（生成種別識別 `[re:]`）:
    ```lrc
    [ti:Sample Title]
    [ar:Sample Artist]
    [al:Sample Album]
    [re:Audio Effector (TextAlignment)]
    [00:12.34]最初の歌詞行
    [00:18.90]次の歌詞行
    ```
  - 生成種別メタデータ（`[re:]`）の引き継ぎ: 新規生成時は `[re:Audio Effector (TextAlignment)]` / `[re:Audio Effector (AudioTranscription)]` を出力し、新規プレビュー微調整・保存だけでなく、`LrcGeneratorViewModel.ApplyExistingLrcDocument()` および `RebuildDocumentFromPreviewLines()` で `Generator` / `OriginType` を引き継ぐことで、既存 `.lrc` を再オープンして手動編集・全体オフセット調整・再保存する経路でも元の `[re:]` メタデータ（外部ツール由来の任意値を含む）を保持する（`[re:]` 未設定の手動作成 `.lrc` には付与しない）。
- **ローカルモデル配置**: 標準モデル（`tiny`, `base`［既定］, `small`）はアプリ管理モデルディレクトリ配下へ保存し、手動指定カスタムモデル（`.bin`、0 バイト不可）と切替可能。著作権ガイドライン承諾状態および既定オフセット（`-10.0`〜`+10.0` 秒）は `settings.json`（`AppSettings.LrcGeneration`）へ永続化する。
