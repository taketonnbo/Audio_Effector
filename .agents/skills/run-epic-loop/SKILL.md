---
name: run-epic-loop
description: Epic Issue 配下の複数子 Issue を依存関係・並列グループに従って順次・並列に完遂させる外側ループ（Outer Loop）スキル。tools/epic_tracker.py で進捗を追跡し、Inner Loop（run-dev-loop）・独立コンテキストでの PR レビュー（review-pr）・指摘対応（address-pr-review）を統括する。
---

# Epic 自律実行スキル (run-epic-loop)

このスキルは、Audio Effector リポジトリにおいて **複数の子 Issue を束ねる Epic Issue 全体** を、単一 Issue 用の自律開発ループ（Inner Loop: `run-dev-loop`）を土台として安全かつ再現可能に完遂させるための **外側ループ（Outer Loop）** 手順を定義します。

本スキルを実行する際は、必ず以下の前提ルールおよび連携スキルを遵守してください：
- **必須ルール**: [loop_engineering_rules.md](../../rules/loop_engineering_rules.md)（特に Section 4・5・6・7）
- **関連ルール**: [cldd_rules.md](../../rules/cldd_rules.md), [branch_operation_rules.md](../../rules/branch_operation_rules.md), [git_operation_rules.md](../../rules/git_operation_rules.md), [build_rules.md](../../rules/build_rules.md), [test_rules.md](../../rules/test_rules.md), [issue_pr_rules.md](../../rules/issue_pr_rules.md)
- **連携ツール・スキル**:
  - `tools/epic_tracker.py`（進捗・依存・並列スロット追跡、`.agent_logs/epic_<番号>_state.json` は親オーケストレーター単独書き込み）
  - `tools/worktree_manager.ps1`（`.agent_worktrees/issue-<番号>` / `epic-<番号>` の一元管理、最大 3 並列上限）
  - `tools/sync_branch.ps1`（非破壊マージ同期・コンフリクト検知 exit 2・`-Abort`）
  - `tools/verify_loop.ps1`（全 10 ゲート統合検証ハーネス）、`tools/check_canon_guard.py`（Gate 10 原典保護・整合検証）
  - 連携スキル: `run-dev-loop`, `review-pr`（独立コンテキスト必須）, `address-pr-review`, `generate-detailed-issue`, [audit-loop-infra](../audit-loop-infra/SKILL.md)

---

## 全体フロー（2 階層ループ＋Epic 統合ブランチ構成）

```mermaid
flowchart TD
    P0["Phase 0: マルチセッション競合確認・Epic 統合ブランチ作成 (epic/<番号>-<説明>)<br/>epic_tracker.py 初期化・実行計画確定"] --> P1["Phase 1: 次タスク選定・専用ワークツリー作成<br/>(派生元: Epic 統合ブランチ)"]
    P1 -->|pending / implementing| INNER["Inner Loop: run-dev-loop (専用 worktree: issue-<番号>)<br/>base: Epic 統合ブランチ"]
    INNER -->|PR作成完了 (in_review)| P2["Phase 2: 別セッション／独立サブエージェントによる PR レビュー (review-pr)"]
    P2 -->|指摘あり (fixing_review)| FIX["run-dev-loop Phase 5: address-pr-review + verify_loop.ps1 -Full -BaseBranch <統合ブランチ>"]
    FIX -->|再レビュー依頼| P2
    P2 -->|指摘解消・承認| P3["Phase 3: Epic 統合ブランチへ直列マージ (Merge Queue・非破壊更新)・epic_tracker.py 再評価"]
    INNER -->|停止条件到達 (blocked)| BLK["blocked 記録・影響範囲切り分け"]
    BLK -->|blocked 2件以上| HALT["Outer Loop 一時停止・ユーザーへエスカレーション"]
    BLK -->|独立タスク継続可| P1
    P3 -->|未完了子 Issue あり| P1
    P3 -->|全子 Issue merged| P4["Phase 4: 一時 worktree (epic-<番号>) で origin/develop 同期 + verify_loop.ps1 -Full<br/>統合 PR 作成 (base: develop) → ユーザー判断による最終マージ待ち"]
```

---

## ワークフロー手順

