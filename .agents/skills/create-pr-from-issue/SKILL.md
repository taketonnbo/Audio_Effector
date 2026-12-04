---
name: create-pr-from-issue
description: Issueの内容を読み取り、実装・適切な粒度での分割コミット・セルフレビュー・特定の命名規則に従ったPR作成までを一貫して行うスキル。
---

# PR作成スキル (create-pr-from-issue)

このスキルは、ユーザーから「Issueの内容を読み、PRを作成する」という指示を受けた際に使用します。エージェントは以下の手順と規則に従ってタスクを進行してください。

## ワークフロー手順

1. **Issueの把握**:
   - 指定されたIssueの番号またはURLから、要望やバグの内容を正確に読み取ります。
   - 関連するコードベース・設計書を調査し、実装計画（Implementation Plan）を策定します。

2. **作業用ブランチの作成**:
   - 対象ベースブランチ `<BaseBranch>` は、通常 Issue の場合は最新の `develop`、**Epic 配下の子 Issue の場合は当該 Epic の統合ブランチ（`epic/<Epic番号>-<説明>`）**とします。
   - 必ず最新の `<BaseBranch>` から `.agents/rules/branch_operation_rules.md` に従った命名規則（`<Type>/<Issue番号>-<簡潔な説明>`）で作業用ブランチを作成してください。

3. **実装と検証**:
   - 策定した計画に沿ってコードを修正・追加します。
   - **仕様書の確認と更新（必須ゲート）**:
     - `python tools/check_spec_sync.py --base <BaseBranch>`（通常は `develop`、Epic 子 Issue は `origin/<統合ブランチ>`）を実行し、変更コードに紐づく `設計/` 配下の仕様書（Primary / Related）を確認します。
     - GitHub Wiki の `仕様書同期・メンテナンスルール`（書くこと／書かないこと方針・正本原則）に従い、仕様・UI・永続化・アーキテクチャ境界に変更が生じる場合は該当仕様書を必ず更新します。
     - 完全に新しい画面・独立機能カテゴリを新設した場合のみ、`設計/spec_map.json` へワイルドカード単位でマッピングを追加し、`python tools/check_spec_sync.py --validate` でパス実在を検証します（既存機能の改修や補助クラス追加では `spec_map.json` の更新は不要、Wiki 側へ個別対応表は転記しません）。
   - **ビルド・テスト確認**: `.agents/rules/build_rules.md` に従い、隔離ビルド（`-p:OutDir="$(Get-Location)\.agent_build\"`、確認後に `.agent_build` を削除）と単体テスト（`dotnet test`）を実行してエラー 0・警告 0・全件合格を確認します。

4. **コミット（粒度分割の厳守）**:
   - **【重要】コミットルールの順守**: コミットを作成する前に、必ず `.agents/rules/git_operation_rules.md` を読み、コミットメッセージフォーマット（`<Type>: <Emoji> #<Issue番号> <Subject>`）およびコミット粒度のルールを厳格に守ってください。
   - **【禁止】`git add .` による巨大な単一コミット**: 複数ファイル・複数責務・数百〜1,000 行超の変更を 1 コミットにまとめてはいけません。
   - **意味のある単位でファイルを指定して分割コミットする**: レイヤー・責務・変更種別ごとに `git add <対象ファイル>` でステージングし、レビュアーが変更のストーリーを追える粒度で複数のコミットに分割してください。
     - 分割例（機能追加の場合）:
       1. `feat: ✨ #<Issue番号> ViewModelおよび業務ロジックを実装する`（`ViewModels/*.cs`, `Domain/`, `Application/`）
       2. `feat: ✨ #<Issue番号> 画面UIレイアウトと操作イベントを実装する`（`Views/*.xaml`, `Views/*.xaml.cs`）
       3. `feat: ✨ #<Issue番号> DI登録およびMainViewModel/MainWindowへ連携する`（`DependencyInjection.cs`, `MainViewModel.cs`, `MainWindow.xaml`）
       4. `test: ✅ #<Issue番号> 〇〇の単体テストを追加する`（`AudioEffector.Tests/**`）
       5. `docs: 📝 #<Issue番号> 関連仕様書を更新する`（`設計/**`）
   - コミット完了後・Push 前に **`python tools/check_commit_messages.py --base "<BaseBranch>" --prefer-origin-base`** を実行し、先頭大文字 Type や英語 Subject 等の規約違反が 0 件であることを機械確認してください。
   - コミット完了後、`git log <BaseBranch>..HEAD --stat`（ワークツリー時は `origin/<BaseBranch>..HEAD`）を実行し、1 コミットに異なる種類の変更や過大な行数（目安: 500 行超）が偏っていないか確認してください。

