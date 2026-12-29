## Audio Effector {{VERSION}}

### インストール方法
1. `AudioEffector-Setup-{{VERSION}}.exe` をダウンロードして実行します。
2. 自己完結型（Self-contained `win-x64`）ビルドのため、.NET ランタイムの事前インストールは不要です。
3. 既定では一般ユーザー権限でもインストールできます（ダイアログで `Program Files` 配下への管理者インストールも選択可能）。
4. `AudioEffector.McpServer` はオプションコンポーネントとして同梱しています。

### 未署名ベータ版での Windows SmartScreen 警告について
ベータ版はコード署名未導入のため、初回実行時に「Windows によって PC が保護されました」と表示される場合があります。
SHA-256 チェックサムでファイル整合性を確認したうえで、「**詳細情報**」→「**実行**」をクリックして起動してください。

### SHA-256 検証手順（PowerShell）
```powershell
Get-FileHash .\AudioEffector-Setup-{{VERSION}}.exe -Algorithm SHA256
```
出力されたハッシュ値が `SHA256SUMS.txt` の値と一致することを確認してください。
