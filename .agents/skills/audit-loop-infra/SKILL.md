---
name: audit-loop-infra
description: ループ基盤（AGENTS.md・.agents/rules/・.agents/skills/・tools/・設計/spec_map.json）および GitHub Epic #371 の定期棚卸しを実施し、陳腐化・旧表記・自動検知化済みによる不要ルール・重複記載・肥大化・未整理バックログを体系的に監査してトリアージレポートとスリム化提案を出力する専用スキル。ユーザーからの棚卸し依頼や #371 Round の節目で使用する。
---

# ループ基盤・ルール・スキル定期棚卸しスキル (audit-loop-infra)

このスキルは、Audio Effector リポジトリの自律開発ループ基盤（`AGENTS.md`・`.agents/rules/`・`.agents/skills/`・`tools/`・`設計/spec_map.json`）および改善バックログ（GitHub Epic `#371`）を横断的に監査し、陳腐化・冗長化・重複・肥大化・未トリアージ候補を可視化してスリム化・整理案を提示するための標準手順を定義します。

本リポジトリでは、毎ループでの全量スキャンによるコンテキスト消費過多を避けるため、**毎ループでは「触った範囲の気づきメモのみ」とし、定期的（ユーザー指示または `#371` Round の節目）に本スキルで横断棚卸しを行うハイブリッド運用**を採用します（[loop_engineering_rules.md](../../rules/loop_engineering_rules.md) Section 6 準拠）。

---

## 安全ガード（厳守事項）

1. **既定は読み取り専用の監査・レポート出力（無断改変の禁止）**:
   - 本スキルは既定で **読み取り専用の監査・トリアージレポート作成** のみを行います。
   - ユーザーの明示的な承認なしに、`AGENTS.md`・`.agents/`・`tools/`・`設計/spec_map.json` のファイル編集・削除、および GitHub Epic `#371` 本文の書き換え・Issue 起票／クローズを **直接実行してはなりません**。
   - ユーザーへレポートを提示し、対応方針（改修用 Issue / Epic 起票、指定範囲の直接整理、`#371` 本文整理、見送り）の承認を得た場合のみ、Step 4 の実行フローへ進みます。
2. **作業ツリーのクリーン維持**:
   - 監査コマンド実行時に一時ファイルをリポジトリ内へ残さないこと（分析ログを保存する必要がある場合は `.gitignore` 登録済みの `.agent_logs/` 配下のみを使用）。
3. **Windows PowerShell 5.1 互換の徹底**:
   - コマンド例および実行コマンドでは `&&` 演算子を使用せず、`; if ($?) { ... }` または `$LASTEXITCODE` チェックを使用します。
   - GitHub API / `gh` CLI で日本語を扱う際は、文字化け防止のため UTF-8 エンコーディング（`chcp 65001`・UTF-8 JSON 標準入力・UTF-8 一時ファイル）を使用します。

---

## 棚卸し対象スコープ

以下の 5 領域を標準の監査対象とします（ユーザーから特定領域のみ指定された場合は対象を絞り込んで構いません）。

| スコープ | 対象パス / リソース | 主な確認内容 |
| :--- | :--- | :--- |
| **ルール・入口文書** | `AGENTS.md`, `.agents/rules/*.md`（`cldd_rules.md` 含む） | 旧表記、自動検知化済み手動ルール、重複記載（`AGENTS.md` への詳細転記含む）、外部ドキュメント参照再混入、肥大化 |
| **スキル定義** | `.agents/skills/*/SKILL.md`（`distill-canon`・`collate-specs` 含む） | 構成・引数・全 10 ゲート数の整合、重複手順、外部ドキュメント参照再混入、相対リンク切れ、トークン効率 |
| **検証・運用ツール** | `tools/*.ps1`, `tools/*.py`（`check_canon_guard.py` 含む）, `tools/tests/test_*.py` | 実引数・実ゲート数（全 10 ゲート）との一致、未使用スクリプト／テストの棚卸し |
| **仕様書マップ** | `設計/spec_map.json` | 仕様書パス実在性、リンク切れ、ルール・スキル記載との整合 |
| **改善バックログ** | GitHub Epic `#371`（本文・コメント・関連 Issue） | 分散した要確認候補の集約、対応済み／重複／見送り候補の仕分け |

