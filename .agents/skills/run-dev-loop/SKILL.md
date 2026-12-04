---
name: run-dev-loop
description: Issue 着手から実装・統合検証（tools/verify_loop.ps1）・修正反復・分割コミット・PR 作成・独立エージェントによる PR レビュー（review-pr）・指摘対応（address-pr-review）・再レビュー収束・振り返り改善ループまでを一気通貫で自律反復する標準開発ワークフロースキル。/goal 等と組み合わせて Issue 対応を一貫推進する際に使用する。
---

# 自律開発ループ実行スキル (run-dev-loop)

このスキルは、Audio Effector リポジトリにおいて **Issue 着手から PR 作成・独立エージェントによる PR レビュー・指摘対応・収束・改善ループまで** を、安全・高速・再現可能に一気通貫で自律反復するための標準ワークフローを定義します。

本スキルを実行する際は、必ず以下の前提ルールおよび連携スキルを遵守してください：
- **必須ルール**: `.agents/rules/loop_engineering_rules.md`（Verifier 保護・停止条件・ロールバック・コンテキスト分離・改善ループ・並列運用基準）
- **関連ルール**: `.agents/rules/branch_operation_rules.md`, `git_operation_rules.md`, `build_rules.md`, `test_rules.md`, `issue_pr_rules.md`
- **連携ツール**: `tools/verify_loop.ps1`, `tools/worktree_manager.ps1`, `tools/sync_branch.ps1`
- **連携スキル**: `create-pr-from-issue`, `review-pr`, `address-pr-review`, `sync-specs`, `check-equivalence`, `generate-detailed-issue`（※公式 PR レビュー `review-pr` は実装履歴を引き継がない独立サブエージェントまたは別セッションで実施）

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
1. 対象 Issue の内容を `gh issue view <Issue番号>` で読み込み、関連コード・設計書（`設計/`）を調査する。
2. 以下の **Done 定義** を作業開始時に明確化する：
   - 対象ベースブランチ `<BaseBranch>`: 通常 Issue は `develop`、Epic 配下の子 Issue は当該 Epic の統合ブランチ（`epic/<Epic番号>-<説明>`）
   - 受け入れ条件（Issue の期待される動作チェックリスト）
   - 変更対象レイヤーと単体テスト対象範囲
   - 更新が必要な仕様書（`python tools/check_spec_sync.py --files ...` で事前確認）
   - 停止条件（同一原因の連続失敗 3 回、実装ループ最大 10 回、レビュー対応最大 5 往復）
3. 最新の `<BaseBranch>`（通常は `develop` / `origin/develop`、Epic 子 Issue は `epic/<Epic番号>-<説明>` / `origin/epic/<Epic番号>-<説明>`）から命名規則（`<Type>/<Issue番号>-<簡潔な説明>`）に従って作業環境を準備する（複数セッション同時稼働時の衝突防止のため、**専用ワークツリーモードを既定**とする）：
   - **専用ワークツリーモード（既定：単一 Issue・Epic 順次／並列実行共通）**:
     - ブランチ作成前に `.agents/rules/branch_operation_rules.md` の許可 `<Type>` 一覧（標準: `feat|fix|docs|refactor|test|chore`、許容: `style|feature`）を確認し、`[パフォーマンス改善]`・`[UI改修]`・`[機能改善]` 等でも `perf/*` 等の未許可 Type を使わず推奨 Type（`fix/*` または `feat/*` 等）を選定する。
     - 作成前に親リポジトリの `git status -sb`・`git worktree list` を確認し、他セッション稼働や未コミット変更へ干渉しないことを確認する（親リポジトリでの `git checkout` は行わない）。
     - `tools/worktree_manager.ps1` を用いて `.agent_worktrees/issue-<Issue番号>` を作成し（最大 3 並列上限ガード付き）、以降の全作業・コマンド実行・検証ログ出力（`.agent_logs/verify_issue_<Issue番号>.json`）はそのワークツリー内で行う。親リポジトリ直下・他ワークツリー、および `.agent_logs/epic_<番号>_state.json` は変更しない。
     ```powershell
     git status -sb
     git worktree list
     .\tools\worktree_manager.ps1 -Action create -IssueNumber <Issue番号> -BranchName "<Type>/<Issue番号>-<説明>" -BaseBranch "<BaseBranch>" -Json
     if ($?) { Set-Location -LiteralPath ".agent_worktrees\issue-<Issue番号>" }
     ```
   - **親リポジトリ直下モード（例外フォールバック：他セッション非稼働が確実かつユーザー明示指定時のみ）**:
     - 他セッションが稼働していないことが確実であり、親リポジトリに未コミット変更がなく、かつユーザーが親リポジトリ直下での直接作業を明示指定した場合に限り使用する。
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
2. `test_rules.md` に準拠した単体テスト（4 層対称配置、`sut` 命名、AAA コメント、日本語テスト名・XML コメント、`using` 破棄、STA スレッドの `InvokeShutdown()`）を追加・更新する。
   - **既存テストファイルの事前確認・追記優先ガード（上書き禁止）**:
     - 単体テストを追加・更新する前に、必ず該当テストファイル（例: `AudioEffector.Domain.Tests/Entities/<ClassName>Tests.cs` 等）の存在有無を事前確認し、存在する場合は内容を読み込んで把握する。
     - 既存テストファイルが存在する場合、`write_file(Overwrite: true)` 等によるファイル全体の新規上書きは**禁止**とし、`edit_file` 等を用いて既存テストケースを保全したまま追記・更新すること（既存の回帰・後方互換性テストの誤欠落を防止する）。
     - テスト編集後・コミット前に `git diff` 等で既存テストケースが誤って削除・上書きされていないことを確認する。
