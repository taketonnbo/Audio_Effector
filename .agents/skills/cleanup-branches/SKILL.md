---
name: cleanup-branches
description: origin/develop・worktree・GitHub PR 状態と照合してマージ済みの不要なローカル／リモートブランチを安全に削除し、ローカル develop を最新化するスキル。ブランチの整理・マージ済みブランチの一括削除・不要ブランチの棚卸しを依頼された際に使用する。
---

# ブランチ整理・マージ済みブランチ削除スキル (cleanup-branches)

このスキルは、Audio Effector リポジトリのローカルブランチおよびリモートブランチ（`origin`）を `origin/develop`・worktree・GitHub PR 状態と照合し、**保護すべきブランチを一切傷つけずにマージ済み不要ブランチを安全に整理する**ための標準手順を定義します。

本リポジトリは [branch_operation_rules.md](../../rules/branch_operation_rules.md) に基づき、開発の統合先を **`develop`（`origin/develop`）**、Epic 統合用ブランチを **`epic/*`** として運用しています。そのため、マージ済み判定は常に **`origin/develop` を基準** に実施します。

---

## 安全ガード（厳守事項）

1. **保護ブランチは絶対に削除しない**:
   - `main`・`develop`（および `origin/HEAD`）
   - 現在チェックアウト中のブランチ（メイン worktree および `.agent_worktrees/*` を含む **全 worktree** でチェックアウト中のブランチ）
   - GitHub 上の **Open PR** の `headRefName` および `baseRefName` に該当するブランチ（レビュー待ち PR や進行中 Epic 統合ブランチ `epic/*` 等）
2. **マージ済み判定は `git merge-base --is-ancestor <ref> origin/develop` で厳密検証する**:
   - `git branch -d` は現在の `HEAD`（`develop` 以外の可能性あり）を基準に判定するため、削除直前に必ず `git merge-base --is-ancestor <ref> origin/develop` が終了コード `0` であることを確認する。
   - `gh pr list --state open` の取得に失敗した場合は、Open PR 保護が不完全になるため削除を実行せずユーザーへ報告して停止する。
3. **削除範囲・未マージブランチの扱いは事前にユーザー確認を取る**:
   - リモートブランチ（`origin/*`）の削除および未マージブランチ（CLOSED 未マージ PR・PR 未作成・Squash マージ疑い等）の削除は、ユーザーが初回依頼で明示指定していない限り、必ず現状サマリーを提示したうえで `ask_question` 等で確認を取ってから実行する。
4. **未コミット変更や作業ツリーを破壊しない**:
   - ブランチ切り替え（`git checkout`）は不要。ローカル `develop` の最新化も、他ブランチをチェックアウトしたまま `git fetch origin develop:develop`（fast-forward のみ）で安全に行う。

---

## ワークフロー手順

### Step 1: リモート同期と読み取り専用監査スクリプトの実行

1. まずリモート参照を最新化し、リモート上で既に削除済みの追跡参照を整理します（作業ブランチは切り替え不要）。
   ```powershell
   git fetch --all --prune
   ```
2. 同梱の読み取り専用監査スクリプト [audit_branches.py](./scripts/audit_branches.py) を実行し、全ローカル／リモートブランチ・worktree・Open PR・未マージブランチの関連 PR 履歴を一括分類します。
   ```powershell
   python .agents/skills/cleanup-branches/scripts/audit_branches.py
   ```
   - 機械処理が必要な場合は `--json` または `--json-out <一時ファイルパス>`（UTF-8 BOM なし出力）も利用できます。

監査スクリプトは以下の 4 区分と `develop` 同期状態を出力します。

| 区分 | 判定基準 | 扱い |
| :--- | :--- | :--- |
| **[A] 保護対象** | `main` / `develop` / チェックアウト中（全 worktree 含む）/ Open PR の head・base | **削除禁止（必ず保持）** |
| **[B] マージ済み（ローカル）** | `origin/develop` の祖先かつ [A] 以外 | ローカル削除候補 |
| **[C] マージ済み（リモート）** | `origin/develop` の祖先かつ [A] 以外 | リモート削除候補 |
| **[D] 未マージ（要確認）** | `origin/develop` の祖先ではなく [A] 以外（CLOSED PR / PR なし / Squash マージ済み疑い等） | 既定では保持（ユーザー明示承認時のみ削除） |

- `[B]`・`[C]`・`[D]` がいずれも 0 件で、ローカル `develop` も最新であれば、その旨を報告して終了します。

---

### Step 2: ユーザーへ現状サマリーを提示し削除方針を確認

ユーザーが初回メッセージで「ローカルのみ／リモートも含める」「未マージの扱い」を明示していない場合は、以下を簡潔に提示して確認します。

- 保持するブランチ（[A] の一覧と理由：Open PR 番号、worktree パス等）
- マージ済み削除候補の件数（ローカル [B] 件数・リモート [C] 件数）とローカル `develop` の遅れ件数
- 未マージ要確認ブランチ（[D]）の一覧（最終コミット日・関連 PR 状態：PR なし / CLOSED / Squash マージ済み疑い）

