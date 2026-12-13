---
name: generate-detailed-issue
description: GitHub Issue の新規作成および更新を行うスキル。コードベース・原典（Canon）・異本仕様書・既存 Issue の事前調査、5セクション必須構成、適切なラベル（タグ）選定、Epic 作成時の GitHub Sub-issues 紐づけ、および文字化け防止を含む作成・検証手順を提供する。
---

# 詳細 Issue 作成・更新スキル (generate-detailed-issue)

本プロジェクト（Audio Effector）で GitHub Issue を新規作成または更新する際は、必ず事前にコードベース・原典（`設計/原典/`）・異本仕様書（`設計/`）・既存 Issue を調査し、実装者が迷わず着手できる粒度と適切なラベル（タグ）を備えて作成してください。

本スキルは [issue_pr_rules.md](../../rules/issue_pr_rules.md) および [cldd_rules.md](../../rules/cldd_rules.md) を正本ルールとし、具体的な調査・ラベル選定・CLI 操作手順をリポジトリ内自己完結で定義します。

---

## ワークフロー手順

### 1. 事前調査（Investigate First）

本文を書く前に、以下の 5 点を必ず確認します。

1. **リポジトリの最新ラベル一覧を取得**:
   - `gh label list` を実行し、現在利用可能なラベル名と説明を確認します。
2. **関連する既存 Issue の確認**:
   - `gh issue list --state all --limit 40` 等で重複 Issue や親/関連 Issue（Epic や類似機能）がないかを確認し、リンク対象を特定します。
3. **コードベース調査**:
   - 変更対象となるレイヤー（Domain / Application / Infrastructure / Presentation / Tests）の実ファイルを読み込み、正確なファイルパス・クラス名・メソッド名・プロパティ名・イベント名・コマンド名を把握します。
4. **関連原典（Canon）および 3 桁要件 ID（`CN-*-*`）の確認（必須）**:
   - [設計/原典/index.md](../../../設計/原典/index.md) および該当する `設計/原典/共通/*.md`・`設計/原典/機能要件/*.md` を読み込み、本 Issue が関係する原典ファイルパスと 3 桁要件 ID（`CN-<AREA>-NNN` / `CN-<AREA>-INV-NNN`）を特定します。
   - **権限分離の注意**: 確定済み原典（`設計/原典/`）は人間のみ編集・確定可能です。原典の追加・改定が必要な Issue の場合は、`distill-canon` スキルによる `設計/原典_draft/` へのドラフト／RFC 提案、または人間による確定を前提とする旨を明記します。
5. **関連異本仕様書（Variant）の確認（必須）**:
   - [cldd_rules.md](../../rules/cldd_rules.md) および `設計/spec_map.json` を確認します。
   - 変更予定のファイルパスが特定できたら `python tools/check_spec_sync.py --files <変更予定ファイルパス...>` を実行し、該当する異本仕様書（Primary / Related）を漏れなく洗い出します。
   - 該当異本仕様書の内容を読み込み、実装方針との整合性および本 Issue で更新すべき異本仕様書を確定します。

---

### 2. タイトル命名規則

タイトルは内容が一目で分かる簡潔な日本語とし、先頭に半角 `[]` の種別プレフィックスを付与します（正本: [issue_pr_rules.md](../../rules/issue_pr_rules.md) Section 1.1）。

- `[機能追加]` : 新規機能の追加
- `[機能改善]` : 既存機能の使い勝手・挙動改善
- `[機能変更]` : 既存仕様の変更・統合・廃止を伴う改修
- `[UI改修]` / `[UI変更]` : 画面レイアウト・デザイン・スタイルの改善
- `[バグ修正]` / `[不具合修正]` : 不具合の修正
- `[パフォーマンス改善]` : 起動速度・描画・メモリ・CPU 負荷の改善
- `[リファクタ]` / `[リファクタリング]` : 機能変更を伴わない内部構造の改善
- `[検討・仕様策定]` : 仕様検討やドキュメント整備が主目的のタスク
- `[Epic]` : 複数のサブ Issue を束ねる親 Issue
- `[OOUI PhaseX]` : OOUI 設計・移行プロジェクトに属するタスク

