<#
.SYNOPSIS
    Audio Effector システムテスト安全実行環境スクリプト (system_test_env.ps1)

.DESCRIPTION
    Windows 実環境上で Audio Effector のシステムテストを安全に実行するため、以下を一貫管理します:
      - Setup: 起動中プロセス検知ガード、%APPDATA%\AudioEffector および %APPDATA%\AudioEffector_Debug の
               タイムスタンプ付きバックアップ退避＋マニフェスト記録＋二重退避防止ロック、
               クリーンなテスト用初期設定配置、隔離ビルド済み AudioEffector.exe 起動
      - Teardown: テスト用プロセス安全終了、NLog / BindingError ログ回収および errors_summary.txt 抽出、
                  %APPDATA% 退避データの 1 バイト欠損なし完全復元・SHA256 検証・ロック解除
      - Restore: 異常中断後のバックアップ＋マニフェストからの安全リカバリ
      - GenerateFixtures: .agent_logs/system_tests/fixtures/ への固定音源・LRC 自動生成
      - Status: 現在の退避ロック状態の確認
    Windows PowerShell 5.1 準拠で実装されています。

.PARAMETER Action
    実行アクション: Setup | Teardown | Restore | GenerateFixtures | Status

.PARAMETER RunId
    実行 ID（既定: yyyyMMdd_HHmmss。Teardown / Restore 時は省略するとロックから自動解決）

.PARAMETER AppDataRoot
    %APPDATA% ルートの差し替えパス（省略時は現在のユーザーの ApplicationData。単体テスト用）

.PARAMETER StateRoot
    バックアップ・ロック・テストログ・フィクスチャのルートディレクトリ（既定: <RepoRoot>\.agent_logs\system_tests）

.PARAMETER RepoRoot
    リポジトリルートパス（省略時は本スクリプトの親ディレクトリ）

.PARAMETER ExePath
    起動対象の隔離ビルド済み AudioEffector.exe パス（省略時は .agent_build 配下を自動探索）

.PARAMETER AppArgs
    AudioEffector.exe 起動時に渡す追加コマンドライン引数（例: @("--normal")）

.PARAMETER BuildConfiguration
    ビルド構成: Debug | Release（既定: Debug）

.PARAMETER LogLevel
    テスト用初期設定に書き込む NLog 出力レベル（既定: Debug）

.PARAMETER BackupDir
    Restore 時に明示指定するバックアップディレクトリパス（省略時はロックファイルまたは最新バックアップを使用）

.PARAMETER SkipProcessCheck
    AudioEffector プロセスの起動中検知および終了処理をスキップする（単体テスト用）

.PARAMETER SkipLaunch
    Setup 時の AudioEffector.exe 起動をスキップする

.PARAMETER GenerateFixtures
    Setup 実行時に固定フィクスチャ生成も同時実行する

.PARAMETER CleanFixtures
    フィクスチャ生成時に既存フィクスチャを削除してクリーン再生成する

.PARAMETER Json
    実行結果を構造化 JSON として標準出力へ出力する
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet("Setup", "Teardown", "Restore", "GenerateFixtures", "Status")]
    [string]$Action,

    [string]$RunId = "",
    [string]$AppDataRoot = "",
    [string]$StateRoot = "",
    [string]$RepoRoot = "",
    [string]$ExePath = "",
    [string[]]$AppArgs = @(),

    [ValidateSet("Debug", "Release")]
    [string]$BuildConfiguration = "Debug",

    [ValidateSet("Trace", "Debug", "Info", "Warn", "Error", "Off")]
    [string]$LogLevel = "Debug",

    [string]$BackupDir = "",
    [switch]$SkipProcessCheck,
    [switch]$SkipLaunch,
    [switch]$GenerateFixtures,
    [switch]$CleanFixtures,
    [switch]$Json
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

try {
    [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
    $OutputEncoding = [System.Text.Encoding]::UTF8
}
catch {
    # 非対話環境で Console が利用できない場合は無視
}

$script:TargetFolderNames = @("AudioEffector", "AudioEffector_Debug")

function Resolve-FullPath {
    param(
        [Parameter(Mandatory = $true)][string]$Path
    )
    return $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
}

function Write-Utf8NoBomFile {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$Content
    )
    $resolvedPath = Resolve-FullPath -Path $Path
    $parentDir = Split-Path -Parent $resolvedPath
    if (-not [string]::IsNullOrWhiteSpace($parentDir) -and -not (Test-Path -LiteralPath $parentDir)) {
        [void](New-Item -ItemType Directory -Path $parentDir -Force)
    }
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($resolvedPath, $Content, $utf8NoBom)
}

function Read-JsonFile {
    param(
        [Parameter(Mandatory = $true)][string]$Path
    )
    $resolvedPath = Resolve-FullPath -Path $Path
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    $text = [System.IO.File]::ReadAllText($resolvedPath, $utf8)
    return ($text | ConvertFrom-Json)
}

function Get-OptionalPropertyValue {
    param(
        [object]$InputObject,
        [Parameter(Mandatory = $true)][string]$PropertyName,
        [object]$DefaultValue = $null
    )
    if ($null -eq $InputObject) {
        return $DefaultValue
    }
    if ($InputObject -is [System.Collections.IDictionary]) {
        if ($InputObject.Contains($PropertyName)) {
            return $InputObject[$PropertyName]
        }
        return $DefaultValue
    }
    $prop = $InputObject.PSObject.Properties[$PropertyName]
    if ($null -ne $prop) {
        return $prop.Value
    }
    return $DefaultValue
}

function Try-ReadLockFile {
    param(
        [Parameter(Mandatory = $true)][string]$Path
    )
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        return [ordered]@{
            exists    = $false
            corrupted = $false
            data      = $null
            error     = $null
        }
    }
    try {
        $data = Read-JsonFile -Path $Path
        if ($null -eq $data) {
            return [ordered]@{
                exists    = $true
                corrupted = $true
                data      = $null
                error     = "ロックファイルの内容が空です。"
            }
        }
        return [ordered]@{
            exists    = $true
            corrupted = $false
            data      = $data
            error     = $null
        }
    }
    catch {
        return [ordered]@{
            exists    = $true
            corrupted = $true
            data      = $null
            error     = $_.Exception.Message
        }
    }
}

