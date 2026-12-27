# Audio Effector システムテスト基盤 (`tests/system/`)

本ディレクトリは、**Windows-MCP** と AI エージェント（Gemini Neon 等）を用いて Windows 実環境上で `Audio Effector` の実画面操作・エンドツーエンド（E2E）検証を行うための **システムテスト運用規約・シナリオ管理構造・テンプレート・レポート仕様** を定義します。

> [!NOTE]
> 各機能領域の個別テストシナリオ本体は、本基盤整備後に必要に応じて段階的に追加します。

---

## 1. テスト階層の棲み分け

| テスト階層 | 配置場所 | 実行手段 | 主な検証対象 |
| :--- | :--- | :--- | :--- |
| **単体テスト** | `AudioEffector.*.Tests/` | `dotnet test`（xUnit + Moq） | ドメインロジック、ユースケース、ViewModel、リポジトリ単体の振る舞い |
| **結合テスト** | 各 `*.Tests` プロジェクト（`[Trait("Category", "Integration")]`） | `dotnet test --filter "Category=Integration"` | 実ファイル I/O・永続化・実 UI 層（WPF 描画/STA）・IPC/MCP・ネイティブ DLL/デバイス境界の結合動作 |
| **システムテスト** | **`tests/system/`** | Windows-MCP × AI エージェント | 実ビルドした `AudioEffector.exe` の実画面レンダリング、UI 操作フロー、DPI 表示、ログ異常検知、原典要件の E2E 適合性 |

---

## 2. OS 操作安全ガードレール（必須厳守）

実 Windows 環境を操作するシステムテストでは、以下の安全制約を無条件で遵守します（詳細正本: [system_test_rules.md](../../.agents/rules/system_test_rules.md)）。

1. **操作対象の厳格限定**:
   - Windows-MCP によるクリック・入力・ショートカット送信の対象は **`Audio Effector` のメインウィンドウ、ミニプレイヤー、およびその子ダイアログに厳格限定** する。
   - 他アプリケーション、タスクバー、OS システム設定、ブラウザ、エクスプローラー上のユーザー個人フォルダ等への操作は一切禁止する。
2. **ユーザー環境データ（`%APPDATA%\AudioEffector`）の退避・復元必須**:
   - テスト実行前に必ず `tools/system_test_env.ps1 -Action Setup`（AI エージェント実行時は `-SkipLaunch` で退避・フィクスチャ準備のみ行い、`windows-mcp` の `App(mode="launch_executable")` で起動）で `%APPDATA%\AudioEffector` を退避し、クリーンなテスト環境で起動する。
   - 正常終了・異常中断を問わず、終了時は必ず `-Action Teardown`（または異常復旧用 `-Action Restore`）を実行してユーザーデータを 1 バイトの欠損・汚染もなく復元する（`CN-APP-INV-004`）。
3. **ローカル音声ファイルの非破壊**:
   - ユーザーの既存音楽フォルダをテスト対象とせず、テスト専用に自動生成した固定フィクスチャ（`.agent_logs/system_tests/fixtures/`）のみを使用する（`CN-APP-INV-001`）。
   - 最長フィクスチャ（`Album_Alpha/03_Long_Sine_660Hz_30s.wav`）は 30 秒のため、通常の GUI 操作でも再生中状態（スペクトラム・ミニプレイヤー・EQ・歌詞追従等）を安定して検証できる。長時間の連続確認が必要な場合のみリピート ON や同一バッチ実行を併用する（詳細手順: [run-system-test](../../.agents/skills/run-system-test/SKILL.md)）。
4. **UI 操作・エビデンス確認の推奨**:
   - 非固定（折りたたみ）状態の左サイドバーは UIA 境界が展開幅を返す場合があるため、画面遷移操作時は原則 **左サイドバー固定 ON** を推奨する。
   - エビデンス PNG の文字・アイコン誤認を防ぐため、目視確認時は **高解像度（`high`）** 参照を推奨する。

---

## 3. 柔軟なシナリオ管理構造（領域数非固定）

原典（[設計/原典/index.md](../../設計/原典/index.md)）の領域構成は今後の機能追加・統廃合で変化し得るため、**特定の領域数（例: 11 機能領域固定）をハードコードせず**、任意の原典領域コード `<AREA>` に合わせて柔軟に拡張・縮小できる構造とします。

