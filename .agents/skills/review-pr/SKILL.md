---
name: review-pr
description: GitHub Pull Request のコードレビューおよび PR 作成前のセルフレビュー（内部レビュー）を実施し、プロジェクト規約・コミット粒度・設計書・パフォーマンス基準・テスト品質に基づいて検証し、必要に応じて GitHub PR へインラインレビューコメントを投稿するスキル。PR レビューやセルフレビューを依頼された際に使用する。
---

# PR レビュー・セルフレビュースキル (review-pr)

このスキルは、Audio Effector リポジトリにおける **GitHub Pull Request のコードレビュー** および **PR 作成前のセルフレビュー（内部レビュー）** を体系的かつ高精度に実施するための手順を定義します。

---

## 適用モード

依頼内容に応じて以下の 2 モードを使い分けます。

1. **GitHub PR レビューモード**: PR 番号・PR URL が指定された場合。差分・コミット履歴（粒度）・関連 Issue・実コードの呼び出し経路を精査し、検証結果と修正完了の条件を実装担当へ報告する。レビュー担当の作業は調査・検証・指摘までとし、PR の実装修正は実装担当が行う。投稿を依頼された場合は Step 5 に従う。マージや関連 Issue のクローズも依頼された場合は、指摘の解消と検証済み HEAD を確認してから実行し、GitHub 上の結果を報告する。
2. **PR 作成前セルフレビュー（内部レビュー）モード**: ローカル作業ブランチの PR 作成前チェックを依頼された場合。対象ベースブランチ `<BaseBranch>`（通常 Issue は `develop`、Epic 子 Issue は当該 Epic の統合ブランチ `epic/<Epic番号>-<説明>`）を基準に `git log <BaseBranch>..HEAD --stat`・`git diff <BaseBranch>...HEAD`（および未コミット差分）を対象として同じ観点で検証し、修正すべき項目を報告（または修正）する。GitHub 投稿は行わない。

---

## ワークフロー手順

### Step 1: コンテキスト・差分・コミット履歴の収集（並列実行）

#### GitHub PR レビューモードの場合
```powershell
# PR メタデータ・関連 Issue・差分・コミット一覧（数・メッセージ・変更規模）を取得
gh pr view <PR番号> --json title,body,baseRefName,headRefName,headRefOid,files,commits,comments,reviews
gh pr diff <PR番号>
gh issue view <関連Issue番号> --json title,body,comments
```

> **必須確認（コミット粒度の把握）**: `commits` の件数と `files` の合計変更行数・レイヤー数を確認し、必要に応じてローカルで `git log origin/<baseRefName>..origin/<headRefName> --stat`（または `gh api repos/<owner>/<repo>/pulls/<PR番号>/commits`）を実行して、**`baseRefName` を基準としたコミットごとの変更ファイル・行数の偏り**を把握します（Epic 子 Issue PR の場合は `baseRefName` が `epic/<Epic番号>-<説明>` となります）。

#### PR 作成前セルフレビューモードの場合
```powershell
git status
git log <BaseBranch>..HEAD --stat
git diff <BaseBranch>...HEAD
```

