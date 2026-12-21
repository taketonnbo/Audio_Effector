---
name: run-dev-loop
description: Issue 着手から実装・統合検証（tools/verify_loop.ps1）・修正反復・分割コミット・PR 作成・独立エージェントによる PR レビュー（review-pr）・指摘対応（address-pr-review）・再レビュー収束・振り返り改善ループまでを一気通貫で自律反復する標準開発ワークフロースキル。/goal 等と組み合わせて Issue 対応を一貫推進する際に使用する。
---

# 自律開発ループ実行スキル (run-dev-loop)

このスキルは、Audio Effector リポジトリにおいて **Issue 着手から PR 作成・独立エージェントによる PR レビュー・指摘対応・収束・改善ループまで** を、安全・高速・再現可能に一気通貫で自律反復するための標準ワークフローを定義します。

本スキルを実行する際は、必ず以下の前提ルールおよび連携スキルを遵守してください：
- **必須ルール**: [loop_engineering_rules.md](../../rules/loop_engineering_rules.md)（Verifier 保護・停止条件・ロールバック・コンテキスト分離・改善ループ・並列運用基準）、[cldd_rules.md](../../rules/cldd_rules.md)（原典保護・異本 As-Is 同期・校合原則）
- **関連ルール**: [branch_operation_rules.md](../../rules/branch_operation_rules.md), [git_operation_rules.md](../../rules/git_operation_rules.md), [build_rules.md](../../rules/build_rules.md), [test_rules.md](../../rules/test_rules.md), [issue_pr_rules.md](../../rules/issue_pr_rules.md)
- **連携ツール**: `tools/verify_loop.ps1`（全 10 ゲート）, `tools/worktree_manager.ps1`, `tools/sync_branch.ps1`, `tools/check_canon_guard.py`
- **連携スキル**: `create-pr-from-issue`, `review-pr`, `address-pr-review`, `sync-specs`, `collate-specs`, `distill-canon`, `generate-detailed-issue`（※公式 PR レビュー `review-pr` は独立サブエージェントまたは別セッションで実施）

---

## 全体フロー

```mermaid
flowchart TD
    P0["Phase 0: 準備・Done定義固定・ブランチ作成"] --> P1["Phase 1: 実装・単体テスト追加"]
    P1 --> P2["Phase 2: 統合検証 (verify_loop.ps1)"]
    P2 -->|FAIL & 停止条件未満| P3["Phase 3: 原因分析・修正反復"]
    P3 --> P2
    P2 -->|停止条件到達| ESC["安全停止・ユーザーへエスカレーション"]
    P2 -->|PASS (Full Gate)| P4["Phase 4: 分割コミット・PR作成・独立エージェントレビュー起動"]
    P4 --> EXT["独立エージェント（サブエージェント / 別セッション）による PR レビュー (review-pr)"]
    EXT -->|指摘あり| P5["Phase 5: PRレビュー指摘対応ループ (address-pr-review + verify_loop.ps1 -Full)"]
    P5 -->|再レビュー依頼| EXT
    EXT -->|指摘 0 件のレビューコメント確認| P6["Phase 6: 振り返り・改善ループ"]
```

---

## ワークフロー手順

### Phase 0: 準備・完了条件（Done 定義）の固定
1. 対象 Issue の内容を `gh issue view <Issue番号>` で読み込み、関連コード・**該当機能の原典（`設計/原典/index.md` および `設計/原典/共通/`・`設計/原典/機能要件/` の要件・不変条件）**・異本設計書（`設計/`）を調査する。
2. 以下の **Done 定義** を作業開始時に明確化する：
   - 対象ベースブランチ `<BaseBranch>`: 通常 Issue は `develop`、Epic 配下の子 Issue は当該 Epic の統合ブランチ（`epic/<Epic番号>-<説明>`）
   - 受け入れ条件（Issue の期待される動作チェックリスト）
   - 変更対象レイヤーと単体テスト対象範囲
   - 更新が必要な仕様書（`python tools/check_spec_sync.py --files ...` で事前確認）
   - 停止条件（[loop_engineering_rules.md](../../rules/loop_engineering_rules.md) Section 3 準拠：同一失敗連続 3 回、実装ループ最大 10 回、レビュー対応最大 5 往復）
