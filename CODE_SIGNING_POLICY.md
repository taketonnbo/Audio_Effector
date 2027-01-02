# Code Signing Policy（コード署名ポリシー）

本ドキュメントは、Audio Effector の正式版リリースにおけるコード署名（SignPath Foundation OSS 無料枠）の運用方針、対象配布物、ビルド・署名フロー、チーム役割、セキュリティ連絡先、およびプライバシーポリシーを定めます。

> **現在のステータス**: SignPath Foundation への申請準備中です（#1333 / #760）。現行の `0.1.0` 配布物（ベータ版含む）は未署名であり、正式承認および GitHub Actions 連携完了後にコード署名が有効化されます。

## 帰属表示（Attribution）

正式版での承認・導入後、本プロジェクトのコード署名は以下により提供されます：

> Free code signing provided by [SignPath.io](https://signpath.io/), certificate by [SignPath Foundation](https://signpath.org/)

## 署名対象となる配布物

本プロジェクトが直接ビルド・配布する以下のファイルのみをコード署名の対象とします。

- **Audio Effector 本体**（Self-contained `win-x64`）
  - `AudioEffector.exe`
  - `AudioEffector.dll` および共通の自前ビルド DLL（`AudioEffector.Domain.dll`・`AudioEffector.Application.dll`・`AudioEffector.Infrastructure.dll`）
- **Audio Effector MCP サーバー**（インストーラーのオプションコンポーネント、Self-contained `win-x64`）
  - `AudioEffector.McpServer.exe`
  - `AudioEffector.McpServer.dll` および共通の自前ビルド DLL（`AudioEffector.Domain.dll`・`AudioEffector.Application.dll`・`AudioEffector.Infrastructure.dll`）
- **インストーラー**（Inno Setup 6: `installer/AudioEffector.iss`）
  - `AudioEffector-Setup-<version>.exe`

### 対象外・配布形式に関する制約

- サードパーティ製ライブラリ（NuGet 依存パッケージ・ネイティブランタイム DLL 等）は本プロジェクトの署名対象外とし、配布物のライセンス構成は [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) に従って管理します。
- `TagLibSharp.dll`（LGPL-2.1）との動的リンク分離配置を維持するため、`PublishSingleFile=false` 構成を必須とします。

## ビルドおよび署名フロー

すべての正式リリース配布物は、公開リポジトリ上の GitHub Actions ワークフロー（[.github/workflows/release.yml](.github/workflows/release.yml)、`windows-latest` ランナー）によって再現可能にビルドされます。

1. バージョンタグ（`v*`）のプッシュまたは `workflow_dispatch` によりリリースワークフローを起動
2. `AudioEffector` および `AudioEffector.McpServer` を `-c Release -r win-x64 --self-contained true -warnaserror -p:PublishSingleFile=false` で `dotnet publish`
3. 必須ファイル・ライセンス文書（`LICENSE`・`THIRD-PARTY-NOTICES.md`）・動的リンク DLL（`TagLibSharp.dll` 等）の同梱を検証
4. **【署名導入後に有効化】** ビルド済みアプリ本体および自前 DLL を SignPath へ提出し、Authenticode コード署名と RFC 3161 タイムスタンプを付与
5. Inno Setup 6（`installer/AudioEffector.iss`）でインストーラー（`AudioEffector-Setup-<version>.exe`）を生成
6. **【署名導入後に有効化】** 生成されたインストーラーを SignPath へ提出し、Authenticode コード署名と RFC 3161 タイムスタンプを付与
7. **【署名導入後に有効化】** `signtool verify /pa /v` により署名チェーンおよびタイムスタンプを検証
8. `SHA256SUMS.txt` を生成してワークフロー Artifact へ出力し、タグ ref 実行時は GitHub Release の Draft を作成（既存リリースが存在する場合はアセット・リリースノートを更新）

## チーム役割と承認フロー

本プロジェクトは現在、個人開発体制（単一メンテナ）で運用されています。

| 役割 | メンバー（GitHub） | 責務 |
| :--- | :--- | :--- |
| **Committer** | `@taketonnbo` | ソースコード・設定・ドキュメントの変更提出 |
| **Reviewer** | `@taketonnbo` | Pull Request のレビューおよび品質確認（AI エージェント等による独立レビューを補助併用） |
| **Approver** | `@taketonnbo` | リリース作成および SignPath コード署名リクエストの最終承認 |

### リポジトリ保護・変更管理

- `develop`・`main`・`release` ブランチは GitHub Ruleset（`protect-main-develop-release`）により保護されており、削除・force push が禁止され、Pull Request 経由の変更が必須となっています。
- 通常の Pull Request では GitHub Actions（[.github/workflows/ci.yml](.github/workflows/ci.yml)・[.github/workflows/security.yml](.github/workflows/security.yml)）によるビルド・テスト・ライセンス同期チェック・NuGet 脆弱性チェックを実行します。
- 署名連携に用いる資格情報（`SIGNPATH_API_TOKEN` 等）は GitHub Secrets / Environment でのみ管理し、ソースコードやログへ出力しません。
- メンテナアカウントの二要素認証（2FA）の有効化を申請前に確認したうえで運用します。

## セキュリティ連絡先

セキュリティ上の脆弱性やコード署名・配布物に関する問題を発見された場合は、以下の窓口へご連絡ください。

- **一般的な不具合・公開可能な報告**: [GitHub Issues](https://github.com/taketonnbo/Audio_Effector/issues)
- **非公開での報告（機微な脆弱性）**: [GitHub Security](https://github.com/taketonnbo/Audio_Effector/security) のプライベート脆弱性報告（利用可能な場合）

## プライバシーポリシー

> This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

本アプリ（Audio Effector）は、ユーザー（またはインストール・運用を行う利用者）が明示的に操作・要求した場合を除き、ユーザーの個人情報・利用状況・ローカル音声ファイル等を外部のネットワークシステムへ自動送信しません。

### ユーザー操作による外部通信・ローカル通信の例

- **Whisper ローカルモデルダウンロード**: ユーザーが歌詞自動生成用の Whisper モデル取得を明示的に実行した場合に限り、モデル配布元からモデルファイルをダウンロードします。
- **MCP サーバー連携（オプション）**: 現行版は標準入出力（`stdio`）およびローカル名前付きパイプ IPC のみを使用します。HTTP ホストモードは現在未実装（終了コード `2` を返却）であり、将来対応する場合もユーザーが明示的に有効化したときに限り指定待ち受けアドレスで通信する方針です。

### サードパーティコンポーネント

本アプリが依存するオープンソースソフトウェアおよび外部アセットの一覧・ライセンス条件については、[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) を参照してください。

## 関連ドキュメント

- [README.md](README.md)
- [LICENSE](LICENSE)（MIT License）
- [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)
- [.github/workflows/release.yml](.github/workflows/release.yml)
- [installer/AudioEffector.iss](installer/AudioEffector.iss)