### 3.1 ディレクトリ構成

```text
tests/system/
├── README.md                          # 本ドキュメント（運用規約・レポート/スキーマ仕様）
├── scenario_index.md                  # シナリオ一覧インデックス（領域増減に追従）
├── templates/
│   ├── scenario_template.md           # 1 シナリオの標準テンプレート
│   └── report_template.md             # report.md 出力テンプレート仕様
└── scenarios/                         # 個別シナリオ格納先（必要な領域のみ段階追加・統廃合可）
    └── <AREA>/                        # 例: PLY/, PL/, EQ/, APP/ など原典領域コード単位
        └── ST-<AREA>-NNN_<簡潔な説明>.md
```

### 3.2 命名規則・増減ルール

- **シナリオ ID**: `ST-<AREA>-NNN`（3 桁ゼロ埋め連番、例: `ST-PLY-001`, `ST-PL-001`, `ST-APP-001`）。
  - `<AREA>` は [設計/原典/index.md](../../設計/原典/index.md) の領域コード（`APP`, `DOM`, `PLY`, `PQ`, `LIB`, `PL`, `EQ`, `DEV`, `LYR`, `TAG`, `STAT`, `SET`, `MCP` 等）または将来追加される新領域コードを使用する。
  - 欠番は再利用せず、廃止されたシナリオは `scenario_index.md` 上でステータスを `Deprecated` として履歴を残すか削除する。
- **段階的追加・縮小**:
  - `scenarios/` 配下に全領域ディレクトリを空のまま事前作成する必要はない。対象領域のシナリオを追加するタイミングで `<AREA>/` を作成し、`scenario_index.md` へ登録する。
  - 領域の統合・廃止時も、該当ディレクトリと `scenario_index.md` のみを更新すればレポート集計ツール（`tools/generate_system_test_report.py`）側へコード変更は不要とする。

---

## 4. 結果・エビデンスの 2 層管理方針

システムテストの実行証跡と不具合管理は、**ローカル実行ログ層** と **GitHub Issue / Epic 層** の 2 層で管理します。

1. **ローカル実行ログ層（Git 管理対象外: `.agent_logs/system_tests/<RunId>/`）**:
   - `<RunId>` 形式: `YYYYMMDD_HHmmss`（例: `20261216_130000`）。
   - ディレクトリ構成:
     ```text
     .agent_logs/system_tests/
     ├── fixtures/                      # 自動生成されたテスト用固定音源・LRC
     └── <RunId>/
         ├── results.json               # 構造化テスト結果（合否・原典 ID・エビデンス・備考配列）
         ├── report.md                  # 自動生成された人間向けサマリレポート
         ├── evidence/                  # 原寸 PNG スクリーンショット（例: ST-PL-001_01_after_create.png）
         └── logs/
             ├── nlog_*.log             # テスト実行中に回収した NLog ログ
             └── errors_summary.txt     # ERROR / WARN / BindingError 抽出サマリ
     ```
   - `.agent_logs/` は `.gitignore` 登録済みであり、画像・ログファイルを Git リポジトリへコミットしてはならない。
2. **GitHub Issue / Epic 層（永続トラッキング）**:
   - 検出された `FAIL` およびバグ相当の備考項目は、[issue_pr_rules.md](../../.agents/rules/issue_pr_rules.md)（および `generate-detailed-issue` スキル／後続 Issue #1079 で整備予定のバグ報告 Issue テンプレート）に従い、システムテストサイクルの親 Epic 配下へバグ Issue として起票・紐づけして追跡する。

---

## 5. `results.json` スキーマ仕様

`results.json` は UTF-8（BOM なし）の JSON ファイルとし、合否だけでなく **実行中に気づいた点・備考（`observations` / `notes`）** を構造化して記録します。

