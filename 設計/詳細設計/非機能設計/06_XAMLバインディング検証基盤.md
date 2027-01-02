# XAML バインディング検証基盤 詳細設計書

- **対応する原典（Canon）**: [プロジェクト憲法](../../原典/共通/00_プロジェクト憲法.md)

## 1. 目的と対象ボトルネック

WPF のデータバインディングエラー（プロパティ名タイポ・未解決パス・`DataContext` スコープ不整合・空コレクションへの固定インデクサ参照）は既定では実行時例外を送出せずサイレントに失敗するため、**実行時トレース監視**と**静的解析検証**の 2 層パイプラインで早期検出・品質担保を行います。

- **対象品質リスク**:
  1. リファクタリングや画面改修時の XAML バインディング切れ・スコープ誤りの見逃し
  2. コレクション 0 件時の固定インデクサ（例: `Tracks[0].FilePath`）による実行時バインディングエラー・表示欠落
  3. `PresentationTraceSources.Refresh()` 呼び出し順序誤りによるリスナー消去（監視漏れ）

### 1.1 実行時トレース監視パイプライン

```mermaid
flowchart LR
    UI["WPF UI Element / Binding"] -->|解決失敗| Source["PresentationTraceSources<br/>DataBindingSource"]
    Source -->|TraceEvent / WriteLine| DebugL["BindingErrorDebugListener<br/>(DEBUG 起動時 / App.xaml.cs)"]
    Source -->|Write / WriteLine| TestL["BindingErrorTraceListener<br/>(単体テスト / DataBindingSource専用)"]
    DebugL --> LogFile["binding_errors.log /<br/>Debug 出力ウィンドウ"]
    TestL -->|AddIfBindingError 8パターン判定| Assert["Errors / HasErrors<br/>(単体テスト Assert)"]
```

### 1.2 静的解析パイプライン (`tools/check_equivalence.py`)

```mermaid
flowchart LR
    XAML["XAML ファイル群"] -->|XamlParser._extract_binding_blocks| Expr["Binding 式・スコープ抽出"]
    CS["C# ViewModel / Entity 群"] -->|CSharpParser.parse_file| Members["継承含む全メンバー辞書"]
    Expr --> Auditor["EquivalenceAuditor<br/>(verify_xaml_bindings / verify_indexer_bindings)"]
    Members --> Auditor
    Auditor -->|未解決・スコープ不整合| Warn1["FAIL / WARN レポート"]
    Auditor -->|固定インデクサ検出| Warn2["境界監視対象レポート"]
```

---

## 2. 適用方式・実装構成

### 2.1 コンポーネント構成と責務（As-Is）

| コンポーネント | 配置場所 | 役割と実装内容（As-Is） |
| :--- | :--- | :--- |
| `BindingErrorDebugListener` | `AudioEffector/Presentation/Diagnostics/` | `TraceListener` 継承。DEBUG ビルド起動時（`App.OnStartup`）に `StartListening("binding_errors.log")` で `PresentationTraceSources.DataBindingSource` へ登録し、`TraceEvent` / `TraceData`（`Error` / `Warning` / `Critical`）および `Write` / `WriteLine` をロック保護下で `binding_errors.log` とデバッグ出力へ記録する（ログ I/O 例外はアプリ動作保護のため抑止）。`App.OnExit` で `Dispose()` する |
| `BindingErrorTraceListener` | `AudioEffector.Tests/Presentation/Diagnostics/` | `TraceListener` 継承・テスト用監視リスナー。`PresentationTraceSources.DataBindingSource.Listeners` のみへ登録（グローバルな `Trace.Listeners` は不使用として無関係な `Trace.TraceWarning` 等の誤検知を防止）し、全ログを `AllLogs`、バインディングエラー判定一致行を重複排除して `Errors`（`HasErrors` / `ErrorCount`）へ蓄積する |
| `BindingErrorDebugListenerTests` / `BindingErrorDetectionTests` | `AudioEffector.Tests/Presentation/Diagnostics/` | デバッグリスナーのファイル出力・解放および不正バインディングの実行時捕捉を検証する単体テスト |
| `tools/check_equivalence.py` | `tools/` | `EquivalenceAuditor` / `CSharpParser` / `XamlParser` により全 XAML と ViewModel / Entity を静的走査し、アクティブ XAML バインディング網羅性（`--xaml`）および固定インデクサ境界（`--indexer`）を機械検証する |