3. 仕様・UI・永続化・アーキテクチャ境界に変更が生じる場合は、該当する `設計/` 配下の仕様書も更新する（必要に応じて `sync-specs` スキルを参照）。

### Phase 2: 統合検証（`tools/verify_loop.ps1`）
1. **途中イテレーション（高速ループ）**:
   - 実装途中の動作確認では、`-SkipSpecSync` や `-TestFilter` を併用して高速にフィードバックを得る。
   ```powershell
   .\tools\verify_loop.ps1 -BaseBranch "<BaseBranch>" -SkipSpecSync -TestFilter "<対象テストフィルタ>" -JsonOut ".agent_logs\verify_iter.json"
   ```
2. **最終完了ゲート（コミット・PR 作成前に必須）**:
   - 実装と仕様書更新が完了したら、必ず `-Full` モードで全 7 ゲート（隔離ビルド・全単体テスト・仕様書同期・XAML 等価性・Python ツール単体テスト・サードパーティライセンス記載同期 `tools/check_license_sync.py`・コミットメッセージ規約検証 `tools/check_commit_messages.py`）を実行し、終了コード `0` を確認する。
   - 製品 `*.csproj` への `<PackageReference>` 追加・バージョン更新、外部アセット追加、またはモデルダウンロード定義変更を伴う場合は、`THIRD-PARTY-NOTICES.md` のライセンス記載更新要否を必ず確認・反映する。
   - 並列ワークツリー実行時は `origin/<BaseBranch>` が比較ベースとして自動優先され、Gate 1 ビルド工程は名前付き Mutex により他ワークツリーと安全に直列化される。明示的に `origin/<BaseBranch>` を最新取得したい場合は `-PreferOriginBase -FetchBase` を併用する。
   ```powershell
   .\tools\verify_loop.ps1 -Full -BaseBranch "<BaseBranch>" -PreferOriginBase -JsonOut ".agent_logs\verify_issue_<Issue番号>.json"
   ```
   - 検証完了後、`.agent_build/` が残留していないことを確認する。

### Phase 3: 原因分析・修正反復
- Phase 2 が失敗（終了コード非 `0`）した場合、標準出力および `.agent_logs/verify_*.json` から失敗ゲート・エラー原因を特定し、**失敗したゲートのみを的確に修正**して Phase 2 を再実行する。
- **厳守事項（`loop_engineering_rules.md`）**:
  - テスト削除・`Skip` 化・アサーション弱体化・`verify_loop.ps1` の基準緩和は**絶対に行わない**。
  - **同一原因の失敗が連続 3 回**、または**実装ループが 10 回**に達した場合は直ちに安全停止し、原因仮説・試した対策・選択肢を添えてユーザーへ報告する。
  - 要件や仕様の判断が必要な場合も無理に進めず安全停止して確認する。

