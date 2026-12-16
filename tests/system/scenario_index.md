# システムテスト シナリオ一覧 (`scenario_index.md`)

本ファイルは `tests/system/scenarios/` 配下で管理するシステムテストシナリオの全体一覧です。
特定の領域数に固定せず、[設計/原典/index.md](../../設計/原典/index.md) の領域コード（`<AREA>`）の増減に合わせて必要な領域のみ段階的に追加・更新します。

## 運用ルール

- **シナリオ ID 規則**: `ST-<AREA>-NNN`（例: `ST-PLY-001`, `ST-PL-001`, `ST-APP-001`）
- **優先度**:
  - `P0`: スモーク・リリースブロッカー（起動・再生・ユーザーデータ保護等の最重要フロー）
  - `P1`: 主要機能フロー（各領域の基本ユースケース）
  - `P2`: 境界値・異常系・サブフロー
- **ステータス**: `Active`（現行有効） / `Draft`（作成中） / `Deprecated`（廃止）
- **追加手順**: [templates/scenario_template.md](templates/scenario_template.md) をコピーして `scenarios/<AREA>/ST-<AREA>-NNN_<説明>.md` を作成し、下表へ追記する。

---

## 登録済みシナリオ一覧

> [!NOTE]
> 現在、システムテスト基盤の整備段階のため登録済みシナリオは 0 件です。今後のシナリオ策定 Issue にて各 `<AREA>` 配下へ順次追加します。

| シナリオ ID | 領域 (`<AREA>`) | シナリオ名 | 関連原典 ID | 優先度 | ステータス | ファイル |
| :--- | :---: | :--- | :--- | :---: | :---: | :--- |
| *(未登録 — 追加時に行を追記)* | - | - | - | - | - | - |

---

## 記述例（追加時の参考）

```markdown
| ST-APP-001 | APP | クリーン起動と通常終了の安定性確認 | CN-APP-002, CN-APP-005 | P0 | Active | [ST-APP-001_clean_launch.md](scenarios/APP/ST-APP-001_clean_launch.md) |
| ST-PL-001 | PL | プレイリスト新規作成と楽曲追加 | CN-PL-001, CN-APP-INV-003 | P1 | Active | [ST-PL-001_create_playlist.md](scenarios/PL/ST-PL-001_create_playlist.md) |
```