3. 最新の `<BaseBranch>`（通常は `develop`、Epic 子 Issue は `epic/<Epic番号>-<説明>`）から [branch_operation_rules.md](../../rules/branch_operation_rules.md) の許可 `<Type>`（標準: `feat|fix|docs|refactor|test|chore`、許容: `style|feature`。`perf/*` 等の未許可 Type 禁止）に従って作業環境を準備する（運用原則の正本: [loop_engineering_rules.md](../../rules/loop_engineering_rules.md) Section 4）：
   - **専用ワークツリーモード（既定）**: 親リポジトリの状態確認後、`tools/worktree_manager.ps1` で `.agent_worktrees/issue-<Issue番号>` を作成し、以降の全作業・検証ログ出力（`.agent_logs/verify_issue_<Issue番号>.json`）をそのワークツリー内で完結させる（親リポジトリ直下・他ワークツリー・`.agent_logs/epic_<番号>_state.json` へ干渉しない）。
     ```powershell
     git status -sb
     git worktree list
     .\tools\worktree_manager.ps1 -Action create -IssueNumber <Issue番号> -BranchName "<Type>/<Issue番号>-<説明>" -BaseBranch "<BaseBranch>" -Json
     if ($?) { Set-Location -LiteralPath ".agent_worktrees\issue-<Issue番号>" }
     ```
   - **親リポジトリ直下モード（例外：他セッション非稼働かつユーザー明示指定時のみ）**:
     ```powershell
     git checkout "<BaseBranch>"
     if ($?) { git pull origin "<BaseBranch>" }
     if ($?) { git checkout -b <Type>/<Issue番号>-<説明> }
     ```

### Phase 1: 実装・単体テスト追加
1. 計画に沿ってプロダクションコードを実装する（アーキテクチャ境界・コーディング規約・パフォーマンス基準を順守）。
   - **新規 JSON 永続化リポジトリ／データファイル追加時の必須連動チェックリスト（4 点セット）**:
     新規に JSON 永続化ファイル・リポジトリを追加する場合は、保存先変更時の移行漏れ・リロード漏れを防ぐため、以下の 4 点を必ず漏れなく実装・確認する：
     1. **動的パス解決と DI 登録**: `IDataDirectoryProvider` による保存先動的追従・`IJsonFileLockHelper` によるプロセス間排他および原子的書き込みを実装し、`AudioEffector.Infrastructure/DependencyInjection.cs`（`AddInfrastructureServices`）へ Singleton 登録する。
     2. **データ移行対象への登録**: `AudioEffector.Application/ApplicationServices/DataDirectoryMigrationService.cs` の `DefaultManagedFileNames` へ対象 JSON ファイル名を追加する（既定ディレクトリ固定の `settings.json` を除く）。
     3. **保存先変更時の UI リロード連動**: `AudioEffector/Presentation/ViewModels/MainViewModel.cs` のデータ保存先変更時リロード処理（`ReloadDataAfterDirectoryChange()`）へ、対象 ViewModel の `Refresh()` / 再読込呼び出しを追加する。
     4. **DI・並行書き込み回帰テスト**: `AudioEffector.Infrastructure.Tests/Repository/JsonRepositoryConcurrencyAndDiTests.cs` のカスタム `dataDirectory` テストおよび専用リポジトリテストへ検証ケースを追加する。
2. [test_rules.md](../../rules/test_rules.md) に準拠したテストを追加・更新する（**単体テスト `[Trait("Category", "Unit")]` 先行 → 結合点がある場合は結合テスト `[Trait("Category", "Integration")]` 追加** の標準フローを順守）。
   - **全テストクラスへの `Trait` 必須付与と古典学派基準の整合確認**: 追加・変更したテストクラス（または混在時の全テストメソッド）へ古典学派基準（[test_rules.md](../../rules/test_rules.md) Section 2.1）に沿って `[Trait("Category", "Unit")]` または `[Trait("Category", "Integration")]` を必須付与し、`python tools/check_test_traits.py --base "<BaseBranch>" --prefer-origin-base` で付与漏れ 0 件を確認する。
   - **既存テストファイルの追記優先ガード（上書き禁止）**: 編集前に対象テストファイルの存在を確認し、既存ファイルがある場合は `write_file(Overwrite: true)` による全体上書きを行わず、`edit_file` 等で既存テストケースを保全したまま追記・更新する。編集後に `git diff` で既存テストの誤欠落がないことを確認する。