---

## ワークフロー手順

### Step 1: 対象一覧と基礎メトリクスの収集（読み取り専用）

まず対象ファイルの規模（行数・文字数）とツール一覧、`#371` の最新状態を一括で取得します。

```powershell
# 1. ルール・スキル・ツールの行数／文字数一覧（肥大化チェックの基礎データ）
$targets = @()
if (Test-Path -LiteralPath "AGENTS.md") { $targets += Get-Item -LiteralPath "AGENTS.md" }
$targets += Get-ChildItem -Path ".agents\rules\*.md" -File
$targets += Get-ChildItem -Path ".agents\skills\*\SKILL.md" -File
$targets += Get-ChildItem -Path "tools\*.ps1", "tools\*.py" -File
$targets | ForEach-Object {
    $lines = (Get-Content -Path $_.FullName -Encoding UTF8).Count
    [PSCustomObject]@{
        Path  = $_.FullName.Replace((Get-Location).Path + "\", "").Replace("\", "/")
        Lines = $lines
        Bytes = $_.Length
    }
} | Sort-Object -Property Lines -Descending | Format-Table -AutoSize

# 2. spec_map.json 実在チェックおよび Markdown 相対リンク切れ検証（AGENTS.md 含む）
python tools/check_spec_sync.py --validate --link-dirs 設計 .agents AGENTS.md
if ($LASTEXITCODE -ne 0) { Write-Warning "check_spec_sync.py --validate で不整合が検出されました" }

# 3. #371 本文・コメントおよび関連 Issue 一覧の取得（UTF-8 出力）
New-Item -ItemType Directory -Force -Path ".agent_logs" | Out-Null
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$OutputEncoding = [System.Text.Encoding]::UTF8
gh issue view 371 --json number,title,state,body,comments | Out-File -FilePath ".agent_logs/audit_371.json" -Encoding utf8
if ($LASTEXITCODE -eq 0) {
    gh issue list --state all --limit 200 --json number,title,state,labels | Out-File -FilePath ".agent_logs/audit_issues.json" -Encoding utf8
}
```

> **補足**: 他のオープン Issue の完了漏れ・Epic 進捗不整合も併せて確認したい場合は、[close-completed-issues](../close-completed-issues/SKILL.md) の読み取り専用スクリプト（`python .agents/skills/close-completed-issues/scripts/audit_open_issues.py`）を参照できます。

---

### Step 2: 5 つの監査観点による体系的チェック

Step 1 の収集結果をもとに、以下の観点 A〜E を順に監査します。

#### 観点 A: 陳腐化・旧表記・矛盾

現行の `tools/` 実装・ディレクトリ構成と食い違うドキュメント記述を検出します。

1. **ゲート数・旧表記の検出**:
   - `tools/verify_loop.ps1` の現行ゲート構成（**全 10 ゲート**: 1. 隔離ビルド / 2. 単体テスト / 3. 仕様書同期・リンク切れ / 4. XAML 等価性 / 5. Python ツール単体テスト / 6. サードパーティライセンス記載同期 / 7. コミットメッセージ規約 / 8. DDD・アーキテクチャ境界 / 9. ユースケース⇔アプリケーション層対応 / **10. 原典保護・整合検証 `tools/check_canon_guard.py`**）と文書内の表記（「全 7〜9 ゲート」等の旧表記）を照合する。
   ```powershell
   Select-String -Path "AGENTS.md", ".agents\rules\*.md", ".agents\skills\*\SKILL.md" -Pattern "全\s*[1-9]\s*ゲート|[6-9]\s*ゲート"
   ```