```json
{
  "schema_version": "1.0",
  "run_id": "20261216_130000",
  "executed_at": "2026-12-16T13:00:00+09:00",
  "environment": {
    "branch": "develop",
    "commit_sha": "1e80c37a",
    "build_configuration": "Debug",
    "os_version": "Windows 11",
    "display": {
      "name": "\\\\.\\DISPLAY1",
      "resolution": "1920x1080",
      "dpi_scale": 1.0
    },
    "audio_device": "Speakers (Realtek Audio)"
  },
  "summary": {
    "total": 2,
    "pass": 1,
    "fail": 1,
    "blocked": 0,
    "skip": 0,
    "pass_rate": 50.0,
    "observation_count": 3
  },
  "scenarios": [
    {
      "scenario_id": "ST-PL-001",
      "area": "PL",
      "title": "プレイリスト新規作成と楽曲追加",
      "status": "PASS",
      "canon_ids": ["CN-PL-001", "CN-APP-INV-003"],
      "duration_sec": 12.4,
      "error_count": 0,
      "evidence_files": [
        "evidence/ST-PL-001_01_created.png"
      ],
      "failure_reason": null,
      "notes": null,
      "observations": [
        {
          "category": "ui_ux",
          "severity": "low",
          "summary": "プレイリスト新規作成直後にリストが一瞬点滅する",
          "detail": "機能上は PASS だが、VirtualizingStackPanel の再計測に伴う軽微なちらつきを確認。",
          "suggested_action": "ux_improvement",
          "evidence_file": "evidence/ST-PL-001_01_created.png"
        }
      ]
    },
    {
      "scenario_id": "ST-PLY-001",
      "area": "PLY",
      "title": "楽曲再生と一時停止の基本フロー",
      "status": "FAIL",
      "canon_ids": ["CN-PLY-001"],
      "duration_sec": 8.1,
      "error_count": 1,
      "evidence_files": [
        "evidence/ST-PLY-001_01_playback_error.png"
      ],
      "failure_reason": "再生開始直後に NLog ERROR が 1 件発生した",
      "notes": "再試行時は正常再生できたため初回デバイス初期化タイミングの競合を疑う",
      "observations": []
    }
  ],
  "run_observations": [
    {
      "category": "spec_question",
      "severity": "medium",
      "summary": "ミニプレイヤー切替時のウィンドウ位置記憶仕様を確認したい",
      "detail": "複数ディスプレイ環境での復元位置について原典記載を確認予定。",
      "suggested_action": "spec_check",
      "evidence_file": null
    }
  ],
  "log_summary": {
    "errors_summary_file": "logs/errors_summary.txt",
    "nlog_error_count": 0,
    "nlog_warn_count": 1,
    "binding_error_count": 0
  }
}
```

### 5.1 フィールド定義

| フィールド | 必須 | 型 | 説明 |
| :--- | :---: | :--- | :--- |
| `schema_version` | 必須 | `string` | スキーマバージョン（現行 `"1.0"`） |
| `run_id` | 必須 | `string` | 実行 ID（`YYYYMMDD_HHmmss`） |
| `executed_at` | 必須 | `string` | ISO 8601 形式の実行日時（タイムゾーン付き） |
| `environment` | 必須 | `object` | `branch`, `commit_sha`, `build_configuration`, `os_version`, `display`（`name`, `resolution`, `dpi_scale`）, `audio_device` |
| `summary` | 任意 | `object` | 全体集計（省略時は集計ツール側で `scenarios` と `run_observations` から自動再計算する） |
| `scenarios` | 必須 | `array` | シナリオ実行結果の配列 |
| `scenarios[].scenario_id` | 必須 | `string` | シナリオ ID（`ST-<AREA>-NNN`） |
| `scenarios[].area` | 任意 | `string` | 領域コード `<AREA>`（省略時は `scenario_id` から抽出） |
| `scenarios[].title` | 必須 | `string` | シナリオ名 |
| `scenarios[].status` | 必須 | `string` | `PASS` / `FAIL` / `BLOCKED` / `SKIP` のいずれか |
| `scenarios[].canon_ids` | 必須 | `string[]` | 検証対象の原典 ID 配列（例: `["CN-PL-001"]`） |
| `scenarios[].duration_sec` | 必須 | `number` | 所要時間（秒） |
| `scenarios[].error_count` | 必須 | `integer` | 当該シナリオ中に観測された異常ログ件数（NLog `ERROR` + `BindingError`） |
| `scenarios[].evidence_files` | 必須 | `string[]` | `<RunId>/` からの相対パス配列（原寸 PNG 等） |
| `scenarios[].failure_reason` | 任意 | `string\|null` | `FAIL` / `BLOCKED` 時の理由 |
| `scenarios[].notes` | 任意 | `string\|string[]\|null` | 簡易メモ・自由記述備考（文字列・文字列配列の双方を受理。空文字・空白のみ・`null` は除外） |
| `scenarios[].observations` | 任意 | `object[]` | 構造化された「気づいた点・備考」配列（`PASS` シナリオでも記録可） |
| `run_observations` | 任意 | `object[]` | 個別シナリオに紐づかない実行全体の気づき・備考配列 |
| `log_summary` | 任意 | `object` | `errors_summary_file`, `nlog_error_count`, `nlog_warn_count`, `binding_error_count` |

