---
name: create-pr-from-issue
description: Issueの内容を読み取り、実装・適切な粒度での分割コミット・セルフレビュー・特定の命名規則に従ったPR作成までを一貫して行うスキル。
---

# PR作成スキル (create-pr-from-issue)

このスキルは、ユーザーから「Issueの内容を読み、PRを作成する」という指示を受けた際に使用します。エージェントは以下の手順と規則に従ってタスクを進行してください。

前提となる正本ルール: [issue_pr_rules.md](../../rules/issue_pr_rules.md)・[cldd_rules.md](../../rules/cldd_rules.md)・[branch_operation_rules.md](../../rules/branch_operation_rules.md)・[git_operation_rules.md](../../rules/git_operation_rules.md)・[build_rules.md](../../rules/build_rules.md)・[test_rules.md](../../rules/test_rules.md)・[loop_engineering_rules.md](../../rules/loop_engineering_rules.md)

## ワークフロー手順

1. **Issue と原典・異本の把握**:
   - 指定された Issue の番号または URL から、要望・受け入れ条件・`4. 更新対象の仕様書 (Target Specs)`（関連原典・`CN-*-*` 含む）を正確に読み取ります。
   - 関連するコードベース・確定済み原典（`設計/原典/`）・異本仕様書（`設計/`）を調査し、実装計画（Implementation Plan）を策定します。

2. **作業用ブランチの作成**:
   - 対象ベースブランチ `<BaseBranch>` は、通常 Issue の場合は最新の `develop`、**Epic 配下の子 Issue の場合は当該 Epic の統合ブランチ（`epic/<Epic番号>-<説明>`）** とします。
   - 必ず最新の `<BaseBranch>` から [branch_operation_rules.md](../../rules/branch_operation_rules.md) に従った命名規則（`<Type>/<Issue番号>-<簡潔な説明>`）で作業用ブランチを作成してください（既定は専用ワークツリー `.agent_worktrees/issue-<Issue番号>`）。

3. **実装と統合検証**:
   - 策定した計画に沿ってプロダクションコードと単体テスト（[test_rules.md](../../rules/test_rules.md) 準拠）を実装します。
   - **異本仕様書の確認と同期（必須ゲート）**:
     - `python tools/check_spec_sync.py --base <BaseBranch>`（通常は `develop`、Epic 子 Issue は `origin/<統合ブランチ>`）を実行し、変更コードに紐づく `設計/` 配下の異本仕様書（Primary / Related）を確認します。
     - [cldd_rules.md](../../rules/cldd_rules.md) に従い、仕様・UI・永続化・アーキテクチャ境界に変更が生じる場合は該当する **異本仕様書（As-Is）** の本文・表・図を直接更新します（末尾への変更履歴メモ追記のみは禁止。**確定済み原典 `設計/原典/` は直接編集禁止**であり、原典改定が必要な場合は `distill-canon` スキルによるドラフト／RFC 提案または人間レビュー用 Issue を起票します）。
     - 完全に新しい画面・独立機能カテゴリを新設した場合のみ、`設計/spec_map.json` へワイルドカード単位でマッピングを追加し、`設計/index.md`・`設計/toc.yml` とあわせて `python tools/check_spec_sync.py --validate` でパス実在・リンク切れ 0 件を検証します（既存機能の改修や補助クラス追加では `spec_map.json` の更新は不要）。
   - **統合検証ハーネス（全 10 ゲート PASS 必須）**:
     - [build_rules.md](../../rules/build_rules.md) および [loop_engineering_rules.md](../../rules/loop_engineering_rules.md) Section 1 に従い、統合検証ハーネスを実行して全 10 ゲート合格（終了コード `0`・ビルドエラー 0・警告 0・全 5 テストプロジェクト合格・仕様書同期 OK・XAML 等価性 OK・Python ツールテスト合格・ライセンス記載同期 OK・コミットメッセージ規約 OK・DDD 境界 OK・ユースケース対応 OK・Gate 10 原典保護 OK）および `.agent_build/` 非残留を確認します。
     ```powershell
     .\tools\verify_loop.ps1 -Full -BaseBranch "<BaseBranch>" -PreferOriginBase -JsonOut ".agent_logs\verify_issue_<Issue番号>.json"
     ```