2. **存在しないファイルパス・廃止コマンド・引数不一致の検出**:
   - ルール・スキル内で言及されている `tools/*.ps1`・`tools/*.py`・`.agents/rules/*.md`・`.agents/skills/*/SKILL.md` がすべて実在するか確認する。
   - `tools/verify_loop.ps1`・`tools/sync_branch.ps1`・`tools/worktree_manager.ps1` の `param(...)` 定義、および `tools/*.py` の `argparse` 引数定義と、スキル内のコマンド例に不一致（廃止オプション・未定義フラグ）がないか確認する。
   ```powershell
   # AGENTS.md / .agents/ 内で参照される tools/ 配下ファイル名を抽出して実在確認
   $refs = Select-String -Path "AGENTS.md", ".agents\rules\*.md", ".agents\skills\*\SKILL.md" -Pattern "tools/[A-Za-z0-9_./-]+\.(ps1|py)" -AllMatches |
       ForEach-Object { $_.Matches.Value } | Sort-Object -Unique
   $refs | ForEach-Object {
       [PSCustomObject]@{ Ref = $_; Exists = (Test-Path $_) }
   } | Format-Table -AutoSize
   ```
3. **相対リンク切れ・`設計/spec_map.json` 整合性**:
   - Step 1 の `python tools/check_spec_sync.py --validate --link-dirs 設計 .agents AGENTS.md`（および `AGENTS.md`・`.agents/` 限定確認の `python tools/check_spec_sync.py --check-links --link-dirs .agents AGENTS.md`）の結果を確認し、リンク切れ・欠落パスをすべて記録する。
4. **PowerShell 5.1 非互換構文の混入チェック**:
   - ルール・スキル内の PowerShell コードブロックに `&&` 演算子が混入していないか確認する。
   ```powershell
   Select-String -Path "AGENTS.md", ".agents\rules\*.md", ".agents\skills\*\SKILL.md" -Pattern "&&"
   ```
5. **外部ドキュメント参照の再混入チェック（リポジトリ内自己完結の検証）**:
   - `AGENTS.md`・`.agents/rules/`・`.agents/skills/` は外部リポジトリ・外部 URL に依存せずリポジトリ内で自己完結する原則のため、外部ドキュメント URL（`https://github.com/` 等）や廃止済み外部ページ名（`仕様書同期・メンテナンスルール` 等）への参照が再混入していないか確認する。
   ```powershell
   Select-String -Path "AGENTS.md", ".agents\rules\*.md", ".agents\skills\*\SKILL.md" -Pattern "https://github\.com/|仕様書同期・メンテナンスルール|PRレビュー・セルフレビューチェックリスト"
   ```
6. **CLDD 基盤整合チェック（`.agents/rules/cldd_rules.md`・`distill-canon`・`collate-specs`・Gate 10）**:
   - `python tools/check_canon_guard.py --validate` がエラー 0 件で通過すること、および仕様書作成スキル（`create-functional-spec`・`create-ui-spec`・`create-detailed-design`）・`ui_spec_rules.md`・`sync-specs`・`review-pr`・`run-dev-loop` が [cldd_rules.md](../../rules/cldd_rules.md) の最新方針（クラス図禁止・HTML スウォッチ禁止・原典保護・フォルダ階層）と矛盾していないか確認する。

#### 観点 B: 自動検知化済みによる不要ルール（スリム化候補）

既に自動検証ゲートや静的解析で機械検知されているにもかかわらず、長文の手動チェック規約として残っている記述を抽出します。

1. **現在の自動検知カバレッジとの照合**:
   - `tools/verify_loop.ps1` 全 10 ゲート:
     - Gate 1: 隔離ビルド・警告 0（StyleCop / .NET Analyzers を含む）
     - Gate 2: 全単体テスト合格
     - Gate 3: `tools/check_spec_sync.py --strict` / `--validate`（仕様書更新漏れ・`spec_map.json` 実在・Markdown 相対リンク切れ）
     - Gate 4: `tools/check_equivalence.py`（XAML バインディング・インデクサ等価性）
     - Gate 5: `tools/tests/test_*.py`（PS 5.1 UTF-8 BOM・CRLF・構文チェック `test_powershell_encoding.py`、ツール挙動テスト群）
     - Gate 6: `tools/check_license_sync.py --strict`（`THIRD-PARTY-NOTICES.md` 更新要否・`PublishSingleFile` LGPL リスク・`bin/` DLL 誤追跡）
     - Gate 7: `tools/check_commit_messages.py`（Semantic Commit Message 規約）
     - Gate 8: `tools/check_ddd_architecture.py --base`（Domain 層 UI/シリアライズ/外部層依存・ViewModel からの Infrastructure / `I*Repository` 直接依存）
     - Gate 9: `tools/check_usecase_app_mapping.py --base`（`設計/基本設計/ユースケース/*.md` の `ServiceName.MethodName` 実在性および `ApplicationService` 公開メソッドの網羅検証）
     - Gate 10: `tools/check_canon_guard.py --base ... --validate`（確定済み原典 `設計/原典/` の無断改変検知・3 桁要件 ID 書式/重複・逆向きリンク禁止・階層規約検証）
