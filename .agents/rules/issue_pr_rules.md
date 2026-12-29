---
description: 本プロジェクトにおけるIssueおよびPull Request (PR) 作成基準、5セクション必須フォーマット、ラベル運用、EpicサブIssue紐づけ、PR作成前セルフレビュー観点、レビュー重要度基準、gh CLI文字化け防止規約、およびシステムテスト由来のバグ管理・備考トリアージ・回帰確認運用
---

# IssueおよびPull Request (PR) 作成ルール

本プロジェクトにおける GitHub Issue と Pull Request の作成基準、ラベル運用、PR 作成前セルフレビュー観点、およびレビュー重要度基準をリポジトリ内自己完結の正本として定めます。
作業（機能追加、バグ修正、UI 改修、リファクタリング、設計策定など）を開始する際は、原則として事前に Issue を作成してください。

---

## 1. Issue の作成ルール

### 1.1 タイトルの付け方
タイトルは作業内容がひと目で分かる簡潔な日本語とし、先頭に半角の角括弧 `[]` で種別プレフィックスを付与します。

| プレフィックス例 | 用途 |
| :--- | :--- |
| `[機能追加]` | 新しい機能の追加 |
| `[機能改善]` / `[機能変更]` | 既存機能の使い勝手・挙動改善・仕様変更 |
| `[バグ修正]` / `[不具合修正]` | 不具合・エラーの修正 |
| `[UI変更]` / `[UI改修]` | 画面レイアウトや見た目の改善 |
| `[パフォーマンス改善]` | 起動速度・描画・メモリ・CPU 負荷の改善 |
| `[リファクタ]` / `[リファクタリング]` | 振る舞いを変えないコード整理・構造改善 |
| `[検討・仕様策定]` | 仕様検討・ドキュメント整備が主目的のタスク |
| `[Epic]` | 複数のサブ Issue を束ねる親 Issue |
| `[OOUI PhaseX]` | OOUI 設計・移行プロジェクトに紐づくタスク |

### 1.2 本文の必須構成（5 セクション）
Issue 本文には、意図・変更範囲・仕様書影響を後から正確に追跡できるよう、以下の 5 セクションを必ず記載します。

1. **`### 1. 概要 (Overview)`**
   - 背景（現状の課題）と目的（達成したいゴール）を簡潔に記載します。
2. **`### 2. 実装内容 (Implementation Details)`**
   - 具体的な変更アプローチをレイヤーやコンポーネントごとに箇条書きで記載します。
   - 変更・新規作成するファイルパスおよび関連するクラス・メソッド・プロパティ名を明記し、複数ステップはチェックボックス（`- [ ]`）で分割します。
3. **`### 3. 期待される動作 (Expected Behavior)`**
   - 実装後に満たすべき完了条件をチェックボックス（`- [ ]`）で記載します（バグ修正時は再現手順も併記）。
4. **`### 4. 更新対象の仕様書 (Target Specs)`【必須】**
   - [cldd_rules.md](cldd_rules.md) に従い、`python tools/check_spec_sync.py --files <変更予定ファイル...>` で該当する異本（`設計/基本設計/`・`設計/詳細設計/` 配下）を確認し、更新対象パスをチェックボックス形式で記載します。
   - 関連する **原典（`設計/原典/`）および 3 桁要件 ID（`CN-*-*` / `CN-*-INV-*`）** がある場合は必ず明記します（確定済み原典は人間のみ編集可のため、原典改定が必要な場合は `distill-canon` によるドラフト／RFC 提案または人間による確定を前提とします）。
   - 仕様変更を伴わない内部変更等で更新不要な場合は、省略せず **「なし（理由: ...）」** と明記します。
5. **`### 5. 関連Issue (Related Issues)`**
   - 親 Issue（Epic）や関連 Issue がある場合はリンクします（例: `- 親Issue: #31`）。

