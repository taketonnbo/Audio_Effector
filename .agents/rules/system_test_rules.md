---
description: Windows-MCP と AI エージェントを用いた実画面システムテストにおける安全制約・%APPDATA% 退避必須原則・柔軟なシナリオ管理・エビデンスおよび備考集計規約
---

# システムテスト運用ルール (System Test Rules)

本プロジェクト（Audio Effector）において、Windows-MCP と AI エージェントを用いて実画面システムテストを設計・実行・記録する際は、以下のルールを厳守すること。

詳細仕様およびテンプレートの正本は [tests/system/README.md](../../tests/system/README.md) を参照。

---

## 1. OS 操作の安全制約（必須厳守）

1. **操作対象ウィンドウの厳格限定**:
   - Windows-MCP（`Click`, `Type`, `Shortcut`, `Scroll` 等）による操作対象は **`Audio Effector` のメインウィンドウ、ミニプレイヤー、およびその子ダイアログに厳格限定** する。
   - 他アプリケーション、OS 設定画面、タスクバー、ブラウザ、エクスプローラー上のユーザー個人フォルダ等への操作を一切禁止する。
2. **ディスプレイ固定と確認**:
   - 実行前に `DisplayInventory` でディスプレイ構成と DPI スケールを確認し、対象ディスプレイを固定したうえで `Snapshot`（UI ツリー取得）により対象要素を確認してから操作を行う。
3. **ローカル音声ファイル実体の非破壊（`CN-APP-INV-001`）**:
   - ユーザーの既存音楽ライブラリフォルダをテスト対象にしてはならない。必ずテスト専用の自動生成フィクスチャ（`.agent_logs/system_tests/fixtures/`）のみを使用する。

### 1.1 操作・エビデンス確認上の推奨事項

- 折りたたみ状態の左サイドバーは UIA 境界が展開幅を返す場合があるため、通常の画面遷移操作では **左サイドバー固定 ON** を推奨する。
- 保存したエビデンス PNG の文字・アイコン誤認を防ぐため、目視確認時は **高解像度（`MediaResolution: "high"`）** 参照を推奨する（詳細手順: [run-system-test](../skills/run-system-test/SKILL.md)）。

---

## 2. `%APPDATA%\AudioEffector` 退避・復元必須原則（`CN-APP-INV-004`）

1. **事前退避なしの実画面テスト禁止**:
   - `AudioEffector` は単一インスタンス制御（`CN-APP-002`）および `%APPDATA%\AudioEffector` からの設定読込を行うため、テスト開始前に必ず `tools/system_test_env.ps1 -Action Setup` を実行し、既存の `%APPDATA%\AudioEffector` をタイムスタンプ付きバックアップへ退避したうえでクリーン環境を起動する。
2. **二重退避防止と終了時復元の徹底**:
   - 既に退避ロックが存在する状態で再度 `Setup` を行い本番バックアップを上書き破壊してはならない。
   - 正常終了・途中エラー・異常中断を問わず、必ず `tools/system_test_env.ps1 -Action Teardown`（異常中断後の手動復旧時は `-Action Restore`）を実行し、`%APPDATA%\AudioEffector` を 1 バイトの欠損・汚染もなく復元する。
3. **隔離ビルドバイナリの使用**:
   - テスト対象の `AudioEffector.exe` は [build_rules.md](build_rules.md) に従い隔離ビルド（`.agent_build/`）したバイナリを使用し、完了後は `.agent_build/` を確実にクリーンアップする。

---

## 3. 柔軟なシナリオ管理規約（`tests/system/`）

1. **領域数非固定（ハードコード禁止）**:
   - 特定の機能領域数（例: 11 領域固定）を前提とせず、[設計/原典/index.md](../../設計/原典/index.md) の領域コード（`<AREA>`）の増減に合わせて `tests/system/scenarios/<AREA>/` を柔軟に追加・統廃合できる構造を維持する。
2. **シナリオ ID と標準テンプレート**:
   - シナリオ ID は `ST-<AREA>-NNN`（3 桁ゼロ埋め・欠番再利用禁止）とし、[scenario_template.md](../../tests/system/templates/scenario_template.md) に準拠して関連原典 ID・手順・エビデンス撮影ポイント・合否基準・備考ガイドを記載する。
   - 新規追加・廃止時は [scenario_index.md](../../tests/system/scenario_index.md) を同期更新する。

---

## 4. エビデンス・ログ・気づき（備考）管理規約

1. **ローカル実行ログの保存先と Git 除外**:
   - 実行結果（`results.json` / `report.md`）、原寸 PNG スクリーンショット（`evidence/`）、回収した NLog・BindingError サマリ（`logs/errors_summary.txt`）は、すべて `.gitignore` 対象の `.agent_logs/system_tests/<RunId>/` 配下へ保存し、Git リポジトリへコミットしてはならない。
2. **気づいた点・備考（`observations` / `notes`）の必須記録と横断集計**:
   - 合否（`PASS` / `FAIL` / `BLOCKED` / `SKIP`）だけでなく、実行中に観察した UI の違和感・仕様確認ポイント・体感遅延・テスト基盤改善点などを、`PASS` シナリオを含めて `results.json` の `observations` / `notes` へ記録し、`report.md` の横断集計セクションへ集約する。
3. **バグ起票とユーザー確認**:
   - `FAIL` 項目およびバグ相当の備考項目は、エージェントが独断で無差別起票せず、レポート確認のうえで [issue_pr_rules.md](issue_pr_rules.md) に従って GitHub Issue / Epic へ登録・追跡する。