### Phase 4: 分割コミット・最新化同期・PR 作成・独立エージェントレビュー起動
1. `create-pr-from-issue` スキルおよび `git_operation_rules.md` に従い、レイヤー・責務・変更種別ごとにファイルを指定して分割コミットする（`git add .` による巨大単一コミットは禁止）。
   - コミットメッセージ形式: `<Type>: <Emoji> #<Issue番号> <現在形の日本語Subject>`（Type は必ず小文字）
   - コミット後・Push 前に **`python tools/check_commit_messages.py --base "<BaseBranch>" --prefer-origin-base`** を実行し、全コミットが規約エラー 0 件（違反がある場合は Push 前に `git commit --amend` 等で修正）であることを確認する。
   - コミット後、`git log origin/<BaseBranch>..HEAD --stat`（または `git log <BaseBranch>..HEAD --stat`）で粒度の偏りがないか確認する。
2. **PR 作成前の `origin/<BaseBranch>` 最新化と自動コンフリクト解消プロトコル**:
   - 未コミット変更がない状態で `.\tools\sync_branch.ps1 -BaseBranch "<BaseBranch>" -Json` を実行し、最新の `origin/<BaseBranch>` への非破壊追従を確認・実施する。
   - `status: "UP_TO_DATE"`（終了コード `0`）: そのまま Push・PR 作成へ進む。
   - `status: "MERGED"`（終了コード `0`）: 取り込み差分を含めて `.\tools\verify_loop.ps1 -Full -BaseBranch "<BaseBranch>" -PreferOriginBase -JsonOut ".agent_logs\verify_final_<Issue番号>.json"` を再実行し、全 7 ゲート合格（終了コード `0`）を確認してから Push へ進む。
   - `status: "CONFLICT"`（終了コード `2`）: `conflict_files` を確認し、`loop_engineering_rules.md` Section 4 の基準に従って対応する：
     - **自動解消許可範囲**（`using` 追記、`.csproj` / `spec_map.json` / DI 登録 / テストの独立追記等）であればコンフリクトを解消・ステージングし、**マージコミット確定前（`MERGE_HEAD` 保持状態）に** `.\tools\verify_loop.ps1 -Full -BaseBranch "<BaseBranch>" -PreferOriginBase` を実行する。全 7 ゲート合格（終了コード `0`）を確認したうえで `git commit --no-edit` によりマージコミットを確定する。
     - **ロジック・設計判断衝突、または解消後の再検証が連続 2 回失敗した場合**は、マージコミットを行わず直ちに `.\tools\sync_branch.ps1 -BaseBranch "<BaseBranch>" -Abort -Json` でロールバックし、コンフリクトファイル一覧と論点を添えてユーザーへ安全停止・エスカレーションする。
3. リモートへプッシュし、`gh pr create --base "<BaseBranch>" --title "[種別] ..." --body-file <一時ファイル>` で PR を作成する（通常 Issue は `--base develop`、Epic 子 Issue は `--base epic/<Epic番号>-<説明>`。一時ファイルは [issue_pr_rules.md](../../rules/issue_pr_rules.md) Section 3 に従い PowerShell の `@'...'@` またはリテラル書き込みで UTF-8 出力し、使用後に削除）。
   - PR 本文には `Closes #<Issue番号>`、概要、対応内容、検証結果、仕様書同期結果、**ライセンス記載更新要否の確認結果（`THIRD-PARTY-NOTICES.md` 更新有無または更新不要の理由、`check_license_sync.py` 結果）**、スコープ差分を記載する。
4. **独立エージェントによる公式 PR レビュー実行（コンテキスト分離の原則）**:
   - 確証バイアス防止のため、**実装エージェント自身で公式の PR レビューコメント投稿（`review-pr`）を行わない**。
   - ユーザーから明示的な停止指示がない限り、PR 作成後に作業を止めず、**実装履歴を引き継がない新規の独立サブエージェント**（`invoke_subagent` 等）を起動して `review-pr` を実行し、PR へ公式レビューを投稿させる。
   - 独立サブエージェントへは PR 番号・関連 Issue 番号・Base ブランチ（Epic 子 Issue の場合は統合ブランチ名）・重点確認観点のみを渡し、実装側の主観や前提は引き継がないこと。また、**「親リポジトリでの `git checkout`・ファイル変更禁止、対象ワークツリー（`.agent_worktrees/issue-<Issue番号>`）または `gh pr diff` のみ参照」**を必ず指示すること。
   - PR マージ完了後（または作業中断時）は、親リポジトリルートへ戻ったうえで `.\tools\worktree_manager.ps1 -Action remove -IssueNumber <Issue番号> -Force -Json` により専用ワークツリーおよび `.agent_build/` を速やかにクリーンアップする。