### 2.2 `PresentationTraceSources.Refresh()` 登録順序制約（必須）

WPF 内部実装（`AvTrace`）では、`PresentationTraceSources.Refresh()` をリスナー登録**後**に呼び出すと内部キャッシュがリセットされ登録済みリスナーが消去されます。両リスナーとも以下の順序を厳守します：

1. `PresentationTraceSources.Refresh()` を最初に呼び出して内部状態を最新化する。
2. 現在の `PresentationTraceSources.DataBindingSource.Switch.Level` を `_originalLevel` へ退避する。
3. `Switch.Level` を `SourceLevels.Error | SourceLevels.Warning` に設定する。
4. `PresentationTraceSources.DataBindingSource.Listeners.Add(this)` で登録する（グローバルな `Trace.Listeners` へは登録せず、WPF データバインディング由来以外の `Trace` 出力による誤検知を防止する）。
5. `Dispose()` 時は `Flush()` → リスナー除去 → `Switch.Level = _originalLevel` 復元 → `PresentationTraceSources.Refresh()` の順で原状回復する。

### 2.3 実行時バインディングエラー判定仕様（`AddIfBindingError`）

`BindingErrorTraceListener` は受信したトレースメッセージに対し、以下のいずれかのキーワード（`string.Contains`）を含む場合にバインディングエラーとして `Errors` へ捕捉します：

- `"Error:"` / `"Warning:"`
- `"System.Windows.Data Error"`
- `"BindingExpression path error"`
- `"Cannot find governing FrameworkElement"`
- `"Cannot find source for binding"`
- `"not found"` / `"Cannot find"`

### 2.4 静的解析ツール（`tools/check_equivalence.py`）の検出仕様と位置づけ

1. **基底クラス再帰メンバー解決**: `ClassInfo.get_all_members()` により `ViewModelBase` 等の基底クラスメンバーも再帰収集し、派生 ViewModel での偽陽性を防止する。
2. **ネスト波括弧対応のバインディング抽出とスコープ追跡**: `XamlParser._extract_binding_blocks()` が `RelativeSource={RelativeSource ...}` 等のネスト波括弧を含む `{Binding ...}` を抽出し、`ElementName=MainWindowRoot` や `AncestorType=Window` の `DataContext.` パスを対象スコープの ViewModel と照合する。
3. **固定インデクサ境界チェック（`--indexer`）**: 正規表現 `\[(\d+)\]` によりコレクション固定インデクサ参照を抽出し、空コレクション時の境界リスク箇所を監視レポート出力する。
4. **開発ループでの位置づけ**: 統合検証ハーネス（`tools/verify_loop.ps1`）の静的ゲートとして自動実行され、リファクタリング・XAML 改修時のバインディングデグレを機械ブロックする。

---

## 3. チューニング定数・計測観点

| 定数 / 指標 | 目標値 / 既定値 | 確認・計測方法 |
| :--- | :--- | :--- |
| DEBUG ログ出力ファイル | `%LocalAppData%\AudioEffector\logs\binding_errors.log`（相対名指定時。絶対パス指定時はそのパス） | DEBUG 起動時の目視確認・`BindingErrorDebugListenerTests` |
| トレース監視レベル | `SourceLevels.Error \| SourceLevels.Warning` | `BindingErrorDebugListener` / `BindingErrorTraceListener` |
| アクティブ XAML バインディング不整合 | `0` 件（全アクティブバインディング `PASS`） | `python tools/check_equivalence.py --xaml` |
| 固定インデクサ監視箇所 | 把握済みの代表トラック参照のみ（現在 `DeviceSyncView.xaml:233` の 1 件を監視） | `python tools/check_equivalence.py --indexer` |
| 実行時バインディング検証テスト | 全件合格（`!listener.HasErrors`） | `dotnet test AudioEffector.Tests\AudioEffector.Tests.csproj --filter "FullyQualifiedName~AudioEffector.Tests.Presentation.Diagnostics"` |