#### `observation_count` および `notes` 展開の集計規約

後続のレポート自動集計ツール（`tools/generate_system_test_report.py`）での解釈揺れを防ぐため、以下を正本仕様とします：

- **集計対象（`summary.observation_count`）**: 以下の 3 要素の合計件数とする。
  1. 全シナリオの `scenarios[].observations[]` の要素数
  2. 全シナリオの `scenarios[].notes` に記載された非空メモ件数（文字列は 1 件、文字列配列は非空要素数）
  3. `run_observations[]` の要素数
- **`notes` の `report.md` セクション 4 への展開ルール**:
  - `scenarios[].notes` に非空テキストが存在する場合、`observations` が空であっても（または併用されていても）1 メモにつき 1 行として `report.md` セクション 4「気づいた点・備考横断集計一覧」へ展開する。
  - その際の既定属性は `category: "other"`, `severity: "info"`, `suggested_action: "note_only"`, `summary: <notes本文>`, `detail: "-"` とする（同一内容の二重計上を避けるため、構造化詳細を `observations` へ記録した場合は `notes` を `null` とすることを推奨）。

### 5.2 `observations[]` 要素定義

| フィールド | 必須 | 許容値 / 説明 |
| :--- | :---: | :--- |
| `category` | 必須 | `bug_candidate`（バグ候補） / `ui_ux`（UI・UX 違和感） / `spec_question`（仕様確認） / `performance`（性能・描画） / `test_infra`（テスト基盤・手順） / `other` |
| `severity` | 必須 | `critical` / `high` / `medium` / `low` / `info` |
| `summary` | 必須 | 気づきの 1 行要約 |
| `detail` | 任意 | 補足詳細・再現メモ |
| `suggested_action` | 任意 | `file_bug`（バグ Issue 化） / `ux_improvement`（改善 Issue 化） / `spec_check`（原典 RFC・仕様確認） / `note_only`（記録のみ） |
| `evidence_file` | 任意 | 関連エビデンスの相対パス（なければ `null`） |

---

## 6. `report.md` 出力仕様

`report.md` は `results.json` から自動生成される人間向けレポートです。テンプレート構造は [templates/report_template.md](templates/report_template.md) を正本とし、最低限以下のセクションを含みます：

1. **実行サマリ**: 実行日時、ブランチ、コミット SHA、対象ディスプレイ / DPI、`PASS` / `FAIL` / `BLOCKED` / `SKIP` 件数および通過率、気づき・備考総件数。
2. **領域別・原典 ID カバレッジ**: 実行された `<AREA>` ごとの集計および検証済み原典 ID 一覧（領域数は `results.json` 内のデータから動的に集計）。
3. **シナリオ別結果一覧表**: シナリオ ID、領域、タイトル、関連原典 ID、合否、所要時間、異常ログ件数、エビデンス PNG リンク、備考抜粋。
4. **気づいた点・備考（Observations / Notes）横断集計一覧**: `PASS` したシナリオを含む全シナリオの `observations` / `notes` および `run_observations` を 1 か所へ集約した表（種別・重要度・発生元シナリオ・要約・推奨アクション・エビデンス）。
5. **異常ログサマリ**: `logs/errors_summary.txt` へのリンクおよび `NLog ERROR` / `NLog WARN` / `BindingError` 件数・抜粋。