#### 参照すべきプロジェクト基準・設計書
変更内容に応じて該当するリポジトリ内ルール・設計書を必ず確認します（セルフレビュー基準および重要度基準の正本は [issue_pr_rules.md](../../rules/issue_pr_rules.md) を参照）：
- **Git / PR 運用・コミット粒度**: [branch_operation_rules.md](../../rules/branch_operation_rules.md), [git_operation_rules.md](../../rules/git_operation_rules.md), [issue_pr_rules.md](../../rules/issue_pr_rules.md)
- **CLDD・原典保護・仕様書同期**: [cldd_rules.md](../../rules/cldd_rules.md), `設計/原典/index.md`（および対象機能の `設計/原典/` 配下）, `設計/spec_map.json`
- **ビルド・テスト**: [build_rules.md](../../rules/build_rules.md), [test_rules.md](../../rules/test_rules.md)
- **アーキテクチャ・規約**: `設計/詳細設計/アーキテクチャ/アーキテクチャ全体設計書.md`、`.editorconfig`（コーディング規約の正本は GitHub Wiki「静的解析・コーディング規約」およびビルド静的解析アナライザ）
- **パフォーマンス**: `設計/詳細設計/非機能設計/index.md`, `設計/詳細設計/非機能設計/00_共通パフォーマンス設計方針.md`（および該当路線の詳細設計書）
- **UI / デザイン / バインディング**: `設計/基本設計/デザインシステム/01_デザイントークン仕様書.md`, [ui_spec_rules.md](../../rules/ui_spec_rules.md), `設計/詳細設計/非機能設計/06_XAMLバインディング検証基盤.md`, および対象画面の `設計/基本設計/画面設計/<画面名>/*UI仕様書.md`

---

### Step 2: 周辺コードと実実行経路の深掘りトレース

初回レビューでは、変更された状態や判定を共有する入口と、その結果を利用する箇所を先に洗い出す。関連 Issue と既存仕様から、操作前の状態・操作・期待する結果を整理し、差分が影響する組み合わせをまとめて検証する。

- 状態が次の操作に引き継がれる場合は、公開 API や UI 操作から開始し、次の遷移や終了通知まで確かめる。例えば再生キューの最終曲判定では、同じ曲が先頭と末尾にある場合の自動送りと、単曲指定で末尾に移った場合の両方が関係する。
- 既存テストがモックや内部フィールドの操作で状態を作っている場合は、通常の入口も同じ分岐を通るか確認する。不足する経路は必要に応じて隔離環境で再現し、再現用の変更は PR に含めない。
- 初回の結果は一括して報告し、各指摘に再現操作、期待値、実際の結果、修正後に守るべき既存動作を添える。再レビューでは前回確認したコミットから最新 HEAD までの差分を調べ、各指摘の完了条件と、修正で影響を受ける共有経路を再確認する。

**diff 内のコードだけを見て終わらせないこと。** 以下の「外側の結合点」を必ず実ファイルで確認します：
1. **データ供給元**: ViewModel / View が参照・表示・検索・ソートしているプロパティ（例: `Track.Genre` 等）が、実際の読み込み処理（例: `LibraryViewModel.LoadLibrary()`）で確実にセットされているか。
2. **イベント購読先・発火元**: イベント（`PlaybackRequested`, `CollectionChanged` 等）の購読先と発火元を両方追い、**二重呼び出し**（例: `SetPlaylist` の重複実行）や **$O(N^2)$ の連鎖発火**（1 件ずつの `Add` に対する毎件フル再構築）が起きないか。
3. **テーマ・スタイル定義**: XAML が参照している `DynamicResource` / `StaticResource` の実定義を `DarkTheme.xaml`・`LightTheme.xaml`・`App.xaml` の両方で確認し、ライトテーマ時のコントラスト崩れやハードコード色がないか。特に選択状態を持つボタンでは、親・共通スタイルの `ControlTemplate.Triggers` と子スタイルの `Style.Triggers` の間で `IsMouseOver` 背景上書きが優先順位競合していないか実テンプレートまで遡って確認する。
4. **DI 登録とライフサイクル**: `DependencyInjection.cs`・`MainViewModel.cs` における Singleton 共有と `Dispose()` の整合性。特に `MainViewModel.cs` で共有リポジトリ・共有アプリケーションサービスの解決／フォールバック生成が、それらを利用する全子 ViewModel の生成より前に配置され、DI 経路・非 DI フォールバック経路の双方で同一インスタンスが共有されているか。
5. **新規 JSON 永続化リポジトリ／データファイルの保存先移行・リロード連動**: 新規 JSON データファイルや永続化リポジトリを追加・変更する PR では、以下の 4 点セットに**片落ち（特に `DefaultManagedFileNames` への登録と `MainViewModel` リロード処理の片側漏れ）**がないか実ファイルで突合する：
   - **動的パス解決と DI 登録**: `IDataDirectoryProvider` による保存先動的追従、`IJsonFileLockHelper` による排他／原子的書き込み、`AudioEffector.Infrastructure/DependencyInjection.cs` への Singleton 登録。
   - **データ移行対象への登録**: `AudioEffector.Application/ApplicationServices/DataDirectoryMigrationService.cs` の `DefaultManagedFileNames` へのファイル名追加。
   - **保存先変更時の UI リロード連動**: `AudioEffector/Presentation/ViewModels/MainViewModel.cs` のデータ保存先変更時リロード処理（`ReloadDataAfterDirectoryChange()`）における対象 ViewModel の `Refresh()` / 再読込呼び出し追加。
   - **DI・並行書き込み回帰テスト**: `AudioEffector.Infrastructure.Tests/Repository/JsonRepositoryConcurrencyAndDiTests.cs` のカスタム `dataDirectory` テストおよび専用リポジトリテストでの検証追加。