### Phase 0: マルチセッション競合確認・Epic 統合ブランチ作成・初期化・実行計画確定・事前コンフリクト回避チェック
0. **マルチセッション競合確認ガード（Phase 0 着手時・セッション再開前に必須）**:
   - ワークツリー作成やブランチ操作の前に、親リポジトリの作業ツリー状態・マージ途中状態（`.git/MERGE_HEAD`）・既存ワークツリー一覧を確認する（Windows PowerShell 5.1 互換構文）：
     ```powershell
     git status -sb
     if (Test-Path -LiteralPath ".git\MERGE_HEAD") {
         Write-Warning "親リポジトリでマージ途中状態 (.git/MERGE_HEAD) を検知しました。親リポジトリへの直接操作を禁止します。"
     }
     git worktree list
     ```
   - 親リポジトリに他ブランチの未コミット変更・`.git/MERGE_HEAD`（マージ途中状態）・他セッションによる意図しないブランチ切替を検知した場合は、**親リポジトリ上で `git checkout`・ファイル編集・`verify_loop.ps1` 実行を一切行わず**、直ちに安全停止してユーザーへ確認するか、親リポジトリ非干渉の **ワークツリー限定モード**（以降の全作業を `.agent_worktrees/` 配下のみで完結）へ切り替える。
1. **Epic 統合ブランチの作成・リモート Push**（未作成の場合）：
   - 親リポジトリのチェックアウト中ブランチへ干渉しないよう、`git checkout` を使わずに最新の `origin/develop` から `epic/<Epic番号>-<簡潔な説明>` を作成し、直ちにリモートへ Push する：
     ```powershell
     $prevEap = $ErrorActionPreference
     $ErrorActionPreference = "Continue"
     try {
         $fetchOut = git fetch origin develop 2>&1
         if ($LASTEXITCODE -ne 0) { throw "git fetch origin develop に失敗しました (exit=$LASTEXITCODE): $($fetchOut -join ' ')" }
         $branchOut = git branch "epic/<Epic番号>-<説明>" origin/develop 2>&1
         if ($LASTEXITCODE -ne 0) { throw "Epic 統合ブランチの作成に失敗しました (exit=$LASTEXITCODE): $($branchOut -join ' ')" }
         $pushOut = git push -u origin "epic/<Epic番号>-<説明>" 2>&1
         if ($LASTEXITCODE -ne 0) { throw "Epic 統合ブランチの Push に失敗しました (exit=$LASTEXITCODE): $($pushOut -join ' ')" }
     } finally {
         $ErrorActionPreference = $prevEap
     }
     ```
2. `tools/epic_tracker.py` を `--integration-branch` 付きで実行し、Epic 本文から全子 Issue・実施順序・依存関係・並列グループ・統合ブランチ／統合 PR 状態・稼働中ワークツリー・並列スロット残数を取得・可視化する：
   ```powershell
   python tools/epic_tracker.py --epic <Epic番号> --integration-branch "epic/<Epic番号>-<説明>" --max-parallel 3
   ```
   - 状態スナップショット（`.agent_logs/epic_<Epic番号>_state.json`）は親オーケストレーター単独で管理する（正本: [loop_engineering_rules.md](../../rules/loop_engineering_rules.md) Section 7.1）。
3. ユーザーと **運用モード** を確定する（未指定時は安全な既定値を採用）：
   - **最大並列数**: 既定 `3`（上限 `3`、最小 `1`）。
   - **レビュー運用モード**: 半自動（既定：人間／別セッション待機）または 自動（独立コンテキストの新規サブエージェントで `review-pr` 実行）。
   - **子 Issue PR → 統合ブランチのマージ方針**: 手動マージ（既定）または 条件付き自動マージ（ユーザー明示承認時のみ：独立レビュー完了・未解決指摘 0 件・最新統合ブランチ同期後 `verify_loop.ps1 -Full` 合格済みの PR を直列マージ）。
   - **統合ブランチ → `develop` の最終マージ方針（固定）**: 常にユーザー判断（自動マージ禁止、Section 7.0 準拠）。
4. **事前コンフリクト回避チェック（事前スコープ分離）**:
   - 同一順序グループに複数の `pending` 子 Issue が存在する場合、並列着手前に各子 Issue の変更対象ファイルを確認する。
   - 以下の **ホットスポットファイル** に複数子 Issue の大規模変更が重複する見込みが高い場合は、無理に並列化せず直列実行へ切り替えるか、変更責務を明確に分離してから着手する：
     - `AudioEffector.sln`, `*.csproj`
     - `App.xaml.cs`, `MainViewModel.cs`
     - `設計/spec_map.json`