---

### 3. ラベル（タグ）付与ルール

Issue 作成時（および更新時）は、必ず `--label`（または `--add-label`）で適切なラベルを設定します。
基本方針として **「種別ラベル（原則 1 つ必須）」＋「該当する領域ラベル（1 つ以上必須・複数可）」＋「フェーズラベル（原則 1 つ必須）」＋「構造・プロジェクトラベル（該当時のみ）」** を組み合わせて付与します。

#### 3.1 種別ラベル（原則 1 つ必須）

| ラベル名 | 付与基準 |
| :--- | :--- |
| `enhancement` | 新機能追加、機能改善、機能変更、UI 改修、パフォーマンス改善、リファクタリング |
| `bug` | バグ・不具合修正 |
| `documentation` | 仕様書・設計書・README 等のドキュメント作成・更新のみが目的の場合 |
| `epic` | 複数のサブ Issue を束ねる親 Issue（必要に応じて `enhancement` 等と併用） |
| `question` | 方針相談や調査・確認が主目的の場合 |

#### 3.2 領域ラベル（必須で 1 つ以上・複数付与可）

| ラベル名 | 付与基準 |
| :--- | :--- |
| `area:frontend` | WPF / XAML 実装、ViewModel、画面遷移、UI 操作、フロントエンド単体テスト等 |
| `area:backend` | コアロジック、音声処理（DSP/再生エンジン）、データ永続化、リポジトリ、機器転送、設定保存等 |
| `area:ui-design` | 新規画面・レイアウト設計、デザイン追加・刷新、テーマ・デザインシステム等 |
| `area:spec` | 原典（Canon）・基本設計（機能仕様・画面設計・ユースケース・主要オブジェクト等）・詳細設計ドキュメントの策定・更新 |

#### 3.3 フェーズラベル（原則 1 つ必須・複数フェーズ跨ぎの親 Epic のみ複数可）

| ラベル名 | 付与基準 |
| :--- | :--- |
| `phase:0-beta` | フェーズ0：ベータ版リリースに向けた必須対応（開発・エージェント基盤などフェーズ 0〜3 通じて対応する基盤タスクも含む） |
| `phase:1-v1.0` | フェーズ1：バージョン1.0（正式版）リリース向け対応 |
| `phase:2` | フェーズ2：v1.0後の機能拡張・UX向上 |
| `phase:3` | フェーズ3：中長期・将来的な拡張テーマ |

#### 3.4 プロジェクト・横断ラベル（該当時のみ）

| ラベル名 | 付与基準 |
| :--- | :--- |
| `ooui` | OOUI（オブジェクト指向 UI）設計・移行プロジェクト関連の Issue |
| `good first issue` / `help wanted` | 該当する場合のみ付与 |

#### 3.5 付与パターンの目安

- **新 UI デザインを伴う機能追加**: `enhancement`, `area:frontend`, `area:ui-design`, `phase:*`
- **設定追加＋バックエンド挙動変更**: `enhancement`, `area:backend`, `area:frontend`, `phase:*`
- **既存画面の操作改善・ViewModel 改修（デザイン変更なし）**: `enhancement`, `area:frontend`, `phase:*`
- **UI / フロントエンド起因の不具合修正**: `bug`, `area:frontend`, `phase:*`
- **音声再生・永続化・デバイス転送の不具合修正**: `bug`, `area:backend`, `phase:*`
- **仕様書・設計ドキュメント策定のみ**: `documentation`, `area:spec`, `phase:*`（OOUI 関連なら `ooui` も追加）
- **複数サブ Issue を束ねる親 Issue**: `epic` ＋ 該当する種別/領域/フェーズラベル（子 Issue が複数フェーズにまたがる場合は該当フェーズを併用可）

> **注意**: リポジトリに存在しないラベル名は指定しないでください。事前に必ず `gh label list` で最新一覧を確認し、新設が必要と思われる場合のみユーザーへ提案してください。

---

### 4. Issue 本文の構成（日本語・5 セクション必須）