---

### Step 3: 自動検証コマンドの実行

レビュー対象ブランチがローカルにチェックアウトされている（または切り替え可能な）場合、以下を実行して事実確認を行います（`.agents/rules/build_rules.md` 厳守）：

```powershell
# 推奨: 統合検証ハーネス（全 10 ゲート一括検証: 隔離ビルド・全5テストプロジェクト・仕様書同期・XAML等価性・Pythonツールテスト・ライセンス同期・コミットメッセージ・DDD境界・ユースケース対応・Gate 10 原典保護）
.\tools\verify_loop.ps1 -Full -BaseBranch "<baseRefName>" -PreferOriginBase

# --- 個別検証コマンド ---
# 1. 隔離ビルド（エラー 0・警告 0 の確認）
dotnet build AudioEffector.sln -p:UseArtifactsOutput=true -p:ArtifactsPath="$(Get-Location)\.agent_build"
dotnet test AudioEffector.sln -p:UseArtifactsOutput=true -p:ArtifactsPath="$(Get-Location)\.agent_build" --no-build
Remove-Item -Recurse -Force -Path '.agent_build' -ErrorAction SilentlyContinue

# 2. XAML 変更を含む場合は静的バインディング・固定インデクサ・UserControl StaticResource 自己完結性検証
python tools/check_equivalence.py --xaml --indexer

# 3. 仕様書同期チェック（変更コードに対応する異本仕様書の更新漏れ・リンク切れ確認）
# ※ PR レビュー時は PR の baseRefName（通常は develop、Epic 子 Issue PR は epic/<Epic番号>-<説明>）を基準に比較する
python tools/check_spec_sync.py --base origin/<baseRefName> --strict
python tools/check_spec_sync.py --validate
# ※ PR 対象ブランチをチェックアウトしていない場合は、PR の変更ファイル一覧を --files で渡して確認可能

# 4. サードパーティライセンス記載同期チェック（製品 *.csproj のパッケージ追加・更新、外部アセット/モデル変更時の THIRD-PARTY-NOTICES.md 更新漏れ・LGPLリスク確認）
python tools/check_license_sync.py --base origin/<baseRefName> --strict

# 5. コミットメッセージ規約チェック（小文字 Type・日本語現在形 Subject・Merge/Revert 免除の機械検証）
python tools/check_commit_messages.py --base origin/<baseRefName>

# 6. DDD・レイヤー境界順守チェック（Domain 層の UI/シリアライズ/外部層依存および Presentation 層の Infrastructure・I*Repository 直接依存を機械検証）
python tools/check_ddd_architecture.py --base origin/<baseRefName>

# 7. ユースケース⇔アプリケーション層対応チェック（設計/基本設計/ユースケース/*.md の Service.Method 実在性および ApplicationService 公開メソッドの仕様書網羅を機械検証）
python tools/check_usecase_app_mapping.py --base origin/<baseRefName>

# 8. Gate 10 原典保護・整合検証（確定済み原典 設計/原典/ の無断改変検知・3 桁要件 ID 書式/重複・逆向きリンク禁止・階層規約を機械検証）
python tools/check_canon_guard.py --base origin/<baseRefName> --validate

# 9. テスト Trait カテゴリ付与検証（変更・追加テストの Category=Unit / Integration 付与漏れ・無効値を機械検証）
python tools/check_test_traits.py --base origin/<baseRefName>
```