### Phase 5: PR レビュー指摘対応・マージ前追従同期ループ
独立エージェント（または人間のレビュアー）から PR にレビューコメントが投稿された後、以下のループを収束するまで反復する（最大 5 往復）：
1. `address-pr-review` スキルの手順に従い、レビュー総評・全インラインコメント・通常コメントを取得し、コードベースと照合して妥当性を判定する（妥当 / 一部妥当・代替案 / 妥当でない・スコープ外）。
2. 妥当と判定した指摘を修正し、必要に応じて単体テスト・仕様書を更新する。
3. **`.\tools\verify_loop.ps1 -Full -BaseBranch "<BaseBranch>" -PreferOriginBase -JsonOut ".agent_logs\verify_review.json"` を実行**し、全 7 ゲート合格（終了コード `0`）を確認する。
4. 対応単位ごとに分割コミットし、Push 前に `python tools/check_commit_messages.py --base "<BaseBranch>" --prefer-origin-base` で追加コミットを含む全コミットの規約エラー 0 件を確認したうえで通常プッシュ（`git push origin <ブランチ名>`、`--force` 禁止）を行う。
5. 各インラインコメントへの個別返信（判定結果・修正内容・コミットハッシュ）および総括コメントを投稿し、必要なら PR 本文を更新する。
6. `git status -sb` と `git log origin/<ブランチ名>..HEAD --oneline` が空であることを確認したうえで、**再度独立エージェントへ再レビューを依頼する**。
   - **2 回目以降の再レビューで指摘が 0 件の場合でも、必ず「指摘解消確認・新規指摘なし・LGTM（マージ可能）」のレビューコメントを PR へ投稿**させ、それをもって収束（Phase 6 へ遷移）とする。
7. **マージ前の追従同期（他並列 PR の先行マージにより `BEHIND` / `CONFLICTING` となった場合）**:
   - `.\tools\sync_branch.ps1 -BaseBranch "<BaseBranch>" -Json` を実行して最新の `origin/<BaseBranch>` を非破壊マージで取り込む（`CONFLICT` 時は Phase 4 手順 2 の自動コンフリクト解消プロトコルまたは `-Abort` エスカレーションを適用）。
   - マージコミットが生成された場合は、必ず `.\tools\verify_loop.ps1 -Full -BaseBranch "<BaseBranch>" -PreferOriginBase` の全 7 ゲート合格を確認したうえで通常 Push し、マージ可能なクリーン状態を保証する。

### Phase 6: 振り返り・改善ループ（メタ改善）
PR の全指摘が解消・完了（または安全停止）したタイミングで、`loop_engineering_rules.md` Section 6 に従い振り返りおよび親 Epic `#371` への要確認集約を実施する：
1. **ループ実績サマリと改善候補の抽出**:
   - イテレーション回数、詰まったゲート、修正に要した手戻り要因、パッケージ／外部モデル／外部素材変更に伴うライセンス記載（`THIRD-PARTY-NOTICES.md`）更新要否の確認結果を整理する。
   - 再発防止・基盤改善候補（今回触った範囲で気づいた明確な陳腐化・重複メモを含む）を抽出する。なお、全量横断の棚卸しは毎ループでは行わず、ユーザー指示または `#371` 改善 Round の節目に [audit-loop-infra](../audit-loop-infra/SKILL.md) で実施する（ハイブリッド運用）。
   - ※ **`run-epic-loop` 配下の子 Issue として実行された場合**は、ここで `#371` への個別起票・追記を行わず、抽出した振り返り知見を親オーケストレーターへ引き継ぐ（`run-epic-loop` Phase 4 の Epic 横断振り返りで一括トリアージする）。
