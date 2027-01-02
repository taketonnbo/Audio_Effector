# Audio Effector

Windows 向けオーディオプレイヤー／エフェクター（`.NET 10.0` / WPF）です。

## インストール（Inno Setup インストーラー）

1. [Releases](https://github.com/taketonnbo/Audio_Effector/releases) から `AudioEffector-Setup-<version>.exe` と `SHA256SUMS.txt` をダウンロードします。
2. 自己完結型（Self-contained `win-x64`）ビルドのため、.NET Desktop Runtime の事前インストールは不要です。
3. 必要に応じて SHA-256 チェックサムでファイル整合性を確認してください（PowerShell）：
   ```powershell
   Get-FileHash .\AudioEffector-Setup-<version>.exe -Algorithm SHA256
   ```
   出力されたハッシュ値が `SHA256SUMS.txt` の値と一致すれば正常です。
4. インストーラーを起動し、画面の案内に従ってインストールします（既定では一般ユーザー権限でも導入可能、`Program Files` 配下への管理者インストールや `AudioEffector.McpServer` のオプション同梱にも対応）。
   - ログ出力先の既定値は `%LocalAppData%\AudioEffector\logs`（本体: `app.log`、MCP サーバー: `mcp-server.log`）です。
   - アンインストール時は、ユーザーデータ（`%AppData%\AudioEffector` / `%LocalAppData%\AudioEffector`）を誤削除しないよう既定で保持します。

### 未署名ベータ版での Windows SmartScreen 警告について

ベータ版（`0.1.0-beta.*`）はコード署名未導入のため、初回実行時に「Windows によって PC が保護されました」という警告が表示される場合があります。
上記 SHA-256 検証で問題ないことを確認のうえ、「**詳細情報**」→「**実行**」をクリックして起動してください（正式版での SignPath Foundation コード署名導入は #760 で対応予定）。

## コード署名ポリシー

正式版リリースに向けて、**SignPath Foundation（OSS 無料枠）** によるコード署名の導入準備を進めています（#1333 / #760）。
署名対象・ビルド／署名フロー・チーム役割・セキュリティ連絡先・プライバシーポリシーの詳細は [CODE_SIGNING_POLICY.md](CODE_SIGNING_POLICY.md) をご覧ください。

- 導入・承認後のクレジット表記（予定）: Free code signing provided by [SignPath.io](https://signpath.io/), certificate by [SignPath Foundation](https://signpath.org/)

## バージョニング方針

- SemVer **`v0.1.0` 体系**（ベータ版: `v0.1.0-beta.1` 等、正式版: `v0.1.0` 等）を採用しています。
- 過去の旧体系タグ（`v22.1`）は履歴保全のため削除せずに残しています。

## ライセンス

このプロジェクトは MIT ライセンスの下で公開されています。詳細は [LICENSE](LICENSE) ファイルをご覧ください。

このプロジェクトでは以下のオープンソースソフトウェア・アセットを使用しています。詳細は [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) をご覧ください。

- NAudio (MIT License)
- MediaDevices (MIT License)
- TagLibSharp (LGPL-2.1 / 動的リンク分離配置維持・`PublishSingleFile` 不使用)
- Whisper.net / Whisper.net.Runtime (MIT License)
- NLog (BSD-3-Clause)
- ModelContextProtocol (Apache License 2.0 / MIT)
- Google Material Symbols (Apache License 2.0)

## ドキュメント

- [設計仕様書トップ](設計/index.md)
- [左サイドバーUI仕様書](設計/基本設計/画面設計/左サイドバー/左サイドバーUI仕様書.md)
- [全体レイアウト・ペイン構成UI仕様書](設計/基本設計/画面設計/全体レイアウト・ペイン構成/全体レイアウト・ペイン構成UI仕様書.md)