> **注意**: テストがバックグラウンド実行になった場合は長時間放置せずログ進行を監視し、ハング時は速やかに中断して原因を報告します。また、未コミット変更がある状態では勝手に `git checkout` を行わないでください。

---

### Step 4: 多角的チェックと重要度分類

以下の 6 カテゴリで漏れなく検証し、検出した指摘を重要度別に分類します。機械検知可能な項目は Step 3 の自動検証コマンドへ委譲し、ここでは各正本を参照したうえでレビュアーが見落としやすい重要観点を重点確認します：

1. **Git・ブランチ・PR 規約・コミット粒度（必須チェック）**（正本: [branch_operation_rules.md](../../rules/branch_operation_rules.md), [git_operation_rules.md](../../rules/git_operation_rules.md), [issue_pr_rules.md](../../rules/issue_pr_rules.md)）:
   - **Base ブランチ・命名規則**: 通常 PR は Base `develop`・Head `<Type>/<Issue番号>-<説明>`、Epic 子 Issue PR は Base `epic/<Epic番号>-<説明>`・Head `<Type>/<子Issue番号>-<説明>`（Epic 子 Issue に「Base が `develop` でない」と誤指摘しないこと）、Epic 統合 PR は Base `develop`・Head `epic/<Epic番号>-<説明>`。
   - **コミットメッセージ規約**: Step 3 の `check_commit_messages.py` 結果でエラー 0 件を確認する。
   - **コミット粒度（巨大単一コミットの禁止）**: `git log --stat` でコミット数・変更行数・レイヤー構成を確認する。複数レイヤー／複数責務の 1 コミット集約、500〜1,000 行超の巨大変更、異なる変更種別（`feat` と `fix`/`test` 等）の混在、変更ストーリー不追従はいずれも NG とし、**🟡 Medium 以上** でレイヤー・責務単位の具体的な分割案を提示する。
   - **PR メタデータ**: タイトル `[種別]`、本文必須項目（`Closes #N` / `Resolves #N`、概要、対応内容、確認事項）、不要ファイル混入なしを確認する。
2. **アーキテクチャ・DI・イベント整合性**:
   - 4 層単方向依存、DI 登録、`MainViewModel.cs` における共有リポジトリ／サービスの解決・フォールバック生成順序（Step 2 項目 4 参照）。
   - **DDD 順守チェック観点**（機械検証は Step 3 の `check_ddd_architecture.py` と併用）：
     - エンティティの同一性判定が強型付け ID のみで行われているか（`FilePath` や可変 `Name` に依存していないか）
     - 集約間の参照が ID 経由で行われているか（ファイルパスリストや他集約インスタンスの直接保持をしていないか）
     - Domain 層に UI 一時状態・表示整形・`INotifyPropertyChanged`・`[JsonIgnore]`・`SchemaVersion` が混入していないか
     - エンティティの不変条件がドメインメソッドで守られているか（不要な `public set` や可変コレクション露出がないか）
     - Presentation 層から Infrastructure 層・`TagLib`・直接ファイル I/O・ドメインリポジトリ（`I*Repository`）へ直接依存していないか（ViewModel から `ApplicationService` をバイパスする二重経路を生んでいないか）
     - **アプリケーション層 ⇔ ユースケース 1 対 1 対応**（機械検証は Step 3 の `check_usecase_app_mapping.py` と併用）：`ApplicationService` の新規・変更公開 API が `設計/基本設計/ユースケース/*.md` と 1 対 1 対応しているか、改名・削除による陳腐化参照が残っていないか
   - 新規 JSON 永続化リポジトリ／データファイル追加時の 4 点セット片落ちチェック（Step 2 項目 5 参照）。
   - イベント購読による単一通知経路と明示リフレッシュ呼び出しの重複による二重リフレッシュ防止、購読解除・`Dispose` 漏れ。
   - スレッド境界とデッドロック防止：`lock` 保持中の同期 `_uiDispatcher.Invoke(...)` 等を禁止し、ロック解放後ディスパッチ・`BeginInvoke`・`volatile` 等のスレッド安全設計を確認する。