#### テンプレート例
```markdown
### 1. 概要 (Overview)
- **背景 (Background)**: 現状の課題を簡潔に記載します。
- **目的 (Objective)**: 本 Issue で達成したいゴールを記載します。

### 2. 実装内容 (Implementation Details)
- **データモデル / バックエンド** (`AppSettings.cs`, `SettingsService.cs`)
  - [ ] 設定プロパティの追加と永続化処理
- **UI / ViewModel** (`SettingsDialog.xaml`, `SettingsViewModel.cs`)
  - [ ] 設定項目の UI コントロール追加とバインディング

### 3. 期待される動作 (Expected Behavior)
- [ ] 設定画面で値を変更すると即座に反映され、アプリ再起動後も設定が保持されること。

### 4. 更新対象の仕様書 (Target Specs)
- 関連する原典: `設計/原典/機能要件/10_設定・カスタマイズ.md`（`CN-SET-001`）
- [ ] `設計/基本設計/画面設計/設定/設定UI仕様書.md`

### 5. 関連Issue (Related Issues)
- 親Issue: #31
```

### 1.3 ラベル（タグ）運用ルール
Issue 作成時は、必ず **種別ラベル**・**領域ラベル（1 つ以上必須）**・**フェーズラベル（原則 1 つ必須、複数フェーズにまたがる親 Epic のみ複数可）**、該当時は **構造・プロジェクトラベル** を組み合わせて付与します（事前に `gh label list` で実在確認すること）。

- **領域ラベル（Area）※必須で 1 つ以上付与**:
  - `area:backend`: コアロジック、音声処理、データ永続化、ファイル操作、機器転送ロジック、設定保存など
  - `area:frontend`: WPF / XAML 実装、ViewModel、画面遷移、ドラッグ＆ドロップ等のインタラクション実装
  - `area:ui-design`: UI デザイン、レイアウト設計、テーマ・デザインシステムなど
  - `area:spec`: 原典（Canon）・基本設計（機能仕様・画面設計・ユースケース・主要オブジェクト等）・詳細設計ドキュメントの策定・更新
- **フェーズラベル（Phase）※原則 1 つ必須（リリース計画・優先度管理）**:
  - `phase:0-beta`: フェーズ0：ベータ版リリースに向けた必須対応（および開発・エージェント基盤などフェーズ 0〜3 通じて対応する基盤タスク）
  - `phase:1-v1.0`: フェーズ1：バージョン1.0（正式版）リリース向け対応
  - `phase:2`: フェーズ2：v1.0後の機能拡張・UX向上
  - `phase:3`: フェーズ3：中長期・将来的な拡張テーマ
  - ※複数フェーズにまたがる親 Epic のみ、該当する複数のフェーズラベルを併用可。
- **構造・プロジェクトラベル（該当時に付与）**:
  - `epic`: 複数のサブ Issue を束ねる親 Issue（Epic）
  - `ooui`: OOUI（オブジェクト指向 UI）設計・移行プロジェクト関連
- **種別ラベル（GitHub 標準）**:
  - `enhancement`: 機能追加・改善・UI 改修・リファクタリング
  - `bug`: バグ・不具合修正
  - `documentation`: ドキュメント作成・更新のみが目的の場合

### 1.4 Epic Issue とサブ Issue の紐づけルール（GitHub Sub-issues）【必須】
複数の子 Issue を束ねる Epic Issue（`epic` ラベル／`[Epic]` プレフィックスを付与する親 Issue）を作成する際は、本文内のチェックリストや一覧表での記載だけにとどめず、**必ず GitHub の Sub-issues（サブ Issue）機能で親 Epic に子 Issue を紐づける**ことを必須ルールとします。

- **Epic Issue 新規作成時**: 配下となる子 Issue をすべて作成（または既存 Issue を特定）したうえで、親 Epic に対して GitHub Sub-issues として紐づけます。
- **既存 Epic への子 Issue 追加時**: 既存の Epic 配下に新しい子 Issue を起票した場合も、同様に親 Epic へ GitHub Sub-issues として紐づけます。
- **他親への既存紐づけ時の注意**: GitHub Sub-issues では 1 つの子 Issue が同時に属せる親 Issue は 1 つのみです。既存 Issue がすでに別の親 Epic に紐づいている場合は、無断で親を付け替えずユーザーへ確認してください。
- **CLI での具体的な紐づけ・確認手順**: [generate-detailed-issue](../skills/generate-detailed-issue/SKILL.md) Section 6 を参照してください。

