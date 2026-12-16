# 結合テスト管理基盤 (`tests/integration/`)

本ディレクトリは、Audio Effector における **結合テスト（`[Trait("Category", "Integration")]`）** のシナリオ正本および原典要件 ID（`CN-*-*`）とのトレーサビリティを管理します。

---

## 1. テストレイヤーの棲み分け

| レイヤー | 管理場所 / 識別子 | 検証対象と目的 | 実行特性 |
| :--- | :--- | :--- | :--- |
| **単体テスト (`Unit`)** | 各 `*.Tests` プロジェクト / `[Trait("Category", "Unit")]` | 単一クラス・値オブジェクト・コンバーター・ドメインサービスをモック／スタブ／軽量フェイクで部品単体検証 | 高速（数秒）・外部 I/O・実 WPF・実 IPC なし |
| **結合テスト (`Integration`)** | 各 `*.Tests` プロジェクト / `[Trait("Category", "Integration")]` ＋ 本ディレクトリ `tests/integration/` | 複数層・DI フル構成・実ファイル永続化・同時アクセス・保存先移行・Named Pipe IPC・MCP ホスト・オーディオパイプライン／ネイティブランタイム・実 WPF ホスト描画／XAML バインディング等の **実コンポーネント間結合境界** | 中速（約 1 分）・一時ディレクトリ分離により `%APPDATA%` 非汚染 |
| **システムテスト (`System`)** | `tests/system/`（将来拡張領域） | 実ビルド済み `.exe` 起動・実機デバイス／実環境 E2E 検証・リリース受入シナリオ | 低速・手動または専用環境実行 |

判定基準の詳細およびテスト記述規約の正本は [test_rules.md](../../.agents/rules/test_rules.md) Section 2.1 を参照してください。

---

## 2. シナリオ ID 規約 (`IT-<境界>-NNN`)

すべての結合テストシナリオには、以下の形式で一意のシナリオ ID を付与します。

| 境界コード | 対象結合境界 | シナリオ定義ファイル |
| :---: | :--- | :--- |
| `IT-DI-NNN` | DI・アプリケーション起動・複数層イベント連動 | [01_di_startup_integration.md](scenarios/01_di_startup_integration.md) |
| `IT-PERSIST-NNN` | データ永続化・同時アクセス・保存先移行 | [02_persistence_migration_integration.md](scenarios/02_persistence_migration_integration.md) |
| `IT-IPC-NNN` | Named Pipe IPC・MCP サーバー連携 | [03_ipc_mcp_integration.md](scenarios/03_ipc_mcp_integration.md) |
| `IT-AUDIO-NNN` | オーディオパイプライン・ネイティブランタイム・外部 I/O | [04_audio_native_io_integration.md](scenarios/04_audio_native_io_integration.md) |
| `IT-UI-NNN` | WPF 実レンダリング・XAML バインディング・画面結合 | [05_wpf_ui_binding_integration.md](scenarios/05_wpf_ui_binding_integration.md) |

- 全シナリオの一覧およびカバー状況・未カバーギャップは [scenario_index.md](scenario_index.md) を参照してください。
- 各シナリオには必ず対応する **原典要件 ID（`CN-*-*`）**（参照先: [設計/原典/index.md](../../設計/原典/index.md)、Read-Only）と、対応する実装テストクラスパスを記載します。

---

## 3. 実行方法と静的検証

`.agents/rules/build_rules.md` に従い、必ず隔離ビルド（`.agent_build/`）を使用して実行し、完了後に `.agent_build/` を削除してください。

```powershell
# 1. 隔離ビルド
dotnet build AudioEffector.sln -p:UseArtifactsOutput=true -p:ArtifactsPath="$(Get-Location)\.agent_build"

# 2. 結合テストのみ実行
dotnet test AudioEffector.sln -p:UseArtifactsOutput=true -p:ArtifactsPath="$(Get-Location)\.agent_build" --no-build --filter "Category=Integration"

# 3. 単体テストのみ高速実行
dotnet test AudioEffector.sln -p:UseArtifactsOutput=true -p:ArtifactsPath="$(Get-Location)\.agent_build" --no-build --filter "Category=Unit"

# 4. 隔離ビルド成果物のクリーンアップ
Remove-Item -Recurse -Force -Path ".agent_build" -ErrorAction SilentlyContinue

# 5. Trait 付与漏れ・無効値の静的検証（全件 / 差分）
python tools/check_test_traits.py --all
python tools/check_test_traits.py --base "<BaseBranch>" --prefer-origin-base
```

---

## 4. メンテナンス運用ルール

1. 複数層・DI・永続化・IPC/MCP・オーディオパイプライン・実 WPF 描画などの結合点を追加・変更する際は、単体テスト先行のうえで `[Trait("Category", "Integration")]` の結合テストを追加・更新し、該当する `scenarios/*.md` と [scenario_index.md](scenario_index.md) を同期してください。
2. 確定済み原典（`設計/原典/`）への参照は常に一方向（`tests/integration/` → `設計/原典/`）とし、テスト整備目的で原典ファイルを直接変更してはなりません。