2. **足切り・重複・対応済みチェック（単独 Issue 実行時）**:
   - 抽出した候補ごとに、`loop_engineering_rules.md` Section 6 の **足切り基準**（静的解析アナライザや既存自動テストで即検知可能な個別事象、特定 1 画面・1 機能固有の局所的知見は対象外）を適用する。
   - 残った候補について、`gh issue view 371`（`#371` 本文の既存子 Issue・要確認候補・見送り履歴）、`gh issue list --state all`（既存・類似 Issue）、および現行の `.agents/rules/`・`.agents/skills/`・`tools/` と照合し、既に起票済み・対応済み・見送り済みの候補はスルーする。
3. **`#371` へのハイブリッド集約（要確認運用）**:
   - 残った有効候補について、**推奨度（高／中／低）** と **見送り時の影響（1 行）** を整理し、以下のハイブリッド基準に従って `#371` へ集約する（本ループのスコープ外で `.agents/rules/`・`.agents/skills/`・`tools/` を無断で直接改変しないこと）：
     - **推奨度：高（実害・自動検証の明確な穴がある項目）**: `generate-detailed-issue` スキルの規約に従って `#371` 配下のサブ Issue を起票し、状態を **`要確認`**（確定タスク `未着手` とは分離し、ユーザー承認まで自動着手禁止）として `#371` 本文へ追記する。
     - **推奨度：中〜低（ルール・スキルへの軽い追記提案や要判断事項）**: サブ Issue は起票せず、`#371` 本文の「要確認候補（トリアージ待ち）」セクションへ 1 行サマリ（推奨度・見送り時の影響付き）として追記する。
   - PowerShell 5.1 環境での文字化け・バッククォート制御文字展開を防ぐため、GitHub Issue の新規作成・本文更新時は [issue_pr_rules.md](../../rules/issue_pr_rules.md) Section 3 に従い、`@'...'@` またはリテラル書き込みで UTF-8 一時ファイルへ書き出して `--body-file` で渡し、実行後に一時ファイルを削除する。
4. **ユーザーへの最終報告**:
   - ループ実績サマリに加え、新規起票した `要確認` サブ Issue／`#371` 要確認候補へ追記した一覧（推奨度・見送り時の影響付き）、スキップした項目（足切り・重複・対応済み・見送り済みの根拠付き）、または有効な新規候補がない旨を明記し、ユーザーの確認を促す。

---

## 完了チェックリスト
- [ ] Phase 0 で Done 定義・対象ベースブランチ（通常は `develop`、Epic 子 Issue は統合ブランチ）を確定し、既定の専用ワークツリー（`.agent_worktrees/issue-<Issue番号>`）上で親リポジトリ直下に干渉せず作業した
- [ ] 新規 JSON 永続化リポジトリ／データファイルを追加した場合、必須連動 4 点セット（動的パス解決・DI 登録／`DataDirectoryMigrationService.DefaultManagedFileNames`／`MainViewModel.ReloadDataAfterDirectoryChange()`／`JsonRepositoryConcurrencyAndDiTests` および専用リポジトリテスト）を漏れなく確認した
- [ ] 単体テストの追加・更新時に既存テストファイルの存在を事前確認し、`edit_file` 等による追記優先で既存テストケースが誤って削除・上書きされていないことを `git diff` 等で確認した
- [ ] Verifier 保護（テスト改ざん・基準緩和なし）と停止条件を順守した
- [ ] 最終ゲートとして `.\tools\verify_loop.ps1 -Full -BaseBranch "<BaseBranch>" -PreferOriginBase` が終了コード `0`（全 7 ゲート合格）で通過し、`.agent_build/` が残留していない
- [ ] パッケージ・外部モデル・外部素材の変更有無を確認し、`THIRD-PARTY-NOTICES.md` のライセンス記載更新要否（更新または更新不要の理由）を PR 本文へ明記した
- [ ] 意味のある単位で分割コミットし、対象ベースブランチ（`develop` または Epic 統合ブランチ）向けに PR を作成した
- [ ] 公式 PR レビューは独立エージェント（サブエージェント / 別セッション）で実施し、コンテキスト分離を守った
- [ ] レビュー指摘対応後、全コメント返信・再レビューでの指摘 0 件コメント確認・リモート同期・作業ツリークリーンを確認した
- [ ] Phase 6 で振り返り候補（スリム化・重複統合観点含む）の足切り・重複／対応済み確認を行い、単独 Issue 実行時はハイブリッド基準で `#371` へ `要確認` 集約（Epic 子 Issue 実行時は親オーケストレーターへ引き継ぎ）したうえで最終報告した