3. 仕様・UI・永続化・アーキテクチャ境界に変更が生じる場合は、[cldd_rules.md](../../rules/cldd_rules.md) に従い該当する **異本仕様書（As-Is）** の本文・表・図を実コードに合わせて直接同期する（必要に応じて [sync-specs](../sync-specs/SKILL.md) を参照）。
   - **確定済み原典（`設計/原典/`）の保護**: 実装ループ中に確定済み原典（`設計/原典/`）を直接変更してはならない（Gate 10 `tools/check_canon_guard.py` でブロック対象）。原典への新要件追加や既存要件の改定が必要と判断した場合は、[distill-canon](../distill-canon/SKILL.md) スキルで `設計/原典_draft/` へドラフト／RFC 提案を作成するか、人間レビュー用 Issue を起票して承認・確定を仰ぐ。
   - 必要に応じて、実装・異本同期完了後に [collate-specs](../collate-specs/SKILL.md) で原典との要件漏れ・不変条件違反がないか確認する。

### Phase 2: 統合検証（`tools/verify_loop.ps1`）
1. **途中イテレーション（高速ループ）**:
   - 実装途中の動作確認では、`-SkipSpecSync` や `-TestFilter` を併用して高速にフィードバックを得る。
   ```powershell
   .\tools\verify_loop.ps1 -BaseBranch "<BaseBranch>" -SkipSpecSync -TestFilter "<対象テストフィルタ>" -JsonOut ".agent_logs\verify_iter.json"
   ```
2. **最終完了ゲート（コミット・PR 作成前に必須）**:
   - 実装・仕様書更新の完了後、[loop_engineering_rules.md](../../rules/loop_engineering_rules.md) Section 1 に従い `-Full` モードで **全 10 ゲート（Gate 10 原典保護含む）** を実行し、終了コード `0` および `.agent_build/` 非残留を確認する（製品 `*.csproj` や外部アセット／モデル定義変更時は `THIRD-PARTY-NOTICES.md` の更新要否も反映する。明示的に最新取得する場合は `-FetchBase` を併用）。
   ```powershell
   .\tools\verify_loop.ps1 -Full -BaseBranch "<BaseBranch>" -PreferOriginBase -JsonOut ".agent_logs\verify_issue_<Issue番号>.json"
   ```

### Phase 3: 原因分析・修正反復
- Phase 2 が失敗（終了コード非 `0`）した場合、標準出力および `.agent_logs/verify_*.json` から失敗ゲート・エラー原因を特定し、**失敗したゲートのみを的確に修正**して Phase 2 を再実行する。
- Verifier 保護（テスト改ざん・基準緩和禁止）および停止条件・エスカレーション基準（同一失敗連続 3 回・実装ループ最大 10 回・要判断時）は [loop_engineering_rules.md](../../rules/loop_engineering_rules.md) Section 2〜3 を厳守する。

### Phase 4: 分割コミット・最新化同期・PR 作成・独立エージェントレビュー起動
1. `create-pr-from-issue` スキルおよび `git_operation_rules.md` に従い、レイヤー・責務・変更種別ごとにファイルを指定して分割コミットする（`git add .` による巨大単一コミットは禁止）。
   - コミットメッセージ形式: `<Type>: <Emoji> #<Issue番号> <現在形の日本語Subject>`（Type は必ず小文字）
   - コミット後・Push 前に **`python tools/check_commit_messages.py --base "<BaseBranch>" --prefer-origin-base`** を実行し、全コミットが規約エラー 0 件（違反がある場合は Push 前に `git commit --amend` 等で修正）であることを確認する。
   - コミット後、`git log origin/<BaseBranch>..HEAD --stat`（または `git log <BaseBranch>..HEAD --stat`）で粒度の偏りがないか確認する。
2. **PR 作成前の `origin/<BaseBranch>` 最新化と自動コンフリクト解消プロトコル**:
   - 未コミット変更がない状態で `.\tools\sync_branch.ps1 -BaseBranch "<BaseBranch>" -Json` を実行し、結果に応じて対応する（自動解消許可範囲とエスカレーション境界の正本: [loop_engineering_rules.md](../../rules/loop_engineering_rules.md) Section 4）：
     - `UP_TO_DATE`（終了コード `0`）: そのまま Push・PR 作成へ進む。
     - `MERGED`（終了コード `0`）: `.\tools\verify_loop.ps1 -Full -BaseBranch "<BaseBranch>" -PreferOriginBase -JsonOut ".agent_logs\verify_final_<Issue番号>.json"` で全 10 ゲート合格を再確認してから Push する。
     - `CONFLICT`（終了コード `2`）: 自動解消許可範囲であれば解消・ステージングし、**マージコミット確定前（`MERGE_HEAD` 保持状態）に** `verify_loop.ps1 -Full` 合格を確認して `git commit --no-edit` で確定する。ロジック衝突または再検証連続 2 回失敗時は直ちに `.\tools\sync_branch.ps1 -BaseBranch "<BaseBranch>" -Abort -Json` でロールバックしユーザーへエスカレーションする。