5. Epic 本文の依存関係に循環依存や不明な外部依存・残留ワークツリー・子 Issue PR の Base ブランチ不一致警告が出ている場合は、着手前に確認・整理する。

### Phase 1: 次タスク選定・並列ディスパッチ（最大 3 並列）
1. 次に実行すべきアクションを機械的に取得する：
   ```powershell
   python tools/epic_tracker.py --epic <Epic番号> --next --max-parallel 3 --json
   ```
2. `epic_tracker.py`（`compute_next_actions()`）の優先順位（`create_integration_branch` / `fix_pr_base` / `sync_branch` [コンフリクト] > `sync_branch` [追従] / `fix_review` > `ready_to_merge` > `review_pr` > `resume_implementing` > `start_issue`）と並列スロット残数（最大 3 並列、[loop_engineering_rules.md](../../rules/loop_engineering_rules.md) Section 7.2 準拠）に従ってディスパッチする：
   - [branch_operation_rules.md](../../rules/branch_operation_rules.md) の許可 `<Type>`（標準: `feat|fix|docs|refactor|test|chore`、許容: `style|feature`）でブランチ名を選定し、単一・並列を問わず親オーケストレーターが `-BaseBranch "<統合ブランチ>"` 付きで専用ワークツリーを作成する：
     ```powershell
     .\tools\worktree_manager.ps1 -Action create -IssueNumber <子Issue番号> -BranchName "<Type>/<子Issue番号>-<説明>" -BaseBranch "<統合ブランチ>" -MaxParallel 3 -Json
     ```
   - 各ワーカーには **自担当ワークツリー（`.agent_worktrees/issue-<子Issue番号>`）内のみでの全作業・PR 作成（`--base "<統合ブランチ>"`）・自ワークツリー配下 `.agent_logs/verify_issue_<子Issue番号>.json` 出力** を厳命し、親リポジトリ直下・他ワークツリー・`.agent_logs/epic_<番号>_state.json` への干渉を禁止する。

### Phase 2: 別セッションレビュー連携・指摘対応
1. `in_review` 状態になった子 Issue PR（Base: `<統合ブランチ>`）について、[loop_engineering_rules.md](../../rules/loop_engineering_rules.md) Section 5・7.3 のコンテキスト分離原則に従い、実装とは独立した別セッションまたは新規サブエージェントで `review-pr` を実施する。
   - 独立レビュー用サブエージェントには、**「親リポジトリでの `git checkout`・ファイル変更禁止、対象ワークツリー（`.agent_worktrees/issue-<子Issue番号>`）または `gh pr diff` のみ参照」**を必ず明示指示する。
2. レビュー結果により `fixing_review`（未解決レビュー指摘あり / `CHANGES_REQUESTED` / CI 失敗）となった子 Issue PR は、実装側コンテキストで `run-dev-loop` の **Phase 5** を実行する：
   - `address-pr-review` スキルに従い全指摘の妥当性判定 → 修正 → **`.\tools\verify_loop.ps1 -Full -BaseBranch "<統合ブランチ>" -PreferOriginBase -JsonOut ".agent_logs\verify_review.json"`** → 分割追加コミット＆通常 Push（`--force` 禁止）→ 各コメント返信を行う。
   - 追従同期が必要な場合は `.\tools\sync_branch.ps1 -BaseBranch "<統合ブランチ>" -Json` を用いる。
   - 再レビューが必要な場合は再び独立コンテキストへ引き継ぐ（最大 5 往復）。