2. **スリム化候補の判定基準**:
   - 機械検証ツールで 100% 検知可能な手順・チェック項目が、複数段落の手動確認手順として重複記述されている → **「ツール実行 1 行＋判断基準のみ」へ圧縮**する候補として記録。
   - 静的解析アナライザが即座にビルドエラー／警告として報告する個別コーディング細則や警告コード羅列 → **削除または 1 行参照化**の候補として記録。
   - ※機械検知できない**設計意図・例外判断基準・安全ガード**（例: Verifier 改ざん禁止、ユーザー承認必須条件）は削除対象外とし、リスク評価（低／中／高）を明記する。

#### 観点 C: 重複記載・Single Source of Truth 違反

複数ファイル間で同一のルール・手順・テンプレートがコピー＆ペーストされている箇所を検出し、正本集約案を作成します。

1. **頻出重複パターンの重点確認**:
   - `loop_engineering_rules.md` と `run-dev-loop/SKILL.md`・`run-epic-loop/SKILL.md` 間での停止条件・ワークツリー規約・マージキュー・改善ループ手順の重複。
   - `git_operation_rules.md` / `branch_operation_rules.md` / `issue_pr_rules.md` と `create-pr-from-issue/SKILL.md`・`review-pr/SKILL.md`・`address-pr-review/SKILL.md` 間でのコミット規約・PR テンプレート・Base ブランチ規約の重複。
   - PowerShell UTF-8 文字化け防止スニペットや `verify_loop.ps1` 実行例の過剰な反復記載。
2. **正本化方針**:
   - 原則として **「規約・基準の正本は `.agents/rules/*.md`、実行手順の正本は `.agents/skills/*/SKILL.md`」** とする。
   - 非正本側では全文コピーを削り、「概要 1〜2 行＋正本への相対リンク参照」へ置き換える案を提示する。

#### 観点 D: 肥大化・トークン効率

毎ターン読み込まれるルールや頻繁に参照されるスキルの肥大化を棚卸しし、コンテキスト効率を改善する提案を作成します。

1. **サイズ基準の目安**:
   - `AGENTS.md`: **150 行超または 5 KB 超**（薄いインデックス原則からの逸脱・詳細ルール重複転記の有無を確認）。
   - `.agents/rules/*.md`: **200 行超**（特に全会話で常時参照されやすいファイル）を要精査対象とする。
   - `.agents/skills/*/SKILL.md`: **300 行超** を要精査対象とする。
2. **削減観点**:
   - 特定の 1 画面・1 Issue のみに当てはまる局所的知見（実コードやテストへ委譲すべき内容）。
   - 過去の改修経緯や廃止済み挙動の履歴的記述（Git 履歴・クローズ済み Issue へ委譲すべき内容）。
   - 冗長な出力サンプルや自明な手順の重複説明。
   - 巨大なスクリプト例を `scripts/` 補助スクリプトまたは簡潔なコマンド 1 行へ分離可能か検討する。

#### 観点 E: `#371` バックログ衛生管理

親 Epic `#371` に蓄積された改善候補を棚卸しし、ユーザーが短時間で取捨選択できる状態へ整理する案を作成します。

1. **分散候補の全量集約**:
   - Step 1 で取得した `.agent_logs/audit_371.json` から、以下の 3 箇所に分散している「要確認候補」・未整理メモをすべて抽出する：
     - `#371` 本文の「要確認候補（トリアージ待ち）」セクション
     - チェックリスト末尾・テーブル外に追記された項目
     - `#371` のコメント欄に投稿された振り返り候補