3. リモートへプッシュし、`gh pr create --base "<BaseBranch>" --title "[種別] ..." --body-file <一時ファイル>` で PR を作成する（通常 Issue は `--base develop`、Epic 子 Issue は `--base epic/<Epic番号>-<説明>`。一時ファイルは [issue_pr_rules.md](../../rules/issue_pr_rules.md) Section 3 に従い `@'...'@` またはリテラル書き込みで UTF-8 出力し、使用後に削除）。
   - PR 本文には **`Closes #<Issue番号>`（必須、1 行 1 件。単一 PR・子 Issue PR ともに対象 Issue を明記し、免除時は `No-Issue: <理由>` を記載）**、概要、対応内容、検証結果、仕様書同期結果、**ライセンス記載更新要否の確認結果（`THIRD-PARTY-NOTICES.md` 更新有無または更新不要の理由、`check_license_sync.py` 結果）**、スコープ差分を記載する（テンプレート: `.github/PULL_REQUEST_TEMPLATE.md`）。
4. **独立エージェントによる公式 PR レビュー実行（コンテキスト分離）**:
   - [loop_engineering_rules.md](../../rules/loop_engineering_rules.md) Section 5 に従い、実装エージェント自身は公式 PR レビューを投稿せず、ユーザーから停止指示がない限り実装履歴を引き継がない新規の独立サブエージェント（`invoke_subagent` 等）で `review-pr` を実行する。
   - 独立サブエージェントへは PR 番号・関連 Issue 番号・Base ブランチ・重点確認観点のみを渡し、**「親リポジトリでの `git checkout`・ファイル変更禁止、対象ワークツリー（`.agent_worktrees/issue-<Issue番号>`）または `gh pr diff` のみ参照」**を必ず指示する。
   - PR マージ完了後（または作業中断時）は、親リポジトリルートへ戻ったうえで `.\tools\worktree_manager.ps1 -Action remove -IssueNumber <Issue番号> -Force -Json` により専用ワークツリーおよび `.agent_build/` を速やかにクリーンアップする。

### Phase 5: PR レビュー指摘対応・マージ前追従同期ループ
独立エージェント（または人間のレビュアー）から PR にレビューコメントが投稿された後、以下のループを収束するまで反復する（最大 5 往復）：
1. `address-pr-review` スキルの手順に従い、レビュー総評・全インラインコメント・通常コメントを取得し、コードベースと照合して妥当性を判定する（妥当 / 一部妥当・代替案 / 妥当でない・スコープ外）。
2. 妥当と判定した指摘を修正し、必要に応じて単体テスト・仕様書を更新する。
3. **`.\tools\verify_loop.ps1 -Full -BaseBranch "<BaseBranch>" -PreferOriginBase -JsonOut ".agent_logs\verify_review.json"` を実行**し、全 10 ゲート合格（終了コード `0`）を確認する。
4. 対応単位ごとに分割コミットし、Push 前に `python tools/check_commit_messages.py --base "<BaseBranch>" --prefer-origin-base` で追加コミットを含む全コミットの規約エラー 0 件を確認したうえで通常プッシュ（`git push origin <ブランチ名>`、`--force` 禁止）を行う。
5. 各インラインコメントへの個別返信（判定結果・修正内容・コミットハッシュ）および総括コメントを投稿し、必要なら PR 本文を更新する。
6. `git status -sb` と `git log origin/<ブランチ名>..HEAD --oneline` が空であることを確認したうえで、**再度独立エージェントへ再レビューを依頼する**。
   - **2 回目以降の再レビューで指摘が 0 件の場合でも、必ず「指摘解消確認・新規指摘なし・LGTM（マージ可能）」のレビューコメントを PR へ投稿**させ、それをもって収束（Phase 6 へ遷移）とする。
7. **マージ前の追従同期（他並列 PR の先行マージにより `BEHIND` / `CONFLICTING` となった場合）**:
   - `.\tools\sync_branch.ps1 -BaseBranch "<BaseBranch>" -Json` を実行して最新の `origin/<BaseBranch>` を非破壊マージで取り込む（`CONFLICT` 時は Phase 4 手順 2 の自動コンフリクト解消プロトコルまたは `-Abort` エスカレーションを適用）。
   - マージコミットが生成された場合は、必ず `.\tools\verify_loop.ps1 -Full -BaseBranch "<BaseBranch>" -PreferOriginBase` の全 10 ゲート合格を確認したうえで通常 Push し、マージ可能なクリーン状態を保証する。