### Phase 3: ローカル Merge Queue（統合ブランチへの直列マージ）・追従同期・次サイクル遷移
1. 承認済み（`ready_to_merge`、かつ `base_branch` が `<統合ブランチ>` と一致）の子 Issue PR は、複数同時マージを行わず **必ず 1 件ずつ直列** で以下の手順を実施する：
   - **マージ前追従同期・再検証**: 対象 PR のワークツリー上で `.\tools\sync_branch.ps1 -BaseBranch "<統合ブランチ>" -Json` を実行する。`MERGED`（先行子 Issue PR 取り込みあり）となった場合は、`.\tools\verify_loop.ps1 -Full -BaseBranch "<統合ブランチ>" -PreferOriginBase` の全 10 ゲート合格を確認したうえで通常 Push する（`CONFLICT` 時は `loop_engineering_rules.md` Section 4 の自動解消基準または `-Abort` エスカレーションを適用）。
   - **統合ブランチへのマージ実行とワークツリー後始末（`--delete-branch` 禁止・安全順序の厳守）**:
     - 対象作業ブランチが `.agent_worktrees/issue-<子Issue番号>` でチェックアウトされた状態のまま `gh pr merge <PR番号> --merge --delete-branch` を実行すると、GitHub 上のマージは成功する一方でローカルブランチ削除がエラー（終了コード `1`）となり後続の自動化処理が中断する。また、対象ワークツリー配下にカレントディレクトリがあるままだと削除時のディレクトリロックやチェックアウト競合で失敗する。
     - そのため、以下の 4 ステップの順序を標準手順とする（Windows PowerShell 5.1 互換のため `&&` は使用せず、`if ($?)` または `$LASTEXITCODE` で制御すること）：
       1. 親リポジトリルートへ戻る（`Set-Location -LiteralPath "<親リポジトリルート>"`）
       2. `gh pr merge <PR番号> --merge`（**`--delete-branch` なし**）で GitHub 上の **Epic 統合ブランチ** へのマージを実行する。なお、追従同期 Push 直後は GitHub 側の同期反映待ちにより `Base branch was modified` や `Pull Request is not mergeable` 等で一時失敗する場合があるため、**最大 3 回・3 秒間隔**の短いリトライを行う
       3. `.\tools\worktree_manager.ps1 -Action remove -IssueNumber <子Issue番号> -Force -Json` でワークツリーを削除する
        4. `git branch -D "<作業ブランチ名>"` でローカル作業ブランチを削除し、必要に応じてリモート作業ブランチ削除（`git push origin --delete "<作業ブランチ名>"`）および `git fetch origin --prune`（単一ブランチ指定なし：削除済みリモート作業ブランチ参照の整理と `origin/<統合ブランチ>` 更新を両立）を実行する。ローカル統合ブランチ参照を更新する場合は、**親リポジトリの HEAD を強制切替する `git checkout` を行わず**、親リポジトリおよび他ワークツリーで `<統合ブランチ>` がチェックアウト中でないことを確認したうえで `git branch -f "<統合ブランチ>" "origin/<統合ブランチ>"` により非破壊更新する
      ```powershell
      Set-Location -LiteralPath "<親リポジトリルート>"
      if ($?) {
          $prevEap = $ErrorActionPreference
          $ErrorActionPreference = "Continue"
          try {
              # 追従同期 Push 直後の GitHub 同期反映待ち（Base branch was modified / not mergeable 等）に備え最大 3 回・3 秒間隔でリトライ
              $mergeSuccess = $false
              $mergeOut = @()
              for ($attempt = 1; $attempt -le 3; $attempt++) {
                  $mergeOut = gh pr merge <PR番号> --merge 2>&1
                  if ($LASTEXITCODE -eq 0) {
                      $mergeSuccess = $true
                      break
                  }
                  if ($attempt -lt 3) {
                      Write-Warning "gh pr merge が一時失敗しました (試行 $attempt/3, exit=$LASTEXITCODE)。3 秒待機後にリトライします: $($mergeOut -join ' ')"
                      Start-Sleep -Seconds 3
                  }
              }
              if (-not $mergeSuccess) { throw "gh pr merge に失敗しました (exit=$LASTEXITCODE): $($mergeOut -join ' ')" }
              .\tools\worktree_manager.ps1 -Action remove -IssueNumber <子Issue番号> -Force -Json
              if (-not $? -or $LASTEXITCODE -ne 0) { throw "worktree 削除に失敗しました (exit=$LASTEXITCODE)" }
              git branch -D "<作業ブランチ名>"
              if ($LASTEXITCODE -ne 0) { throw "ローカル作業ブランチ削除に失敗しました (exit=$LASTEXITCODE)" }
              # リモート作業ブランチ削除が必要な場合（未削除なら削除）
              $deleteRemoteOut = git push origin --delete "<作業ブランチ名>" 2>&1
              if ($LASTEXITCODE -ne 0) { Write-Warning "リモート作業ブランチの削除をスキップしました（既に削除済みの可能性があります / exit=$LASTEXITCODE）: $($deleteRemoteOut -join ' ')" }
              $fetchOut = git fetch origin --prune 2>&1
              if ($LASTEXITCODE -ne 0) { throw "git fetch origin --prune に失敗しました (exit=$LASTEXITCODE): $($fetchOut -join ' ')" }
              # 親リポジトリの HEAD を強制切替せず、ローカル統合ブランチ参照のみ非破壊更新する
              $wtPorcelain = git worktree list --porcelain 2>&1
              $integrationCheckedOut = ($wtPorcelain -contains "branch refs/heads/<統合ブランチ>")
              if (-not $integrationCheckedOut) {
                  $branchUpdateOut = git branch -f "<統合ブランチ>" "origin/<統合ブランチ>" 2>&1
                  if ($LASTEXITCODE -ne 0) { throw "git branch -f <統合ブランチ> に失敗しました (exit=$LASTEXITCODE): $($branchUpdateOut -join ' ')" }
              }
              else {
                  Write-Warning "<統合ブランチ> は既にいずれかのワークツリーでチェックアウト中のため git branch -f をスキップしました（origin/<統合ブランチ> は最新化済みです）。"
              }
          } finally {
              $ErrorActionPreference = $prevEap
          }
      }
      ```
      - **PowerShell `$ErrorActionPreference = "Stop"` 下での注意点**: `git push origin --delete`、`git fetch`、`git branch -f` などの Git コマンドは正常終了時にも標準エラー出力（stderr）へ進捗・削除ログを出力する。PowerShell 5.1 で `$ErrorActionPreference = "Stop"` が有効な場合、stderr への正常ログが `NativeCommandError` として例外中断する原因となるため、上記のように一時的に `$ErrorActionPreference = "Continue"` へ切り替えたうえで出力リダイレクト（`2>&1`）を変数へ捕捉し、終了コード（`$LASTEXITCODE`）が非 0 の場合のみ詳細を出力して制御すること。
   - **残存並列 PR への順次追従同期**: 他に稼働中またはレビュー済みの並列 PR が残っている場合、`python tools/epic_tracker.py --epic <Epic番号> --next --max-parallel 3` を再実行して `sync_branch` / `ready_to_merge` 状態を再評価し、次の 1 件に対して追従同期 → 検証 → 統合ブランチへマージを順次繰り返す。
   - 孤立ディレクトリが残っている場合は `.\tools\worktree_manager.ps1 -Action prune -Json` で整理する（既定で稼働中ワークツリーの `.agent_build/` は保護される）。
