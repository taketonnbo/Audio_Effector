---
name: run-system-test
description: Windows-MCP を用いて Audio Effector の実画面システムテストを安全かつ再現可能に一貫実行するスキル。事前チェック・%APPDATA% 退避・隔離ビルド起動・対象ウィンドウ限定操作・原寸 PNG エビデンス保存・気づき/備考（observations/notes）構造化記録・終了時復元および異常中断リカバリ・report.md 自動生成・ユーザー確認付きバグ Issue 起票連携までを標準化する。
---

# Windows-MCP システムテスト実行スキル (run-system-test)

本スキルは、Windows 実環境上で `windows-mcp` と AI エージェントを用いて `Audio Effector` の実画面システムテストを **準備 → 退避・起動 → 安全操作・エビデンス保存 → 気づき/備考記録 → ログ回収・環境復元 → レポート自動生成 → トリアージ・起票連携** まで一貫実行するための標準手順を定義します。

本スキルを実行する際は、以下の正本ルールおよび関連ドキュメントを必ず遵守してください：
- **必須ルール**: [system_test_rules.md](../../rules/system_test_rules.md)（OS 操作安全制約・`%APPDATA%` 退避必須原則・エビデンス/備考規約）、[build_rules.md](../../rules/build_rules.md)（隔離ビルド・`.agent_build/` 非残留）、[issue_pr_rules.md](../../rules/issue_pr_rules.md) Section 4（バグ管理・備考トリアージ・回帰確認運用）
- **システムテスト仕様**: [tests/system/README.md](../../../tests/system/README.md)（`results.json` スキーマ・`observation_count` / `notes` 展開規約）、[scenario_index.md](../../../tests/system/scenario_index.md)、[scenario_template.md](../../../tests/system/templates/scenario_template.md)、[report_template.md](../../../tests/system/templates/report_template.md)
- **連携ツール**: [system_test_env.ps1](../../../tools/system_test_env.ps1)、[generate_system_test_report.py](../../../tools/generate_system_test_report.py)
- **連携スキル / テンプレート**: [generate-detailed-issue](../generate-detailed-issue/SKILL.md)、[distill-canon](../distill-canon/SKILL.md)、[bug_report.yml](../../../.github/ISSUE_TEMPLATE/bug_report.yml)

---

## 全体フロー

```mermaid
flowchart TD
    P0["Phase 0: 事前チェック・隔離ビルド・Setup 退避起動"] --> P1["Phase 1: 対象ウィンドウ限定操作・シナリオ実行・PNG 保存"]
    P1 --> P2["Phase 2: 気づき・備考 (observations / notes) 記録"]
    P2 --> P3["Phase 3: Teardown 復元・ログ回収・report.md 自動生成"]
    P1 -.->|異常中断・エラー時| REC["緊急リカバリ: Teardown / Restore で %APPDATA% 復元"]
    REC --> P3
    P3 --> P4["Phase 4: レポート提示・ユーザー確認・トリアージ / バグ起票連携"]
```

---

## 最重要ガードレール（絶対違反禁止）

1. **操作対象の厳格限定**:
   - `windows-mcp`（`Click` / `Type` / `Shortcut` / `Scroll` / `Move` 等）の操作対象は **`Audio Effector` のメインウィンドウ、ミニプレイヤー、およびその子ダイアログのみ** に限定する。
   - 他アプリケーション、タスクバー、OS システム設定、ブラウザ、エクスプローラー上のユーザー個人フォルダ等への操作は一切禁止する。
2. **`%APPDATA%` 退避なしの実画面テスト禁止（`CN-APP-INV-004`）**:
   - 必ず `tools/system_test_env.ps1 -Action Setup` で `%APPDATA%\AudioEffector` および Debug 時の `%APPDATA%\AudioEffector_Debug` を退避してから起動する。
   - 正常終了・途中エラー・異常中断を問わず、必ず `-Action Teardown`（ロック破損・異常中断時は `-Action Restore`）で 1 バイトの欠損・汚染もなく完全復元する。
3. **ローカル既存音声ファイルの非破壊（`CN-APP-INV-001`）**:
   - テスト対象ファイルは自動生成フィクスチャ（`.agent_logs/system_tests/fixtures/`）のみを使用し、ユーザーの既存音楽フォルダを一切参照・変更しない。
4. **確定済み原典の読み取り専用保護**:
   - `設計/原典/` 配下は参照のみとし、本スキル実行中に一切編集しない。
5. **実行ログの Git 非コミット**:
   - 実行結果・PNG・ログはすべて `.gitignore` 対象の `.agent_logs/system_tests/<RunId>/` 配下へ保存し、Git へコミットしない。

---

## ワークフロー手順