---

## 2. Pull Request (PR) の作成ルール

作業が完了し、ベースブランチ（原則 `develop`、Epic 子 Issue の場合は当該 Epic の統合ブランチ）へマージする際は Pull Request を作成します。

### 2.1 Base ブランチ・ブランチ命名・タイトル規約
- **Base ブランチ（原則）**: **`develop`** を指定します（`main` への直接 PR / マージは禁止）。
- **例外規定（Epic 配下の子 Issue PR）**: Epic Issue 配下の子 Issue に限り、マージ先（Base ブランチ）は **`develop` ではなく当該 Epic の統合ブランチ（`epic/<Epic番号>-<簡潔な説明>`）** を指定します（例: `gh pr create --base epic/401-lyrics-display`）。全子 Issue の統合ブランチへのマージ完了後、改めて統合ブランチから `develop` へ最終統合 PR を作成し、ユーザー判断で `develop` へマージします。
- **PR タイトル命名規則**: `[機能追加]` / `[バグ修正]` / `[UI改修]` / `[リファクタ]` など半角 `[]` の日本語プレフィックスを使用します（`feat:` 等の英語プレフィックスは使用禁止）。

### 2.2 Pull Request 本文の必須項目
1. **関連 Issue の紐付け（必須）**:
   - 本文の先頭に **`Closes #<Issue番号>`** を **1 行 1 件** で必須記載します（`Resolves #N` や `Fixes #N` ではなく `Closes #N` に統一）。解決対象 Issue が複数ある場合は、対象全件を 1 行 1 件で列挙します。
   - **Epic 子 Issue PR（`epic/<Epic番号>-*` 向け）**: 追跡性のため、当該子 Issue の `Closes #<子Issue番号>` を必須記載します（※GitHub の自動クローズはデフォルトブランチ向けマージ時にのみ発火します）。
   - **Epic 統合 PR（`epic/<Epic番号>-*` → `develop`）**: 統合 PR で解決される **親 Epic（`Closes #<Epic番号>`）および対象子 Issue 全件（`Closes #<子Issue番号>`）** を 1 行 1 件で必須記載します。**別枠で継続運用する親 Epic（例: `#371`）や今回完了しない Issue は `Closes` せず**、本文内で参照のみ記載してください。
   - **明示免除ルール**: Issue をクローズしない特別な PR（緊急ホットフィックス・Revert・リリース準備等）に限り、`Closes #<Issue番号>` の代わりに **`No-Issue: <具体的な理由>`** を 1 行で明記できます（理由なし・プレースホルダー `<理由>` のみは無効）。
   - **テンプレート・機械検証**: [.github/PULL_REQUEST_TEMPLATE.md](../../.github/PULL_REQUEST_TEMPLATE.md) を標準テンプレートとし、`tools/check_pr_closes.py`（GitHub Actions: [.github/workflows/pr-body-check.yml](../../.github/workflows/pr-body-check.yml)）で PR 本文の有効な `Closes #<数値>` または `No-Issue: <理由>` を自動検証します。
2. **概要 (Overview)**: この PR で何を行ったかの全体像。
3. **対応内容 (Changes Made)**: 実際に変更・追加した内容の箇条書き。
4. **確認事項 (Checklist)／検証結果**:
   - 統合検証ハーネス（`.\tools\verify_loop.ps1 -Full -BaseBranch "<BaseBranch>" -PreferOriginBase`）全 10 ゲートの実行結果。
   - **仕様書同期結果**: 更新した `設計/` 配下の異本ファイル一覧、または更新不要の理由（確定済み原典 `設計/原典/` への無断変更がないことも含む）。
   - **ライセンス記載確認結果**: `THIRD-PARTY-NOTICES.md` の更新有無または更新不要の理由、`tools/check_license_sync.py` の結果。
   - **スコープ差分**: 後続 Issue 化する事項がある場合は明記。

