; Audio Effector Inno Setup インストーラースクリプト
; ※ LGPL-2.1 (TagLibSharp.dll) 遵守のため PublishSingleFile=false の動的リンク分離配置を維持すること

#ifndef MyAppVersion
  #define MyAppVersion "0.1.0-beta.1"
#endif

#ifndef MyAppName
  #define MyAppName "Audio Effector"
#endif

#ifndef MyAppPublisher
  #define MyAppPublisher "Audio Effector"
#endif

#ifndef MyAppURL
  #define MyAppURL "https://github.com/taketonnbo/Audio_Effector"
#endif

#ifndef AppSourceDir
  #define AppSourceDir "..\publish\AudioEffector"
#endif

#ifndef McpSourceDir
  #define McpSourceDir "..\publish\AudioEffector.McpServer"
#endif

#ifndef OutputDir
  #define OutputDir "..\publish\installer"
#endif

[Setup]
; ベータ版と正式版で共通の固定 AppId（GUID）を維持し、上書きアップデート互換性を担保する
AppId={{8C5E2D4B-9F3A-4A72-B6E1-3D9C4F7A2E10}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
VersionInfoTextVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
DefaultDirName={autopf}\AudioEffector
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
LicenseFile=..\LICENSE
OutputDir={#OutputDir}
OutputBaseFilename=AudioEffector-Setup-{#MyAppVersion}
SetupIconFile=..\AudioEffector\AudioEffector.ico
UninstallDisplayIcon={app}\AudioEffector.exe
UninstallDisplayName={#MyAppName} {#MyAppVersion}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; 既定は一般ユーザー権限（Per-User）でも導入可能とし、ダイアログで管理者権限（Program Files）を選択可能にする
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
CloseApplications=yes
RestartApplications=no
; ユーザーデータ（%AppData%\AudioEffector / %LocalAppData%\AudioEffector）はアンインストール時に削除しない

[Languages]
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
japanese.TypeFull=標準インストール（Audio Effector 本体 + MCP サーバー）
japanese.TypeCompact=本体のみ（Audio Effector 本体）
japanese.TypeCustom=カスタムインストール
japanese.CompMain=Audio Effector 本体（必須）
japanese.CompMcp=AudioEffector.McpServer（AI / MCP 連携用オプション）
japanese.ThirdPartyNotices=サードパーティライセンス
english.TypeFull=Full installation (Audio Effector + MCP Server)
english.TypeCompact=Compact installation (Audio Effector only)
english.TypeCustom=Custom installation
english.CompMain=Audio Effector (required)
english.CompMcp=AudioEffector.McpServer (optional AI / MCP integration)
english.ThirdPartyNotices=Third-Party Licenses

[Types]
Name: "full"; Description: "{cm:TypeFull}"
Name: "compact"; Description: "{cm:TypeCompact}"
Name: "custom"; Description: "{cm:TypeCustom}"; Flags: iscustom

[Components]
Name: "main"; Description: "{cm:CompMain}"; Types: full compact custom; Flags: fixed
Name: "mcp"; Description: "{cm:CompMcp}"; Types: full

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; Audio Effector 本体（TagLibSharp.dll を含む動的リンク構成・PublishSingleFile=false）
Source: "{#AppSourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: main
; ライセンス文書をルートに明示配置（アプリ内 AboutDialog 表示・LGPL-2.1 遵守）
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion; Components: main
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion; Components: main
; MCP サーバー（オプションコンポーネント）
Source: "{#McpSourceDir}\*"; DestDir: "{app}\mcp"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: mcp

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\AudioEffector.exe"; WorkingDir: "{app}"; IconFilename: "{app}\AudioEffector.exe"; Components: main
Name: "{group}\{cm:ThirdPartyNotices}"; Filename: "{app}\THIRD-PARTY-NOTICES.md"; Components: main
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\AudioEffector.exe"; WorkingDir: "{app}"; IconFilename: "{app}\AudioEffector.exe"; Tasks: desktopicon; Components: main

[Run]
Filename: "{app}\AudioEffector.exe"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent; Components: main