### Phase 0: 事前チェック・環境準備

1. **実行対象シナリオの確認**:
   - [scenario_index.md](../../../tests/system/scenario_index.md) および `tests/system/scenarios/<AREA>/` を確認し、今回実行するシナリオ ID 一覧・関連原典 ID（`CN-*`）を確定する（特定領域数に固定せず、存在する `<AREA>` を柔軟に扱う）。
2. **`windows-mcp` 接続とディスプレイ構成の確認**:
   - `windows-mcp` の `DisplayInventory` を実行し、接続確認および各ディスプレイの `index`、デバイス名、解像度、DPI スケールを取得する。
   - テスト対象ディスプレイの 0 始まりインデックス（例: `display=[0]`）を固定し、`results.json` の `environment.display` 用に `name` / `resolution` / `dpi_scale` を控える。
3. **既存退避ロック・起動中プロセスの確認**:
   ```powershell
   .\tools\system_test_env.ps1 -Action Status -Json
   ```
   - `locked: true` または `lock_corrupted: true` の場合、二重退避を避けるため **絶対に `Setup` を実行せず**、まず `-Action Restore -Json`（または必要に応じ `-Action Teardown -Json`）で前回状態を安全に復元・ロック解除する。
   - `running_process_pids` が空でない場合は、単一インスタンス Mutex 競合（`CN-APP-002`）防止のためユーザーへ確認または安全終了してから次へ進む。
4. **隔離ビルドの実行**（[build_rules.md](../../rules/build_rules.md) 準拠、通常 `dotnet build` 禁止）:
   ```powershell
   dotnet build AudioEffector.sln -p:UseArtifactsOutput=true -p:ArtifactsPath="$(Get-Location)\.agent_build"
   ```
5. **環境退避・フィクスチャ準備・隔離ビルド `AudioEffector.exe` 起動（2 ステップ）**:
   - `<RunId>` を `yyyyMMdd_HHmmss` 形式で決定し、`-SkipLaunch` を付けて `Setup` を実行して `%APPDATA%` 退避・クリーン設定配置・フィクスチャ準備のみを行う：
   ```powershell
   $runId = Get-Date -Format "yyyyMMdd_HHmmss"
   .\tools\system_test_env.ps1 -Action Setup -RunId $runId -BuildConfiguration Debug -GenerateFixtures -SkipLaunch -Json
   ```
   - 返却 JSON の `ok: true`、`run_dir`、`evidence_dir`、`test_log_dir`、`exe_path`（および `launched_pid: 0`）を確認する。
     - ※`-SkipLaunch` 指定時は exe 存在チェックがスキップされるため、手順 4 の隔離ビルドが完了し `exe_path` が実在することを前提とする。
   - 続いて、`windows-mcp` の `App` ツールで隔離ビルド済み `AudioEffector.exe` を起動する（`<exe_dir>` は `exe_path` の親ディレクトリ）：
   ```text
   App(mode="launch_executable", executable="<exe_path>", cwd="<exe_dir>")
   ```
   - **理由**: `run_command` 経由で `Setup` から起動すると、コマンド終了時のジョブオブジェクト終了に巻き込まれてアプリが自動終了するため、`App(mode="launch_executable")` を使用する。終了時の `-Action Teardown` はプロセス名 `AudioEffector` でも探索して安全終了するため、`launched_pid: 0` でも停止・ログ回収・復元は正常に完了する。

---

### Phase 1: 安全操作とシナリオ実行

各シナリオについて、以下の手順で安全かつ再現性高く実行する：

1. **画面状態の把握（`Snapshot` 優先）**:
   - 操作前に必ず `windows-mcp` の `Snapshot(display=[<index>], use_ui_tree=True, use_vision=True)` を呼び出し、現在のフォーカスウィンドウが **`Audio Effector`（またはその子ダイアログ）であること** と対象 UI 要素の座標・コントロール名を確認する。
   - フォーカスが他アプリへ移っている場合は、他アプリをクリックせず、`Audio Effector` ウィンドウのタイトルバーまたは安全領域のみを対象にする（見当たらない場合は `BLOCKED` として中断し Phase 3 へ移る）。