[issue_pr_rules.md](../../rules/issue_pr_rules.md) Section 1.2 に従い、以下の 5 セクション構成で記述します。

#### `### 1. 概要 (Overview)`
- **背景 (Background)**: なぜこの Issue が必要か、現状の課題や制約を簡潔に記載します。
- **目的 (Objective)**: 本 Issue で最終的に達成したいゴールを明記します。

#### `### 2. 実装内容 (Implementation Details)`
最重要セクションです。事前調査の結果に基づき、具体的に記述します。
- アーキテクチャ層または論理コンポーネントごとにグループ化します（例: `① 設定データモデルの拡張`, `② ViewModel・UI 拡張`, `③ 永続化・サービス層`, `④ テストおよびドキュメント更新`）。
- **明示的なファイルパス**を必ずカッコ書きで記載します（例: `` `AudioEffector/Domain/Entities/AppSettings.cs` ``, `` `AudioEffector/Presentation/Views/SettingsDialog.xaml` ``）。
- **具体的なコードシンボル**（クラス名、列挙体名、プロパティ名、メソッド名、コマンド名、イベント名、XAML 要素名など）を記載します。
- 実装上の注意点（イベント購読解除によるメモリリーク防止、UI 仮想化の維持、フォールバック表示、既存動作との互換性など）も補足します。

#### `### 3. 期待される動作 (Expected Behavior)`
- 実装完了後に満たすべき受け入れ条件をチェックボックス（`- [ ]`）形式で列挙します（バグ修正時は再現手順も併記）。
- 既存機能へのデグレがないことの確認項目も含めます。

#### `### 4. 更新対象の仕様書 (Target Specs)`【必須】
- **関連する原典と 3 桁要件 ID の明記**: 該当する原典（`設計/原典/共通/*.md` または `設計/原典/機能要件/*.md`）および原典要件 ID（`CN-<AREA>-NNN` / `CN-<AREA>-INV-NNN`）がある場合は必ず明記します（例: `` - 関連する原典: `設計/原典/機能要件/10_設定・カスタマイズ.md`（`CN-SET-001`） ``）。確定済み原典は人間のみ編集可のため、原典改定を伴う場合は `distill-canon` / ドラフト経由である旨を注記します。
- **更新対象の異本（As-Is 仕様書）一覧**: `python tools/check_spec_sync.py --files <変更予定ファイル...>` の結果および [cldd_rules.md](../../rules/cldd_rules.md) に基づき、本 Issue で更新対象となる `設計/` 配下の異本仕様書パスをチェックボックス形式（`- [ ]`）で明記します。
  - 例: `` - [ ] `設計/基本設計/画面設計/最近再生した曲/最近再生した曲UI仕様書.md` ``
- 完全に新しい画面・独立機能カテゴリを新設する場合のみ、`設計/spec_map.json`（ワイルドカード単位）・`設計/index.md`・`設計/toc.yml` への登録をあわせて記載します（既存機能の改修や補助クラス追加では `spec_map.json` の更新は不要です）。
- 仕様変更を伴わない内部リファクタリング・軽微なバグ修正などで更新不要な場合は、省略せず **「なし（理由: 既存の仕様・UI・永続化形式に変更がないため）」** のように理由を明記します。

#### `### 5. 関連Issue (Related Issues)`
- 親 Issue・子 Issue・関連 Issue・統合対象 Issue がある場合は番号と概要をリンクします（例: `- 親Issue: #211`、`- 関連Issue: #217（...）`）。該当がない場合は「なし」と記載します。

---

### 5. GitHub CLI での作成・更新（文字化け防止必須）

Windows PowerShell 環境では、日本語の本文をコマンドライン引数（`--body "..."`）で直接渡すと文字化けする恐れがあります。必ず以下の手順で実行してください。