### Phase 6: 振り返り・改善ループ（メタ改善）
PR の全指摘が解消・完了（または安全停止）したタイミングで、[loop_engineering_rules.md](../../rules/loop_engineering_rules.md) Section 6（足切り基準・重複確認・ハイブリッド集約・`要確認` ステータス分離・ハイブリッド棚卸し）に従って振り返りを実施する：
1. **ループ実績サマリと改善候補の抽出**:
   - イテレーション回数・詰まったゲート・手戻り要因・ライセンス記載確認結果・今回触った範囲で気づいた明確な陳腐化／重複メモを整理する（全量横断棚卸しは節目で [audit-loop-infra](../audit-loop-infra/SKILL.md) を使用）。
   - **`run-epic-loop` 配下の子 Issue 実行時**はここで `#371` へ個別起票・追記せず、振り返り知見を親オーケストレーターへ引き継ぐ。
2. **単独 Issue 実行時の `#371` 要確認集約**:
   - `loop_engineering_rules.md` Section 6 の足切り基準および `gh issue view 371`・`gh issue list --state all`・現行 `.agents/` / `tools/` との重複確認を通過した有効候補のみ、**推奨度（高／中／低）** と **見送り時の影響（1 行）** を添えてハイブリッド集約する（推奨度高は `generate-detailed-issue` で `要確認` サブ Issue 起票＋`#371` 追記、推奨度中〜低は `#371`「要確認候補」へ 1 行追記。`.agents/` / `tools/` の無断直接改変は禁止）。
   - GitHub Issue の新規作成・更新時は [issue_pr_rules.md](../../rules/issue_pr_rules.md) Section 3 に従い UTF-8 一時ファイル＋`--body-file` で実行し、使用後に削除する。
3. **ユーザーへの最終報告**:
   - ループ実績サマリ、`#371` へ追加した要確認事項一覧（推奨度・見送り時の影響付き）、スキップ項目（根拠付き）、または新規候補 0 件の旨を明記して報告する。

---

## 完了チェックリスト
- [ ] Phase 0 で Done 定義・対象ベースブランチ（通常は `develop`、Epic 子 Issue は統合ブランチ）を確定し、既定の専用ワークツリー（`.agent_worktrees/issue-<Issue番号>`）上で親リポジトリ直下に干渉せず作業した
- [ ] 新規 JSON 永続化リポジトリ／データファイルを追加した場合、必須連動 4 点セット（動的パス解決・DI 登録／`DataDirectoryMigrationService.DefaultManagedFileNames`／`MainViewModel.ReloadDataAfterDirectoryChange()`／`JsonRepositoryConcurrencyAndDiTests` および専用リポジトリテスト）を漏れなく確認した
- [ ] テストの追加・更新時に古典学派基準に沿った `[Trait("Category", "Unit")]` / `[Trait("Category", "Integration")]` の必須付与（`check_test_traits.py` 合格）を確認し、既存テストファイルは `edit_file` 等による追記優先で誤削除・上書きがないことを `git diff` 等で確認した
- [ ] Verifier 保護（テスト改ざん・基準緩和なし）と停止条件を順守した
- [ ] 最終ゲートとして `.\tools\verify_loop.ps1 -Full -BaseBranch "<BaseBranch>" -PreferOriginBase` が終了コード `0`（全 10 ゲート合格・Gate 10 原典保護含む）で通過し、`.agent_build/` が残留していない
- [ ] パッケージ・外部モデル・外部素材の変更有無を確認し、`THIRD-PARTY-NOTICES.md` のライセンス記載更新要否（更新または更新不要の理由）を PR 本文へ明記した
- [ ] 意味のある単位で分割コミットし、対象ベースブランチ（`develop` または Epic 統合ブランチ）向けに PR を作成した
- [ ] 公式 PR レビューは独立エージェント（サブエージェント / 別セッション）で実施し、コンテキスト分離を守った
- [ ] レビュー指摘対応後、全コメント返信・再レビューでの指摘 0 件コメント確認・リモート同期・作業ツリークリーンを確認した
- [ ] Phase 6 で振り返り候補（スリム化・重複統合観点含む）の足切り・重複／対応済み確認を行い、単独 Issue 実行時はハイブリッド基準で `#371` へ `要確認` 集約（Epic 子 Issue 実行時は親オーケストレーターへ引き継ぎ）したうえで最終報告した