2. **突合と仕分け**:
   - 抽出した全候補を `.agent_logs/audit_issues.json`（全オープン／クローズ済み Issue）および現行 `.agents/`・`tools/` と照合し、以下に分類する：
     - **対応済み**: 既に別 Issue / PR で反映済み、または現行ツール・ルールで実現済み
     - **重複**: 既存オープン Issue や他の要確認候補と内容が重複（統合先 Issue 番号を明記）
     - **見送り候補**: 足切り基準（[loop_engineering_rules.md](../../rules/loop_engineering_rules.md) Section 6.3: 既存自動テスト／静的解析で即検知可能、または特定 1 画面の局所知見）に該当、または費用対効果が低い
     - **有効な未トリアージ候補**: 推奨度（`高` / `中` / `低`）と「見送り時の影響（1 行）」を付与して優先度別に整理

---

### Step 3: トリアージレポートの作成と提示（読み取り専用フェーズ完了）

監査結果を以下の標準テンプレートに従って整理し、ユーザーへ提示します。**この時点では一切のファイル変更・GitHub 更新を行わず、ユーザーの承認・指示を待ちます。**

#### 出力レポートテンプレート

```markdown
## ループ基盤 定期棚卸しレポート（実施日: YYYY-MM-DD）

### 1. サマリ表

| 監査観点 | 検出件数 | 推奨度: 高 | 推奨度: 中 | 推奨度: 低 | 主な所見（1 行要約） |
| :--- | :---: | :---: | :---: | :---: | :--- |
| **A. 陳腐化・旧表記・矛盾** | 0 | 0 | 0 | 0 | - |
| **B. 自動検知化済み（スリム化候補）** | 0 | 0 | 0 | 0 | - |
| **C. 重複記載・SSoT 違反** | 0 | 0 | 0 | 0 | - |
| **D. 肥大化・トークン効率** | 0 | 0 | 0 | 0 | - |
| **E. `#371` バックログ衛生管理** | 0 | 0 | 0 | 0 | - |

- `python tools/check_spec_sync.py --validate --link-dirs 設計 .agents AGENTS.md` 結果: `PASS / FAIL`（エラー件数・概要）

### 2. 削除・スリム化推奨一覧（観点 B・D）

| 対象ファイル | 該当行 | 観点 | 根拠（自動検知手段 / 局所知見等） | リスク | 推奨アクション |
| :--- | :--- | :---: | :--- | :---: | :--- |
| `<パス>` | `Lxx-Lyy` | B / D | `<根拠>` | 低 / 中 / 高 | 削除 / 要約 / 参照化 |

### 3. 統合・正本化推奨一覧（観点 C）

| 重複トピック | 重複箇所（ファイル・行） | 正本候補 | 非正本側の整理案 |
| :--- | :--- | :--- | :--- |
| `<トピック>` | `<ファイルA Lxx>`, `<ファイルB Lyy>` | `<正本ファイル>` | `<要約＋相対リンク参照へ置換>` |

### 4. 旧表記・矛盾・リンク切れ一覧（観点 A）

| 対象ファイル | 該当行 | 種別 | 現行表記 / 問題 | 正値・修正案 | 根拠 |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `<パス>` | `Lxx` | 旧表記 / リンク切れ / 引数不一致 | `<現行>` | `<修正案>` | `<参照先実装・スクリプト>` |

### 5. `#371` 整理案（観点 E）

#### 5-1. 対応済み・重複・見送り候補
| 候補内容（出典: 本文 / コメント） | 区分 | 根拠（関連 Issue / 現行実装） | 推奨処置 |
| :--- | :--- | :--- | :--- |
| `<候補>` | 対応済み / 重複 / 見送り | `<#XXX で反映済み等>` | 候補一覧から削除 / `#XXX` へ統合 |

