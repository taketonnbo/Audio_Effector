Closes #<Issue番号>
<!--
【必須】解決する Issue を 1 行 1 件で `Closes #<Issue番号>` と記載してください（`Resolves` / `Fixes` ではなく `Closes` に統一）。
- Epic 統合 PR（`epic/<Epic番号>-*` → `develop`）: 親 Epic（`Closes #<Epic番号>`）と今回完了する対象子 Issue 全件（`Closes #<子Issue番号>`）をすべて列挙してください。
  ※ 別枠で継続する親 Epic（例: `#371`）は `Closes` せず、本文で参照のみ記載してください。
- Issue をクローズしない特別な PR（緊急ホットフィックス・Revert 等）は、`Closes #<Issue番号>` の代わりに `No-Issue: <理由>` を明記してください。
-->

## 概要 (Overview)
- 

## 対応内容 (Changes Made)
- 

## 検証結果 (Verification)
- [ ] `.\tools\verify_loop.ps1 -Full -BaseBranch "<BaseBranch>" -PreferOriginBase` 全 10 ゲート PASS（`.agent_build/` 非残留）

## 仕様書同期結果 (Spec Sync)
- 更新対象（`設計/` 配下の異本）: なし（理由: ）
- 確定済み原典（`設計/原典/`）への無断変更なし（Gate 10 PASS）

## ライセンス記載確認 (`THIRD-PARTY-NOTICES.md`)
- [ ] `THIRD-PARTY-NOTICES.md` を更新した
- [ ] 更新不要（理由: ）
- `python tools/check_license_sync.py --base origin/<BaseBranch> --strict` 結果: 

## スコープ差分 (Out of Scope / Follow-up)
- なし