2. 子 Issue が Inner Loop の停止条件に到達し `blocked` となった場合：
   - ローカル状態へ記録する（GitHub への不要な書き込みは行わない）：
     ```powershell
     python tools/epic_tracker.py --epic <Epic番号> --mark-blocked <子Issue番号> --reason "<停止理由>"
     ```
   - 該当子 Issue に依存する後続 Issue のみを保留（`waiting_deps`）とし、連続または累計 **2 件以上 `blocked`** となった場合は [loop_engineering_rules.md](../../rules/loop_engineering_rules.md) Section 7.5 に従い Outer Loop 全体を一時停止してユーザーへエスカレーションする。

### Phase 4: Epic 統合検証（一時ワークツリー）・`develop` 向け統合 PR 作成・ユーザー判断待ち
1. `tools/epic_tracker.py --epic <Epic番号>` で全子 Issue が統合ブランチへ `merged` になり、次アクションが `create_integration_pr` となったことを確認する。
2. 親リポジトリ直下へ干渉せず（`git checkout` 禁止）、一時統合ワークツリー（`.agent_worktrees/epic-<Epic番号>`）を作成して最新の `origin/develop` を非破壊同期し、**`develop` 比較での最終統合検証**を実行して全 10 ゲート合格（終了コード `0`：Epic 全体の `origin/develop` 差分に対する `tools/check_license_sync.py`・`tools/check_commit_messages.py`・`tools/check_ddd_architecture.py`・`tools/check_usecase_app_mapping.py`・`tools/check_canon_guard.py` 検証を含む）および `.agent_build/` 非残留を確認したうえで Push し、検証完了後に一時ワークツリーを確実に削除する（Windows PowerShell 5.1 互換構文）：
   ```powershell
   $repoRoot = "<親リポジトリルート>"
   $epicNumber = <Epic番号>
   $integrationBranch = "<統合ブランチ>"
   $epicWorktree = Join-Path $repoRoot (".agent_worktrees\epic-{0}" -f $epicNumber)

   Set-Location -LiteralPath $repoRoot
   $prevEap = $ErrorActionPreference
   $ErrorActionPreference = "Continue"
   $createdWorktree = $false
   try {
       $fetchOut = git fetch origin --prune 2>&1
       if ($LASTEXITCODE -ne 0) { throw "git fetch origin --prune に失敗しました (exit=$LASTEXITCODE): $($fetchOut -join ' ')" }

       # 統合ブランチがどこでもチェックアウト中でなければローカル参照を origin 最新へ揃える
       $wtPorcelain = git worktree list --porcelain 2>&1
       if (-not ($wtPorcelain -contains "branch refs/heads/$integrationBranch")) {
           $branchOut = git branch -f $integrationBranch "origin/$integrationBranch" 2>&1
           if ($LASTEXITCODE -ne 0) { throw "git branch -f $integrationBranch に失敗しました (exit=$LASTEXITCODE): $($branchOut -join ' ')" }
       }

       .\tools\worktree_manager.ps1 -Action create -EpicNumber $epicNumber -BranchName $integrationBranch -UseExistingBranch -Json
       if (-not $? -or $LASTEXITCODE -ne 0) { throw "Epic 統合検証用ワークツリーの作成に失敗しました (exit=$LASTEXITCODE)" }
       $createdWorktree = $true

       Set-Location -LiteralPath $epicWorktree
       .\tools\sync_branch.ps1 -BaseBranch "develop" -Json
       if (-not $? -or $LASTEXITCODE -ne 0) { throw "origin/develop との同期に失敗しました (exit=$LASTEXITCODE)" }

       .\tools\verify_loop.ps1 -Full -BaseBranch develop -PreferOriginBase -JsonOut ".agent_logs\verify_epic_final.json"
       # 注意: 人間承認・確定済みの原典（設計/原典/）変更を含む Epic では、Verifier 保護のため Gate 10 のみが原典差分を検知して終了コード 1 となる。
       #       その場合は直下の「承認済み原典変更を含む Epic の Gate 10 確認・証跡提示手順」に従って全条件と補完証跡を確認してから Push へ進むこと。
       if (-not $? -or $LASTEXITCODE -ne 0) { throw "最終統合検証 (verify_loop.ps1 -Full) に失敗しました (exit=$LASTEXITCODE)" }

       $pushOut = git push origin $integrationBranch 2>&1
       if ($LASTEXITCODE -ne 0) { throw "git push origin $integrationBranch に失敗しました (exit=$LASTEXITCODE): $($pushOut -join ' ')" }
   } finally {
       Set-Location -LiteralPath $repoRoot
       if ($createdWorktree) {
           .\tools\worktree_manager.ps1 -Action remove -EpicNumber $epicNumber -Force -Json | Out-Null
       }
       $ErrorActionPreference = $prevEap
   }
   ```
   - `sync_branch.ps1` で `CONFLICT`（終了コード `2`）が発生した場合は、`loop_engineering_rules.md` Section 4 の基準に従い一時ワークツリー内で対応し、ロジック衝突や再検証連続 2 回失敗時は `.\tools\sync_branch.ps1 -BaseBranch "develop" -Abort -Json` でロールバックしたうえで一時ワークツリーを削除し、ユーザーへエスカレーションする。
   - 万一最終統合検証が失敗した場合は、統合 PR を作成せず直ちに停止して原因と影響範囲をユーザーへ報告する。
   - **承認済み原典（`設計/原典/`）変更を含む Epic の Gate 10 確認・証跡提示手順**:
     - **原典保護・Verifier 保護の原則（緩和禁止）**: 確定済み原典（`設計/原典/`）は人間のみ編集・確定可能であり、エージェントによる直接改変禁止および `tools/verify_loop.ps1` 側で `--allow-canon-edit` を受け付けない設計（[cldd_rules.md](../../rules/cldd_rules.md) Section 6 / [loop_engineering_rules.md](../../rules/loop_engineering_rules.md) Section 2）を一切崩してはならない。そのため、人間承認・確定済みの原典変更を含む Epic で `.\tools\verify_loop.ps1 -Full -BaseBranch develop -PreferOriginBase` を実行すると、Gate 1〜9 がすべて合格しても Gate 10（`canon_guard`）が `origin/develop` 比較で原典差分（`unauthorized_canon_edit: true`）を検知し、仕様通り終了コード `1` を返す。
     - **切り分け・確認フロー（以下 1〜3 をすべて満たす場合のみ Push・統合 PR 作成へ進行可）**:
       1. **Gate 1〜9 全合格と `.agent_build/` 非残留の確認**: `.agent_logs/verify_epic_final.json`（および標準出力）で Gate 1〜9 がすべて `PASSED` かつ `cleanup_succeeded: true` であることを確認する。Gate 1〜9 に 1 件でも失敗がある場合は通常の最終統合検証失敗として停止する。
       2. **Gate 10 検知内容の厳密照合（整合違反 0 件・無断改変 0 件）**:
          - `canon_guard.validation_error_count == 0`（要件 ID 書式・重複・逆向きリンク禁止・階層規約違反が 0 件）であることを確認する。整合検証エラーが 1 件でもあれば停止してユーザーへ報告する。
          - 検知された全ファイル（`canon_guard.changed_canon_files`）の変更履歴を `git -c core.quotepath=false log --stat origin/develop..HEAD -- 設計/原典/` および `git -c core.quotepath=false status --short -- 設計/原典/` で確認し、**すべての原典差分が人間承認・確定済みのコミット／子 Issue PR に由来すること**（エージェントによる無断改変・未承認の作業ツリー差分が 0 件であること）を照合する。1 件でも未承認変更が混在していれば直ちに停止してユーザーへエスカレーションする。
       3. **補完コマンド 2 点による機械証跡の取得**（一時ワークツリー内で `tools/check_canon_guard.py` を実引数で直接実行。`tools/verify_loop.ps1` 本体は改変しない）：
          ```powershell
          # (A) origin/develop 比較での変更原典一覧＋全原典ファイルの整合検証（--allow-canon-edit 明示確認）
          python tools/check_canon_guard.py --base develop --prefer-origin-base --validate --allow-canon-edit
          if ($LASTEXITCODE -ne 0) { throw "原典整合検証 (--validate --allow-canon-edit) に失敗しました (exit=$LASTEXITCODE)" }

          # (B) 人間承認・確定済みの最新原典変更コミット（または当該子 Issue PR のマージコミット SHA）以降の無断改変 0 件検証
          python tools/check_canon_guard.py --base "<承認済み原典確定コミットSHA>" --validate
          if ($LASTEXITCODE -ne 0) { throw "承認済み原典確定コミット以降の無断改変検証に失敗しました (exit=$LASTEXITCODE)" }
          ```
          - (A)・(B) ともに終了コード `0`（PASS）であることを確認する。
     - **統合 PR 本文・ユーザー報告への証跡明記**: 上記 1〜3 をすべて満たした場合に限り、統合ブランチの Push および手順 3 の統合 PR 作成へ進み、以下を統合 PR 本文および手順 4 のユーザー報告へ必ず明記する：
       - `verify_loop.ps1 -Full -BaseBranch develop -PreferOriginBase` の結果（Gate 1〜9 PASS、Gate 10 は承認済み原典変更の仕様通り検知・`validation_error_count: 0`）
       - 変更対象となった `設計/原典/` ファイル一覧および根拠となる人間承認済みコミット SHA／子 Issue・PR 番号
       - 上記補完コマンド (A)・(B) の実行結果（PASS・対象ファイル数・要件 ID 数・違反 0 件・承認確定以降の無断改変 0 件）