#### 5-2. 有効な未トリアージ候補（優先度別）
| 推奨度 | 候補サマリ | 見送り時の影響（1 行） | 推奨アクション |
| :---: | :--- | :--- | :--- |
| **高** | `<要約>` | `<影響>` | `#371` 配下のサブ Issue 起票 |
| **中** | `<要約>` | `<影響>` | 次回 Round 候補として `#371` 本文へ集約 |
| **低** | `<要約>` | `<影響>` | 保留 / 必要時に再評価 |

### 6. 次のアクション確認（承認待ち）
以下のうち、実施する範囲をご指示ください（承認なしにファイルや `#371` 本文を変更することはありません）：
1. 優先度「高」項目を改修用 Issue / Epic として起票する
2. 指定した観点・ファイルの整理（PR 作成または作業ブランチ反映）を実施する
3. `#371` 本文の候補集約・整理案のみ反映する
4. レポート確認のみ（今回は変更なし）
```

---

### Step 4: ユーザー承認後の実行フロー（承認時のみ実施）

ユーザーから明示的な承認・範囲指定を受けた場合のみ、指定されたアクションを実行します。

1. **改修用 Issue / Epic 起票が承認された場合**:
   - [generate-detailed-issue](../generate-detailed-issue/SKILL.md) スキルに従い、対象ファイル・修正方針・期待される動作を明記した Issue（複数件をまとめる場合は Epic）を起票する。
2. **`AGENTS.md`・`.agents/`・`tools/`・`設計/spec_map.json` の整理が承認された場合**:
   - 必ず作業用ブランチ（または専用ワークツリー）上で変更を実施する（`develop` / `main` 直接編集禁止）。
   - 変更後は `python tools/check_spec_sync.py --validate --link-dirs 設計 .agents AGENTS.md` および `.\tools\verify_loop.ps1 -Full -BaseBranch "<BaseBranch>" -PreferOriginBase` の全 10 ゲート合格（終了コード `0`）を確認する。
   - 設計仕様書側の乖離も併せて解消する場合は [sync-specs](../sync-specs/SKILL.md) の手順を併用する。
3. **`#371` 本文の整理が承認された場合**:
   - 既存の構成・確定済みタスク・完了済み履歴を壊さないよう、最新の `gh issue view 371 --json body` をベースに必要箇所のみ更新する。
   - 文字化け防止のため、UTF-8 JSON を標準入力で渡す `gh api --method PATCH repos/:owner/:repo/issues/371 --input -`（または作業外 UTF-8 一時ファイル＋`gh issue edit 371 --body-file`、使用後即時削除）を使用する。
   - 更新後は `gh issue view 371 --json title,state,body` で文字化け・意図しない欠落がないことを確認する。

---

## 完了チェックリスト

- [ ] 棚卸し対象 5 スコープ（`AGENTS.md`・`.agents/rules/*.md`・`.agents/skills/*/SKILL.md`・`tools/*.ps1` / `*.py` / `tests/test_*.py`・`設計/spec_map.json`・Epic `#371`）を漏れなく確認した
- [ ] 5 つの監査観点（A: 陳腐化・旧表記・矛盾 / B: 自動検知化済みによる不要ルール / C: 重複記載・SSoT 違反 / D: 肥大化・トークン効率 / E: `#371` バックログ衛生管理）をすべて実施した
- [ ] `python tools/check_spec_sync.py --validate --link-dirs 設計 .agents AGENTS.md` を実行し、`AGENTS.md` を含む相対リンク切れおよび `spec_map.json` 実在性を機械検証した
- [ ] ユーザー承認前に `AGENTS.md`・`.agents/`・`tools/`・`設計/spec_map.json`・`#371` 本文を一切改変していない（読み取り専用ガード順守）
- [ ] 標準テンプレートの 5 セクション（サマリ表、削除・スリム化推奨一覧、統合・正本化推奨一覧、旧表記・リンク切れ一覧、`#371` 整理案）を網羅したレポートを提示した
- [ ] ユーザー承認後の実行を行った場合、更新後の検証（`check_spec_sync.py --validate --link-dirs 設計 .agents AGENTS.md` / `verify_loop.ps1 -Full` / `gh issue view 371`）を完了し、一時ファイルをリポジトリ内へ残していない