5. **PR（Pull Request）の作成前セルフレビュー（内部レビュー）**:
   - **Wiki チェックリストによる内部レビュー**: GitHub Wiki の `PRレビュー・セルフレビューチェックリスト`（および `review-pr` スキルのセルフレビュー観点）に基づき、PR 作成前に以下を必ず検証します：
     - **パフォーマンス設計書の確認**: `設計/詳細設計/速度改善/00_共通パフォーマンス設計方針.md`（および関連する `設計/詳細設計/速度改善/` 配下の路線別設計書）の共通 10 原則（UI スロットリング・デバウンス、`CollectionChanged` 連続発火・重複集計による $O(N^2)$ / $O(A \times T)$ 防止、キャッシュ優先＆差分更新、非同期並列度制御・遅延初期化、親 `ScrollViewer` 禁止＋UI 仮想化 4 属性、非表示パネルの `Visibility="Collapsed"`、高負荷エフェクト禁止、画像 `Freeze()`、リアルタイムオーディオスレッドのゼロアロケーション・ノンブロッキング規約）に違反していないか。
     - **XAML バインディング検証**: XAML を変更した場合は `python tools/check_equivalence.py --indexer` を実行し、新規警告がないか。
     - **仕様書同期チェック（必須）**: `python tools/check_spec_sync.py --base <BaseBranch>` を実行し、未更新の主要仕様書（Primary）が残っていないか（更新不要と判断した場合はその妥当な理由を説明できるか）。
     - **テーマ・実データ結合**: ダーク／ライト両テーマでの視認性、表示・検索対象プロパティが実スキャン経路で設定されているか、イベントとサービスの二重呼び出しがないか。
     - **テスト・規約**: `.agents/rules/test_rules.md` および静的解析・XML コメント規約に準拠しているか。
   - 問題が見つかった場合は、PR 作成前に修正し、適切な粒度でコミットします。

6. **PR（Pull Request）の作成**:
   - 作業ブランチをリモートリポジトリに Push します（`git push -u origin <ブランチ名>`）。
   - GitHub CLI (`gh pr create --base "<BaseBranch>" ...`) を利用して PR を作成します（通常 Issue は `--base develop`、Epic 子 Issue は `--base epic/<Epic番号>-<説明>`）。
   - **【重要】PR タイトルの命名規則**:
     - プレフィックスとして `feat:` や `fix:` などの従来の Conventional Commits の英語表記は**使用しないでください**。
     - 代わりに、「`[機能追加]`」、「`[バグ修正]`」、「`[UI改修]`」、「`[リファクタ]`」などのように、対応の概要を**半角の角括弧 `[]`** で囲ってタイトルの先頭に付与してください。
     - 例: `[機能追加] 基本操作のショートカットキー割り当て (Issue #43)`
   - **PR の説明文 (Body) の記述要件**（`.agents/rules/issue_pr_rules.md` 準拠）:
     - 解決する Issue 番号（`Closes #<Issue番号>` または `Resolves #<Issue番号>`。`issue_pr_rules.md` 準拠の `Closes #<Issue番号>` を推奨）を先頭に記載します。
     - 概要、具体的な対応内容（箇条書き）、確認事項チェックリスト（ビルド・テスト・セルフレビュー結果）、**仕様書同期結果（更新した `設計/` ファイル一覧、または更新不要の理由）**、仕様書とのスコープ差分（後続 Issue 化項目があれば）を分かりやすく記載してください。
     - コマンド実行時の文字数制限やエンコーディング・バッククォート展開問題を回避するため、説明文は [issue_pr_rules.md](../../rules/issue_pr_rules.md) Section 3 に従い PowerShell の `@'...'@` または `write_file` 等のリテラル書き込みで UTF-8 一時ファイル（例: `pr_desc.md`）へ書き出し、`--body-file pr_desc.md` オプションを使用して PR を作成してください（使用後は一時ファイルを必ず削除してください）。

## 注意事項
- PR のターゲット（Base）ブランチは、通常 Issue では `develop`、**Epic 配下の子 Issue では当該 Epic の統合ブランチ（`epic/<Epic番号>-<説明>`）**となります。誤ったベースブランチに作成されてしまった場合は、`gh pr edit <PR番号> --base <BaseBranch>` で修正してください。