3. 検証合格後、Epic 統合ブランチから **`develop` 向けの統合 PR** を作成する（本文は [issue_pr_rules.md](../../rules/issue_pr_rules.md) Section 3 に従い `@'...'@` またはリテラル書き込みで UTF-8 一時ファイルへ書き出し、使用後に削除）：
   ```powershell
   gh pr create --base develop --head "<統合ブランチ>" --title "[Epic] <Epicタイトル> (#<Epic番号>)" --body-file "<一時ファイル>"
   ```
   - 統合 PR 本文には、Epic 全体の `origin/develop` 差分に対するサードパーティライセンス記載（`THIRD-PARTY-NOTICES.md`）更新要否の確認結果（更新済み一覧または更新不要の理由、`check_license_sync.py` 検証結果）を必ず明記する。承認済み原典変更を含む Epic の場合は、上記 Gate 10 確認・証跡（対象原典ファイル一覧・承認済みコミット／PR・`check_canon_guard.py` 補完コマンド (A)(B) の PASS 結果）もあわせて明記する。
   - 統合 PR 作成後に `origin/develop` が進んで `BEHIND` / `CONFLICTING` となった場合は、`epic_tracker.py` の `sync_integration_branch` 案内に従い、上記 2 の同期・検証・Push を再実施する。
