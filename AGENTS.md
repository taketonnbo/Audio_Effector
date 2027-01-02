# Audio Effector — AI Agent Guide

全体地図・最重要ガードレール・既存ルール／スキル／設計書（SSoT）の入口。詳細は各正本を参照。

## 1. 概要・技術スタック

- **アプリ**: Windows オーディオプレイヤー／エフェクター（`.NET 10.0` / WPF / MVVM / DDD 4 層＋MCP）
- **TFM**: `net10.0-windows`（Presentation / Infrastructure / McpServer）、`net10.0`（Domain / Application）
- **品質（[Directory.Build.props](Directory.Build.props)）**: `Nullable`, `ImplicitUsings`, `EnableNETAnalyzers`, `AnalysisLevel=latest-recommended`、本番 `EnforceCodeStyleInBuild` / `GenerateDocumentationFile` / `StyleCop.Analyzers`、テスト `xUnit` + `Moq`（`InternalsVisibleTo`）

## 2. ソリューション・ディレクトリ構成

### [AudioEffector.sln](AudioEffector.sln)（5 本番 ＋ 5 テスト）

- `AudioEffector` ↔ `AudioEffector.Tests`: WPF Presentation / DI（→ Domain, Application, Infrastructure）
- `AudioEffector.Application` ↔ `AudioEffector.Application.Tests`: ユースケース・ポート・イベント（→ Domain）
- `AudioEffector.Domain` ↔ `AudioEffector.Domain.Tests`: エンティティ・値オブジェクト・ドメインサービス（依存なし）
- `AudioEffector.Infrastructure` ↔ `AudioEffector.Infrastructure.Tests`: NAudio・永続化・IPC・機器転送（→ Domain, Application）
- `AudioEffector.McpServer` ↔ `AudioEffector.McpServer.Tests`: MCP サーバ・Tools/Resources（→ Domain, Application, Infrastructure）

### 主要ディレクトリ

- `設計/`: CLDD 設計書（`原典/`〔Read-Only〕・`原典_draft/`・`基本設計/`・`詳細設計/`・`spec_map.json`）
- `tests/system/`: Windows-MCP 実画面システムテスト規約・シナリオ管理・レポート仕様（[README.md](tests/system/README.md)）
- `tools/`: `verify_loop.ps1`・ワークツリー管理・静的検証・Python テスト
- `.agents/rules/`・`.agents/skills/`: 運用ルール正本（全 9）・スキル（全 16）
- `.agent_worktrees/`・`.agent_logs/`: 専用ワークツリー・検証 JSON／進捗（`.gitignore`）

## 3. 最重要ガードレール・頻出コマンド

- **隔離ビルド**（通常 `dotnet build` 禁止・終了後 `.agent_build` 削除・テストは同指定＋`--no-build`）:
  ```powershell
  dotnet build AudioEffector.sln -p:UseArtifactsOutput=true -p:ArtifactsPath="$(Get-Location)\.agent_build"
  ```
- **統合検証**（PR 前・レビュー後に全 10 ゲート exit `0` 必須）:
  ```powershell
  .\tools\verify_loop.ps1 -Full -BaseBranch "<BaseBranch>" -PreferOriginBase
  ```
- **PS 5.1 / UTF-8**: `&&` / `||` 禁止（`;` と `$LASTEXITCODE` / `$?`）。`gh` 日本語本文は `@'...'@`→UTF-8 一時ファイル→`--body-file`→削除
- **作業ツリー**: `develop` / `main` 直接作業禁止。`tools/worktree_manager.ps1` で `.agent_worktrees/` 作成、`.agent_build/` 非残留
- **Verifier / 原典保護**: テスト改ざん・警告抑制・ゲート緩和・`設計/原典/` 無断編集（Gate 10）禁止
- **個人情報保護**: Issue/PR/コメント・コミット・コード・設計書への個人名／ローカルユーザー名記載禁止（[issue_pr_rules.md](.agents/rules/issue_pr_rules.md) Section 5）

## 4. 参照マップ（Single Source of Truth）

### 運用ルール（`.agents/rules/` 全 9）

- [build_rules.md](.agents/rules/build_rules.md): 隔離ビルド・タイムアウト
- [test_rules.md](.agents/rules/test_rules.md): 1:1 テスト・`Unit`/`Integration` Trait 峻別・命名・フレーク対策
- [system_test_rules.md](.agents/rules/system_test_rules.md): Windows-MCP システムテスト安全制約・退避復元・エビデンス規約
- [branch_operation_rules.md](.agents/rules/branch_operation_rules.md): ブランチ命名・派生元・マージ
- [git_operation_rules.md](.agents/rules/git_operation_rules.md): コミット規約・粒度・`.gitignore`
- [issue_pr_rules.md](.agents/rules/issue_pr_rules.md): Issue/PR・ラベル・`gh` 文字化け防止・個人情報保護
- [ui_spec_rules.md](.agents/rules/ui_spec_rules.md): UI 仕様・デザインシステム・描画性能
- [loop_engineering_rules.md](.agents/rules/loop_engineering_rules.md): 全 10 ゲート・Verifier 保護・独立レビュー
- [cldd_rules.md](.agents/rules/cldd_rules.md): 原典/異本分離・要件 ID・Gate 10

### 主要スキル（`.agents/skills/` 全 16）

- 開発: [run-dev-loop](.agents/skills/run-dev-loop/SKILL.md) / [run-epic-loop](.agents/skills/run-epic-loop/SKILL.md) / [run-system-test](.agents/skills/run-system-test/SKILL.md) / [review-pr](.agents/skills/review-pr/SKILL.md) / [address-pr-review](.agents/skills/address-pr-review/SKILL.md) / [generate-detailed-issue](.agents/skills/generate-detailed-issue/SKILL.md)（+ `create-pr-from-issue`, `close-completed-issues`, `cleanup-branches`）
- 仕様: [sync-specs](.agents/skills/sync-specs/SKILL.md) / [collate-specs](.agents/skills/collate-specs/SKILL.md) / [audit-loop-infra](.agents/skills/audit-loop-infra/SKILL.md)（+ `distill-canon`, `create-functional-spec`, `create-ui-spec`, `create-detailed-design`）

### 主要設計書（`設計/`）

- [設計仕様書トップ](設計/index.md) / [確定済み原典](設計/原典/index.md)（Read-Only）
- [アーキテクチャ全体設計書](設計/詳細設計/アーキテクチャ/アーキテクチャ全体設計書.md) / [共通パフォーマンス設計方針](設計/詳細設計/非機能設計/00_共通パフォーマンス設計方針.md) / [spec_map.json](設計/spec_map.json)