3. **ロジック・コーディング規約・XML コメント**:
   - Null 安全、並行・状態遷移のスレッド安全性（ロック解放後ディスパッチ時の最新状態・破棄済みガード）、ソート昇降順の対称性（タイブレーカー）。
   - **ファイル名サニタイズとパス逸脱防御**: 外部デバイス由来パスの末尾セパレータ基準抽出（`Path.GetFileName` 単独による `:` 切り捨て回避）、禁止文字（`Path.GetInvalidFileNameChars()`＋`:`）置換、`.` / `..` 拒否、`IsPathWithinDirectory` による兄弟プレフィックスディレクトリ混同防止。
   - **既存ファイル保護と途中キャンセル後始末**: `File.Exists` 事前チェック＋`FileMode.CreateNew`＋`destCreated` フラグにより、既存同名ファイルの 0 バイト誤上書き・誤削除を防ぎ、今回新規作成した不完全ファイルのみを削除する構成になっているか。
   - **双方向転送の切断検知と並行アクセス直列化**: 転送元・保存先ルート消失の回復不能中断（`WasAbortedByFatalError` 等）、およびキャンセル直後の後続操作と進行中の非スレッドセーフ同期 I/O（`MediaDevice` / WPD COM 等）の競合防止。
   - `public` 要素への日本語 XML コメント（句点なし・`<param>`/`<returns>` 完備）および命名規則。
4. **パフォーマンス最適化**（正本: [00_共通パフォーマンス設計方針.md](../../../設計/詳細設計/非機能設計/00_共通パフォーマンス設計方針.md) 共通 10 原則）:
   - `CollectionChanged` コアレッシング・一括更新・重複集計（$O(A \times T)$ 等）の排除、キャッシュ優先＆差分更新、検索デバウンス、非表示パネルの `Visibility="Collapsed"`、高負荷エフェクト禁止、画像 `Freeze()`（原則 1〜8）。
   - **安全な `Dispatcher` ガード**: 遅延ディスパッチで MTA スレッドプールの暗黙非ポンプ `Dispatcher` を誤参照しない `!IsThreadPoolThread && GetApartmentState() == ApartmentState.STA` 限定ガード（原則 4）。
   - **UI 仮想化とビューポート整合**: 親 `ScrollViewer` 禁止＋UI 仮想化 4 属性に加え、`ScrollViewer.CanContentScroll="True"` の `ListBox` で `ItemsPresenter.Margin` 等によるビューポート縮小・コンテナ消滅が起きないか（原則 5）。
   - **非同期並列度制御・遅延初期化・共有タスクのキャンセル分離**: `SemaphoreSlim` 並列度制御、共有非同期初期化タスクの `CancellationToken.None` 完走＋`WaitAsync(ct)` 分離、同期フォールバック／先行書き込み競合に対する `volatile`＋`onlyIfNotLoaded` 二重ガード（原則 9）。
   - **リアルタイムオーディオと NAudio `WaveBuffer` 互換**: ゼロアロケーション・ノンブロッキング規約に加え、`ISampleProvider.Read` 内で `buffer` に対する `Array.Copy` / `Array.Clear` / `Span` 実体型依存操作を行わず、`Buffer.BlockCopy` またはインデックス指定ループを使用しているか（原則 10）。