4. **コミット（粒度分割の厳守）**:
   - **【重要】コミットルールの順守**: コミットを作成する前に、必ず [git_operation_rules.md](../../rules/git_operation_rules.md) を確認し、コミットメッセージフォーマット（`<Type>: <Emoji> #<Issue番号> <現在形の日本語Subject>`、Type は小文字の `feat|fix|docs|style|refactor|test|chore` のみ）およびコミット粒度のルールを厳格に守ってください。
   - **【禁止】`git add .` による巨大な単一コミット**: 複数ファイル・複数責務・数百〜1,000 行超の変更を 1 コミットにまとめてはいけません。
   - **意味のある単位でファイルを指定して分割コミットする**: レイヤー・責務・変更種別ごとに `git add <対象ファイル>` でステージングし、レビュアーが変更のストーリーを追える粒度で複数のコミットに分割してください。
     - 分割例（機能追加の場合）:
       1. `feat: ✨ #<Issue番号> ViewModelおよび業務ロジックを実装する`（`ViewModels/*.cs`, `Domain/`, `Application/`）
       2. `feat: ✨ #<Issue番号> 画面UIレイアウトと操作イベントを実装する`（`Views/*.xaml`, `Views/*.xaml.cs`）
       3. `feat: ✨ #<Issue番号> DI登録およびMainViewModel/MainWindowへ連携する`（`DependencyInjection.cs`, `MainViewModel.cs`, `MainWindow.xaml`）
       4. `test: ✅ #<Issue番号> 〇〇の単体テストを追加する`（`AudioEffector.*.Tests/**`）
       5. `docs: 📝 #<Issue番号> 関連仕様書を更新する`（`設計/**`）
   - コミット完了後・Push 前に **`python tools/check_commit_messages.py --base "<BaseBranch>" --prefer-origin-base`** を実行し、規約違反が 0 件であることを機械確認してください。
   - コミット完了後、`git log origin/<BaseBranch>..HEAD --stat`（または `git log <BaseBranch>..HEAD --stat`）を実行し、1 コミットに異なる種類の変更や過大な行数（目安: 500 行超）が偏っていないか確認してください。

5. **PR（Pull Request）の作成前セルフレビュー（内部レビュー）**:
   - [issue_pr_rules.md](../../rules/issue_pr_rules.md) Section 2.3 および [review-pr](../review-pr/SKILL.md)（セルフレビューモード）に基づき、PR 作成前に以下 7 観点をリポジトリ内自己完結で必ず検証します：
     1. **統合検証（全 10 ゲート）＆不要ファイル確認**: `tools/verify_loop.ps1 -Full` 全 10 ゲート PASS、`.agent_build/`・`bin/`・`obj/`・一時ファイル非混入、コミット粒度の適正化。
     2. **アーキテクチャ・DI・ライフサイクル**: 4 層単方向依存、DI 登録・Singleton 共有、`IDisposable`・イベント購読解除、イベントとサービスの二重呼び出し・副作用競合がないこと。
     3. **コーディング規約・静的解析・XML コメント**: ビルド警告 0、全 `public` 要素への日本語 XML コメント（末尾句点なし・`<param>`/`<returns>` 完備）、Null 安全、ソート対称性。
     4. **パフォーマンス最適化**: `設計/詳細設計/非機能設計/00_共通パフォーマンス設計方針.md`（および関連する `設計/詳細設計/非機能設計/` 配下の設計書）の共通 10 原則（UI スロットリング・デバウンス、`CollectionChanged` 連続発火・重複集計による $O(N^2)$ / $O(A \times T)$ 防止、キャッシュ優先＆差分更新、非同期並列度制御・遅延初期化、親 `ScrollViewer` 禁止＋UI 仮想化 4 属性、非表示パネルの `Visibility="Collapsed"`、高負荷エフェクト禁止、画像 `Freeze()`、安全な `Dispatcher` ガード、リアルタイムオーディオスレッドのゼロアロケーション・ノンブロッキング規約）に違反していないこと。
     5. **UI / XAML・デザインシステム・実データ結合**: [ui_spec_rules.md](../../rules/ui_spec_rules.md)（Dark／Light 両テーマ視認性、色直書き禁止、`CommonControlStyles.xaml` 優先利用、`MultiDataTrigger` ホバー配色分離）、`python tools/check_equivalence.py --indexer` の新規警告 0 件、表示・検索対象プロパティの実データ供給経路結合。
     6. **テスト品質・ライセンス記載確認**: [test_rules.md](../../rules/test_rules.md) 準拠（5 テストプロジェクト対称配置、`sut`、AAA、日本語テスト名、`using` 破棄、`WpfStaTestHelper`）、および `THIRD-PARTY-NOTICES.md` の更新要否確認結果。
     7. **異本同期・原典整合（CLDD）**: `python tools/check_spec_sync.py --base "<BaseBranch>" --strict` 合格（未更新 Primary 0 件、形式的末尾追記なし）、確定済み原典（`設計/原典/`）への無断改変がないこと（Gate 10: `tools/check_canon_guard.py` PASS）、該当機能の原典要件・不変条件に違反していないこと。
   - 問題が見つかった場合は PR 作成前に修正し、適切な粒度でコミットして統合検証を再実行します。