### 2.3 PR 作成前セルフレビュー基準（統合検証・主要チェック観点）
PR 作成前に必ず以下を検証します（詳細なチェック手順・外部結合点トレースは [review-pr](../skills/review-pr/SKILL.md) を正本として参照してください）：

1. **統合検証ハーネス（全 10 ゲート PASS 必須）**:
   ```powershell
   .\tools\verify_loop.ps1 -Full -BaseBranch "<BaseBranch>" -PreferOriginBase
   git log origin/<BaseBranch>..HEAD --stat
   ```
   - Gate 1 隔離ビルド（エラー 0・警告 0）／Gate 2 全 5 テストプロジェクト合格／Gate 3 仕様書同期・リンク切れ 0／Gate 4 XAML バインディング等価性／Gate 5 Python ツール単体テスト／Gate 6 サードパーティライセンス記載同期／Gate 7 コミットメッセージ規約／Gate 8 DDD・アーキテクチャ境界／Gate 9 ユースケース⇔アプリケーション層対応／**Gate 10 原典保護・整合検証（`tools/check_canon_guard.py`）** のすべてが終了コード `0` で合格し、`.agent_build/` が残留していないこと。
2. **Git・コミット粒度**: 複数レイヤー・複数責務を 1 コミットへ集約せず（目安 500 行超の巨大単一コミット禁止）、意味のある単位で分割コミットしていること。不要ファイル（`bin/`, `obj/`, `.agent_build/`, 一時ファイル等）が混入していないこと。
3. **アーキテクチャ・DI・ライフサイクル**: 4 層単方向依存、DI 登録・Singleton 共有、`IDisposable`・イベント購読解除、イベントとサービスの二重呼び出し防止。
4. **コーディング規約・XML コメント**: 全 `public` 要素への日本語 XML コメント（末尾句点なし・`<param>`/`<returns>` 完備）、Null 安全、ソート対称性。
5. **パフォーマンス最適化**: `設計/詳細設計/非機能設計/index.md` および `設計/詳細設計/非機能設計/00_共通パフォーマンス設計方針.md`（共通 10 原則：UI スロットリング／デバウンス、UI 仮想化 4 属性・親 `ScrollViewer` 禁止、`Visibility="Collapsed"`、高負荷エフェクト排除、画像 `Freeze()`、安全な `Dispatcher` ガード、キャッシュ優先／増分更新、非同期並列度制御、リアルタイムオーディオスレッドのゼロアロケーション・ノンブロッキング）への準拠。
6. **UI / XAML・デザインシステム**: [ui_spec_rules.md](ui_spec_rules.md)（Dark/Light 両テーマ視認性、色直書き禁止、`CommonControlStyles.xaml` 優先利用、`MultiDataTrigger` ホバー配色分離、実データ供給経路との結合）。
7. **テスト品質・異本同期・原典整合**: [test_rules.md](test_rules.md)（5 テストプロジェクト 1 対 1 配置、`sut`、AAA、日本語名、`using` 破棄、`WpfStaTestHelper`）、[cldd_rules.md](cldd_rules.md)（異本 As-Is 直接書き換え・形式的末尾追記禁止・確定済み原典の無断改変禁止・該当原典の要件／不変条件との整合）。

### 2.4 レビュー指摘の重要度基準（4 段階）

| 重要度 | 位置づけ | 判定基準 | 対応方針 |
| :--- | :--- | :--- | :--- |
| 🔴 **Critical** | マージブロッカー | クラッシュ、データ破損、UI フリーズ（$O(N^2)$ 等）、イベント多重発火による状態破綻、セキュリティ問題、確定済み原典（`設計/原典/`）の無断改変 | **マージ前に必須修正** |
| 🟠 **High** | 重大な不具合・機能欠損 | 実運用で機能が動作しない（データ未ロード・ボタン非活性固着等）、デッドロックリスク、`PublishSingleFile` LGPL 静的結合等のライセンス違反リスク・`bin/` DLL 誤追跡、誤操作による意図しない挙動、明確な原典要件・不変条件違反 | **原則マージ前に修正** |
| 🟡 **Medium** | 品質・保守性・UX 改善 | コミット粒度の過大、`Closes #<Issue番号>`（または免除表記 `No-Issue: <理由>`）の欠落／Epic 統合 PR での対象子 Issue 列挙漏れ、仕様・UI・永続化変更に伴う異本仕様書の未更新または形式的末尾追記のみ、`THIRD-PARTY-NOTICES.md` 更新漏れ、テーマ視認性低下、レイアウトズレ、デバウンス欠如、ソート不安定、`CanExecute` 連動漏れ、設計の軽微な不整合 | 修正推奨（大きい場合は後続 Issue 化も可） |
| 🟢 **Low** | 軽微・提案 (Nitpick) | テスト拡充提案、`using` 化、文言・コメントの微調整、PR 記述形式の統一 | 任意対応 / 次回反映 |