確認事項の例（`ask_question` 推奨）：
1. **マージ済みブランチの削除範囲**:
   - ローカルとリモートの両方を削除し、ローカル `develop` も最新化する（推奨）
   - ローカルのみ削除し、ローカル `develop` を最新化する（リモートは残す）
2. **未マージ要確認ブランチ（[D]）が存在する場合の扱い**:
   - 残す（マージ済みのみ削除する）（推奨）
   - 指定したブランチ（または全件）も削除する

---

### Step 3: ローカル `develop` の最新化とマージ済みローカルブランチ削除

1. **ローカル `develop` の最新化（behind > 0 の場合）**:
   - 現在 `develop` 以外のブランチにいる場合（かつ他 worktree で `develop` を使用していない場合）：
     ```powershell
     git fetch origin develop:develop
     ```
   - 現在 `develop` をチェックアウト中の場合：
     ```powershell
     git pull --ff-only origin develop
     ```
   - ※ローカル `develop` が `ahead > 0` で fast-forward できない場合は無理に書き換えず、ユーザーへ報告する。
2. **マージ済みローカルブランチ（[B]）の安全削除**:
   - 保護リスト（[A] および残置指定の [D]）を明示的に除外したうえで、1 件ずつ `git merge-base --is-ancestor <branch> origin/develop` を再検証して削除します。
   ```powershell
   $protected = @('main', 'develop') # + Step 1 の [A] および残置する [D]
   $targets = git branch --merged origin/develop --format='%(refname:short)' |
     Where-Object { $_ -and ($protected -notcontains $_) }

   foreach ($b in $targets) {
     git merge-base --is-ancestor $b origin/develop
     if ($LASTEXITCODE -eq 0) {
       git branch -d $b
       if ($LASTEXITCODE -ne 0) {
         # 現在 HEAD が develop 以外にいることで -d が拒否された場合のみ、
         # 直前の origin/develop 祖先チェック通過済みであることを条件に -D を実行
         git branch -D $b
       }
     } else {
       Write-Error "Safety abort: $b is not an ancestor of origin/develop"
     }
   }
   ```

---

### Step 4: マージ済みリモートブランチ削除（承認時）

リモート削除が承認された場合、保護リスト除外および `git merge-base --is-ancestor origin/<branch> origin/develop` の再検証を通過したブランチのみを削除します。

```powershell
$protected = @('HEAD', 'main', 'develop') # + Step 1 の [A] および残置する [D]
$remoteTargets = git branch -r --merged origin/develop --format='%(refname:short)' |
  Where-Object { $_ -like 'origin/*' } |
  ForEach-Object { $_ -replace '^origin/', '' } |
  Where-Object { $_ -and ($protected -notcontains $_) }

$verified = @()
foreach ($b in $remoteTargets) {
  git merge-base --is-ancestor "origin/$b" origin/develop
  if ($LASTEXITCODE -eq 0) {
    $verified += $b
  } else {
    Write-Error "Safety abort: origin/$b is not an ancestor of origin/develop"
  }
}

if ($verified.Count -gt 0) {
  git push origin --delete @verified
}
git fetch --all --prune
```

---

### Step 5: 未マージ要確認ブランチ削除（明示承認時のみ）

ユーザーが特定の未マージブランチ（[D]）の削除を明示的に指示した場合のみ、保護対象（[A]）に含まれていないことを再確認のうえ削除します。

```powershell
# ローカル削除（存在する場合）
git branch -D <branch>

# リモート削除（承認時かつ存在する場合）
git push origin --delete <branch>
git fetch --all --prune
```

---

### Step 6: 事後検証と完了報告

1. **事後検証**:
   ```powershell
   python .agents/skills/cleanup-branches/scripts/audit_branches.py
   git branch -vv
   git branch -r
   ```
   以下を確認します：
   - 削除対象に指定したマージ済みブランチが 0 件になっていること
   - 保護対象（`main`・`develop`・Open PR ブランチ・worktree 使用中ブランチ）がすべて維持されていること
   - ローカル `develop` が `origin/develop` と同期済み（`behind=0`）であること
2. **ユーザーへの完了報告フォーマット**:
   - **実施内容の要約**: ローカル `develop` 更新結果、削除したローカル件数、削除したリモート件数
   - **整理後の残存ブランチ一覧**: ブランチ名・状態／用途（Open PR 番号、worktree パス、未マージ残置理由）の表
   - **削除したブランチ一覧**: 件数が多い場合は `<details>` 折りたたみ等で一覧性を保つ

---

## 完了チェックリスト

- [ ] `git fetch --all --prune` と `audit_branches.py` で最新の `origin/develop`・worktree・Open PR 状態を監査した
- [ ] `main`・`develop`・チェックアウト中（全 worktree 含む）・Open PR の head/base ブランチを保護対象から外していない
- [ ] リモート削除および未マージブランチの扱いについてユーザー方針を確認した
- [ ] すべてのマージ済み削除対象に対して `git merge-base --is-ancestor <ref> origin/develop` を検証してから削除した
- [ ] 整理後に `audit_branches.py` / `git branch -vv` / `git branch -r` で残存ブランチと `develop` 同期状態を検証し、結果を簡潔に報告した