5. **UI / XAML・テーマ・インタラクション**（正本: [ui_spec_rules.md](../../rules/ui_spec_rules.md)、静的バインディング検証は Step 3 の `check_equivalence.py --indexer` へ委譲）:
   - Dark / Light 両テーマ視認性、色直書き禁止、`CommonControlStyles.xaml` 優先利用（`ui_spec_rules.md` Section 2.1〜2.2）。
   - **選択状態ボタンのホバー競合回避**: `ControlTemplate.Triggers` での無条件 `IsMouseOver` 背景上書きを禁止し、`Style.Triggers` の `MultiDataTrigger` で非選択／選択ホバーを分離しているか（`ui_spec_rules.md` Section 2.3）。
   - **`BindsTwoWayByDefault` の `Mode=OneWay` 明示**: `ProgressBar.Value`（`RangeBase.Value`）等へ読み取り専用プロパティをバインドする際の `Mode=OneWay` 漏れ（実行時 `InvalidOperationException` 防止）。
   - **`UserControl` の `StaticResource` 自己完結性**: `UserControl` 配下からコンバーター等を `{StaticResource ...}` 参照する際、`App.xaml` のみ定義のキーへ暗黙依存せず `<UserControl.Resources>`（またはマージ済み `ResourceDictionary`）へローカル定義しているか（単独 STA ビューテスト時の `XamlParseException` 防止。機械検知は `check_equivalence.py --static-resources` と併用）。
   - **`CanExecute` 更新漏れと操作境界**: `RelayCommand` の状態遷移時に `InvalidateRequerySuggested()` / `CanExecuteChanged` が発火し実 WPF でボタン非活性固着しないか、列ヘッダー幅ズレ、`MouseDoubleClick` の `OriginalSource` 判定、実データ結合。
   - **破壊的データ操作・警告文言の三点突合**: UI 仕様書・PR 本文・実 XAML 表示文言／確認ダイアログ文言（削除対象・削除非対象・復元不可の明記）が一致しているか。