---

## 3. GitHub CLI (`gh`) で Markdown 本文を扱う際の規約（文字化け・制御文字展開防止）

Windows PowerShell 環境で `gh issue create` / `gh issue edit` / `gh pr create` / `gh pr edit` に日本語やコードスパンを含む Markdown 本文を渡す際は、以下を徹底してください（関連スキルでは本セクションを正本として参照します）。

1. **シングルクォートヒアストリング（`@'...'@`）またはリテラル書き込みの使用**:
   - `--body-file` 用の Markdown 一時ファイルを PowerShell で生成する場合、ダブルクォートヒアストリング（`@"..."@`）はバッククォート記法（`` `a ``・`` `t ``・`` `r ``・`` `n `` 等）が制御文字へ展開され、コードスパン内のパスや識別子が破損・文字化けする原因となるため**使用禁止**とします。
   - 必ず **シングルクォートヒアストリング（`@'...'@`）** または `write_file` 等のリテラル書き込みを使用してください。
2. **UTF-8 エンコーディング出力と `--body-file` 経由の実行**:
   - 日本語を含む本文はコマンド引数（`--body "..."`）へ直接渡さず、UTF-8 で一時ファイルへ出力したうえで `--body-file` 経由で渡してください。
3. **使用後の確実な削除**:
   - 作成した一時ファイルは `gh` コマンド実行後に必ず削除し、リポジトリや `git status` へ残留させないでください。

---

## 4. システムテスト由来のバグ管理・備考トリアージ・回帰確認運用

Windows-MCP と AI エージェントを用いた実画面システムテスト（正本: [system_test_rules.md](system_test_rules.md) および [tests/system/README.md](../../tests/system/README.md)）で検出された不具合（`FAIL`）および実行中の気づき・備考（`observations` / `notes`）は、以下の手順に従って GitHub Issue / Epic 上で一貫管理します。

### 4.1 システムテストサイクルごとの親 Epic 運用
1. **テストサイクル親 Epic の作成**:
   - リリース前検証や特定機能群の回帰確認など、システムテストの実施サイクルごとに 1 件の親 Epic Issue（タイトル例: `[Epic] システムテスト実施（<サイクル名>）`、`epic` ラベル付与）を作成します。
2. **バグ Issue の起票と 5 セクション準拠**:
   - `report.md` で検出された `FAIL` および後述のトリアージでバグ起票対象と判定された項目は、[.github/ISSUE_TEMPLATE/bug_report.yml](../../.github/ISSUE_TEMPLATE/bug_report.yml)（CLI 起票時は [generate-detailed-issue](../skills/generate-detailed-issue/SKILL.md) を用い、セクション 1.2 の 5 セクション構成に準拠）を使用してバグ Issue を起票します。
   - 関連シナリオ ID（例: `ST-PL-001`）、関連原典 ID（例: `CN-PL-001`）、重要度（セクション 2.4 の 4 段階基準）、再現手順・発生頻度、実行環境（OS / 解像度・DPI / 音声出力デバイス / ビルド種別・コミット SHA）、エビデンス（スクリーンショット PNG・NLog / `BindingError` 抜粋）を漏れなく記載します。
   - ラベルはセクション 1.3 に従い、`bug` に加えて **領域ラベル（`area:*`）1 つ以上** と **フェーズラベル（`phase:*`）1 つ** を付与します。
   - エージェントが独断で無差別起票せず、`report.md` の内容を確認・トリアージしたうえで起票します（[system_test_rules.md](system_test_rules.md) Section 4.3 準拠）。