2. **操作実行と状態確認**:
   - シナリオ手順（[scenario_template.md](../../../tests/system/templates/scenario_template.md)）に従い、`Click` / `Type` / `Shortcut` / `Scroll` 等で 1 ステップずつ操作し、都度 `Snapshot` で期待する UI 変化・フリーズ有無・レイアウト崩れ有無を確認する。
   - 音源読み込みが必要なシナリオでは、必ず `.agent_logs/system_tests/fixtures/` 配下の固定フィクスチャのみを使用する。
   - **再生系シナリオ実行時の注意点（曲終了の回避）**: 最長フィクスチャ（`Album_Alpha/03_Long_Sine_660Hz_30s.wav`）は再生時間 **30 秒** のため、通常のターン往復時間内であれば曲終了を回避しやすい。ただしスペクトラム・ミニプレイヤー・EQ・歌詞追従など複数ターンにまたがる再生中状態の検証では、必要に応じて **リピート ON** を併用するか、**再生開始〜撮影〜停止を同一バッチで行う** こと。
   - **左サイドバー固定 ON の推奨（折りたたみ時 UIA 境界の注意点）**: 非固定（折りたたみ）状態の左サイドバーは UIA 境界が展開幅を返す場合があり、アイコン外側をクリックすると反応しないことがある。画面遷移を伴うシナリオでは原則 **左サイドバー固定 ON** の状態で操作し、非固定状態自体を検証する場合のみ画像でアイコン実座標または展開状態を確認してからクリックすること。
3. **原寸 PNG エビデンスの取得・保存**:
   - 各シナリオの撮影ポイントで `Screenshot(display=[<index>], use_annotation=False)` 等を用いてクリーンな画面を撮影し、`.agent_logs/system_tests/<RunId>/evidence/` 配下へ原寸 PNG として保存する。
   - ファイル名規則: `ST-<AREA>-NNN_<2桁連番>_<簡潔な説明>.png`（例: `ST-PL-001_01_created.png`）。
   - `results.json` には `<RunId>/` からの相対パス（`evidence/ST-PL-001_01_created.png`）を記録する。
   - **スクリーンショット目視確認時の高解像度推奨**: 小さな文字・アイコン・サイドバー固定トグル状態・バッジ等の誤認を防ぐため、保存した PNG を `read_file` で参照する際は `ImageOptions.MediaResolution` を **`"high"`**（高解像度）で確認することを推奨する。
4. **合否判定**:
   - `PASS`: 全手順が期待通りに完了し、フリーズ・レイアウト崩れ・想定外の異常ログがない。
   - `FAIL`: 機能不具合、クラッシュ、表示崩れ、想定外の NLog `ERROR` / XAML `BindingError` を確認（`failure_reason` に具体的原因を必ず記載）。
   - `BLOCKED`: MCP 接続断、オーディオデバイス不在、前提シナリオの致命的失敗等の環境要因で完遂不能（`failure_reason` に理由を記載）。
   - `SKIP`: 明示的にスキップ対象としたシナリオ。

---

### Phase 2: 気づき・備考（Observations / Notes）の構造化記録

合否が **`PASS` であっても**、操作中に観察した UI の違和感・ちらつき・仕様確認点・体感遅延・テスト基盤の改善点を見逃さず、`results.json`（[tests/system/README.md](../../../tests/system/README.md) Section 5 準拠）へ構造化記録する。

1. **記録先**:
   - シナリオ固有の気づき: `scenarios[].observations[]`（構造化配列）および簡易メモ `scenarios[].notes`（文字列または文字列配列）。
   - 実行全体・複数シナリオ横断の気づき: `run_observations[]`。
   - ※同一内容の二重計上を防ぐため、構造化詳細を `observations[]` へ記録した場合は `notes` を `null` とすることを推奨する。
2. **`observations[]` の属性定義**:

| フィールド | 必須 | 許容値 / 記載内容 |
| :--- | :---: | :--- |
| `category` | 必須 | `bug_candidate` / `ui_ux` / `spec_question` / `performance` / `test_infra` / `other` |
| `severity` | 必須 | `critical` / `high` / `medium` / `low` / `info` |
| `summary` | 必須 | 気づきの 1 行要約 |
| `detail` | 任意 | 補足詳細・再現メモ |
| `suggested_action` | 任意 | `file_bug` / `ux_improvement` / `spec_check` / `note_only` |
| `evidence_file` | 任意 | 関連エビデンスの相対パス（なければ `null`） |

3. **`notes` 展開規約**:
   - `scenarios[].notes` に非空テキストを残した場合、レポート集計ツール側で `category: "other"`, `severity: "info"`, `suggested_action: "note_only"` として自動的に横断一覧へ展開され、`observation_count` に計上される。

---

### Phase 3: 終了・ログ回収・`%APPDATA%` 復元・レポート自動生成（リカバリ含む）

> [!CAUTION]
> 正常終了・途中エラー・異常中断のいずれの場合でも、**必ず `Teardown`（失敗時は `Restore`）を実行して `%APPDATA%\AudioEffector` および `%APPDATA%\AudioEffector_Debug` を復元すること**。復元を完了せずにセッションを終了してはならない。