6. **テスト品質・仕様書同期・CLDD 原典整合・ライセンス記載確認**（正本: [test_rules.md](../../rules/test_rules.md)・[cldd_rules.md](../../rules/cldd_rules.md)、仕様書・ライセンス・原典保護の機械検証は Step 3 の `check_spec_sync.py` / `check_license_sync.py --strict` / `check_canon_guard.py` へ委譲）:
   - **基本規約**: 5 テストプロジェクト 1 対 1 対称配置、`[Trait("Category", "Unit")]` / `[Trait("Category", "Integration")]` の必須付与（`check_test_traits.py` で付与漏れ・無効値 0 件、かつ判定基準に沿った適切な区分であること）、`sut` 命名、AAA コメント、日本語テスト名・XML コメント、`using` 破棄、`WpfStaTestHelper` 利用（`test_rules.md` Section 1〜6.2）。
   - **単体・結合テスト区分整合確認（古典学派基準）**: 実ファイル I/O・永続化・実 UI 層（WPF `Window`/`UserControl`/`Dialog`・STA）・IPC/MCP・ネイティブ DLL/デバイス等のプロセス外依存・実 UI 境界を改修する PR では、単体テスト先行に加えて結合テスト（`Category=Integration`）の追加・更新漏れがないか、および各テストの `Category=Unit` / `Category=Integration` 判定が古典学派基準（`test_rules.md` Section 2.1）と整合しているか確認する。
   - **変更領域別の必須回帰テスト**（`test_rules.md` Section 6.2〜7）:
     - WPF 実ホスト `Window` 検証（非同期コマンドの `CheckAccess()` 分岐スタブ、`BindingErrorTraceListener`、仮想化 `ListBox` 可視領域・自動スクロール、`Button.IsEnabled` 遷移、破壊的警告文言の `x:Name`＋`FindName` 検証）。
     - `MainViewModel` 変更時の DI フル登録経路＋一時 `DataDirectoryProvider` 隔離の非 DI フォールバック 2 経路テスト、新規 JSON リポジトリ追加時の `JsonRepositoryConcurrencyAndDiTests`＋専用リポジトリテスト。
     - ファイル I/O・機器転送変更時の境界ケース（サニタイズ・既存ファイル保護・途中キャンセル・ルート切断・完了追跡）、新規／改修 `ISampleProvider` の NAudio `WaveBuffer` 互換テスト、共有非同期初期化タスクのキャンセル非巻き添え回帰テスト。
   - **仕様書同期・ライセンス記載確認**: Step 3 の `check_spec_sync.py`・`check_license_sync.py --strict` 結果と突き合わせ、PR 本文に仕様書同期結果（または更新不要理由・スコープ差分）および `THIRD-PARTY-NOTICES.md` 更新要否確認結果が明記されているか、LGPL 静的結合リスクや `bin/` 配下 DLL 誤追跡がないかを確認する。
     - **形式的な末尾追記の禁止**: `check_spec_sync.py --strict` を通過させるためだけに、仕様書末尾へ「〜同期（#NNN）: ...」のような 1〜2 行メモを追記するだけの形式的な更新を禁止する。
     - **本文・表・図の旧記述直接書き換え確認**: 仕様書の変更差分がある場合は、ファイル全体の本文・属性表（列見出し含む）・責務文・Mermaid 図に古いプロパティ名・クラス名・レイヤー配置が残っていないかを確認し、矛盾する旧記述が直接書き換えられていることを検証する。
     - **主要オブジェクト・ユースケース新規追加時の同期網羅確認**: 主要オブジェクト（`AudioEffector.Domain/Entities/**`）やアプリケーション層入出力（`AudioEffector.Application/ApplicationServices/**` / ユースケース）が新規追加された PR では、`設計/基本設計/主要オブジェクト/`・`設計/基本設計/ユースケース/`・各層詳細設計書へ漏れなく反映されていることを確認する。
     - **内部リファクタリング時の不要追記回避**: 純粋な内部リファクタリングで仕様・UI・永続化契約に変更がない場合は、無意味な末尾追記で仕様書を汚さず、PR 本文へ更新不要理由を明記する（`設計/spec_map.json` のマッピング粒度が過剰な場合は改善候補として記録する）。
   - **CLDD 原典保護（Gate 10）と簡易校合（必須チェック）**:
     - **確定済み原典（`設計/原典/`）の無断改変確認**: Step 3 の `check_canon_guard.py` 結果および PR 差分を確認し、人間の明示承認を伴う原典確定 PR 以外で `設計/原典/` 配下に編集・削除・追加が混入していないか検証する（無断改変は 🔴 Critical）。
     - **原典との簡易校合**: 変更対象機能に対応する原典（`設計/原典/共通/`・`設計/原典/機能要件/`）が存在する場合、変更後の実装および異本（As-Is）が該当原典の要件（`CN-<AREA>-NNN`）・不変条件（`CN-<AREA>-INV-NNN`）・対象外要件に違反していないか簡易校合を行う。違反が疑われる場合は 🟠 High 以上として指摘し、領域全体の網羅的な 4 分類突合が必要な場合は [collate-specs](../collate-specs/SKILL.md) の実行を推奨する。

#### 重要度基準（正本: [issue_pr_rules.md](../../rules/issue_pr_rules.md) Section 2.4）
- 🔴 **Critical**: マージブロッカー（クラッシュ、UI フリーズ、状態破綻・イベント多重発火、データ破損、**確定済み原典 `設計/原典/` の無断改変**）
- 🟠 **High**: 重大な不具合・機能欠損（実アプリ上で動作しない・ボタン非活性固着、`lock` 保持中の同期 UI ディスパッチ等のデッドロックリスク、**`PublishSingleFile` による LGPL 静的結合等のライセンス違反リスク・`bin/` 配下 DLL 誤追跡**、誤操作による意図しない挙動、**明確な原典要件・不変条件違反**）
- 🟡 **Medium**: 品質・UX・保守性・運用規約改善（**コミット粒度の過大・単一コミット集約**、**仕様・UI・永続化変更に伴う該当仕様書の未更新**、**`check_spec_sync.py --strict` 通過目的の仕様書末尾への形式的追記のみ（本文・表・図の旧記述未修正）**、**製品 `*.csproj` のパッケージ追加・更新に伴う `THIRD-PARTY-NOTICES.md` の更新漏れ**、テーマ視認性低下、レイアウトズレ、デバウンス欠如、ソート不安定、軽微な `CanExecute` 更新漏れ）
- 🟢 **Low**: 軽微・改善提案（テスト拡充、`using` 化、文言・規約微調整）