3. **GitHub Sub-issues による親 Epic への紐づけ（必須）**:
   - 起票したすべてのバグ Issue は、セクション 1.4 に従い **必ず当該テストサイクルの親 Epic へ GitHub Sub-issues として紐づけ**、未修正バグの残件数・重要度別進捗を一元追跡します。

### 4.2 `report.md`「気づいた点・備考（Observations / Notes）」のトリアージ基準
`report.md` セクション 4 に横断集計された `observations` / `notes`（`PASS` シナリオ由来の観察事項および `run_observations` を含む）は、以下の 4 分類に基づいてトリアージします。

| 分類 | 対応する `suggested_action` | 判定基準 | アクション |
| :--- | :---: | :--- | :--- |
| **① バグ Issue 化** | `file_bug` | 機能不具合、クラッシュ、想定外の NLog `ERROR` / XAML `BindingError`、明確な原典要件・不変条件違反 | [.github/ISSUE_TEMPLATE/bug_report.yml](../../.github/ISSUE_TEMPLATE/bug_report.yml) で `bug` Issue を起票し、セクション 2.4 の基準で重要度を判定したうえでテストサイクル親 Epic へ GitHub Sub-issues 紐づけする。 |
| **② 機能改善 Issue 化** | `ux_improvement` | 仕様違反ではないが、UI/UX の違和感・ちらつき・操作性向上・体感パフォーマンス改善・テスト基盤改善として対応価値がある事項 | `enhancement` ラベルで機能改善 Issue（`[機能改善]` / `[UI改修]` / `[パフォーマンス改善]` 等）を起票し、適切な領域・フェーズラベルを付与してバックログ化する。 |
| **③ 原典 RFC / 仕様確認** | `spec_check` | 原典（`設計/原典/`）の記載が曖昧・未定義、または実装・ユーザー期待との解釈差が確認された事項 | 確定済み原典は人間のみ編集可（[cldd_rules.md](cldd_rules.md)）のため、必要に応じて [distill-canon](../skills/distill-canon/SKILL.md) による改定提案（RFC / `設計/原典_draft/`）または `[検討・仕様策定]` Issue を作成し、仕様確定後に実装・シナリオへ反映する。 |
| **④ 記録のみクローズ** | `note_only` | 一過性の環境事象、既知の軽微事項、または現時点で追加対応不要と判断した事項 | GitHub Issue は起票せず、当該実行の `report.md`（ローカル実行ログ）への記録をもってトリアージ完了（記録のみクローズ）とする。 |

### 4.3 バグ修正 PR マージ後の回帰確認・クローズフロー
1. **修正 PR マージと再実行の分離**:
   - バグ修正 PR のマージ直後をもってシステムテスト上の不具合解消とはみなさず、**マージ後の最新ビルドで該当するシステムテストシナリオ（`ST-<AREA>-NNN`）を再実行し、`PASS`（NLog `ERROR` / XAML `BindingError` が 0 件、かつ関連シナリオにデグレがないこと）を確認して初めて回帰確認完了**とします。
2. **Issue クローズおよび Reopen の扱い**:
   - **Epic 統合ブランチ等へマージされた場合（Issue が Open 維持）**: 該当シナリオの再実行 `PASS` を確認したうえで、確認結果（Run ID・再実行シナリオ ID・PASS 確認日時）を Issue コメントへ記録し、Issue をクローズします。
   - **デフォルトブランチ（`develop`）へマージされ `Closes #<Issue番号>` で自動クローズされた場合**: 該当シナリオの再実行 `PASS` を確認したうえで、回帰確認結果コメントを同 Issue へ追記します。万一再実行で `FAIL` となった場合は、同 Issue を Reopen する（または新規バグ Issue を起票して親 Epic へ Sub-issues 紐づけする）。
3. **テストサイクル親 Epic のクローズ**:
   - 親 Epic 配下に紐づく全バグ Issue の回帰確認・クローズが完了し、当該テストサイクルの終了基準を満たした時点で親 Epic をクローズします。