4. **Epic 横断振り返りの `#371` 要確認集約およびユーザーへの最終マージ判断依頼（自動マージ禁止）**:
   - **エージェントが統合 PR を `develop` へ自動マージしてはならない**（[loop_engineering_rules.md](../../rules/loop_engineering_rules.md) Section 7.0）。
   - **Epic 横断振り返りの `#371` 要確認集約**: 全子 Issue から引き継いだ振り返り知見・今回触った範囲の陳腐化／重複メモをまとめ、[loop_engineering_rules.md](../../rules/loop_engineering_rules.md) Section 6（足切り基準・`gh issue view 371` / `gh issue list --state all` / 現行 `.agents/`・`tools/` との重複確認・ハイブリッド基準・`要確認` 分離・無断直接改変禁止）に従って `#371` へ一括集約する（新規候補 0 件なら追記なし、GitHub Issue 操作時は [issue_pr_rules.md](../../rules/issue_pr_rules.md) Section 3 の UTF-8 `--body-file` を使用。全量横断棚卸しは節目で [audit-loop-infra](../audit-loop-infra/SKILL.md) を使用）。
   - 以下の情報を添えて、ユーザーへ統合 PR の確認および `develop` マージ判断を依頼する：
     - 統合 PR URL・全子 Issue と紐づく子 Issue PR の完了サマリ
     - 最終統合検証（`verify_loop.ps1 -Full -BaseBranch develop -PreferOriginBase`）の結果サマリ（サードパーティライセンス記載更新要否の確認結果、および承認済み原典変更を含む場合は Gate 10 確認・証跡を含む）
     - Epic 本文の残タスクチェックリスト更新案（自動編集せず、ユーザー承認後に更新）
     - Epic 横断の振り返り結果および **`#371` へ追加した要確認事項一覧（推奨度・見送り時の影響付き）とスキップした項目（根拠付き）**（新規候補 0 件の場合はその旨を明記）
   - ユーザーが統合 PR を `develop` へマージ完了した後、統合ブランチ削除および Epic Issue クローズ準備（`complete_epic`）を実施する。