各指摘には必ず **根拠（ファイルパス・行番号またはコミット SHA・具体的な実行経路/再現条件）** と **具体的な改善案** を記載します。

---

### Step 5: GitHub PR へのレビューコメント投稿（PR レビューモードのみ）

ユーザーから PR へのコメント投稿が求められている場合、総評（サマリーテーブル・コミット粒度確認結果・仕様書スコープ確認）と該当行へのインライン指摘コメントを一括で投稿します。

#### 投稿時の注意事項
1. **レビューイベント種別**: 自身の PR に対しては GitHub API の仕様上 `APPROVE` / `REQUEST_CHANGES` を送信できないため、**`event: "COMMENT"`** を使用します（他者 PR で明示指示がある場合のみ `REQUEST_CHANGES` 等を選択）。
2. **2 回目以降の再レビュー（指摘 0 件時）の必須コメント投稿**: 2 回目以降の再レビューで新たな指摘が 0 件であった場合も、**レビューコメントの投稿を省略してはなりません**。前回指摘の解消確認結果・検証済みコミット（`headRefOid`）・新規指摘なし（LGTM / マージ可能）を明記したレビュー総評コメント（`comments: []`）を必ず GitHub PR へ投稿し、監査可能な完了証跡を残します。
3. **行番号の制約**: 各インラインコメントの `path`・`line`（および複数行指定時の `start_line`）は、必ず PR diff 内の追加・変更行（`RIGHT` 側）に一致させてください。`start_line` を指定する場合は **`"start_side": "RIGHT"`** も必ず付与します。
4. **コミット粒度等の PR 全体指摘**: ファイル行に紐づかないコミット粒度・PR 運用上の指摘は、レビュー総評（`body`）に明記するか、`gh pr comment` で明確に指摘します。
5. **文字化け防止**: PowerShell の引数エスケープ崩れを避けるため、UTF-8（BOM なし）の JSON ファイルに書き出してから `gh api --input` で送信します。

#### 投稿コマンド手順
一時 JSON（例: スクラッチディレクトリ配下の `pr_review.json`）を以下の形式で作成して送信します：

```json
{
  "commit_id": "<headRefOid>",
  "event": "COMMENT",
  "body": "## PR #<番号> コードレビュー総評\n...",
  "comments": [
    {
      "path": "AudioEffector/Presentation/ViewModels/ExampleViewModel.cs",
      "start_line": 10,
      "start_side": "RIGHT",
      "line": 20,
      "side": "RIGHT",
      "body": "🔴 **[Critical] 指摘タイトル**\n\n根拠と具体的な改善案..."
    }
  ]
}
```

```powershell
# 投稿と結果検証
gh api --method POST repos/<owner>/<repo>/pulls/<PR番号>/reviews `
  --input "<jsonファイルパス>" `
  --jq '{id: .id, state: .state, html_url: .html_url}'
```

---

### Step 6: ユーザーへの報告

1. 投稿したレビューの URL（PR レビューモード時）と、ビルド・テスト・静的検証およびコミット粒度確認の実行結果を報告する。
2. 指摘事項を重要度別（Critical / High / Medium / Low）に簡潔に要約し、該当ファイルへのリンクを添える。
3. 仕様書とのスコープ差分（後続 Issue 化候補）があればあわせて確認事項として共有する。