1. **通常終了（プロセス終了・ログ回収・`%APPDATA%` 復元・ロック解除）**:
   ```powershell
   .\tools\system_test_env.ps1 -Action Teardown -Json
   ```
   - 返却 JSON の以下を確認する：
     - `ok: true`、`lock_released: true`
     - `restored_targets` の全項目が `verified: true`（SHA256 完全一致）
     - `log_summary`（`nlog_error_count`, `nlog_warn_count`, `binding_error_count`, `errors_summary_file`）
2. **異常中断・ロック破損時の緊急リカバリ**:
   - `Teardown` が `LOCK_CORRUPTED` や予期せぬエラーで失敗した場合は、直ちに以下を実行してバックアップマニフェストから安全復旧する（必要に応じ `-BackupDir "<パス>"` を明示）：
   ```powershell
   .\tools\system_test_env.ps1 -Action Restore -Json
   ```
   - 復旧後、`-Action Status -Json` で `locked: false` であることを確認する。
3. **`results.json` の確定保存**:
   - `Teardown` の返却 `log_summary`（`nlog_error_count`, `nlog_warn_count`, `binding_error_count`, `errors_summary_file: "logs/errors_summary.txt"`）を反映し、`.agent_logs/system_tests/<RunId>/results.json` を UTF-8（BOM なし）で保存する。
   - `nlog_error_count > 0` または `binding_error_count > 0` の場合、該当シナリオの `error_count` と合否（想定外エラーなら `FAIL`）を整合させる。
4. **`report.md` の自動生成**:
   ```powershell
   python tools/generate_system_test_report.py --run-dir ".agent_logs/system_tests/$runId"
   ```
   - `.agent_logs/system_tests/<RunId>/report.md` が生成され、実行サマリ・領域別カバレッジ・シナリオ一覧・気づいた点/備考横断一覧・異常ログサマリ（`errors_summary.txt` 抜粋含む）が出力されていることを確認する。
5. **隔離ビルド成果物のクリーンアップ**:
   ```powershell
   if (Test-Path ".agent_build") { Remove-Item -Recurse -Force ".agent_build" }
   ```

---

### Phase 4: トリアージとバグ起票連携（ユーザー確認必須）

1. **レポート結果のユーザー報告**:
   - 生成された `.agent_logs/system_tests/<RunId>/report.md` のパスを提示し、以下を簡潔に報告する：
     - 合否サマリ（総数 / PASS / FAIL / BLOCKED / SKIP / 通過率 / 気づき件数）
     - `FAIL` / `BLOCKED` の詳細および異常ログ件数（`NLog ERROR` / `WARN` / `BindingError`）
     - セクション 4「気づいた点・備考」の一覧と、`.agents/rules/issue_pr_rules.md` Section 4.2 に基づく 4 分類トリアージ案
     - `%APPDATA%` 復元（SHA256 検証済み）および `.agent_build/` クリーンアップ完了の確認結果
2. **ユーザー確認のうえでの起票連携（無差別自動起票禁止）**:
   - `FAIL` 項目および備考項目は **独断で一括起票せず**、必ずユーザーに起票対象・分類・優先度を確認する。
   - ユーザー承認後、[issue_pr_rules.md](../../rules/issue_pr_rules.md) Section 4 に従って以下を実施する：
     - **`file_bug`（バグ Issue 化）**: [generate-detailed-issue](../generate-detailed-issue/SKILL.md) および [bug_report.yml](../../../.github/ISSUE_TEMPLATE/bug_report.yml) 準拠（5 セクション構成、関連シナリオ ID・関連原典 ID・4 段階重要度・発生頻度・再現手順・実行環境・エビデンス PNG/ログ抜粋、`bug` + `area:*` + `phase:*` ラベル、`gh` CLI は UTF-8 一時ファイル + `--body-file`）で起票し、システムテストサイクルの親 Epic がある場合は **GitHub Sub-issues で親 Epic へ紐づけ** する。
     - **`ux_improvement`（機能改善 Issue 化）**: `enhancement` + `area:*` + `phase:*` ラベルで改善 Issue を起票する。
     - **`spec_check`（原典 RFC / 仕様確認）**: 確定済み原典は人間のみ編集可のため、必要に応じ [distill-canon](../distill-canon/SKILL.md) によるドラフト／RFC 提案または `[検討・仕様策定]` Issue を作成する。
     - **`note_only`（記録のみクローズ）**: GitHub Issue は起票せず、当該実行の `report.md` 記録をもって完了とする。
3. **修正後の回帰確認**:
   - 起票したバグ Issue の修正 PR マージ後は、[issue_pr_rules.md](../../rules/issue_pr_rules.md) Section 4.3 に従い、本スキルで該当シナリオを再実行して `PASS`（異常ログ 0 件）を確認したうえで回帰確認完了とする。