---

## 完了チェックリスト
- [ ] Phase 0 / 再開前に親リポジトリのマルチセッション競合確認ガード（`git status -sb`・`.git/MERGE_HEAD`・`git worktree list`）を実施し、親リポジトリ直下へ干渉せず Epic 統合ブランチ（`epic/<Epic番号>-<説明>`）を作成・Push して `tools/epic_tracker.py` で初期化した
- [ ] 全子 Issue（単一・並列を問わず）の作業を `.agent_worktrees/issue-<子Issue番号>` で実施し、PR Base・`sync_branch.ps1`・`verify_loop.ps1`・直列 Merge Queue（親リポジトリ非破壊更新）をすべて Epic 統合ブランチ対象で運用し、完了後にワークツリーと `.agent_build/` をクリーンアップした
- [ ] 全子 Issue の公式 PR レビュー（`review-pr`）を実装とは独立したコンテキストで実施し、親リポジトリでの `git checkout`・ファイル変更禁止を徹底した
- [ ] `blocked` 発生時の切り分けと Epic 停止条件（2 件以上 `blocked` / 統合ブランチ検証または `develop` 最終検証失敗）を順守した
- [ ] 全子 Issue 完了後、一時統合ワークツリー（`.agent_worktrees/epic-<Epic番号>`）上で統合ブランチへの `origin/develop` 同期と `.\tools\verify_loop.ps1 -Full -BaseBranch develop -PreferOriginBase` 全 10 ゲート合格（Epic 全体差分に対する `check_license_sync.py`・`check_canon_guard.py` 確認含む。承認済み原典変更を含む Epic では Gate 1〜9 合格＋Gate 10 承認済み原典差分・整合エラー 0 件の補完証跡確認および統合 PR 本文・ユーザー報告への証跡明記）・Push・ワークツリー削除を経て `develop` 向け統合 PR を作成した
- [ ] Epic 全体の `origin/develop` 差分に対するサードパーティライセンス記載（`THIRD-PARTY-NOTICES.md`）更新要否の確認結果を統合 PR 本文およびユーザー報告へ明記した
- [ ] Phase 4 で Epic 横断振り返り候補（スリム化・重複統合観点含む）の足切り・重複／対応済み確認を行い、有効候補をハイブリッド基準で `#371` へ `要確認` 集約した（新規候補 0 件の場合は追記なし）
- [ ] `develop` への最終マージを自動実行せず、統合 PR サマリ・検証結果・チェックリスト更新案・`#371` へ追加した要確認事項一覧およびスキップ項目を添えてユーザー判断を依頼した