function Test-ValidRunId {
    param(
        [Parameter(Mandatory = $true)][string]$Value
    )
    if ([string]::IsNullOrWhiteSpace($Value)) {
        return $false
    }
    if ($Value -eq "." -or $Value -eq ".." -or $Value.Contains("..")) {
        return $false
    }
    if ($Value.IndexOfAny([char[]]@('\', '/')) -ge 0) {
        return $false
    }
    $invalidChars = [System.IO.Path]::GetInvalidFileNameChars()
    if ($Value.IndexOfAny($invalidChars) -ge 0) {
        return $false
    }
    return $true
}

function Clear-ExeDirTransientLogs {
    param(
        [string]$ExeDir
    )
    if ([string]::IsNullOrWhiteSpace($ExeDir) -or -not (Test-Path -LiteralPath $ExeDir -PathType Container)) {
        return
    }
    $bindingLogPath = Join-Path $ExeDir "binding_errors.log"
    if (Test-Path -LiteralPath $bindingLogPath -PathType Leaf) {
        Remove-Item -LiteralPath $bindingLogPath -Force -ErrorAction SilentlyContinue
    }
    $exeLogsDir = Join-Path $ExeDir "logs"
    if (Test-Path -LiteralPath $exeLogsDir -PathType Container) {
        $oldLogs = @(Get-ChildItem -LiteralPath $exeLogsDir -Filter "*.log" -File -Recurse -ErrorAction SilentlyContinue)
        foreach ($oldLog in $oldLogs) {
            Remove-Item -LiteralPath $oldLog.FullName -Force -ErrorAction SilentlyContinue
        }
    }
}

function Get-UniqueDestinationPath {
    param(
        [Parameter(Mandatory = $true)][string]$Directory,
        [Parameter(Mandatory = $true)][string]$FileName
    )
    $candidate = Join-Path $Directory $FileName
    if (-not (Test-Path -LiteralPath $candidate)) {
        return $candidate
    }
    $baseName = [System.IO.Path]::GetFileNameWithoutExtension($FileName)
    $ext = [System.IO.Path]::GetExtension($FileName)
    $suffix = 2
    while ($true) {
        $candidate = Join-Path $Directory "${baseName}_${suffix}${ext}"
        if (-not (Test-Path -LiteralPath $candidate)) {
            return $candidate
        }
        $suffix++
    }
}

function Read-LogLinesShared {
    param(
        [Parameter(Mandatory = $true)][string]$FilePath
    )
    $lines = New-Object System.Collections.Generic.List[string]
    $stream = $null
    $reader = $null
    try {
        $stream = [System.IO.File]::Open(
            $FilePath,
            [System.IO.FileMode]::Open,
            [System.IO.FileAccess]::Read,
            ([System.IO.FileShare]::ReadWrite -bor [System.IO.FileShare]::Delete)
        )
        $reader = New-Object System.IO.StreamReader($stream, [System.Text.Encoding]::UTF8, $true)
        while (-not $reader.EndOfStream) {
            $lines.Add($reader.ReadLine())
        }
    }
    finally {
        if ($null -ne $reader) {
            $reader.Dispose()
        }
        elseif ($null -ne $stream) {
            $stream.Dispose()
        }
    }
    return ,($lines.ToArray())
}

function Get-FileSha256Hex {
    param(
        [Parameter(Mandatory = $true)][string]$FilePath
    )
    $sha256 = [System.Security.Cryptography.SHA256]::Create()
    $stream = $null
    try {
        $stream = [System.IO.File]::OpenRead($FilePath)
        $hashBytes = $sha256.ComputeHash($stream)
        return ([System.BitConverter]::ToString($hashBytes) -replace "-", "").ToLowerInvariant()
    }
    finally {
        if ($null -ne $stream) {
            $stream.Dispose()
        }
        $sha256.Dispose()
    }
}

function Get-RelativePathNormalized {
    param(
        [Parameter(Mandatory = $true)][string]$BaseDir,
        [Parameter(Mandatory = $true)][string]$TargetPath
    )
    $baseNormalized = $BaseDir.TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
    $targetNormalized = $TargetPath
    if ($targetNormalized.StartsWith($baseNormalized, [System.StringComparison]::OrdinalIgnoreCase)) {
        return $targetNormalized.Substring($baseNormalized.Length).Replace('\', '/')
    }
    throw "パス '$TargetPath' は基準ディレクトリ '$BaseDir' 配下ではありません。"
}

function Write-ResultAndExit {
    param(
        [Parameter(Mandatory = $true)][System.Collections.IDictionary]$Payload,
        [Parameter(Mandatory = $true)][int]$ExitCode
    )
    if ($Json) {
        $jsonText = ConvertTo-Json -InputObject $Payload -Depth 10
        Write-Output $jsonText
    }
    else {
        $statusLabel = if ($ExitCode -eq 0) { "OK" } else { "ERROR" }
        Write-Output "[$statusLabel] Action=$($Payload['action']) Message=$($Payload['message'])"
    }
    exit $ExitCode
}

function Get-RunningAudioEffectorProcesses {
    $procs = @(Get-Process -Name "AudioEffector" -ErrorAction SilentlyContinue)
    return $procs
}

function Stop-AudioEffectorProcessesSafely {
    param(
        [int]$PreferredPid = 0,
        [int]$GracefulTimeoutMs = 5000
    )

    $stoppedPids = New-Object System.Collections.Generic.List[int]
    $targets = New-Object System.Collections.Generic.List[System.Diagnostics.Process]

    if ($PreferredPid -gt 0) {
        try {
            $proc = Get-Process -Id $PreferredPid -ErrorAction Stop
            if ($proc.ProcessName -eq "AudioEffector") {
                $targets.Add($proc)
            }
        }
        catch {
            # 既に終了済み
        }
    }

    foreach ($p in (Get-RunningAudioEffectorProcesses)) {
        $alreadyAdded = $false
        foreach ($existing in $targets) {
            if ($existing.Id -eq $p.Id) {
                $alreadyAdded = $true
                break
            }
        }
        if (-not $alreadyAdded) {
            $targets.Add($p)
        }
    }

    foreach ($proc in $targets) {
        try {
            if (-not $proc.HasExited) {
                if ($proc.MainWindowHandle -ne [System.IntPtr]::Zero) {
                    [void]$proc.CloseMainWindow()
                    [void]$proc.WaitForExit($GracefulTimeoutMs)
                }
                if (-not $proc.HasExited) {
                    $proc.Kill()
                    [void]$proc.WaitForExit(3000)
                }
            }
            $stoppedPids.Add($proc.Id)
        }
        catch {
            # プロセス終了競合時は再確認して続行
            if (-not $proc.HasExited) {
                throw
            }
        }
    }

    return ,($stoppedPids.ToArray())
}

function Resolve-IsolatedExePath {
    param(
        [Parameter(Mandatory = $true)][string]$ResolvedRepoRoot,
        [Parameter(Mandatory = $true)][string]$Config,
        [string]$ExplicitExePath
    )
    if (-not [string]::IsNullOrWhiteSpace($ExplicitExePath)) {
        return Resolve-FullPath -Path $ExplicitExePath
    }

    $configLower = $Config.ToLowerInvariant()
    $candidates = @(
        (Join-Path $ResolvedRepoRoot ".agent_build\bin\AudioEffector\$configLower\AudioEffector.exe"),
        (Join-Path $ResolvedRepoRoot ".agent_build\bin\AudioEffector\${configLower}_net10.0-windows\AudioEffector.exe"),
        (Join-Path $ResolvedRepoRoot ".agent_build\bin\AudioEffector\$Config\AudioEffector.exe")
    )

    foreach ($cand in $candidates) {
        if (Test-Path -LiteralPath $cand -PathType Leaf) {
            return $cand
        }
    }

    $buildBinDir = Join-Path $ResolvedRepoRoot ".agent_build\bin\AudioEffector"
    if (Test-Path -LiteralPath $buildBinDir -PathType Container) {
        $found = @(Get-ChildItem -LiteralPath $buildBinDir -Filter "AudioEffector.exe" -Recurse -File -ErrorAction SilentlyContinue | Sort-Object FullName)
        foreach ($exeFile in $found) {
            $relExe = Get-RelativePathNormalized -BaseDir $buildBinDir -TargetPath $exeFile.FullName
            $segments = @($relExe.Split('/') | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
            $matchedConfig = $false
            foreach ($seg in $segments) {
                $segLower = $seg.ToLowerInvariant()
                if ($segLower -eq $configLower -or $segLower.StartsWith("${configLower}_")) {
                    $matchedConfig = $true
                    break
                }
            }
            if ($matchedConfig) {
                return $exeFile.FullName
            }
        }
    }

    return $candidates[0]
}

function Backup-TargetDirectory {
    param(
        [Parameter(Mandatory = $true)][string]$FolderName,
        [Parameter(Mandatory = $true)][string]$SourceDir,
        [Parameter(Mandatory = $true)][string]$BackupDataRoot
    )

    $destDir = Join-Path $BackupDataRoot $FolderName
    $dirsList = New-Object System.Collections.Generic.List[string]
    $filesList = New-Object System.Collections.Generic.List[object]

    if (-not (Test-Path -LiteralPath $SourceDir -PathType Container)) {
        return [ordered]@{
            folder_name = $FolderName
            source_path = $SourceDir
            backup_path = $destDir
            existed     = $false
            directories = @()
            files       = @()
        }
    }

    [void](New-Item -ItemType Directory -Path $destDir -Force)

    # 空ディレクトリを含め全サブディレクトリを保持
    $subDirs = @(Get-ChildItem -LiteralPath $SourceDir -Directory -Recurse -Force -ErrorAction Stop | Sort-Object FullName)
    foreach ($d in $subDirs) {
        $relDir = Get-RelativePathNormalized -BaseDir $SourceDir -TargetPath $d.FullName
        $dirsList.Add($relDir)
        $destSubDir = Join-Path $destDir ($relDir.Replace('/', [System.IO.Path]::DirectorySeparatorChar))
        if (-not (Test-Path -LiteralPath $destSubDir)) {
            [void](New-Item -ItemType Directory -Path $destSubDir -Force)
        }
    }

    # 全ファイルをバイナリそのままコピーし SHA256 を記録
    $allFiles = @(Get-ChildItem -LiteralPath $SourceDir -File -Recurse -Force -ErrorAction Stop | Sort-Object FullName)
    foreach ($f in $allFiles) {
        $relFile = Get-RelativePathNormalized -BaseDir $SourceDir -TargetPath $f.FullName
        $destFile = Join-Path $destDir ($relFile.Replace('/', [System.IO.Path]::DirectorySeparatorChar))
        $destFileParent = Split-Path -Parent $destFile
        if (-not (Test-Path -LiteralPath $destFileParent)) {
            [void](New-Item -ItemType Directory -Path $destFileParent -Force)
        }
        [System.IO.File]::Copy($f.FullName, $destFile, $true)
        $srcHash = Get-FileSha256Hex -FilePath $f.FullName
        $dstHash = Get-FileSha256Hex -FilePath $destFile
        if ($srcHash -ne $dstHash) {
            throw "バックアップコピーの SHA256 検証に失敗しました: $relFile (src=$srcHash, dst=$dstHash)"
        }
        $filesList.Add([ordered]@{
                relative_path = $relFile
                size_bytes    = [int64]$f.Length
                sha256        = $srcHash
            })
    }

    return [ordered]@{
        folder_name = $FolderName
        source_path = $SourceDir
        backup_path = $destDir
        existed     = $true
        directories = @($dirsList.ToArray())
        files       = @($filesList.ToArray())
    }
}

function Restore-AppDataFromManifest {
    param(
        [Parameter(Mandatory = $true)][string]$ManifestPath,
        [string]$OverrideAppDataRoot = ""
    )

    if (-not (Test-Path -LiteralPath $ManifestPath -PathType Leaf)) {
        throw "復元マニフェストが見つかりません: $ManifestPath"
    }

    $manifest = Read-JsonFile -Path $ManifestPath
    $targets = @($manifest.targets)
    if ($targets.Count -eq 0) {
        throw "復元マニフェストに対象ディレクトリ定義がありません: $ManifestPath"
    }

    # Phase 1: 復元前にバックアップデータの完全性を事前検証（破損バックアップで本番を削除しない）
    foreach ($target in $targets) {
        if (-not [bool]$target.existed) {
            continue
        }
        $backupPath = [string]$target.backup_path
        if (-not (Test-Path -LiteralPath $backupPath -PathType Container)) {
            throw "バックアップディレクトリが見つかりません: $backupPath"
        }
        foreach ($fileEntry in @($target.files)) {
            $relPath = [string]$fileEntry.relative_path
            $expectedSha = [string]$fileEntry.sha256
            $backupFile = Join-Path $backupPath ($relPath.Replace('/', [System.IO.Path]::DirectorySeparatorChar))
            if (-not (Test-Path -LiteralPath $backupFile -PathType Leaf)) {
                throw "バックアップファイルが欠損しています: $backupFile"
            }
            $actualSha = Get-FileSha256Hex -FilePath $backupFile
            if ($actualSha -ne $expectedSha) {
                throw "バックアップファイルの整合性検証に失敗しました: $backupFile (expected=$expectedSha, actual=$actualSha)"
            }
        }
    }

    # Phase 2: テスト用ディレクトリをクリーン削除し、バックアップから完全復元
    $restoredSummary = New-Object System.Collections.Generic.List[object]
    foreach ($target in $targets) {
        $folderName = [string]$target.folder_name
        $destPath = if (-not [string]::IsNullOrWhiteSpace($OverrideAppDataRoot)) {
            Join-Path $OverrideAppDataRoot $folderName
        }
        else {
            [string]$target.source_path
        }

        if (Test-Path -LiteralPath $destPath) {
            Remove-Item -LiteralPath $destPath -Recurse -Force -ErrorAction Stop
        }

        if (-not [bool]$target.existed) {
            $restoredSummary.Add([ordered]@{
                    folder_name    = $folderName
                    path           = $destPath
                    existed_before = $false
                    restored_files = 0
                    verified       = (-not (Test-Path -LiteralPath $destPath))
                })
            continue
        }

        $backupPath = [string]$target.backup_path
        [void](New-Item -ItemType Directory -Path $destPath -Force)

        foreach ($relDir in @($target.directories)) {
            if ([string]::IsNullOrWhiteSpace([string]$relDir)) {
                continue
            }
            $destSubDir = Join-Path $destPath (([string]$relDir).Replace('/', [System.IO.Path]::DirectorySeparatorChar))
            if (-not (Test-Path -LiteralPath $destSubDir)) {
                [void](New-Item -ItemType Directory -Path $destSubDir -Force)
            }
        }

        $expectedFiles = @($target.files)
        foreach ($fileEntry in $expectedFiles) {
            $relPath = [string]$fileEntry.relative_path
            $backupFile = Join-Path $backupPath ($relPath.Replace('/', [System.IO.Path]::DirectorySeparatorChar))
            $destFile = Join-Path $destPath ($relPath.Replace('/', [System.IO.Path]::DirectorySeparatorChar))
            $destFileParent = Split-Path -Parent $destFile
            if (-not (Test-Path -LiteralPath $destFileParent)) {
                [void](New-Item -ItemType Directory -Path $destFileParent -Force)
            }
            [System.IO.File]::Copy($backupFile, $destFile, $true)
        }

        # Phase 3: 復元結果の完全一致検証（ファイル数・相対パス・SHA256）
        $actualFiles = @(Get-ChildItem -LiteralPath $destPath -File -Recurse -Force -ErrorAction Stop | Sort-Object FullName)
        if ($actualFiles.Count -ne $expectedFiles.Count) {
            throw "復元後のファイル数が一致しません ($folderName): expected=$($expectedFiles.Count), actual=$($actualFiles.Count)"
        }

        foreach ($fileEntry in $expectedFiles) {
            $relPath = [string]$fileEntry.relative_path
            $expectedSha = [string]$fileEntry.sha256
            $destFile = Join-Path $destPath ($relPath.Replace('/', [System.IO.Path]::DirectorySeparatorChar))
            if (-not (Test-Path -LiteralPath $destFile -PathType Leaf)) {
                throw "復元先ファイルが存在しません: $destFile"
            }
            $actualSha = Get-FileSha256Hex -FilePath $destFile
            if ($actualSha -ne $expectedSha) {
                throw "復元後ファイルの SHA256 が一致しません: $destFile (expected=$expectedSha, actual=$actualSha)"
            }
        }

        $restoredSummary.Add([ordered]@{
                folder_name    = $folderName
                path           = $destPath
                existed_before = $true
                restored_files = $expectedFiles.Count
                verified       = $true
            })
    }

    return ,($restoredSummary.ToArray())
}

function Collect-TestLogsAndSummarize {
    param(
        [Parameter(Mandatory = $true)][string]$DestinationLogDir,
        [Parameter(Mandatory = $true)][string[]]$AdditionalLogDirs,
        [Parameter(Mandatory = $true)][string[]]$BindingErrorFileCandidates
    )

    if (-not (Test-Path -LiteralPath $DestinationLogDir)) {
        [void](New-Item -ItemType Directory -Path $DestinationLogDir -Force)
    }

    $collectedFiles = New-Object System.Collections.Generic.List[string]
    $seenDestPaths = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    $resolvedDst = Resolve-FullPath -Path $DestinationLogDir

    # 既に DestinationLogDir 配下（ローテーション・サブフォルダ含む）に出力された NLog ファイルを登録
    $existingLogs = @(Get-ChildItem -LiteralPath $resolvedDst -Filter "*.log" -File -Recurse -ErrorAction SilentlyContinue | Sort-Object FullName)
    foreach ($f in $existingLogs) {
        if ($seenDestPaths.Add($f.FullName)) {
            $collectedFiles.Add($f.FullName)
        }
    }

    # 追加ログディレクトリ（ExeDir\logs や AppData\*\logs 等）からサブフォルダ含め網羅回収
    $sourceIndex = 0
    foreach ($srcDir in $AdditionalLogDirs) {
        if ([string]::IsNullOrWhiteSpace($srcDir) -or -not (Test-Path -LiteralPath $srcDir -PathType Container)) {
            continue
        }
        $resolvedSrc = Resolve-FullPath -Path $srcDir
        if ([string]::Equals($resolvedSrc.TrimEnd('\'), $resolvedDst.TrimEnd('\'), [System.StringComparison]::OrdinalIgnoreCase)) {
            continue
        }

        $sourceIndex++
        $srcLogs = @(Get-ChildItem -LiteralPath $resolvedSrc -Filter "*.log" -File -Recurse -ErrorAction SilentlyContinue | Sort-Object FullName)
        foreach ($logFile in $srcLogs) {
            $relLogPath = Get-RelativePathNormalized -BaseDir $resolvedSrc -TargetPath $logFile.FullName
            $flattenedName = $relLogPath.Replace('/', '_')
            $targetName = if ($flattenedName -match '^nlog_|^binding_errors') {
                $flattenedName
            }
            else {
                "nlog_collected_${sourceIndex}_${flattenedName}"
            }
            $destPath = Get-UniqueDestinationPath -Directory $resolvedDst -FileName $targetName
            [System.IO.File]::Copy($logFile.FullName, $destPath, $true)
            if ($seenDestPaths.Add($destPath)) {
                $collectedFiles.Add($destPath)
            }
        }
    }

    # BindingErrorDebugListener の binding_errors.log を回収
    $bindingIndex = 0
    foreach ($candPath in $BindingErrorFileCandidates) {
        if ([string]::IsNullOrWhiteSpace($candPath) -or -not (Test-Path -LiteralPath $candPath -PathType Leaf)) {
            continue
        }
        $resolvedCand = Resolve-FullPath -Path $candPath
        $candParent = (Split-Path -Parent $resolvedCand).TrimEnd('\')
        if ([string]::Equals($candParent, $resolvedDst.TrimEnd('\'), [System.StringComparison]::OrdinalIgnoreCase)) {
            if ($seenDestPaths.Add($resolvedCand)) {
                $collectedFiles.Add($resolvedCand)
            }
            continue
        }

        $bindingIndex++
        $baseDestName = if ($bindingIndex -eq 1) { "binding_errors.log" } else { "binding_errors_${bindingIndex}.log" }
        $destPath = Get-UniqueDestinationPath -Directory $resolvedDst -FileName $baseDestName
        [System.IO.File]::Copy($resolvedCand, $destPath, $true)
        if ($seenDestPaths.Add($destPath)) {
            $collectedFiles.Add($destPath)
        }
    }

    # ERROR / WARN / BindingError 抽出および回収ファイル詳細記録
    $nlogErrors = New-Object System.Collections.Generic.List[string]
    $nlogWarnings = New-Object System.Collections.Generic.List[string]
    $bindingErrors = New-Object System.Collections.Generic.List[string]
    $collectedDetails = New-Object System.Collections.Generic.List[string]

    foreach ($filePath in ($collectedFiles | Sort-Object)) {
        $relDisplayName = Get-RelativePathNormalized -BaseDir $resolvedDst -TargetPath $filePath
        $fileName = Split-Path -Leaf $filePath
        $fileInfo = Get-Item -LiteralPath $filePath -ErrorAction Stop
        $lines = Read-LogLinesShared -FilePath $filePath
        $collectedDetails.Add("${relDisplayName} (size=$($fileInfo.Length) bytes, lines=$($lines.Count))")
        $lineNo = 0
        if ($fileName -match '^binding_errors') {
            foreach ($line in $lines) {
                $lineNo++
                if ([string]::IsNullOrWhiteSpace($line)) {
                    continue
                }
                if ($line -match '^===\s*DataBinding Error Trace (Started|Stopped):') {
                    continue
                }
                $bindingErrors.Add("${relDisplayName}:${lineNo}: $line")
            }
        }
        else {
            foreach ($line in $lines) {
                $lineNo++
                if ([string]::IsNullOrWhiteSpace($line)) {
                    continue
                }
                if ($line -match '\|\s*(ERROR|FATAL)\s*\|') {
                    $nlogErrors.Add("${relDisplayName}:${lineNo}: $line")
                }
                elseif ($line -match '\|\s*WARN\s*\|') {
                    $nlogWarnings.Add("${relDisplayName}:${lineNo}: $line")
                }
                elseif ($line -match '\[BindingError\]|System\.Windows\.Data Error:') {
                    $bindingErrors.Add("${relDisplayName}:${lineNo}: $line")
                }
            }
        }
    }

    $summaryLines = New-Object System.Collections.Generic.List[string]
    $summaryLines.Add("# System Test Log Summary")
    $summaryLines.Add("GeneratedAt: $([DateTimeOffset]::Now.ToString('yyyy-MM-ddTHH:mm:sszzz'))")
    $summaryLines.Add("CollectedLogFiles: $($collectedFiles.Count)")
    $summaryLines.Add("NLogErrorCount: $($nlogErrors.Count)")
    $summaryLines.Add("NLogWarnCount: $($nlogWarnings.Count)")
    $summaryLines.Add("BindingErrorCount: $($bindingErrors.Count)")
    $summaryLines.Add("")
    $summaryLines.Add("## Collected Log Files")
    if ($collectedDetails.Count -eq 0) {
        $summaryLines.Add("(none)")
    }
    else {
        foreach ($detail in $collectedDetails) {
            $summaryLines.Add($detail)
        }
    }
    $summaryLines.Add("")
    $summaryLines.Add("## NLog ERROR / FATAL")
    if ($nlogErrors.Count -eq 0) {
        $summaryLines.Add("(none)")
    }
    else {
        foreach ($entry in $nlogErrors) {
            $summaryLines.Add($entry)
        }
    }
    $summaryLines.Add("")
    $summaryLines.Add("## NLog WARN")
    if ($nlogWarnings.Count -eq 0) {
        $summaryLines.Add("(none)")
    }
    else {
        foreach ($entry in $nlogWarnings) {
            $summaryLines.Add($entry)
        }
    }
    $summaryLines.Add("")
    $summaryLines.Add("## BindingError")
    if ($bindingErrors.Count -eq 0) {
        $summaryLines.Add("(none)")
    }
    else {
        foreach ($entry in $bindingErrors) {
            $summaryLines.Add($entry)
        }
    }

    $summaryFilePath = Join-Path $DestinationLogDir "errors_summary.txt"
    Write-Utf8NoBomFile -Path $summaryFilePath -Content (($summaryLines -join "`r`n") + "`r`n")

    return [ordered]@{
        logs_dir            = $DestinationLogDir
        errors_summary_file = $summaryFilePath
        collected_files     = @($collectedFiles.ToArray())
        nlog_error_count    = $nlogErrors.Count
        nlog_warn_count     = $nlogWarnings.Count
        binding_error_count = $bindingErrors.Count
    }
}

function Invoke-FixtureGenerator {
    param(
        [Parameter(Mandatory = $true)][string]$ResolvedRepoRoot,
        [Parameter(Mandatory = $true)][string]$FixturesDir,
        [bool]$Clean = $false
    )

    $generatorScript = Join-Path $ResolvedRepoRoot "tools\generate_system_test_fixtures.py"
    if (-not (Test-Path -LiteralPath $generatorScript -PathType Leaf)) {
        throw "フィクスチャ生成スクリプトが見つかりません: $generatorScript"
    }

    $pyArgs = @($generatorScript, "--output-dir", $FixturesDir, "--json")
    if ($Clean) {
        $pyArgs += "--clean"
    }

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = "python"
    $escapedArgs = foreach ($arg in $pyArgs) {
        if ($arg -match '[\s"]') {
            '"' + ($arg -replace '(\\*)"', '$1$1\"' -replace '(\\+)$', '$1$1') + '"'
        }
        else {
            $arg
        }
    }
    $psi.Arguments = ($escapedArgs -join " ")
    $psi.WorkingDirectory = $ResolvedRepoRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = [System.Text.Encoding]::UTF8
    $psi.StandardErrorEncoding = [System.Text.Encoding]::UTF8

    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    [void]$proc.Start()
    $stdoutTask = $proc.StandardOutput.ReadToEndAsync()
    $stderrTask = $proc.StandardError.ReadToEndAsync()
    $proc.WaitForExit()
    $stdout = $stdoutTask.GetAwaiter().GetResult()
    $stderr = $stderrTask.GetAwaiter().GetResult()
    $exitCode = $proc.ExitCode
    $proc.Dispose()

    if ($exitCode -ne 0) {
        throw "フィクスチャ生成に失敗しました (exit=$exitCode): $stderr"
    }

    return ($stdout | ConvertFrom-Json)
}

# --- メイン処理 ---
$resolvedRepoRoot = if (-not [string]::IsNullOrWhiteSpace($RepoRoot)) {
    Resolve-FullPath -Path $RepoRoot
}
else {
    Split-Path -Parent $PSScriptRoot
}

$resolvedAppDataRoot = if (-not [string]::IsNullOrWhiteSpace($AppDataRoot)) {
    Resolve-FullPath -Path $AppDataRoot
}
else {
    [Environment]::GetFolderPath("ApplicationData")
}

$resolvedStateRoot = if (-not [string]::IsNullOrWhiteSpace($StateRoot)) {
    Resolve-FullPath -Path $StateRoot
}
else {
    Join-Path $resolvedRepoRoot ".agent_logs\system_tests"
}

$lockFilePath = Join-Path $resolvedStateRoot "active_env.lock.json"
$backupsRoot = Join-Path $resolvedStateRoot "backups"
$fixturesDir = Join-Path $resolvedStateRoot "fixtures"

try {
    switch ($Action) {
        "Status" {
            $lockInfo = Try-ReadLockFile -Path $lockFilePath
            $isLocked = [bool]$lockInfo["exists"]
            $isCorrupted = [bool]$lockInfo["corrupted"]
            $lockData = $lockInfo["data"]
            $runningPids = @((Get-RunningAudioEffectorProcesses) | ForEach-Object { $_.Id })
            $statusMsg = if (-not $isLocked) {
                "退避ロックはありません。"
            }
            elseif ($isCorrupted) {
                "破損したシステムテスト退避ロックが存在します。Restore で復旧してください。"
            }
            else {
                "アクティブなシステムテスト退避ロックが存在します。"
            }
            $payload = [ordered]@{
                action               = "Status"
                ok                   = $true
                message              = $statusMsg
                locked               = $isLocked
                lock_corrupted       = $isCorrupted
                lock_error           = $lockInfo["error"]
                lock_file            = $lockFilePath
                lock_data            = $lockData
                app_data_root        = $resolvedAppDataRoot
                state_root           = $resolvedStateRoot
                running_process_pids = $runningPids
            }
            Write-ResultAndExit -Payload $payload -ExitCode 0
        }

        "GenerateFixtures" {
            $fixtureManifest = Invoke-FixtureGenerator -ResolvedRepoRoot $resolvedRepoRoot -FixturesDir $fixturesDir -Clean ([bool]$CleanFixtures)
            $payload = [ordered]@{
                action       = "GenerateFixtures"
                ok           = $true
                message      = "テスト用固定フィクスチャを生成しました ($($fixtureManifest.file_count) 件)。"
                fixtures_dir = $fixturesDir
                manifest     = $fixtureManifest
            }
            Write-ResultAndExit -Payload $payload -ExitCode 0
        }

        "Setup" {
            # 1. 二重退避防止ガード（最優先: 既存バックアップ上書きを絶対防止）
            if (Test-Path -LiteralPath $lockFilePath -PathType Leaf) {
                $existingLock = $null
                try {
                    $existingLock = Read-JsonFile -Path $lockFilePath
                }
                catch {
                    # 破損ロックでも二重退避は禁止
                }
                $payload = [ordered]@{
                    action        = "Setup"
                    ok            = $false
                    error_code    = "ALREADY_LOCKED"
                    message       = "既に退避ロックが存在するため二重 Setup を中止しました。先に Teardown または Restore を実行してください。"
                    lock_file     = $lockFilePath
                    existing_lock = $existingLock
                }
                Write-ResultAndExit -Payload $payload -ExitCode 1
            }

            # 2. 起動中 AudioEffector プロセス検知ガード
            if (-not $SkipProcessCheck) {
                $running = @(Get-RunningAudioEffectorProcesses)
                if ($running.Count -gt 0) {
                    $pids = @($running | ForEach-Object { $_.Id })
                    $payload = [ordered]@{
                        action               = "Setup"
                        ok                   = $false
                        error_code           = "PROCESS_ALREADY_RUNNING"
                        message              = "AudioEffector が既に起動中です (PID: $($pids -join ', '))。単一インスタンス Mutex 競合防止のため終了してから再実行してください。"
                        running_process_pids = $pids
                    }
                    Write-ResultAndExit -Payload $payload -ExitCode 1
                }
            }

            # 3. 隔離ビルド exe 存在確認（起動スキップでない場合）
            $resolvedExePath = Resolve-IsolatedExePath -ResolvedRepoRoot $resolvedRepoRoot -Config $BuildConfiguration -ExplicitExePath $ExePath
            $exeDir = Split-Path -Parent $resolvedExePath
            if (-not $SkipLaunch -and -not (Test-Path -LiteralPath $resolvedExePath -PathType Leaf)) {
                $payload = [ordered]@{
                    action     = "Setup"
                    ok         = $false
                    error_code = "EXE_NOT_FOUND"
                    message    = "隔離ビルド済み AudioEffector.exe が見つかりません: $resolvedExePath"
                    exe_path   = $resolvedExePath
                }
                Write-ResultAndExit -Payload $payload -ExitCode 1
            }

            # 4. RunId バリデーション / ディレクトリ確定とバックアップ退避
            $effectiveRunId = if (-not [string]::IsNullOrWhiteSpace($RunId)) {
                $RunId.Trim()
            }
            else {
                Get-Date -Format "yyyyMMdd_HHmmss"
            }

            if (-not (Test-ValidRunId -Value $effectiveRunId)) {
                $payload = [ordered]@{
                    action     = "Setup"
                    ok         = $false
                    error_code = "INVALID_RUN_ID"
                    message    = "RunId に無効な文字またはパス区切りが含まれています: $effectiveRunId"
                    run_id     = $effectiveRunId
                }
                Write-ResultAndExit -Payload $payload -ExitCode 1
            }

            $timestamp = Get-Date -Format "yyyyMMdd_HHmmss_fff"
            $backupDirPath = Join-Path $backupsRoot "${effectiveRunId}_${timestamp}"
            $backupDataRoot = Join-Path $backupDirPath "appdata"
            [void](New-Item -ItemType Directory -Path $backupDataRoot -Force)

            $targetRecords = New-Object System.Collections.Generic.List[object]
            foreach ($folderName in $script:TargetFolderNames) {
                $sourceDir = Join-Path $resolvedAppDataRoot $folderName
                $rec = Backup-TargetDirectory -FolderName $folderName -SourceDir $sourceDir -BackupDataRoot $backupDataRoot
                $targetRecords.Add($rec)
            }

            $manifestPath = Join-Path $backupDirPath "manifest.json"
            $manifestObj = [ordered]@{
                schema_version = "1.0"
                run_id         = $effectiveRunId
                created_at     = [DateTimeOffset]::Now.ToString("yyyy-MM-ddTHH:mm:sszzz")
                app_data_root  = $resolvedAppDataRoot
                backup_dir     = $backupDirPath
                targets        = @($targetRecords.ToArray())
            }
            Write-Utf8NoBomFile -Path $manifestPath -Content ((ConvertTo-Json -InputObject $manifestObj -Depth 10) + "`r`n")

            # テスト実行用ディレクトリ群を準備
            $runDir = Join-Path $resolvedStateRoot $effectiveRunId
            $testDataDir = Join-Path $runDir "test_data"
            $testLogDir = Join-Path $runDir "logs"
            $evidenceDir = Join-Path $runDir "evidence"
            [void](New-Item -ItemType Directory -Path $testDataDir -Force)
            [void](New-Item -ItemType Directory -Path $testLogDir -Force)
            [void](New-Item -ItemType Directory -Path $evidenceDir -Force)

            # ロックファイルを先に確定（万が一クリーン設定配置途中で中断しても Restore で復旧可能にする）
            $lockObj = [ordered]@{
                schema_version      = "1.0"
                run_id              = $effectiveRunId
                created_at          = [DateTimeOffset]::Now.ToString("yyyy-MM-ddTHH:mm:sszzz")
                app_data_root       = $resolvedAppDataRoot
                state_root          = $resolvedStateRoot
                backup_dir          = $backupDirPath
                manifest_path       = $manifestPath
                run_dir             = $runDir
                test_data_dir       = $testDataDir
                test_log_dir        = $testLogDir
                evidence_dir        = $evidenceDir
                build_configuration = $BuildConfiguration
                exe_path            = $resolvedExePath
                exe_dir             = $exeDir
                launched_pid        = 0
            }
            Write-Utf8NoBomFile -Path $lockFilePath -Content ((ConvertTo-Json -InputObject $lockObj -Depth 10) + "`r`n")

            # 5. 既存の %APPDATA% 対象フォルダをクリアし、クリーンなテスト用初期設定を配置
            $settingsDoc = [ordered]@{
                Settings = [ordered]@{
                    DataDirectoryPath = $testDataDir
                    LogLevel          = $LogLevel
                    LogDirectoryPath  = $testLogDir
                }
                Values   = [ordered]@{}
            }
            $settingsJson = (ConvertTo-Json -InputObject $settingsDoc -Depth 6) + "`r`n"

            foreach ($folderName in $script:TargetFolderNames) {
                $targetDir = Join-Path $resolvedAppDataRoot $folderName
                if (Test-Path -LiteralPath $targetDir) {
                    Remove-Item -LiteralPath $targetDir -Recurse -Force -ErrorAction Stop
                }
                [void](New-Item -ItemType Directory -Path $targetDir -Force)
                Write-Utf8NoBomFile -Path (Join-Path $targetDir "settings.json") -Content $settingsJson
            }

            # 6. 任意で固定フィクスチャ生成
            $fixtureManifest = $null
            if ($GenerateFixtures) {
                $fixtureManifest = Invoke-FixtureGenerator -ResolvedRepoRoot $resolvedRepoRoot -FixturesDir $fixturesDir -Clean ([bool]$CleanFixtures)
            }

            # 7. 同一ビルド配下の前回テスト残留ログを事前クリアし、隔離ビルド済み AudioEffector.exe を起動
            if ((Test-Path -LiteralPath $resolvedExePath -PathType Leaf) -or -not [string]::IsNullOrWhiteSpace($ExePath)) {
                Clear-ExeDirTransientLogs -ExeDir $exeDir
            }

            $launchedPid = 0
            if (-not $SkipLaunch) {
                $startParams = @{
                    FilePath         = $resolvedExePath
                    WorkingDirectory = $exeDir
                    PassThru         = $true
                }
                if ($AppArgs.Count -gt 0) {
                    $startParams["ArgumentList"] = $AppArgs
                }
                $proc = Start-Process @startParams
                $launchedPid = $proc.Id
                $lockObj["launched_pid"] = $launchedPid
                Write-Utf8NoBomFile -Path $lockFilePath -Content ((ConvertTo-Json -InputObject $lockObj -Depth 10) + "`r`n")
            }

            $payload = [ordered]@{
                action           = "Setup"
                ok               = $true
                message          = "システムテスト環境のセットアップが完了しました (RunId=$effectiveRunId)。"
                run_id           = $effectiveRunId
                backup_dir       = $backupDirPath
                manifest_path    = $manifestPath
                lock_file        = $lockFilePath
                run_dir          = $runDir
                test_data_dir    = $testDataDir
                test_log_dir     = $testLogDir
                evidence_dir     = $evidenceDir
                exe_path         = $resolvedExePath
                launched_pid     = $launchedPid
                fixtures         = $fixtureManifest
            }
            Write-ResultAndExit -Payload $payload -ExitCode 0
        }

        "Teardown" {
            $lockInfo = Try-ReadLockFile -Path $lockFilePath
            if (-not [bool]$lockInfo["exists"]) {
                $payload = [ordered]@{
                    action     = "Teardown"
                    ok         = $false
                    error_code = "LOCK_NOT_FOUND"
                    message    = "アクティブな退避ロックが見つかりません: $lockFilePath"
                    lock_file  = $lockFilePath
                }
                Write-ResultAndExit -Payload $payload -ExitCode 1
            }
            if ([bool]$lockInfo["corrupted"]) {
                $payload = [ordered]@{
                    action     = "Teardown"
                    ok         = $false
                    error_code = "LOCK_CORRUPTED"
                    message    = "退避ロックファイルが破損しています。-Action Restore で復旧してください: $($lockInfo['error'])"
                    lock_file  = $lockFilePath
                }
                Write-ResultAndExit -Payload $payload -ExitCode 1
            }

            $lockData = $lockInfo["data"]
            $lockRunId = [string](Get-OptionalPropertyValue -InputObject $lockData -PropertyName "run_id" -DefaultValue "")
            $effectiveRunId = if (-not [string]::IsNullOrWhiteSpace($RunId)) { $RunId.Trim() } else { $lockRunId }
            if (-not (Test-ValidRunId -Value $effectiveRunId)) {
                $payload = [ordered]@{
                    action     = "Teardown"
                    ok         = $false
                    error_code = "INVALID_RUN_ID"
                    message    = "RunId が無効です: $effectiveRunId"
                    run_id     = $effectiveRunId
                }
                Write-ResultAndExit -Payload $payload -ExitCode 1
            }
            $rawPid = Get-OptionalPropertyValue -InputObject $lockData -PropertyName "launched_pid" -DefaultValue 0
            $preferredPid = if ($null -ne $rawPid) { [int]$rawPid } else { 0 }

            # 1. テスト用プロセス安全終了
            $stoppedPids = @()
            if (-not $SkipProcessCheck) {
                $stoppedPids = @(Stop-AudioEffectorProcessesSafely -PreferredPid $preferredPid)
            }

            # 2. ログ回収および errors_summary.txt 生成
            $lockTestLogDir = [string](Get-OptionalPropertyValue -InputObject $lockData -PropertyName "test_log_dir" -DefaultValue "")
            $lockExeDir = [string](Get-OptionalPropertyValue -InputObject $lockData -PropertyName "exe_dir" -DefaultValue "")
            $destLogDir = if (-not [string]::IsNullOrWhiteSpace($RunId) -or [string]::IsNullOrWhiteSpace($lockTestLogDir)) {
                Join-Path (Join-Path $resolvedStateRoot $effectiveRunId) "logs"
            }
            else {
                $lockTestLogDir
            }

            $additionalLogDirs = New-Object System.Collections.Generic.List[string]
            if (-not [string]::IsNullOrWhiteSpace($lockTestLogDir)) {
                $additionalLogDirs.Add($lockTestLogDir)
            }
            if (-not [string]::IsNullOrWhiteSpace($lockExeDir)) {
                $additionalLogDirs.Add((Join-Path $lockExeDir "logs"))
            }
            foreach ($folderName in $script:TargetFolderNames) {
                $additionalLogDirs.Add((Join-Path (Join-Path $resolvedAppDataRoot $folderName) "logs"))
            }

            $bindingCandidates = New-Object System.Collections.Generic.List[string]
            if (-not [string]::IsNullOrWhiteSpace($lockExeDir)) {
                $bindingCandidates.Add((Join-Path $lockExeDir "binding_errors.log"))
            }
            $bindingCandidates.Add((Join-Path $destLogDir "binding_errors.log"))

            $logSummary = Collect-TestLogsAndSummarize `
                -DestinationLogDir $destLogDir `
                -AdditionalLogDirs @($additionalLogDirs.ToArray()) `
                -BindingErrorFileCandidates @($bindingCandidates.ToArray())

            # 回収完了後に exe_dir 配下の一時ログをクリアし、次回 Run への過去ログ混入を防止
            if (-not [string]::IsNullOrWhiteSpace($lockExeDir)) {
                Clear-ExeDirTransientLogs -ExeDir $lockExeDir
            }

            # 3. %APPDATA% 完全復元・SHA256 検証
            $manifestPath = [string](Get-OptionalPropertyValue -InputObject $lockData -PropertyName "manifest_path" -DefaultValue "")
            $restoredTargets = @(Restore-AppDataFromManifest -ManifestPath $manifestPath -OverrideAppDataRoot $resolvedAppDataRoot)

            # 4. 復元・検証完了後にロック解除
            Remove-Item -LiteralPath $lockFilePath -Force -ErrorAction Stop

            $payload = [ordered]@{
                action           = "Teardown"
                ok               = $true
                message          = "システムテスト環境のクリーンアップと %APPDATA% 完全復元が完了しました (RunId=$effectiveRunId)。"
                run_id           = $effectiveRunId
                stopped_pids     = $stoppedPids
                log_summary      = $logSummary
                restored_targets = $restoredTargets
                lock_released    = (-not (Test-Path -LiteralPath $lockFilePath))
            }
            Write-ResultAndExit -Payload $payload -ExitCode 0
        }

        "Restore" {
            # 1. プロセスが残っていれば安全終了（破損ロックでも復旧処理を継続する）
            $stoppedPids = @()
            $lockInfo = Try-ReadLockFile -Path $lockFilePath
            $lockData = $lockInfo["data"]
            $rawPid = Get-OptionalPropertyValue -InputObject $lockData -PropertyName "launched_pid" -DefaultValue 0
            $preferredPid = if ($null -ne $rawPid) { [int]$rawPid } else { 0 }

            if (-not $SkipProcessCheck) {
                $stoppedPids = @(Stop-AudioEffectorProcessesSafely -PreferredPid $preferredPid)
            }

            # 2. マニフェスト解決（-BackupDir 明示 > ロックファイル > backups 配下の最新マニフェスト）
            $manifestPath = ""
            $lockManifestPath = [string](Get-OptionalPropertyValue -InputObject $lockData -PropertyName "manifest_path" -DefaultValue "")
            if (-not [string]::IsNullOrWhiteSpace($BackupDir)) {
                $resolvedBackupDir = Resolve-FullPath -Path $BackupDir
                $manifestPath = Join-Path $resolvedBackupDir "manifest.json"
            }
            elseif (-not [string]::IsNullOrWhiteSpace($lockManifestPath)) {
                $manifestPath = $lockManifestPath
            }
            elseif (Test-Path -LiteralPath $backupsRoot -PathType Container) {
                $latestManifest = @(Get-ChildItem -LiteralPath $backupsRoot -Filter "manifest.json" -Recurse -File -ErrorAction SilentlyContinue | Sort-Object LastWriteTimeUtc -Descending)
                if ($latestManifest.Count -gt 0) {
                    $manifestPath = $latestManifest[0].FullName
                }
            }

            if ([string]::IsNullOrWhiteSpace($manifestPath) -or -not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) {
                $payload = [ordered]@{
                    action     = "Restore"
                    ok         = $false
                    error_code = "MANIFEST_NOT_FOUND"
                    message    = "復旧可能なバックアップマニフェストが見つかりません。"
                }
                Write-ResultAndExit -Payload $payload -ExitCode 1
            }

            # 3. 復元実行・SHA256 検証
            $restoredTargets = @(Restore-AppDataFromManifest -ManifestPath $manifestPath -OverrideAppDataRoot $resolvedAppDataRoot)

            # 4. ロックファイルが存在すれば解除
            if (Test-Path -LiteralPath $lockFilePath -PathType Leaf) {
                Remove-Item -LiteralPath $lockFilePath -Force -ErrorAction Stop
            }

            $payload = [ordered]@{
                action           = "Restore"
                ok               = $true
                message          = "バックアップマニフェストから %APPDATA% を完全復旧しました。"
                manifest_path    = $manifestPath
                stopped_pids     = $stoppedPids
                restored_targets = $restoredTargets
                lock_released    = (-not (Test-Path -LiteralPath $lockFilePath))
            }
            Write-ResultAndExit -Payload $payload -ExitCode 0
        }
    }
}
catch {
    $payload = [ordered]@{
        action     = $Action
        ok         = $false
        error_code = "UNHANDLED_ERROR"
        message    = $_.Exception.Message
    }
    Write-ResultAndExit -Payload $payload -ExitCode 1
}