1. 本文を **UTF-8 の一時ファイル**（リポジトリ外の一時領域、または scratch ディレクトリなど `git status` を汚さない場所）に書き出します。PowerShell で生成する場合は、バッククォート（`` `a ``・`` `t ``・`` `r `` 等）の制御文字展開を防ぐため **シングルクォートヒアストリング（`@'...'@`）** または `write_file` 等のリテラル書き込みを使用し、実行後に一時ファイルを削除します（正本: [issue_pr_rules.md](../../rules/issue_pr_rules.md) Section 3）。
2. PowerShell でコンソール入出力エンコーディングを UTF-8 に切り替えたうえで、`--body-file` と `--label` を指定して `gh issue create`（または `gh issue edit`）を実行します。

```powershell
chcp 65001 > $null
[Console]::InputEncoding = [System.Text.Encoding]::UTF8
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$OutputEncoding = [System.Text.Encoding]::UTF8

gh issue create `
  --title "[機能追加] タイトルをここに記載" `
  --body-file "<UTF-8の本文ファイルパス>" `
  --label "enhancement" `
  --label "area:frontend" `
  --label "area:ui-design" `
  --label "phase:1-v1.0"
```

---

### 6. Epic Issue へのサブ Issue 紐づけ（GitHub Sub-issues）【Epic 関連時必須】

[issue_pr_rules.md](../../rules/issue_pr_rules.md) Section 1.4 に従い、Epic Issue を新規作成した場合、または既存 Epic 配下に子 Issue を追加した場合は、本文への記載（タスクリスト・子 Issue 一覧表・`親Issue: #<Epic番号>`）に加えて、**必ず GitHub の Sub-issues 機能で親 Epic に子 Issue を紐づけます**。

`gh issue` には Sub-issues 紐づけ用の標準サブコマンドが存在しないため、`gh api` から GitHub REST API（`POST repos/:owner/:repo/issues/<Epic番号>/sub_issues`）を実行します。

- **`sub_issue_id` の注意点**: Issue 番号（`number`）ではなく、子 Issue の **REST API 内部データベース ID（`id`: 整数）** を指定します。
- **`-F` オプションの必須指定**: `gh api` では文字列扱いとなる `-f` ではなく、整数として JSON 送信する **`-F`** を使用してください。
- **別親への既存紐づけ時の注意**: 既存 Issue がすでに別の親 Issue に紐づいている場合は、無断で `replace_parent=true` による親付け替えを行わずユーザーへ確認します。

```powershell
# 単一または複数の子 Issue を親 Epic のサブ Issue として紐づける（Windows PowerShell 5.1 互換）
$epicNumber = <Epic番号>
$subIssueNumbers = @(<子Issue番号1>, <子Issue番号2>)

foreach ($subNumber in $subIssueNumbers) {
    $subId = (gh api "repos/:owner/:repo/issues/$subNumber" --jq ".id").Trim()
    if ($LASTEXITCODE -ne 0) { throw "子 Issue #$subNumber の ID 取得に失敗しました" }

    gh api --method POST "repos/:owner/:repo/issues/$epicNumber/sub_issues" -F "sub_issue_id=$subId" --silent
    if ($LASTEXITCODE -ne 0) { throw "Epic #$epicNumber へのサブ Issue #$subNumber 紐づけに失敗しました" }
}
```

---

### 7. 作成・更新後の検証

コマンド実行直後に、必ず作成・更新した Issue を取得して目視確認します。

```powershell
gh issue view <Issue番号>

# Epic Issue（または Epic 配下の子 Issue）の場合は GitHub Sub-issues 紐づけ状態も確認
gh api "repos/:owner/:repo/issues/<Epic番号>/sub_issues" --paginate --jq 'map({number, title, state})'
```

以下を確認してからユーザーへ報告してください：
- タイトルおよび本文の日本語が文字化けしていないこと
- 5 セクション構成（特に `4. 更新対象の仕様書 (Target Specs)` と関連原典・`CN-*-*`）が漏れなく揃っていること
- 適切なラベル（種別・領域・フェーズ等）が漏れなく付与されていること
- Epic Issue または Epic 配下の子 Issue の場合、対象の子 Issue がすべて GitHub Sub-issues として親 Epic に紐づいていること
- 関連 Issue 番号やファイルパスに誤りがないこと
- リポジトリ内に一時ファイルが残っていないこと