6. **PR（Pull Request）の作成**:
   - 作業ブランチをリモートリポジトリに Push します（`git push -u origin <ブランチ名>`）。
   - GitHub CLI (`gh pr create --base "<BaseBranch>" ...`) を利用して PR を作成します（通常 Issue は `--base develop`、Epic 子 Issue は `--base epic/<Epic番号>-<説明>`）。
   - **【重要】PR タイトルの命名規則**:
     - `feat:` や `fix:` などの英語プレフィックスは**使用禁止**とし、「`[機能追加]`」「`[バグ修正]`」「`[UI改修]`」「`[リファクタ]`」などの半角角括弧 `[]` 日本語プレフィックスを先頭に付与します。
     - 例: `[機能追加] 基本操作のショートカットキー割り当て (Issue #43)`
   - **PR の説明文 (Body) の記述要件**（[issue_pr_rules.md](../../rules/issue_pr_rules.md) Section 2.2 準拠）:
     - 解決する Issue 番号（**`Closes #<Issue番号>` が必須**、1 行 1 件。複数対象時は全件列挙、Epic 統合 PR は親 Epic＋対象子 Issue 全件を列挙し継続 Epic `#371` 等は参照のみ、Issue をクローズしない特別な PR は `No-Issue: <理由>` を明記）を先頭に記載します。
     - 概要、具体的な対応内容（箇条書き）、確認事項チェックリスト（全 10 ゲート検証・セルフレビュー結果）、**仕様書同期結果（更新した `設計/` ファイル一覧、または更新不要の理由）**、**ライセンス記載更新要否の確認結果（`THIRD-PARTY-NOTICES.md` 更新有無または更新不要の理由、`check_license_sync.py` 結果）**、仕様書とのスコープ差分（後続 Issue 化項目があれば）を明記してください。
     - 説明文は [issue_pr_rules.md](../../rules/issue_pr_rules.md) Section 3 に従い PowerShell の `@'...'@` または `write_file` 等のリテラル書き込みで UTF-8 一時ファイル（例: `pr_desc.md`）へ書き出し、`--body-file pr_desc.md` オプションを使用して PR を作成してください（使用後は一時ファイルを必ず削除してください）。

## 注意事項
- PR のターゲット（Base）ブランチは、通常 Issue では `develop`、**Epic 配下の子 Issue では当該 Epic の統合ブランチ（`epic/<Epic番号>-<説明>`）** となります。誤ったベースブランチに作成されてしまった場合は、`gh pr edit <PR番号> --base <BaseBranch>` で修正してください。
