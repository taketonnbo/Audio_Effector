<#
.SYNOPSIS
    Audio Effector ループエンジニアリング用 統合検証ハーネス (Verifier)

.DESCRIPTION
    AI エージェントが自律開発ループの各イテレーション完了判定として単一コマンドで実行できる品質ゲートスクリプトです。
    以下の 10 ゲートを順次実行し、全ゲート合格時に終了コード 0、いずれか失敗時に終了コード 1 を返します。
      1. 隔離ビルド検証 (build_rules.md 準拠、警告 0 必須、終了時 .agent_build 自動削除)
      2. 単体テスト検証 (ソリューション単位 dotnet test、フィルタおよびタイムアウト保護対応、-Full 時は check_test_traits.py --all で Trait 付与も検証)
      3. 仕様書同期検証 (check_spec_sync.py --strict、設計/.agents/README.md/AGENTS.md 変更時および -Full 時は --validate で spec_map/toc.yml/Markdown リンク切れ/設計外リンクも検証、途中反復時のみ -SkipSpecSync 許可)
      4. XAML バインディング・インデクサ等価性検証 (XAML 変更時または -Full 指定時に check_equivalence.py を実行)
      5. Python ツール単体テスト検証 (tools/ 変更時または -Full 指定時に tools/tests の unittest を実行)
      6. サードパーティライセンス記載同期検証 (対象ファイル変更時または -Full 指定時に check_license_sync.py --strict を実行)
      7. コミットメッセージ規約検証 (check_commit_messages.py による base..HEAD の規約チェック、未コミット時は 0 件 PASS)
      8. DDD・アーキテクチャ境界検証 (対象 C# 変更時または -Full 指定時に check_ddd_architecture.py --base を実行)
      9. ユースケース⇔アプリケーション層対応検証 (対象サービス/ユースケース仕様書変更時または -Full 指定時に check_usecase_app_mapping.py --base を実行)
     10. 原典保護・整合検証 (設計/原典/ 変更時または -Full 指定時に check_canon_guard.py --base を実行。-Full 時は --validate も併用)

.PARAMETER BaseBranch
    仕様書同期チェック、XAML 変更検出、およびライセンス同期チェックの比較ベースブランチ (既定: develop)

.PARAMETER PreferOriginBase
    比較元コミット解決時にローカルブランチより origin/<BaseBranch> を優先する。
    git worktree 内での実行時は指定の有無に関わらず自動で有効になる。

.PARAMETER FetchBase
    比較元コミット解決前に git fetch origin <BaseBranch> を実行してリモート追跡ブランチを最新化する。

.PARAMETER TestFilter
    dotnet test に渡す --filter 式 (途中イテレーションの絞り込み用)

.PARAMETER TestTimeoutSeconds
    dotnet test のタイムアウト秒数 (既定: 480)

.PARAMETER BuildTimeoutSeconds
    dotnet build のタイムアウト秒数 (既定: 180)

.PARAMETER PythonTestTimeoutSeconds
    Python ツール単体テスト (Gate 5) のタイムアウト秒数 (既定: 600)

.PARAMETER BuildLockTimeoutSeconds
    並列ワークツリー実行時のビルド競合保護用名前付き Mutex の待機タイムアウト秒数 (既定: 300)

.PARAMETER NoBuildLock
    ビルド競合保護用 Mutex を無効化する (単体デバッグ専用。通常の並列運用では使用しない)

.PARAMETER SkipSpecSync
    実装途中の高速イテレーション時のみ仕様書同期検証をスキップする (最終ゲート・PR 作成前は使用禁止、-Full 指定時は無視される)

.PARAMETER SkipLicenseSync
    実装途中の高速イテレーション時のみライセンス記載同期検証をスキップする (最終ゲート・PR 作成前は使用禁止、-Full 指定時は無視される)

.PARAMETER StrictAllLicenses
    ライセンス記載同期検証で比較ベース以前からの既存未記載パッケージも含めて失敗扱いとする (--strict-all を転送)

.PARAMETER SkipCommitMessageCheck
    実装途中の高速イテレーション時のみコミットメッセージ規約検証をスキップする (最終ゲート・PR 作成前は使用禁止、-Full 指定時は無視される)

.PARAMETER SkipDddCheck
    実装途中の高速イテレーション時のみ DDD・アーキテクチャ境界検証をスキップする (最終ゲート・PR 作成前は使用禁止、-Full 指定時は無視される)

.PARAMETER StrictAllDdd
    DDD・アーキテクチャ境界検証で既存ベースラインを含め全量ゼロ違反を強制する (--strict-all を転送)

.PARAMETER SkipUseCaseMappingCheck
    実装途中の高速イテレーション時のみユースケース⇔アプリケーション層対応検証をスキップする (最終ゲート・PR 作成前はスキップ禁止、-Full 指定時は無視される)

.PARAMETER StrictAllUseCaseMapping
    ユースケース⇔アプリケーション層対応検証で既存ベースラインを無視し全公開メソッドの仕様書記載を強制する (--strict-all を転送)

.PARAMETER Full
    最終完了ゲートモード。-SkipSpecSync / -SkipLicenseSync / -SkipCommitMessageCheck / -SkipDddCheck / -SkipUseCaseMappingCheck を無効化し、XAML 等価性・Python ツールテスト・ライセンス記載同期・コミットメッセージ規約・DDD 境界検証・ユースケース⇔アプリケーション層対応検証・原典保護/整合検証を含めた全 10 ゲートを実行する

.PARAMETER StrictWarnings
    ビルド警告が 1 件以上ある場合に失敗とする厳格モード (本ソリューションは現状警告 0 のため既定で有効)

.PARAMETER JsonOut
    構造化された検証結果 JSON の出力先ファイルパス (例: .agent_logs/verify_latest.json)。
    相対パスは PowerShell カレントディレクトリ基準で解決される。

.EXAMPLE
    .\tools\verify_loop.ps1 -Full
    最終完了ゲートとして全検証を実行します。

.EXAMPLE
    .\tools\verify_loop.ps1 -SkipSpecSync -TestFilter "FullyQualifiedName~TrackTests" -JsonOut ".agent_logs\iter1.json"
    実装途中の高速イテレーションとして対象テストを絞り込み、結果を JSON に出力します。
#>
[CmdletBinding()]
param(
    [string]$BaseBranch = "develop",
    [switch]$PreferOriginBase,
    [switch]$FetchBase,
    [string]$TestFilter = "",
    [int]$TestTimeoutSeconds = 480,
    [int]$BuildTimeoutSeconds = 180,
    [int]$PythonTestTimeoutSeconds = 600,
    [int]$BuildLockTimeoutSeconds = 300,
    [switch]$NoBuildLock,
    [switch]$SkipSpecSync,
    [switch]$SkipLicenseSync,
    [switch]$StrictAllLicenses,
    [switch]$SkipCommitMessageCheck,
    [switch]$SkipDddCheck,
    [switch]$StrictAllDdd,
    [switch]$SkipUseCaseMappingCheck,
    [switch]$StrictAllUseCaseMapping,
    [switch]$Full,
    [switch]$StrictWarnings,
    [string]$JsonOut = ""
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

# Windows PowerShell での文字化け防止
try {
    [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
    $OutputEncoding = [System.Text.Encoding]::UTF8
}
catch {
    # 非対話環境で Console が利用できない場合は無視
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$solutionPath = Join-Path $repoRoot "AudioEffector.sln"
$agentBuildRoot = Join-Path $repoRoot ".agent_build"
$runId = "run_{0}_{1}" -f $PID, ([Guid]::NewGuid().ToString("N").Substring(0, 8))
$agentBuildDir = Join-Path $agentBuildRoot $runId
# プロジェクトごとの出力先 (bin/<ProjectName>, obj/<ProjectName>) を分離し、
# ソリューション内の依存パッケージバージョン差による DLL 上書き競合を防止する
$artifactsOutputArgs = @("-p:UseArtifactsOutput=true", "-p:ArtifactsPath=$agentBuildDir")
$overallStopwatch = [System.Diagnostics.Stopwatch]::StartNew()

function Stop-ProcessTree {
    param(
        [int]$ProcessId,
        [int]$WaitExitTimeoutMs = 1500
    )

    if ($ProcessId -le 0) {
        return
    }

    $prevLastExitCodeVar = Get-Variable -Name LASTEXITCODE -Scope Global -ErrorAction SilentlyContinue
    $hadPrevLastExitCode = ($null -ne $prevLastExitCodeVar)
    $prevLastExitCode = if ($hadPrevLastExitCode) { $prevLastExitCodeVar.Value } else { $null }
    try {
        # 親プロセスが taskkill 途中で先に終了して子孫プロセスツリーが孤児化する競合を防ぐため、
        # 強制終了前に Win32_Process から子孫 PID をボトムアップ順でスナップショット取得する
        $descendantPids = New-Object System.Collections.Generic.List[int]
        try {
            $allProcs = @(Get-CimInstance -ClassName Win32_Process -Property ProcessId, ParentProcessId -ErrorAction SilentlyContinue)
            if ($allProcs.Count -gt 0) {
                $childrenByParent = @{}
                foreach ($p in $allProcs) {
                    $parentKey = [int]$p.ParentProcessId
                    if (-not $childrenByParent.ContainsKey($parentKey)) {
                        $childrenByParent[$parentKey] = New-Object System.Collections.Generic.List[int]
                    }
                    $childrenByParent[$parentKey].Add([int]$p.ProcessId)
                }

                $visited = New-Object "System.Collections.Generic.HashSet[int]"
                $queue = New-Object System.Collections.Generic.Queue[int]
                $breadthOrder = New-Object System.Collections.Generic.List[int]
                [void]$visited.Add($ProcessId)
                $queue.Enqueue($ProcessId)
                while ($queue.Count -gt 0) {
                    $current = $queue.Dequeue()
                    if ($childrenByParent.ContainsKey($current)) {
                        foreach ($childPid in $childrenByParent[$current]) {
                            if ($childPid -gt 0 -and $visited.Add($childPid)) {
                                $breadthOrder.Add($childPid)
                                $queue.Enqueue($childPid)
                            }
                        }
                    }
                }
                for ($idx = $breadthOrder.Count - 1; $idx -ge 0; $idx--) {
                    $descendantPids.Add($breadthOrder[$idx])
                }
            }
        }
        catch {
            # CIM 取得不可環境では taskkill /T /F および Stop-Process フォールバックへ委譲
        }

        $taskkillExit = -1
        try {
            & taskkill /PID $ProcessId /T /F 2>$null | Out-Null
            $taskkillExit = $LASTEXITCODE
        }
        catch {
            $taskkillExit = -1
        }

        $targetPids = New-Object System.Collections.Generic.List[int]
        foreach ($dPid in $descendantPids) {
            $targetPids.Add($dPid)
        }
        $targetPids.Add($ProcessId)

        # taskkill が非 0 終了した場合や子孫がなお残存している場合はボトムアップで個別強制終了する
        foreach ($targetPid in $targetPids) {
            $stillRunning = $false
            try {
                $null = Get-Process -Id $targetPid -ErrorAction Stop
                $stillRunning = $true
            }
            catch {
                $stillRunning = $false
            }

            if ($stillRunning -or ($taskkillExit -ne 0 -and $targetPid -eq $ProcessId)) {
                try {
                    & taskkill /PID $targetPid /T /F 2>$null | Out-Null
                }
                catch {
                }
                try {
                    Stop-Process -Id $targetPid -Force -ErrorAction SilentlyContinue
                }
                catch {
                }
            }
        }

        # ディレクトリロックやパイプハンドルが解放されるまで対象 PID 群の終了を短時間待機する
        if ($WaitExitTimeoutMs -gt 0) {
            $waitSw = [System.Diagnostics.Stopwatch]::StartNew()
            while ($waitSw.ElapsedMilliseconds -lt $WaitExitTimeoutMs) {
                $anyAlive = $false
                foreach ($targetPid in $targetPids) {
                    try {
                        $null = Get-Process -Id $targetPid -ErrorAction Stop
                        $anyAlive = $true
                        break
                    }
                    catch {
                    }
                }
                if (-not $anyAlive) {
                    break
                }
                Start-Sleep -Milliseconds 50
            }
            $waitSw.Stop()
        }
    }
    finally {
        if ($hadPrevLastExitCode) {
            $global:LASTEXITCODE = $prevLastExitCode
        }
        elseif ($null -ne (Get-Variable -Name LASTEXITCODE -Scope Global -ErrorAction SilentlyContinue)) {
            Remove-Variable -Name LASTEXITCODE -Scope Global -ErrorAction SilentlyContinue
        }
    }
}

function Invoke-ExternalCommand {
    param(
        [Parameter(Mandatory = $true)][string]$FilePath,
        [Parameter(Mandatory = $true)][string[]]$ArgumentList,
        [Parameter(Mandatory = $true)][string]$WorkingDirectory,
        [int]$TimeoutSeconds = 180,
        [switch]$StreamProgress,
        [int]$HeartbeatIntervalSeconds = 0,
        [string]$ProgressPrefix = "  [PROGRESS]"
    )

    $escapedArgs = foreach ($arg in $ArgumentList) {
        if ($arg -match '[\s"]') {
            '"' + ($arg -replace '(\\*)"', '$1$1\"' -replace '(\\+)$', '$1$1') + '"'
        }
        else {
            $arg
        }
    }
    $argString = $escapedArgs -join " "

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $FilePath
    $psi.Arguments = $argString
    $psi.WorkingDirectory = $WorkingDirectory
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = [System.Text.Encoding]::UTF8
    $psi.StandardErrorEncoding = [System.Text.Encoding]::UTF8

    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi

    $timedOut = $false
    $startFailed = $false
    $startError = ""
    $exitCode = -1
    $stdoutText = ""
    $stderrText = ""

    try {
        try {
            $null = $proc.Start()
        }
        catch {
            $startFailed = $true
            $startError = $_.Exception.Message
        }

        if (-not $startFailed) {
            $stdoutBuilder = New-Object System.Text.StringBuilder
            $stderrBuilder = New-Object System.Text.StringBuilder
            $stdoutBuf = New-Object char[] 8192
            $stderrBuf = New-Object char[] 8192
            $stdoutTask = $proc.StandardOutput.ReadAsync($stdoutBuf, 0, $stdoutBuf.Length)
            $stderrTask = $proc.StandardError.ReadAsync($stderrBuf, 0, $stderrBuf.Length)
            $stdoutDone = $false
            $stderrDone = $false

            $timeoutMs = [Math]::Max(1L, [long]([Math]::Min([double]$TimeoutSeconds * 1000.0, [double][int]::MaxValue)))
            $heartbeatMs = if ($HeartbeatIntervalSeconds -gt 0) { [long]([Math]::Min([double]$HeartbeatIntervalSeconds * 1000.0, [double][int]::MaxValue)) } else { 0L }
            $trackProgress = ([bool]$StreamProgress) -or ($heartbeatMs -gt 0L)
            $stdoutLineBuf = if ($trackProgress) { New-Object System.Text.StringBuilder } else { $null }
            $stderrLineBuf = if ($trackProgress) { New-Object System.Text.StringBuilder } else { $null }
            $lastProgressMs = 0L

            # タイムアウト強制終了直前までの標準出力・標準エラーを取りこぼさないよう、
            # 実行中も非同期チャンク読み取りで逐次バッファへ回収する
            while ($true) {
                if (-not $stdoutDone -and $null -ne $stdoutTask -and $stdoutTask.IsCompleted) {
                    if ($stdoutTask.IsFaulted -or $stdoutTask.IsCanceled) {
                        $stdoutDone = $true
                        $stdoutTask = $null
                    }
                    else {
                        $readCount = $stdoutTask.Result
                        if ($readCount -gt 0) {
                            [void]$stdoutBuilder.Append($stdoutBuf, 0, $readCount)
                            if ($trackProgress) {
                                [void]$stdoutLineBuf.Append($stdoutBuf, 0, $readCount)
                                $bufText = $stdoutLineBuf.ToString()
                                $nlIndex = $bufText.IndexOf("`n")
                                if ($nlIndex -ge 0) {
                                    $consumed = 0
                                    while ($nlIndex -ge 0) {
                                        $lineText = $bufText.Substring($consumed, $nlIndex - $consumed).TrimEnd("`r")
                                        if ($StreamProgress -and -not [string]::IsNullOrWhiteSpace($lineText)) {
                                            $outLine = if ([string]::IsNullOrWhiteSpace($ProgressPrefix)) { $lineText } else { "{0} {1}" -f $ProgressPrefix, $lineText }
                                            Write-Host $outLine -ForegroundColor DarkGray
                                            $lastProgressMs = $sw.ElapsedMilliseconds
                                        }
                                        $consumed = $nlIndex + 1
                                        $nlIndex = $bufText.IndexOf("`n", $consumed)
                                    }
                                    [void]$stdoutLineBuf.Remove(0, $consumed)
                                }
                            }
                            $stdoutTask = $proc.StandardOutput.ReadAsync($stdoutBuf, 0, $stdoutBuf.Length)
                        }
                        else {
                            $stdoutDone = $true
                            $stdoutTask = $null
                        }
                    }
                }

                if (-not $stderrDone -and $null -ne $stderrTask -and $stderrTask.IsCompleted) {
                    if ($stderrTask.IsFaulted -or $stderrTask.IsCanceled) {
                        $stderrDone = $true
                        $stderrTask = $null
                    }
                    else {
                        $readCount = $stderrTask.Result
                        if ($readCount -gt 0) {
                            [void]$stderrBuilder.Append($stderrBuf, 0, $readCount)
                            if ($trackProgress) {
                                [void]$stderrLineBuf.Append($stderrBuf, 0, $readCount)
                                $bufText = $stderrLineBuf.ToString()
                                $nlIndex = $bufText.IndexOf("`n")
                                if ($nlIndex -ge 0) {
                                    $consumed = 0
                                    while ($nlIndex -ge 0) {
                                        $lineText = $bufText.Substring($consumed, $nlIndex - $consumed).TrimEnd("`r")
                                        if ($StreamProgress -and -not [string]::IsNullOrWhiteSpace($lineText)) {
                                            $outLine = if ([string]::IsNullOrWhiteSpace($ProgressPrefix)) { $lineText } else { "{0} {1}" -f $ProgressPrefix, $lineText }
                                            Write-Host $outLine -ForegroundColor DarkGray
                                            $lastProgressMs = $sw.ElapsedMilliseconds
                                        }
                                        $consumed = $nlIndex + 1
                                        $nlIndex = $bufText.IndexOf("`n", $consumed)
                                    }
                                    [void]$stderrLineBuf.Remove(0, $consumed)
                                }
                            }
                            $stderrTask = $proc.StandardError.ReadAsync($stderrBuf, 0, $stderrBuf.Length)
                        }
                        else {
                            $stderrDone = $true
                            $stderrTask = $null
                        }
                    }
                }

                if ($proc.HasExited) {
                    break
                }

                $remainingMs = $timeoutMs - $sw.ElapsedMilliseconds
                if ($remainingMs -le 0) {
                    $timedOut = $true
                    Stop-ProcessTree -ProcessId $proc.Id
                    try { $proc.WaitForExit(5000) | Out-Null } catch {}
                    break
                }

                if ($heartbeatMs -gt 0L -and ($sw.ElapsedMilliseconds - $lastProgressMs) -ge $heartbeatMs) {
                    $elapsedSec = [int][Math]::Floor($sw.Elapsed.TotalSeconds)
                    $pendingHint = $stderrLineBuf.ToString().Trim()
                    if ([string]::IsNullOrWhiteSpace($pendingHint)) {
                        $pendingHint = $stdoutLineBuf.ToString().Trim()
                    }
                    if ($pendingHint.Length -gt 120) {
                        $pendingHint = $pendingHint.Substring(0, 117) + "..."
                    }
                    $prefixText = if ([string]::IsNullOrWhiteSpace($ProgressPrefix)) { "" } else { "$ProgressPrefix " }
                    $hbMsg = if (-not [string]::IsNullOrWhiteSpace($pendingHint)) {
                        "{0}実行中... (経過: {1}秒 / タイムアウト: {2}秒) | {3}" -f $prefixText, $elapsedSec, $TimeoutSeconds, $pendingHint
                    }
                    else {
                        "{0}実行中... (経過: {1}秒 / タイムアウト: {2}秒)" -f $prefixText, $elapsedSec, $TimeoutSeconds
                    }
                    Write-Host $hbMsg -ForegroundColor DarkGray
                    $lastProgressMs = $sw.ElapsedMilliseconds
                }

                $sliceMs = [int][Math]::Max(1L, [Math]::Min(50L, $remainingMs))
                $waitList = New-Object System.Collections.Generic.List[System.Threading.Tasks.Task]
                if (-not $stdoutDone -and $null -ne $stdoutTask) { $waitList.Add($stdoutTask) }
                if (-not $stderrDone -and $null -ne $stderrTask) { $waitList.Add($stderrTask) }

                if ($waitList.Count -gt 0) {
                    [void][System.Threading.Tasks.Task]::WaitAny($waitList.ToArray(), $sliceMs)
                }
                else {
                    try { $proc.WaitForExit($sliceMs) | Out-Null } catch {}
                }
            }

            # プロセス終了・強制終了直後にパイプへ残存している出力を最大 3 秒まで回収する
            $drainSw = [System.Diagnostics.Stopwatch]::StartNew()
            while ((-not $stdoutDone) -or (-not $stderrDone)) {
                $progressed = $false

                if (-not $stdoutDone -and $null -ne $stdoutTask -and $stdoutTask.IsCompleted) {
                    $progressed = $true
                    if ($stdoutTask.IsFaulted -or $stdoutTask.IsCanceled) {
                        $stdoutDone = $true
                        $stdoutTask = $null
                    }
                    else {
                        $readCount = $stdoutTask.Result
                        if ($readCount -gt 0) {
                            [void]$stdoutBuilder.Append($stdoutBuf, 0, $readCount)
                            if ($StreamProgress) {
                                [void]$stdoutLineBuf.Append($stdoutBuf, 0, $readCount)
                                $bufText = $stdoutLineBuf.ToString()
                                $nlIndex = $bufText.IndexOf("`n")
                                if ($nlIndex -ge 0) {
                                    $consumed = 0
                                    while ($nlIndex -ge 0) {
                                        $lineText = $bufText.Substring($consumed, $nlIndex - $consumed).TrimEnd("`r")
                                        if (-not [string]::IsNullOrWhiteSpace($lineText)) {
                                            $outLine = if ([string]::IsNullOrWhiteSpace($ProgressPrefix)) { $lineText } else { "{0} {1}" -f $ProgressPrefix, $lineText }
                                            Write-Host $outLine -ForegroundColor DarkGray
                                        }
                                        $consumed = $nlIndex + 1
                                        $nlIndex = $bufText.IndexOf("`n", $consumed)
                                    }
                                    [void]$stdoutLineBuf.Remove(0, $consumed)
                                }
                            }
                            $stdoutTask = $proc.StandardOutput.ReadAsync($stdoutBuf, 0, $stdoutBuf.Length)
                        }
                        else {
                            $stdoutDone = $true
                            $stdoutTask = $null
                        }
                    }
                }

                if (-not $stderrDone -and $null -ne $stderrTask -and $stderrTask.IsCompleted) {
                    $progressed = $true
                    if ($stderrTask.IsFaulted -or $stderrTask.IsCanceled) {
                        $stderrDone = $true
                        $stderrTask = $null
                    }
                    else {
                        $readCount = $stderrTask.Result
                        if ($readCount -gt 0) {
                            [void]$stderrBuilder.Append($stderrBuf, 0, $readCount)
                            if ($StreamProgress) {
                                [void]$stderrLineBuf.Append($stderrBuf, 0, $readCount)
                                $bufText = $stderrLineBuf.ToString()
                                $nlIndex = $bufText.IndexOf("`n")
                                if ($nlIndex -ge 0) {
                                    $consumed = 0
                                    while ($nlIndex -ge 0) {
                                        $lineText = $bufText.Substring($consumed, $nlIndex - $consumed).TrimEnd("`r")
                                        if (-not [string]::IsNullOrWhiteSpace($lineText)) {
                                            $outLine = if ([string]::IsNullOrWhiteSpace($ProgressPrefix)) { $lineText } else { "{0} {1}" -f $ProgressPrefix, $lineText }
                                            Write-Host $outLine -ForegroundColor DarkGray
                                        }
                                        $consumed = $nlIndex + 1
                                        $nlIndex = $bufText.IndexOf("`n", $consumed)
                                    }
                                    [void]$stderrLineBuf.Remove(0, $consumed)
                                }
                            }
                            $stderrTask = $proc.StandardError.ReadAsync($stderrBuf, 0, $stderrBuf.Length)
                        }
                        else {
                            $stderrDone = $true
                            $stderrTask = $null
                        }
                    }
                }

                if ($stdoutDone -and $stderrDone) {
                    break
                }

                if (-not $progressed) {
                    $drainRemaining = 3000L - $drainSw.ElapsedMilliseconds
                    if ($drainRemaining -le 0) {
                        break
                    }
                    $drainSlice = [int][Math]::Max(1L, [Math]::Min(50L, $drainRemaining))
                    $drainList = New-Object System.Collections.Generic.List[System.Threading.Tasks.Task]
                    if (-not $stdoutDone -and $null -ne $stdoutTask) { $drainList.Add($stdoutTask) }
                    if (-not $stderrDone -and $null -ne $stderrTask) { $drainList.Add($stderrTask) }
                    if ($drainList.Count -gt 0) {
                        [void][System.Threading.Tasks.Task]::WaitAny($drainList.ToArray(), $drainSlice)
                    }
                    else {
                        break
                    }
                }
            }
            $drainSw.Stop()

            if (-not $timedOut) {
                # プロセス完全終了と終了コード取得を保証
                $proc.WaitForExit()
                $exitCode = $proc.ExitCode
            }

            $stdoutText = $stdoutBuilder.ToString()
            $stderrText = $stderrBuilder.ToString()
        }
    }
    finally {
        $sw.Stop()
        if ($null -ne $proc) {
            try {
                if (-not $startFailed -and -not $proc.HasExited) {
                    Stop-ProcessTree -ProcessId $proc.Id
                    try { $proc.WaitForExit(3000) | Out-Null } catch {}
                }
            }
            catch {
            }
            $proc.Dispose()
        }
    }

    return [PSCustomObject]@{
        ExitCode        = $exitCode
        TimedOut        = $timedOut
        StartFailed     = $startFailed
        StartError      = $startError
        FilePath        = $FilePath
        DurationSeconds = [Math]::Round($sw.Elapsed.TotalSeconds, 2)
        StdOut          = $stdoutText
        StdErr          = $stderrText
        Command         = "$FilePath $argString"
    }
}

function Test-IsGitWorktree {
    param([string]$RepoPath)

    if ([string]::IsNullOrWhiteSpace($RepoPath)) {
        return $false
    }
    $gitEntry = Join-Path $RepoPath ".git"
    return (Test-Path -LiteralPath $gitEntry -PathType Leaf)
}

function Get-CurrentBranchName {
    param([string]$WorkingDirectory = "")

    $workDir = if (-not [string]::IsNullOrWhiteSpace($WorkingDirectory)) { $WorkingDirectory } else { $repoRoot }
    $branchRes = Invoke-ExternalCommand -FilePath "git" -ArgumentList @("rev-parse", "--abbrev-ref", "HEAD") -WorkingDirectory $workDir -TimeoutSeconds 15
    if (-not $branchRes.StartFailed -and -not $branchRes.TimedOut -and $branchRes.ExitCode -eq 0 -and -not [string]::IsNullOrWhiteSpace($branchRes.StdOut)) {
        return ($branchRes.StdOut -split "`r?`n")[0].Trim()
    }
    return ""
}

function Invoke-WithBuildLock {
    param(
        [Parameter(Mandatory = $true)][scriptblock]$Action,
        [string]$MutexName = "Local\AudioEffector_VerifyLoop_BuildLock",
        [int]$TimeoutSeconds = 300,
        [switch]$Bypass
    )

    if ($Bypass) {
        $lockInfo = [PSCustomObject]@{
            WasAbandoned = $false
            WaitSeconds  = 0.0
        }
        $actionResult = & $Action $lockInfo
        return [PSCustomObject]@{
            Acquired     = $true
            TimedOut     = $false
            WasAbandoned = $false
            WaitSeconds  = 0.0
            Error        = ""
            Result       = $actionResult
        }
    }

    $mutex = $null
    $acquired = $false
    $wasAbandoned = $false
    $timedOut = $false
    $waitSeconds = 0.0
    $actionResult = $null
    $lockError = ""

    $lockSw = [System.Diagnostics.Stopwatch]::StartNew()
    try {
        try {
            $mutex = New-Object System.Threading.Mutex($false, $MutexName)
            $timeoutMs = [int]([Math]::Min([double]$TimeoutSeconds * 1000.0, [double][int]::MaxValue))
            try {
                $acquired = $mutex.WaitOne($timeoutMs, $false)
            }
            catch [System.Threading.AbandonedMutexException] {
                $acquired = $true
                $wasAbandoned = $true
            }
            catch {
                $ex = $_.Exception
                if ($ex -is [System.Threading.AbandonedMutexException] -or ($null -ne $ex.InnerException -and $ex.InnerException -is [System.Threading.AbandonedMutexException])) {
                    $acquired = $true
                    $wasAbandoned = $true
                }
                else {
                    throw
                }
            }
        }
        catch {
            $lockSw.Stop()
            $waitSeconds = [Math]::Round($lockSw.Elapsed.TotalSeconds, 2)
            $lockError = "ビルドロック ('$MutexName') の取得中にエラーが発生しました: $($_.Exception.Message)"
            return [PSCustomObject]@{
                Acquired     = $false
                TimedOut     = $false
                WasAbandoned = $false
                WaitSeconds  = $waitSeconds
                Error        = $lockError
                Result       = $null
            }
        }

        $lockSw.Stop()
        $waitSeconds = [Math]::Round($lockSw.Elapsed.TotalSeconds, 2)

        if (-not $acquired) {
            $timedOut = $true
            $lockError = "ビルドロック ('$MutexName') の取得がタイムアウトしました (${TimeoutSeconds}秒超過)。他の並列ビルドが完了していないか確認してください。"
            return [PSCustomObject]@{
                Acquired     = $false
                TimedOut     = $true
                WasAbandoned = $false
                WaitSeconds  = $waitSeconds
                Error        = $lockError
                Result       = $null
            }
        }

        $lockInfo = [PSCustomObject]@{
            WasAbandoned = $wasAbandoned
            WaitSeconds  = $waitSeconds
        }
        $actionResult = & $Action $lockInfo
        return [PSCustomObject]@{
            Acquired     = $true
            TimedOut     = $false
            WasAbandoned = $wasAbandoned
            WaitSeconds  = $waitSeconds
            Error        = ""
            Result       = $actionResult
        }
    }
    finally {
        if ($acquired -and $null -ne $mutex) {
            try {
                $mutex.ReleaseMutex()
            }
            catch {
                # すでに解放済み等の例外は無視
            }
        }
        if ($null -ne $mutex) {
            try {
                $mutex.Dispose()
            }
            catch {
            }
        }
    }
}

function Resolve-BaseMergeCommit {
    param(
        [Parameter(Mandatory = $true)][string]$BaseRef,
        [switch]$PreferOriginBase,
        [switch]$FetchBase,
        [string]$WorkingDirectory = ""
    )

    $workDir = if (-not [string]::IsNullOrWhiteSpace($WorkingDirectory)) { $WorkingDirectory } else { $repoRoot }
    $isWorktree = Test-IsGitWorktree -RepoPath $workDir
    $useOriginPriority = ([bool]$PreferOriginBase) -or $isWorktree

    $trimmedRef = if ($null -ne $BaseRef) { $BaseRef.Trim() } else { "" }
    if ([string]::IsNullOrWhiteSpace($trimmedRef)) {
        return [PSCustomObject]@{
            Success     = $false
            MergeBase   = ""
            ResolvedRef = ""
            Error       = "-BaseBranch には空でないブランチ名またはコミット参照を指定してください。"
        }
    }

    $normalizedBaseRef = if ($trimmedRef -match '^refs/remotes/origin/(.+)$') {
        "origin/" + $Matches[1]
    }
    elseif ($trimmedRef -match '^refs/heads/(.+)$') {
        $Matches[1]
    }
    else {
        $trimmedRef
    }

    if ($FetchBase) {
        $fetchBranch = ($normalizedBaseRef -replace '^origin/', '')
        $fetchRefSpec = "+refs/heads/${fetchBranch}:refs/remotes/origin/${fetchBranch}"
        $fetchRes = Invoke-ExternalCommand -FilePath "git" -ArgumentList @("fetch", "origin", $fetchRefSpec) -WorkingDirectory $workDir -TimeoutSeconds 60
        if ($fetchRes.StartFailed) {
            return [PSCustomObject]@{
                Success     = $false
                MergeBase   = ""
                ResolvedRef = ""
                Error       = "コマンド '$($fetchRes.FilePath)' の起動に失敗しました: $($fetchRes.StartError)"
            }
        }
        if ($fetchRes.TimedOut) {
            return [PSCustomObject]@{
                Success     = $false
                MergeBase   = ""
                ResolvedRef = ""
                Error       = "git fetch origin $fetchRefSpec がタイムアウトしました (60秒超過)。"
            }
        }
        if ($fetchRes.ExitCode -ne 0) {
            $errText = ($fetchRes.StdErr + " " + $fetchRes.StdOut).Trim()
            return [PSCustomObject]@{
                Success     = $false
                MergeBase   = ""
                ResolvedRef = ""
                Error       = "git fetch origin $fetchRefSpec に失敗しました: $errText"
            }
        }
    }

    $candidates = @()
    if ($normalizedBaseRef -notmatch '^origin/') {
        if ($useOriginPriority) {
            $candidates += [PSCustomObject]@{ Name = "origin/$normalizedBaseRef"; Spec = "origin/$normalizedBaseRef^{commit}" }
            $candidates += [PSCustomObject]@{ Name = $normalizedBaseRef; Spec = "$normalizedBaseRef^{commit}" }
        }
        else {
            $candidates += [PSCustomObject]@{ Name = $normalizedBaseRef; Spec = "$normalizedBaseRef^{commit}" }
            $candidates += [PSCustomObject]@{ Name = "origin/$normalizedBaseRef"; Spec = "origin/$normalizedBaseRef^{commit}" }
        }
    }
    else {
        $candidates += [PSCustomObject]@{ Name = $normalizedBaseRef; Spec = "$normalizedBaseRef^{commit}" }
    }

    $resolvedTarget = $null
    $resolvedRefName = ""
    $lastError = ""
    foreach ($candidate in $candidates) {
        $revRes = Invoke-ExternalCommand -FilePath "git" -ArgumentList @("rev-parse", "--verify", "--quiet", $candidate.Spec) -WorkingDirectory $workDir -TimeoutSeconds 30
        if ($revRes.StartFailed) {
            return [PSCustomObject]@{
                Success     = $false
                MergeBase   = ""
                ResolvedRef = ""
                Error       = "コマンド '$($revRes.FilePath)' の起動に失敗しました: $($revRes.StartError)"
            }
        }
        if ($revRes.ExitCode -eq 0 -and -not [string]::IsNullOrWhiteSpace($revRes.StdOut)) {
            $resolvedTarget = ($revRes.StdOut -split "`r?`n")[0].Trim()
            $resolvedRefName = $candidate.Name
            break
        }
        $errText = ($revRes.StdErr + " " + $revRes.StdOut).Trim()
        if (-not [string]::IsNullOrWhiteSpace($errText)) {
            $lastError = $errText
        }
    }

    if ([string]::IsNullOrWhiteSpace($resolvedTarget)) {
        $detail = if ($lastError) { " ($lastError)" } else { "" }
        return [PSCustomObject]@{
            Success     = $false
            MergeBase   = ""
            ResolvedRef = ""
            Error       = "比較元 '$BaseRef'（および 'origin/$BaseRef'）を解決できませんでした。ブランチ名またはコミット指定を確認してください。$detail"
        }
    }

    $mbRes = Invoke-ExternalCommand -FilePath "git" -ArgumentList @("merge-base", $resolvedTarget, "HEAD") -WorkingDirectory $workDir -TimeoutSeconds 30
    if ($mbRes.StartFailed) {
        return [PSCustomObject]@{
            Success     = $false
            MergeBase   = ""
            ResolvedRef = $resolvedRefName
            Error       = "コマンド '$($mbRes.FilePath)' の起動に失敗しました: $($mbRes.StartError)"
        }
    }
    if ($mbRes.ExitCode -ne 0 -or [string]::IsNullOrWhiteSpace($mbRes.StdOut)) {
        $errText = ($mbRes.StdErr + " " + $mbRes.StdOut).Trim()
        return [PSCustomObject]@{
            Success     = $false
            MergeBase   = ""
            ResolvedRef = $resolvedRefName
            Error       = "比較元 '$resolvedRefName' ($resolvedTarget) と HEAD のマージベースを解決できませんでした: $errText"
        }
    }

    $mergeBase = ($mbRes.StdOut -split "`r?`n")[0].Trim()
    return [PSCustomObject]@{
        Success     = $true
        MergeBase   = $mergeBase
        ResolvedRef = $resolvedRefName
        Error       = ""
    }
}

function Get-ChangedFiles {
    param([string]$BaseCommit)

    $changed = New-Object System.Collections.Generic.HashSet[string] ([System.StringComparer]::OrdinalIgnoreCase)

    $diffRes = Invoke-ExternalCommand -FilePath "git" -ArgumentList @("-c", "core.quotepath=false", "diff", "--name-only", "--no-renames", "$BaseCommit..HEAD") -WorkingDirectory $repoRoot -TimeoutSeconds 30
    if ($diffRes.StartFailed) {
        return [PSCustomObject]@{
            Success = $false
            Files   = @()
            Error   = "コマンド '$($diffRes.FilePath)' の起動に失敗しました: $($diffRes.StartError)"
        }
    }
    if ($diffRes.ExitCode -ne 0) {
        return [PSCustomObject]@{
            Success = $false
            Files   = @()
            Error   = "ベースコミット '$BaseCommit' からの差分取得に失敗しました: $(($diffRes.StdErr + ' ' + $diffRes.StdOut).Trim())"
        }
    }
    if (-not [string]::IsNullOrWhiteSpace($diffRes.StdOut)) {
        foreach ($line in ($diffRes.StdOut -split "`r?`n")) {
            $norm = $line.Trim().Replace("\", "/")
            if ($norm) { [void]$changed.Add($norm) }
        }
    }

    $workingCommands = @(
        @("-c", "core.quotepath=false", "diff", "--name-only", "--no-renames", "--cached"),
        @("-c", "core.quotepath=false", "diff", "--name-only", "--no-renames"),
        @("-c", "core.quotepath=false", "ls-files", "--others", "--exclude-standard")
    )

    foreach ($cmdArgs in $workingCommands) {
        $res = Invoke-ExternalCommand -FilePath "git" -ArgumentList $cmdArgs -WorkingDirectory $repoRoot -TimeoutSeconds 30
        if ($res.StartFailed) {
            return [PSCustomObject]@{
                Success = $false
                Files   = @()
                Error   = "コマンド '$($res.FilePath)' の起動に失敗しました: $($res.StartError)"
            }
        }
        if ($res.ExitCode -eq 0 -and -not [string]::IsNullOrWhiteSpace($res.StdOut)) {
            foreach ($line in ($res.StdOut -split "`r?`n")) {
                $norm = $line.Trim().Replace("\", "/")
                if ($norm) { [void]$changed.Add($norm) }
            }
        }
    }

    return [PSCustomObject]@{
        Success = $true
        Files   = @($changed | Sort-Object)
        Error   = ""
    }
}

function Get-BaseXamlIndexerKeyCounts {
    param(
        [Parameter(Mandatory = $true)][string]$BaseCommit,
        [Parameter(Mandatory = $true)][string[]]$RelativePaths
    )

    $counts = @{}
    if ($RelativePaths.Count -eq 0) {
        return [PSCustomObject]@{ Success = $true; Counts = $counts; Error = "" }
    }

    $tempBaseDir = Join-Path ([System.IO.Path]::GetTempPath()) ("verify_base_xaml_{0}_{1}" -f $PID, ([Guid]::NewGuid().ToString("N").Substring(0, 8)))
    try {
        New-Item -ItemType Directory -Path $tempBaseDir -Force | Out-Null
        $manifest = @()

        foreach ($rel in $RelativePaths) {
            $normRel = $rel.Replace("\", "/")
            $showRes = Invoke-ExternalCommand -FilePath "git" -ArgumentList @("show", "${BaseCommit}:${normRel}") -WorkingDirectory $repoRoot -TimeoutSeconds 30
            if ($showRes.StartFailed) {
                return [PSCustomObject]@{
                    Success = $false
                    Counts  = $counts
                    Error   = "コマンド '$($showRes.FilePath)' の起動に失敗しました: $($showRes.StartError)"
                }
            }
            if ($showRes.ExitCode -ne 0) {
                # 比較元に存在しない新規 XAML ファイルはベース側 0 件として扱う
                continue
            }

            $outFile = Join-Path $tempBaseDir (([Guid]::NewGuid().ToString("N")) + ".xaml")
            $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
            [System.IO.File]::WriteAllText($outFile, $showRes.StdOut, $utf8NoBom)
            $manifest += [PSCustomObject]@{
                rel_path  = $normRel
                temp_path = $outFile
            }
        }

        if ($manifest.Count -eq 0) {
            return [PSCustomObject]@{ Success = $true; Counts = $counts; Error = "" }
        }

        $manifestPath = Join-Path $tempBaseDir "manifest.json"
        $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
        [System.IO.File]::WriteAllText($manifestPath, (ConvertTo-Json -InputObject @($manifest) -Depth 4), $utf8NoBom)

        $pyCode = @"
import json, re, sys
from pathlib import Path
sys.path.insert(0, str(Path(sys.argv[1]) / "tools"))
from check_equivalence import XamlParser
manifest = json.loads(Path(sys.argv[2]).read_text(encoding="utf-8"))
if isinstance(manifest, dict):
    manifest = [manifest]
pat = re.compile(r"\[(\d+)\]")
counts = {}
for entry in manifest:
    rel = entry["rel_path"].replace("\\", "/").lower()
    for b in XamlParser.parse_file(Path(entry["temp_path"])):
        if pat.search(b.path):
            key = f"{rel}|{b.path} ({b.target_property})|{b.raw_binding}"
            counts[key] = counts.get(key, 0) + 1
print(json.dumps(counts, ensure_ascii=False))
"@

        $pyRes = Invoke-ExternalCommand -FilePath "python" -ArgumentList @("-B", "-c", $pyCode, $repoRoot, $manifestPath) -WorkingDirectory $repoRoot -TimeoutSeconds 30
        if ($pyRes.StartFailed) {
            return [PSCustomObject]@{
                Success = $false
                Counts  = $counts
                Error   = "コマンド '$($pyRes.FilePath)' の起動に失敗しました: $($pyRes.StartError)"
            }
        }
        if ($pyRes.ExitCode -ne 0) {
            return [PSCustomObject]@{
                Success = $false
                Counts  = $counts
                Error   = "比較元 XAML のインデクサ解析に失敗しました: $(($pyRes.StdErr + ' ' + $pyRes.StdOut).Trim())"
            }
        }

        if (-not [string]::IsNullOrWhiteSpace($pyRes.StdOut)) {
            $parsed = $pyRes.StdOut | ConvertFrom-Json
            if ($null -ne $parsed) {
                foreach ($prop in $parsed.PSObject.Properties) {
                    $counts[$prop.Name] = [int]$prop.Value
                }
            }
        }

        return [PSCustomObject]@{ Success = $true; Counts = $counts; Error = "" }
    }
    finally {
        if (Test-Path -LiteralPath $tempBaseDir) {
            Remove-Item -Recurse -Force -LiteralPath $tempBaseDir -ErrorAction SilentlyContinue
        }
    }
}

function Get-TrxTestCounts {
    param([string]$ResultsDir)

    $total = 0
    $executed = 0
    $passed = 0
    $failed = 0
    $fileCount = 0

    if (-not (Test-Path -LiteralPath $ResultsDir)) {
        return [PSCustomObject]@{
            FileCount = 0
            Total     = 0
            Executed  = 0
            Passed    = 0
            Failed    = 0
            ParseError = ""
        }
    }

    $trxFiles = @(Get-ChildItem -LiteralPath $ResultsDir -Filter "*.trx" -Recurse -File -ErrorAction SilentlyContinue)
    foreach ($file in $trxFiles) {
        $fileCount++
        try {
            [xml]$doc = Get-Content -LiteralPath $file.FullName -Raw -Encoding UTF8
            $counters = $doc.SelectSingleNode("//*[local-name()='ResultSummary']/*[local-name()='Counters']")
            if ($null -ne $counters) {
                $tAttr = $counters.GetAttribute("total")
                $eAttr = $counters.GetAttribute("executed")
                $pAttr = $counters.GetAttribute("passed")
                $fAttr = $counters.GetAttribute("failed")

                $tVal = if (-not [string]::IsNullOrWhiteSpace($tAttr)) { [int]$tAttr } else { 0 }
                $eVal = if (-not [string]::IsNullOrWhiteSpace($eAttr)) { [int]$eAttr } else { $tVal }
                $pVal = if (-not [string]::IsNullOrWhiteSpace($pAttr)) { [int]$pAttr } else { 0 }
                $fVal = if (-not [string]::IsNullOrWhiteSpace($fAttr)) { [int]$fAttr } else { 0 }

                $total += $tVal
                $executed += $eVal
                $passed += $pVal
                $failed += $fVal
            }
        }
        catch {
            return [PSCustomObject]@{
                FileCount  = $fileCount
                Total      = $total
                Executed   = $executed
                Passed     = $passed
                Failed     = $failed
                ParseError = "TRX ファイル '$($file.Name)' の解析に失敗しました: $($_.Exception.Message)"
            }
        }
    }

    return [PSCustomObject]@{
        FileCount  = $fileCount
        Total      = $total
        Executed   = $executed
        Passed     = $passed
        Failed     = $failed
        ParseError = ""
    }
}

function Remove-AgentBuildDir {
    param(
        [string]$RunDirToRemove,
        [string]$RootDirToPrune,
        [int]$MaxAttempts = 6,
        [switch]$Detailed
    )

    $prevLastExitCodeVar = Get-Variable -Name LASTEXITCODE -Scope Global -ErrorAction SilentlyContinue
    $hadPrevLastExitCode = ($null -ne $prevLastExitCodeVar)
    $prevLastExitCode = if ($hadPrevLastExitCode) { $prevLastExitCodeVar.Value } else { $null }
    $effectiveMaxAttempts = [Math]::Max(1, $MaxAttempts)
    $removedRunDir = $true
    $runDirExists = $false
    $rootDirExists = $false
    $rootEmptyResidual = $false
    $attemptsUsed = 0
    $lastErrorMsg = ""
    $otherRunDirs = New-Object System.Collections.Generic.List[string]
    $nonRunEntries = New-Object System.Collections.Generic.List[string]
    $residualPaths = New-Object System.Collections.Generic.List[string]
    $diagnostics = New-Object System.Collections.Generic.List[string]

    $formatLongPath = {
        param([string]$TargetPath)
        $trimmed = $TargetPath.Trim()
        if ($trimmed.StartsWith('\\?\')) {
            return $trimmed.Replace('/', '\').TrimEnd('\')
        }
        $resolved = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($trimmed)
        $full = [System.IO.Path]::GetFullPath($resolved).TrimEnd('\')
        if ($full.StartsWith('\\')) {
            return "\\?\UNC\" + $full.Substring(2)
        }
        return "\\?\$full"
    }

    $clearReadOnlySingle = {
        param([string]$TargetPath)
        try {
            $rootItem = Get-Item -LiteralPath $TargetPath -Force -ErrorAction SilentlyContinue
            if ($null -ne $rootItem -and (($rootItem.Attributes -band [System.IO.FileAttributes]::ReadOnly) -ne 0)) {
                $rootItem.Attributes = ($rootItem.Attributes -band (-bnot [System.IO.FileAttributes]::ReadOnly))
            }
        }
        catch {
        }
    }

    $clearReadOnlyRecursive = {
        param([string]$TargetPath)
        & $clearReadOnlySingle $TargetPath
        try {
            Get-ChildItem -LiteralPath $TargetPath -Recurse -Force -ErrorAction SilentlyContinue | ForEach-Object {
                try {
                    if (($_.Attributes -band [System.IO.FileAttributes]::ReadOnly) -ne 0) {
                        $_.Attributes = ($_.Attributes -band (-bnot [System.IO.FileAttributes]::ReadOnly))
                    }
                }
                catch {
                }
            }
        }
        catch {
        }
    }

    try {
        if (-not [string]::IsNullOrWhiteSpace($RunDirToRemove) -and (Test-Path -LiteralPath $RunDirToRemove)) {
            $removedRunDir = $false
            for ($attempt = 1; $attempt -le $effectiveMaxAttempts; $attempt++) {
                $attemptsUsed = $attempt
                $lastErrorMsg = ""
                try {
                    Remove-Item -Recurse -Force -LiteralPath $RunDirToRemove -ErrorAction Stop
                }
                catch {
                    $lastErrorMsg = $_.Exception.Message
                }

                if (-not (Test-Path -LiteralPath $RunDirToRemove)) {
                    $removedRunDir = $true
                    break
                }

                # 例外有無にかかわらず残存していた場合は読み取り専用属性を解除して再試行する
                & $clearReadOnlyRecursive $RunDirToRemove

                # 後半リトライでは長パス (MAX_PATH 超) や PowerShell 5.1 の削除競合対策として cmd rmdir を併用する
                if ($effectiveMaxAttempts -gt 1 -and $attempt -ge [Math]::Min(4, $effectiveMaxAttempts)) {
                    try {
                        $longPathArg = & $formatLongPath $RunDirToRemove
                        if ($longPathArg.Contains('%')) {
                            if ([string]::IsNullOrWhiteSpace($lastErrorMsg)) {
                                $lastErrorMsg = "パスに '%' が含まれるため cmd.exe rmdir フォールバックをスキップしました"
                            }
                        }
                        else {
                            & cmd.exe /c "rmdir /s /q `"$longPathArg`"" 2>$null | Out-Null
                        }
                    }
                    catch {
                        if ([string]::IsNullOrWhiteSpace($lastErrorMsg)) {
                            $lastErrorMsg = $_.Exception.Message
                        }
                    }
                    if (-not (Test-Path -LiteralPath $RunDirToRemove)) {
                        $removedRunDir = $true
                        break
                    }
                }

                if ($attempt -lt $effectiveMaxAttempts) {
                    $delayMs = [Math]::Min(1000, 200 * $attempt)
                    Start-Sleep -Milliseconds $delayMs
                }
            }

            $runDirExists = Test-Path -LiteralPath $RunDirToRemove
            if ($runDirExists) {
                $removedRunDir = $false
                $errDetail = if (-not [string]::IsNullOrWhiteSpace($lastErrorMsg)) { $lastErrorMsg } else { "例外なしだがディレクトリが残存" }
                $diagnostics.Add("実行用ビルドディレクトリ '$RunDirToRemove' を ${attemptsUsed} 回試行しても削除できませんでした (原因: $errDetail)。")
                try {
                    $leftovers = @(Get-ChildItem -LiteralPath $RunDirToRemove -Recurse -Force -ErrorAction SilentlyContinue | Select-Object -First 20)
                    foreach ($item in $leftovers) {
                        $residualPaths.Add($item.FullName)
                        $diagnostics.Add(("残存: {0} (Attributes={1})" -f $item.FullName, $item.Attributes))
                    }
                    if ($leftovers.Count -eq 0 -and -not ($residualPaths -contains $RunDirToRemove)) {
                        $residualPaths.Add($RunDirToRemove)
                        $diagnostics.Add("残存: $RunDirToRemove (空ディレクトリがロックまたは削除不可)")
                    }
                }
                catch {
                    if (-not ($residualPaths -contains $RunDirToRemove)) {
                        $residualPaths.Add($RunDirToRemove)
                    }
                    $diagnostics.Add("残存ファイル一覧の取得に失敗しました: $($_.Exception.Message)")
                }
            }
        }

        # 他の並行実行がなければ親の .agent_build ディレクトリも空削除し、空残存を厳密検証する
        if ($removedRunDir -and -not [string]::IsNullOrWhiteSpace($RootDirToPrune) -and (Test-Path -LiteralPath $RootDirToPrune)) {
            $rootLastError = ""
            for ($pruneAttempt = 1; $pruneAttempt -le $effectiveMaxAttempts; $pruneAttempt++) {
                $remaining = @(Get-ChildItem -LiteralPath $RootDirToPrune -Force -ErrorAction SilentlyContinue)
                if ($remaining.Count -gt 0) {
                    $otherRunDirs.Clear()
                    $nonRunEntries.Clear()
                    foreach ($entry in $remaining) {
                        if ($entry.PSIsContainer -and $entry.Name -match '^run_\d+_[0-9a-fA-F]{8}$') {
                            $otherRunDirs.Add($entry.Name)
                        }
                        else {
                            $nonRunEntries.Add($entry.Name)
                        }
                    }
                    if ($otherRunDirs.Count -gt 0) {
                        $diagnostics.Add("他並列実行ディレクトリが残存しているため親ディレクトリ '$RootDirToPrune' の削除をスキップしました: $($otherRunDirs -join ', ')")
                    }
                    if ($nonRunEntries.Count -gt 0) {
                        $diagnostics.Add("親ディレクトリ '$RootDirToPrune' 配下に run_* 以外の残存エントリがあります (誤削除防止のため保持): $($nonRunEntries -join ', ')")
                    }
                    break
                }

                $rootLastError = ""
                try {
                    # TOCTOU で他並列実行がサブディレクトリを作成した際に確認プロンプトや誤削除を起こさないよう非再帰削除を優先する
                    $resolvedRootDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($RootDirToPrune)
                    [System.IO.Directory]::Delete($resolvedRootDir, $false)
                }
                catch {
                    $rootLastError = $_.Exception.Message
                }

                if (-not (Test-Path -LiteralPath $RootDirToPrune)) {
                    break
                }

                # TOCTOU 時に他並列実行ディレクトリの属性へ触れないよう親ディレクトリ自身のみ非再帰で解除する
                & $clearReadOnlySingle $RootDirToPrune
                if ($effectiveMaxAttempts -gt 1 -and $pruneAttempt -ge [Math]::Min(4, $effectiveMaxAttempts)) {
                    try {
                        $longRootArg = & $formatLongPath $RootDirToPrune
                        if ($longRootArg.Contains('%')) {
                            if ([string]::IsNullOrWhiteSpace($rootLastError)) {
                                $rootLastError = "パスに '%' が含まれるため cmd.exe rmdir フォールバックをスキップしました"
                            }
                        }
                        else {
                            & cmd.exe /c "rmdir /q `"$longRootArg`"" 2>$null | Out-Null
                        }
                    }
                    catch {
                        if ([string]::IsNullOrWhiteSpace($rootLastError)) {
                            $rootLastError = $_.Exception.Message
                        }
                    }
                    if (-not (Test-Path -LiteralPath $RootDirToPrune)) {
                        break
                    }
                }

                if ($pruneAttempt -lt $effectiveMaxAttempts) {
                    $delayMs = [Math]::Min(1000, 150 * $pruneAttempt)
                    Start-Sleep -Milliseconds $delayMs
                }
            }

            $rootDirExists = Test-Path -LiteralPath $RootDirToPrune
            if ($rootDirExists) {
                $remainingAfter = @(Get-ChildItem -LiteralPath $RootDirToPrune -Force -ErrorAction SilentlyContinue)
                if ($remainingAfter.Count -eq 0) {
                    $rootEmptyResidual = $true
                    if (-not ($residualPaths -contains $RootDirToPrune)) {
                        $residualPaths.Add($RootDirToPrune)
                    }
                    $rootErrDetail = if (-not [string]::IsNullOrWhiteSpace($rootLastError)) { $rootLastError } else { "例外なしだが空ディレクトリが残存" }
                    $diagnostics.Add("親ビルドディレクトリ '$RootDirToPrune' が空のまま削除できませんでした (原因: $rootErrDetail)。")
                }
            }
        }
        elseif (-not [string]::IsNullOrWhiteSpace($RootDirToPrune)) {
            $rootDirExists = Test-Path -LiteralPath $RootDirToPrune
        }
    }
    finally {
        if ($hadPrevLastExitCode) {
            $global:LASTEXITCODE = $prevLastExitCode
        }
        elseif ($null -ne (Get-Variable -Name LASTEXITCODE -Scope Global -ErrorAction SilentlyContinue)) {
            Remove-Variable -Name LASTEXITCODE -Scope Global -ErrorAction SilentlyContinue
        }
    }

    $succeeded = $removedRunDir -and (-not $runDirExists) -and (-not $rootEmptyResidual)
    if ($Detailed) {
        return [PSCustomObject][ordered]@{
            Succeeded         = $succeeded
            RunDirRemoved     = $removedRunDir
            RunDirExists      = $runDirExists
            RootDirExists     = $rootDirExists
            RootEmptyResidual = $rootEmptyResidual
            AttemptsUsed      = $attemptsUsed
            OtherRunDirs      = @($otherRunDirs.ToArray())
            NonRunEntries     = @($nonRunEntries.ToArray())
            ResidualPaths     = @($residualPaths.ToArray())
            Diagnostics       = @($diagnostics.ToArray())
        }
    }

    return $succeeded
}

function Write-GateHeader {
    param([string]$Title)
    Write-Host ""
    Write-Host "------------------------------------------------------------------------" -ForegroundColor DarkGray
    Write-Host "  $Title" -ForegroundColor Cyan
    Write-Host "------------------------------------------------------------------------" -ForegroundColor DarkGray
}

function New-GateResult {
    param(
        [string]$Name,
        [string]$Status,
        [double]$DurationSeconds,
        [int]$WarningCount = 0,
        [int]$ErrorCount = 0,
        [string]$Summary = "",
        [string[]]$Details = @()
    )
    return [PSCustomObject][ordered]@{
        name             = $Name
        status           = $Status
        duration_seconds = $DurationSeconds
        warning_count    = $WarningCount
        error_count      = $ErrorCount
        summary          = $Summary
        details          = @($Details)
    }
}

function Invoke-PythonToolsTestGate {
    param(
        [Parameter(Mandatory = $true)][string]$RepoRootPath,
        [string[]]$ChangedFiles = @(),
        [switch]$Full,
        [int]$TimeoutSeconds = 600,
        [bool]$StreamProgress = $true,
        [int]$HeartbeatIntervalSeconds = 15,
        [string]$TestsRelativePath = "tools/tests"
    )

    $pyTestsDir = Join-Path $RepoRootPath ($TestsRelativePath.Replace("/", "\"))
    if (-not (Test-Path -LiteralPath $pyTestsDir)) {
        $msg = "$TestsRelativePath ディレクトリが存在しないためスキップしました。"
        return [PSCustomObject]@{
            Passed     = $true
            GateResult = (New-GateResult -Name "python_tools_test" -Status "SKIPPED" -DurationSeconds 0 -Summary $msg)
            Command    = ""
            RanCount   = 0
            TimedOut   = $false
        }
    }

    $changedToolsFiles = @($ChangedFiles | Where-Object { $_ -match '^tools/' })
    if (-not $Full -and $changedToolsFiles.Count -eq 0) {
        $msg = "tools/ 配下の変更がないためスキップしました (-Full 指定で強制実行可能)。"
        return [PSCustomObject]@{
            Passed     = $true
            GateResult = (New-GateResult -Name "python_tools_test" -Status "SKIPPED" -DurationSeconds 0 -Summary $msg)
            Command    = ""
            RanCount   = 0
            TimedOut   = $false
        }
    }

    $pyArgs = @("-B", "-u", "-m", "unittest", "discover", "-s", $TestsRelativePath, "-v")
    $pyExec = Invoke-ExternalCommand -FilePath "python" -ArgumentList $pyArgs -WorkingDirectory $RepoRootPath -TimeoutSeconds $TimeoutSeconds -StreamProgress:$StreamProgress -HeartbeatIntervalSeconds $HeartbeatIntervalSeconds
    $combinedPyOut = ($pyExec.StdOut + "`n" + $pyExec.StdErr)

    if ($pyExec.StartFailed) {
        $msg = "コマンド '$($pyExec.FilePath)' の起動に失敗しました: $($pyExec.StartError)"
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "python_tools_test" -Status "FAILED" -DurationSeconds $pyExec.DurationSeconds -ErrorCount 1 -Summary $msg -Details @($pyExec.Command, $pyExec.StartError))
            Command    = $pyExec.Command
            RanCount   = 0
            TimedOut   = $false
        }
    }

    if ($pyExec.TimedOut) {
        $msg = "Python ツール単体テストがタイムアウトしました (${TimeoutSeconds}秒超過)。プロセスツリーを強制終了しました。"
        $tailLines = @($combinedPyOut -split "`r?`n" | Where-Object { $_.Trim() -ne "" } | Select-Object -Last 20)
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "python_tools_test" -Status "FAILED" -DurationSeconds $pyExec.DurationSeconds -ErrorCount 1 -Summary $msg -Details $tailLines)
            Command    = $pyExec.Command
            RanCount   = 0
            TimedOut   = $true
        }
    }

    $ranCount = 0
    if ($combinedPyOut -match 'Ran\s+(\d+)\s+tests?') {
        $ranCount = [int]$Matches[1]
    }

    if ($pyExec.ExitCode -ne 0) {
        $msg = "Python ツール単体テストに失敗しました (ExitCode=$($pyExec.ExitCode), 実行: ${ranCount}件, 所要: $($pyExec.DurationSeconds)秒)。"
        $detailLines = @($combinedPyOut -split "`r?`n" | Where-Object { $_.Trim() -ne "" } | Select-Object -Last 20)
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "python_tools_test" -Status "FAILED" -DurationSeconds $pyExec.DurationSeconds -ErrorCount 1 -Summary $msg -Details $detailLines)
            Command    = $pyExec.Command
            RanCount   = $ranCount
            TimedOut   = $false
        }
    }

    $msg = "Python ツール単体テスト合格 (実行: ${ranCount}件, 所要: $($pyExec.DurationSeconds)秒)。"
    return [PSCustomObject]@{
        Passed     = $true
        GateResult = (New-GateResult -Name "python_tools_test" -Status "PASSED" -DurationSeconds $pyExec.DurationSeconds -WarningCount 0 -ErrorCount 0 -Summary $msg)
        Command    = $pyExec.Command
        RanCount   = $ranCount
        TimedOut   = $false
    }
}

function Invoke-LicenseSyncGate {
    param(
        [Parameter(Mandatory = $true)][string]$RepoRootPath,
        [Parameter(Mandatory = $true)][string]$BaseCommit,
        [string[]]$ChangedFiles = @(),
        [switch]$Full,
        [switch]$SkipLicenseSync,
        [switch]$StrictAllLicenses,
        [int]$TimeoutSeconds = 60
    )

    if ($SkipLicenseSync -and -not $Full) {
        $msg = "-SkipLicenseSync 指定によりスキップしました (最終ゲート・PR 作成前はスキップ禁止)。"
        return [PSCustomObject]@{
            Passed     = $true
            GateResult = (New-GateResult -Name "license_sync" -Status "SKIPPED" -DurationSeconds 0 -Summary $msg)
            Report     = $null
        }
    }

    $licenseScript = Join-Path $RepoRootPath "tools\check_license_sync.py"
    if (-not (Test-Path -LiteralPath $licenseScript)) {
        $msg = "tools/check_license_sync.py が見つからないためライセンス同期検証に失敗しました。"
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "license_sync" -Status "FAILED" -DurationSeconds 0 -ErrorCount 1 -Summary $msg)
            Report     = $null
        }
    }

    $licenseTriggerFiles = @($ChangedFiles | Where-Object {
        $_ -match '(?i)(\.csproj$|\.pubxml$|Directory\.Build\.props$|THIRD-PARTY-NOTICES\.md$|^AudioEffector/Assets/|Model.*\.cs$|(^|/)bin/.*\.dll$|^tools/check_license_sync\.py$)'
    })

    if (-not $Full -and $licenseTriggerFiles.Count -eq 0) {
        $msg = "ライセンス関連ファイルの変更がないためスキップしました (-Full 指定で強制実行可能)。"
        return [PSCustomObject]@{
            Passed     = $true
            GateResult = (New-GateResult -Name "license_sync" -Status "SKIPPED" -DurationSeconds 0 -Summary $msg)
            Report     = $null
        }
    }

    $licenseArgs = @("-B", $licenseScript, "--base", $BaseCommit, "--strict", "--json", "--repo-root", $RepoRootPath)
    if ($StrictAllLicenses) {
        $licenseArgs += "--strict-all"
    }

    $licExec = Invoke-ExternalCommand -FilePath "python" -ArgumentList $licenseArgs -WorkingDirectory $RepoRootPath -TimeoutSeconds $TimeoutSeconds
    if ($licExec.StartFailed) {
        $msg = "コマンド '$($licExec.FilePath)' の起動に失敗しました: $($licExec.StartError)"
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "license_sync" -Status "FAILED" -DurationSeconds $licExec.DurationSeconds -ErrorCount 1 -Summary $msg -Details @($licExec.Command, $licExec.StartError))
            Report     = $null
        }
    }

    if ($licExec.TimedOut) {
        $msg = "サードパーティライセンス記載同期チェックがタイムアウトしました (${TimeoutSeconds}秒)。"
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "license_sync" -Status "FAILED" -DurationSeconds $licExec.DurationSeconds -ErrorCount 1 -Summary $msg)
            Report     = $null
        }
    }

    $licJson = $null
    try {
        if (-not [string]::IsNullOrWhiteSpace($licExec.StdOut)) {
            $licJson = $licExec.StdOut | ConvertFrom-Json
        }
    }
    catch {
        $licJson = $null
    }

    if ($null -eq $licJson) {
        $msg = "check_license_sync.py の出力解析に失敗しました (ExitCode=$($licExec.ExitCode))。"
        $detailLines = @(($licExec.StdOut + "`n" + $licExec.StdErr) -split "`r?`n" | Where-Object { $_.Trim() -ne "" } | Select-Object -Last 15)
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "license_sync" -Status "FAILED" -DurationSeconds $licExec.DurationSeconds -ErrorCount 1 -Summary $msg -Details $detailLines)
            Report     = $null
        }
    }

    $blockingErrors = @($licJson.blocking_errors)
    $warnings = @($licJson.warnings)
    $missingPkgs = @($licJson.missing_packages)
    $versionMismatches = @($licJson.version_mismatches)
    $diffViolations = @($licJson.diff_package_violations)
    $reviewTriggers = @($licJson.review_triggers)
    $lgplRisks = @($licJson.lgpl_single_file_risks)
    $trackedDlls = @($licJson.tracked_bin_dlls)

    $reportSummary = [PSCustomObject][ordered]@{
        notices_updated         = [bool]$licJson.notices_updated
        needs_update            = [bool]$licJson.needs_update
        missing_packages        = @($missingPkgs | ForEach-Object { $_.name })
        version_mismatches      = @($versionMismatches | ForEach-Object { $_.name })
        diff_package_violations = @($diffViolations | ForEach-Object { $_.reason })
        review_triggers         = @($reviewTriggers | ForEach-Object { $_.message })
        lgpl_single_file_risks  = @($lgplRisks | ForEach-Object { $_.message })
        tracked_bin_dlls        = @($trackedDlls)
        summary                 = [string]$licJson.summary
    }

    if ($licExec.ExitCode -ne 0 -or $blockingErrors.Count -gt 0) {
        $errCount = [Math]::Max($blockingErrors.Count, 1)
        $msg = [string]$licJson.summary
        $detailLines = @($blockingErrors | Select-Object -First 20)
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "license_sync" -Status "FAILED" -DurationSeconds $licExec.DurationSeconds -WarningCount $warnings.Count -ErrorCount $errCount -Summary $msg -Details $detailLines)
            Report     = $reportSummary
        }
    }

    $msg = [string]$licJson.summary
    $warnDetails = @($warnings | Select-Object -First 20)
    return [PSCustomObject]@{
        Passed     = $true
        GateResult = (New-GateResult -Name "license_sync" -Status "PASSED" -DurationSeconds $licExec.DurationSeconds -WarningCount $warnings.Count -ErrorCount 0 -Summary $msg -Details $warnDetails)
        Report     = $reportSummary
    }
}

function Invoke-CommitMessageGate {
    param(
        [Parameter(Mandatory = $true)][string]$RepoRootPath,
        [Parameter(Mandatory = $true)][string]$BaseCommit,
        [switch]$Full,
        [switch]$SkipCommitMessageCheck,
        [int]$TimeoutSeconds = 30
    )

    if ($SkipCommitMessageCheck -and -not $Full) {
        $msg = "-SkipCommitMessageCheck 指定によりスキップしました (最終ゲート・PR 作成前はスキップ禁止)。"
        return [PSCustomObject]@{
            Passed     = $true
            GateResult = (New-GateResult -Name "commit_messages" -Status "SKIPPED" -DurationSeconds 0 -Summary $msg)
            Report     = $null
        }
    }

    $commitScript = Join-Path $RepoRootPath "tools\check_commit_messages.py"
    if (-not (Test-Path -LiteralPath $commitScript)) {
        $msg = "tools/check_commit_messages.py が見つからないためコミットメッセージ規約検証に失敗しました。"
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "commit_messages" -Status "FAILED" -DurationSeconds 0 -ErrorCount 1 -Summary $msg)
            Report     = $null
        }
    }

    $commitArgs = @("-B", $commitScript, "--base", $BaseCommit, "--json", "--repo-root", $RepoRootPath)
    $commitExec = Invoke-ExternalCommand -FilePath "python" -ArgumentList $commitArgs -WorkingDirectory $RepoRootPath -TimeoutSeconds $TimeoutSeconds

    if ($commitExec.StartFailed) {
        $msg = "コマンド '$($commitExec.FilePath)' の起動に失敗しました: $($commitExec.StartError)"
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "commit_messages" -Status "FAILED" -DurationSeconds $commitExec.DurationSeconds -ErrorCount 1 -Summary $msg -Details @($commitExec.Command, $commitExec.StartError))
            Report     = $null
        }
    }

    if ($commitExec.TimedOut) {
        $msg = "コミットメッセージ規約検証がタイムアウトしました (${TimeoutSeconds}秒)。"
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "commit_messages" -Status "FAILED" -DurationSeconds $commitExec.DurationSeconds -ErrorCount 1 -Summary $msg)
            Report     = $null
        }
    }

    $commitJson = $null
    try {
        if (-not [string]::IsNullOrWhiteSpace($commitExec.StdOut)) {
            $commitJson = $commitExec.StdOut | ConvertFrom-Json
        }
    }
    catch {
        $commitJson = $null
    }

    if ($null -eq $commitJson) {
        $msg = "check_commit_messages.py の出力解析に失敗しました (ExitCode=$($commitExec.ExitCode))。"
        $detailLines = @(($commitExec.StdOut + "`n" + $commitExec.StdErr) -split "`r?`n" | Where-Object { $_.Trim() -ne "" } | Select-Object -Last 15)
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "commit_messages" -Status "FAILED" -DurationSeconds $commitExec.DurationSeconds -ErrorCount 1 -Summary $msg -Details $detailLines)
            Report     = $null
        }
    }

    $checkedCount = [int]$commitJson.checked_count
    $exemptCount = [int]$commitJson.exempt_count
    $failedCount = [int]$commitJson.failed_count
    $errorCount = [int]$commitJson.error_count
    $warningCount = [int]$commitJson.warning_count

    $detailLines = @()
    if (-not [string]::IsNullOrWhiteSpace([string]$commitJson.error_message)) {
        $detailLines += [string]$commitJson.error_message
    }
    foreach ($item in @($commitJson.results)) {
        $shortSha = if (-not [string]::IsNullOrWhiteSpace([string]$item.sha)) { ([string]$item.sha).Substring(0, [Math]::Min(7, ([string]$item.sha).Length)) + " " } else { "" }
        foreach ($err in @($item.errors)) {
            $detailLines += ("{0}{1} -> [ERROR:{2}] {3}" -f $shortSha, [string]$item.header, [string]$err.code, [string]$err.message)
        }
        foreach ($warn in @($item.warnings)) {
            $detailLines += ("{0}{1} -> [WARN:{2}] {3}" -f $shortSha, [string]$item.header, [string]$warn.code, [string]$warn.message)
        }
    }

    $reportSummary = [PSCustomObject][ordered]@{
        passed        = [bool]$commitJson.passed
        checked_count = $checkedCount
        exempt_count  = $exemptCount
        failed_count  = $failedCount
        error_count   = $errorCount
        warning_count = $warningCount
    }

    if ($commitExec.ExitCode -ne 0 -or -not [bool]$commitJson.passed) {
        $errTotal = [Math]::Max($errorCount, 1)
        $msg = "コミットメッセージ規約違反を検出しました (対象: ${checkedCount}件, 違反コミット: ${failedCount}件, エラー: ${errorCount}件, 警告: ${warningCount}件)。"
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "commit_messages" -Status "FAILED" -DurationSeconds $commitExec.DurationSeconds -WarningCount $warningCount -ErrorCount $errTotal -Summary $msg -Details @($detailLines | Select-Object -First 20))
            Report     = $reportSummary
        }
    }

    $msg = "コミットメッセージ規約検証合格 (対象: ${checkedCount}件, 免除: ${exemptCount}件, 警告: ${warningCount}件, 所要: $($commitExec.DurationSeconds)秒)。"
    return [PSCustomObject]@{
        Passed     = $true
        GateResult = (New-GateResult -Name "commit_messages" -Status "PASSED" -DurationSeconds $commitExec.DurationSeconds -WarningCount $warningCount -ErrorCount 0 -Summary $msg -Details @($detailLines | Select-Object -First 20))
        Report     = $reportSummary
    }
}

function Invoke-DddArchitectureGate {
    param(
        [Parameter(Mandatory = $true)][string]$RepoRootPath,
        [Parameter(Mandatory = $true)][string]$BaseCommit,
        [string[]]$ChangedFiles = @(),
        [switch]$Full,
        [switch]$SkipDddCheck,
        [switch]$StrictAllDdd,
        [int]$TimeoutSeconds = 60
    )

    if ($SkipDddCheck -and -not $Full) {
        $msg = "-SkipDddCheck 指定によりスキップしました (最終ゲート・PR 作成前はスキップ禁止)。"
        return [PSCustomObject]@{
            Passed     = $true
            GateResult = (New-GateResult -Name "ddd_architecture" -Status "SKIPPED" -DurationSeconds 0 -Summary $msg)
            Report     = $null
        }
    }

    $dddScript = Join-Path $RepoRootPath "tools\check_ddd_architecture.py"
    if (-not (Test-Path -LiteralPath $dddScript)) {
        $msg = "tools/check_ddd_architecture.py が見つからないため DDD・アーキテクチャ境界検証に失敗しました。"
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "ddd_architecture" -Status "FAILED" -DurationSeconds 0 -ErrorCount 1 -Summary $msg)
            Report     = $null
        }
    }

    $dddTriggerFiles = @($ChangedFiles | Where-Object {
        $_ -match '(?i)(^(AudioEffector\.Domain|AudioEffector\.Application|AudioEffector\.Infrastructure|AudioEffector/Presentation)/.*\.cs$|^tools/check_ddd_architecture\.py$|^tools/ddd_architecture_baseline\.json$)'
    })

    if (-not $Full -and $dddTriggerFiles.Count -eq 0) {
        $msg = "対象レイヤー (.cs) および DDD 検証ツールの変更がないためスキップしました (-Full 指定で強制実行可能)。"
        return [PSCustomObject]@{
            Passed     = $true
            GateResult = (New-GateResult -Name "ddd_architecture" -Status "SKIPPED" -DurationSeconds 0 -Summary $msg)
            Report     = $null
        }
    }

    $dddArgs = @("-B", $dddScript, "--base", $BaseCommit, "--json", "--repo-root", $RepoRootPath)
    if ($StrictAllDdd) {
        $dddArgs += "--strict-all"
    }

    $dddExec = Invoke-ExternalCommand -FilePath "python" -ArgumentList $dddArgs -WorkingDirectory $RepoRootPath -TimeoutSeconds $TimeoutSeconds
    if ($dddExec.StartFailed) {
        $msg = "コマンド '$($dddExec.FilePath)' の起動に失敗しました: $($dddExec.StartError)"
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "ddd_architecture" -Status "FAILED" -DurationSeconds $dddExec.DurationSeconds -ErrorCount 1 -Summary $msg -Details @($dddExec.Command, $dddExec.StartError))
            Report     = $null
        }
    }

    if ($dddExec.TimedOut) {
        $msg = "DDD・アーキテクチャ境界検証がタイムアウトしました (${TimeoutSeconds}秒)。"
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "ddd_architecture" -Status "FAILED" -DurationSeconds $dddExec.DurationSeconds -ErrorCount 1 -Summary $msg)
            Report     = $null
        }
    }

    $dddJson = $null
    try {
        if (-not [string]::IsNullOrWhiteSpace($dddExec.StdOut)) {
            $dddJson = $dddExec.StdOut | ConvertFrom-Json
        }
    }
    catch {
        $dddJson = $null
    }

    if ($null -eq $dddJson) {
        $msg = "check_ddd_architecture.py の出力解析に失敗しました (ExitCode=$($dddExec.ExitCode))。"
        $detailLines = @(($dddExec.StdOut + "`n" + $dddExec.StdErr) -split "`r?`n" | Where-Object { $_.Trim() -ne "" } | Select-Object -Last 15)
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "ddd_architecture" -Status "FAILED" -DurationSeconds $dddExec.DurationSeconds -ErrorCount 1 -Summary $msg -Details $detailLines)
            Report     = $null
        }
    }

    $getJsonProp = {
        param($Obj, [string]$PropName, $DefaultValue)
        if ($null -ne $Obj -and $null -ne $Obj.PSObject.Properties[$PropName]) {
            return $Obj.PSObject.Properties[$PropName].Value
        }
        return $DefaultValue
    }

    $blockingViolations = @(& $getJsonProp $dddJson "blocking_violations" @())
    $ratchetCandidates = @(& $getJsonProp $dddJson "ratchet_candidates" @())
    $warnings = @(& $getJsonProp $dddJson "warnings" @())
    $jsonPassed = [bool](& $getJsonProp $dddJson "passed" $false)
    $jsonBlockingCount = [int](& $getJsonProp $dddJson "blocking_count" $blockingViolations.Count)
    $jsonSummary = [string](& $getJsonProp $dddJson "summary" "")
    $jsonErrorMessage = [string](& $getJsonProp $dddJson "error_message" "")

    $reportSummary = [PSCustomObject][ordered]@{
        passed                  = $jsonPassed
        mode                    = [string](& $getJsonProp $dddJson "mode" "")
        baseline_used           = [bool](& $getJsonProp $dddJson "baseline_used" $false)
        baseline_total          = [int](& $getJsonProp $dddJson "baseline_total" 0)
        scanned_file_count      = [int](& $getJsonProp $dddJson "scanned_file_count" 0)
        total_violations        = [int](& $getJsonProp $dddJson "total_violations" 0)
        blocking_count          = $jsonBlockingCount
        ratchet_candidate_count = $ratchetCandidates.Count
        summary                 = $jsonSummary
    }

    if ($dddExec.ExitCode -ne 0 -or -not $jsonPassed) {
        $errCount = [Math]::Max($jsonBlockingCount, 1)
        $msg = if (-not [string]::IsNullOrWhiteSpace($jsonSummary)) { $jsonSummary } else { "DDD・アーキテクチャ境界検証に失敗しました (ExitCode=$($dddExec.ExitCode))。" }
        $detailLines = @()
        if (-not [string]::IsNullOrWhiteSpace($jsonErrorMessage)) {
            $detailLines += $jsonErrorMessage
        }
        foreach ($v in ($blockingViolations | Select-Object -First 20)) {
            $pats = (@(& $getJsonProp $v "patterns" @()) -join ", ")
            $detailLines += ("{0}:{1} [{2}] ({3}) [{4}] -> {5}" -f [string](& $getJsonProp $v "file" ""), [int](& $getJsonProp $v "line" 0), [string](& $getJsonProp $v "rule_id" ""), $pats, [string](& $getJsonProp $v "reason" ""), [string](& $getJsonProp $v "snippet" ""))
        }
        if ($blockingViolations.Count -gt 20) {
            $omittedCount = $blockingViolations.Count - 20
            $detailLines += "... 他 ${omittedCount} 件省略（詳細は python tools/check_ddd_architecture.py を直接実行して確認してください）"
        }
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "ddd_architecture" -Status "FAILED" -DurationSeconds $dddExec.DurationSeconds -WarningCount $warnings.Count -ErrorCount $errCount -Summary $msg -Details $detailLines)
            Report     = $reportSummary
        }
    }

    $msg = $jsonSummary
    $warnDetails = @($warnings | Select-Object -First 20)
    return [PSCustomObject]@{
        Passed     = $true
        GateResult = (New-GateResult -Name "ddd_architecture" -Status "PASSED" -DurationSeconds $dddExec.DurationSeconds -WarningCount $warnings.Count -ErrorCount 0 -Summary $msg -Details $warnDetails)
        Report     = $reportSummary
    }
}

function Invoke-UseCaseMappingGate {
    param(
        [Parameter(Mandatory = $true)][string]$RepoRootPath,
        [Parameter(Mandatory = $true)][string]$BaseCommit,
        [string[]]$ChangedFiles = @(),
        [switch]$Full,
        [switch]$SkipUseCaseMappingCheck,
        [switch]$StrictAllUseCaseMapping,
        [int]$TimeoutSeconds = 60
    )

    if ($SkipUseCaseMappingCheck -and -not $Full) {
        $msg = "-SkipUseCaseMappingCheck 指定によりスキップしました (最終ゲート・PR 作成前はスキップ禁止)。"
        return [PSCustomObject]@{
            Passed     = $true
            GateResult = (New-GateResult -Name "usecase_app_mapping" -Status "SKIPPED" -DurationSeconds 0 -Summary $msg)
            Report     = $null
        }
    }

    $ucScript = Join-Path $RepoRootPath "tools\check_usecase_app_mapping.py"
    if (-not (Test-Path -LiteralPath $ucScript)) {
        $msg = "tools/check_usecase_app_mapping.py が見つからないためユースケース⇔アプリケーション層対応検証に失敗しました。"
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "usecase_app_mapping" -Status "FAILED" -DurationSeconds 0 -ErrorCount 1 -Summary $msg)
            Report     = $null
        }
    }

    $ucTriggerFiles = @($ChangedFiles | Where-Object {
        $_ -match '(?i)(^AudioEffector\.Application/ApplicationServices/.*\.cs$|^設計/基本設計/ユースケース/.*\.md$|^tools/check_usecase_app_mapping\.py$|^tools/usecase_app_mapping_baseline\.json$)'
    })

    if (-not $Full -and $ucTriggerFiles.Count -eq 0) {
        $msg = "ApplicationServices・ユースケース仕様書および検証ツールの変更がないためスキップしました (-Full 指定で強制実行可能)。"
        return [PSCustomObject]@{
            Passed     = $true
            GateResult = (New-GateResult -Name "usecase_app_mapping" -Status "SKIPPED" -DurationSeconds 0 -Summary $msg)
            Report     = $null
        }
    }

    $ucArgs = @("-B", $ucScript, "--base", $BaseCommit, "--json", "--repo-root", $RepoRootPath)
    if ($StrictAllUseCaseMapping) {
        $ucArgs += "--strict-all"
    }

    $ucExec = Invoke-ExternalCommand -FilePath "python" -ArgumentList $ucArgs -WorkingDirectory $RepoRootPath -TimeoutSeconds $TimeoutSeconds
    if ($ucExec.StartFailed) {
        $msg = "コマンド '$($ucExec.FilePath)' の起動に失敗しました: $($ucExec.StartError)"
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "usecase_app_mapping" -Status "FAILED" -DurationSeconds $ucExec.DurationSeconds -ErrorCount 1 -Summary $msg -Details @($ucExec.Command, $ucExec.StartError))
            Report     = $null
        }
    }

    if ($ucExec.TimedOut) {
        $msg = "ユースケース⇔アプリケーション層対応検証がタイムアウトしました (${TimeoutSeconds}秒)。"
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "usecase_app_mapping" -Status "FAILED" -DurationSeconds $ucExec.DurationSeconds -ErrorCount 1 -Summary $msg)
            Report     = $null
        }
    }

    $ucJson = $null
    try {
        if (-not [string]::IsNullOrWhiteSpace($ucExec.StdOut)) {
            $ucJson = $ucExec.StdOut | ConvertFrom-Json
        }
    }
    catch {
        $ucJson = $null
    }

    if ($null -eq $ucJson) {
        $msg = "check_usecase_app_mapping.py の出力解析に失敗しました (ExitCode=$($ucExec.ExitCode))。"
        $detailLines = @(($ucExec.StdOut + "`n" + $ucExec.StdErr) -split "`r?`n" | Where-Object { $_.Trim() -ne "" } | Select-Object -Last 15)
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "usecase_app_mapping" -Status "FAILED" -DurationSeconds $ucExec.DurationSeconds -ErrorCount 1 -Summary $msg -Details $detailLines)
            Report     = $null
        }
    }

    $getJsonProp = {
        param($Obj, [string]$PropName, $DefaultValue)
        if ($null -ne $Obj -and $null -ne $Obj.PSObject.Properties[$PropName]) {
            return $Obj.PSObject.Properties[$PropName].Value
        }
        return $DefaultValue
    }

    $blockingIssues = @(& $getJsonProp $ucJson "blocking_issues" @())
    $ratchetCandidates = @(& $getJsonProp $ucJson "ratchet_candidates" @())
    $warnings = @(& $getJsonProp $ucJson "warnings" @())
    $jsonPassed = [bool](& $getJsonProp $ucJson "passed" $false)
    $jsonBlockingCount = [int](& $getJsonProp $ucJson "blocking_count" $blockingIssues.Count)
    $jsonSummary = [string](& $getJsonProp $ucJson "summary" "")
    $jsonErrorMessage = [string](& $getJsonProp $ucJson "error_message" "")

    $reportSummary = [PSCustomObject][ordered]@{
        passed                     = $jsonPassed
        mode                       = [string](& $getJsonProp $ucJson "mode" "")
        baseline_used              = [bool](& $getJsonProp $ucJson "baseline_used" $false)
        baseline_total             = [int](& $getJsonProp $ucJson "baseline_total" 0)
        scanned_service_files      = [int](& $getJsonProp $ucJson "scanned_service_files" 0)
        scanned_spec_files         = [int](& $getJsonProp $ucJson "scanned_spec_files" 0)
        total_public_methods       = [int](& $getJsonProp $ucJson "total_public_methods" 0)
        documented_public_methods  = [int](& $getJsonProp $ucJson "documented_public_methods" 0)
        stale_spec_reference_count = [int](& $getJsonProp $ucJson "stale_spec_reference_count" 0)
        undocumented_method_count  = [int](& $getJsonProp $ucJson "undocumented_method_count" 0)
        blocking_count             = $jsonBlockingCount
        ratchet_candidate_count    = $ratchetCandidates.Count
        summary                    = $jsonSummary
    }

    if ($ucExec.ExitCode -ne 0 -or -not $jsonPassed) {
        $errCount = [Math]::Max($jsonBlockingCount, 1)
        $msg = if (-not [string]::IsNullOrWhiteSpace($jsonSummary)) { $jsonSummary } else { "ユースケース⇔アプリケーション層対応検証に失敗しました (ExitCode=$($ucExec.ExitCode))。" }
        $detailLines = @()
        if (-not [string]::IsNullOrWhiteSpace($jsonErrorMessage)) {
            $detailLines += $jsonErrorMessage
        }
        foreach ($item in ($blockingIssues | Select-Object -First 20)) {
            $detailLines += ("{0}:{1} [{2}] {3}.{4} ({5}) -> {6}" -f [string](& $getJsonProp $item "file" ""), [int](& $getJsonProp $item "line" 0), [string](& $getJsonProp $item "rule_id" ""), [string](& $getJsonProp $item "service" ""), [string](& $getJsonProp $item "method" ""), [string](& $getJsonProp $item "blocking_reason" ""), [string](& $getJsonProp $item "reason" ""))
        }
        if ($blockingIssues.Count -gt 20) {
            $omittedCount = $blockingIssues.Count - 20
            $detailLines += "... 他 ${omittedCount} 件省略（詳細は python tools/check_usecase_app_mapping.py を直接実行して確認してください）"
        }
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "usecase_app_mapping" -Status "FAILED" -DurationSeconds $ucExec.DurationSeconds -WarningCount $warnings.Count -ErrorCount $errCount -Summary $msg -Details $detailLines)
            Report     = $reportSummary
        }
    }

    $msg = $jsonSummary
    $warnDetails = @($warnings | Select-Object -First 20)
    return [PSCustomObject]@{
        Passed     = $true
        GateResult = (New-GateResult -Name "usecase_app_mapping" -Status "PASSED" -DurationSeconds $ucExec.DurationSeconds -WarningCount $warnings.Count -ErrorCount 0 -Summary $msg -Details $warnDetails)
        Report     = $reportSummary
    }
}

function Invoke-CanonGuardGate {
    param(
        [Parameter(Mandatory = $true)][string]$RepoRootPath,
        [Parameter(Mandatory = $true)][string]$BaseCommit,
        [string[]]$ChangedFiles = @(),
        [switch]$Full,
        [int]$TimeoutSeconds = 60
    )

    $canonScript = Join-Path $RepoRootPath "tools\check_canon_guard.py"
    if (-not (Test-Path -LiteralPath $canonScript)) {
        $msg = "tools/check_canon_guard.py が見つからないため原典保護・整合検証に失敗しました。"
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "canon_guard" -Status "FAILED" -DurationSeconds 0 -ErrorCount 1 -Summary $msg)
            Report     = $null
        }
    }

    $canonTriggerFiles = @($ChangedFiles | Where-Object {
        $_ -match '(?i)(^設計/原典(/|$)|^tools/check_canon_guard\.py$)'
    })

    if (-not $Full -and $canonTriggerFiles.Count -eq 0) {
        $msg = "設計/原典/ および原典保護検証ツールの変更がないためスキップしました (-Full 指定で強制実行可能)。"
        return [PSCustomObject]@{
            Passed     = $true
            GateResult = (New-GateResult -Name "canon_guard" -Status "SKIPPED" -DurationSeconds 0 -Summary $msg)
            Report     = $null
        }
    }

    # verify_loop.ps1 からは --allow-canon-edit を一切渡さず、エージェントによる安易な無効化を禁止する
    $canonArgs = @("-B", $canonScript, "--base", $BaseCommit, "--json", "--repo-root", $RepoRootPath)
    if ($Full) {
        $canonArgs += "--validate"
    }

    $canonExec = Invoke-ExternalCommand -FilePath "python" -ArgumentList $canonArgs -WorkingDirectory $RepoRootPath -TimeoutSeconds $TimeoutSeconds
    if ($canonExec.StartFailed) {
        $msg = "コマンド '$($canonExec.FilePath)' の起動に失敗しました: $($canonExec.StartError)"
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "canon_guard" -Status "FAILED" -DurationSeconds $canonExec.DurationSeconds -ErrorCount 1 -Summary $msg -Details @($canonExec.Command, $canonExec.StartError))
            Report     = $null
        }
    }

    if ($canonExec.TimedOut) {
        $msg = "原典保護・整合検証がタイムアウトしました (${TimeoutSeconds}秒)。"
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "canon_guard" -Status "FAILED" -DurationSeconds $canonExec.DurationSeconds -ErrorCount 1 -Summary $msg)
            Report     = $null
        }
    }

    $canonJson = $null
    try {
        if (-not [string]::IsNullOrWhiteSpace($canonExec.StdOut)) {
            $canonJson = $canonExec.StdOut | ConvertFrom-Json
        }
    }
    catch {
        $canonJson = $null
    }

    if ($null -eq $canonJson) {
        $msg = "check_canon_guard.py の出力解析に失敗しました (ExitCode=$($canonExec.ExitCode))。"
        $detailLines = @(($canonExec.StdOut + "`n" + $canonExec.StdErr) -split "`r?`n" | Where-Object { $_.Trim() -ne "" } | Select-Object -Last 15)
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "canon_guard" -Status "FAILED" -DurationSeconds $canonExec.DurationSeconds -ErrorCount 1 -Summary $msg -Details $detailLines)
            Report     = $null
        }
    }

    $getJsonProp = {
        param($Obj, [string]$PropName, $DefaultValue)
        if ($null -ne $Obj -and $null -ne $Obj.PSObject.Properties[$PropName]) {
            return $Obj.PSObject.Properties[$PropName].Value
        }
        return $DefaultValue
    }

    $changedCanonFiles = @(& $getJsonProp $canonJson "changed_canon_files" @())
    $validationErrors = @(& $getJsonProp $canonJson "validation_errors" @())
    $warnings = @(& $getJsonProp $canonJson "warnings" @())
    $jsonPassed = [bool](& $getJsonProp $canonJson "passed" $false)
    $jsonBlockingCount = [int](& $getJsonProp $canonJson "blocking_count" 0)
    $jsonSummary = [string](& $getJsonProp $canonJson "summary" "")
    $jsonErrorMessage = [string](& $getJsonProp $canonJson "error_message" "")
    $unauthorizedCanonEdit = [bool](& $getJsonProp $canonJson "unauthorized_canon_edit" $false)
    $guidance = [string](& $getJsonProp $canonJson "guidance" "")

    $reportSummary = [PSCustomObject][ordered]@{
        passed                  = $jsonPassed
        mode                    = [string](& $getJsonProp $canonJson "mode" "")
        allow_canon_edit        = [bool](& $getJsonProp $canonJson "allow_canon_edit" $false)
        validate_executed       = [bool](& $getJsonProp $canonJson "validate_executed" $false)
        changed_canon_count     = [int](& $getJsonProp $canonJson "changed_canon_count" $changedCanonFiles.Count)
        changed_canon_files     = @($changedCanonFiles | ForEach-Object { [string](& $getJsonProp $_ "path" "") })
        unauthorized_canon_edit = $unauthorizedCanonEdit
        scanned_file_count      = [int](& $getJsonProp $canonJson "scanned_file_count" 0)
        total_requirement_ids   = [int](& $getJsonProp $canonJson "total_requirement_ids" 0)
        unique_requirement_ids  = [int](& $getJsonProp $canonJson "unique_requirement_ids" 0)
        validation_error_count  = [int](& $getJsonProp $canonJson "validation_error_count" $validationErrors.Count)
        blocking_count          = $jsonBlockingCount
        summary                 = $jsonSummary
    }

    if ($canonExec.ExitCode -ne 0 -or -not $jsonPassed) {
        $errCount = [Math]::Max($jsonBlockingCount, 1)
        $msg = if (-not [string]::IsNullOrWhiteSpace($jsonSummary)) { $jsonSummary } else { "原典保護・整合検証に失敗しました (ExitCode=$($canonExec.ExitCode))。" }
        $detailLines = @()
        if (-not [string]::IsNullOrWhiteSpace($jsonErrorMessage)) {
            $detailLines += $jsonErrorMessage
        }
        if ($unauthorizedCanonEdit) {
            foreach ($cf in ($changedCanonFiles | Select-Object -First 20)) {
                $detailLines += ("[UNAUTHORIZED_CANON_EDIT] [{0}] {1}" -f [string](& $getJsonProp $cf "status" "M"), [string](& $getJsonProp $cf "path" ""))
            }
            if ($changedCanonFiles.Count -gt 20) {
                $omittedCanon = $changedCanonFiles.Count - 20
                $detailLines += "... 他 ${omittedCanon} 件の原典変更を省略"
            }
            if (-not [string]::IsNullOrWhiteSpace($guidance)) {
                $detailLines += "[GUIDE] $guidance"
            }
        }
        foreach ($ve in ($validationErrors | Select-Object -First 20)) {
            $vFile = [string](& $getJsonProp $ve "file" "")
            $vLine = [int](& $getJsonProp $ve "line" 0)
            $vLoc = if ($vLine -gt 0) { "${vFile}:${vLine}" } else { $vFile }
            $detailLines += ("[{0}] {1} -> {2}" -f [string](& $getJsonProp $ve "rule_id" ""), $vLoc, [string](& $getJsonProp $ve "message" ""))
        }
        if ($validationErrors.Count -gt 20) {
            $omittedVal = $validationErrors.Count - 20
            $detailLines += "... 他 ${omittedVal} 件省略（詳細は python tools/check_canon_guard.py --validate を直接実行して確認してください）"
        }
        return [PSCustomObject]@{
            Passed     = $false
            GateResult = (New-GateResult -Name "canon_guard" -Status "FAILED" -DurationSeconds $canonExec.DurationSeconds -WarningCount $warnings.Count -ErrorCount $errCount -Summary $msg -Details $detailLines)
            Report     = $reportSummary
        }
    }

    $msg = $jsonSummary
    $warnDetails = @($warnings | Select-Object -First 20)
    return [PSCustomObject]@{
        Passed     = $true
        GateResult = (New-GateResult -Name "canon_guard" -Status "PASSED" -DurationSeconds $canonExec.DurationSeconds -WarningCount $warnings.Count -ErrorCount 0 -Summary $msg -Details $warnDetails)
        Report     = $reportSummary
    }
}

function Invoke-TestTraitsCheck {
    param(
        [Parameter(Mandatory = $true)][string]$RepoRootPath,
        [int]$TimeoutSeconds = 60
    )

    $traitScript = Join-Path $RepoRootPath "tools\check_test_traits.py"
    if (-not (Test-Path -LiteralPath $traitScript)) {
        $msg = "tools/check_test_traits.py が見つからないためテスト Trait カテゴリ検証に失敗しました。"
        return [PSCustomObject]@{
            Passed          = $false
            DurationSeconds = 0.0
            ErrorCount      = 1
            Summary         = $msg
            Details         = @($msg)
            Report          = $null
        }
    }

    $traitArgs = @("-B", $traitScript, "--all", "--json", "--repo-root", $RepoRootPath)
    $traitExec = Invoke-ExternalCommand -FilePath "python" -ArgumentList $traitArgs -WorkingDirectory $RepoRootPath -TimeoutSeconds $TimeoutSeconds

    if ($traitExec.StartFailed) {
        $msg = "コマンド '$($traitExec.FilePath)' の起動に失敗しました: $($traitExec.StartError)"
        return [PSCustomObject]@{
            Passed          = $false
            DurationSeconds = $traitExec.DurationSeconds
            ErrorCount      = 1
            Summary         = $msg
            Details         = @($traitExec.Command, $traitExec.StartError)
            Report          = $null
        }
    }

    if ($traitExec.TimedOut) {
        $msg = "テスト Trait カテゴリ検証がタイムアウトしました (${TimeoutSeconds}秒)。"
        return [PSCustomObject]@{
            Passed          = $false
            DurationSeconds = $traitExec.DurationSeconds
            ErrorCount      = 1
            Summary         = $msg
            Details         = @($msg)
            Report          = $null
        }
    }

    $traitJson = $null
    try {
        if (-not [string]::IsNullOrWhiteSpace($traitExec.StdOut)) {
            $traitJson = $traitExec.StdOut | ConvertFrom-Json
        }
    }
    catch {
        $traitJson = $null
    }

    if ($null -eq $traitJson) {
        $msg = "check_test_traits.py の出力解析に失敗しました (ExitCode=$($traitExec.ExitCode))。"
        $detailLines = @(($traitExec.StdOut + "`n" + $traitExec.StdErr) -split "`r?`n" | Where-Object { $_.Trim() -ne "" } | Select-Object -Last 15)
        return [PSCustomObject]@{
            Passed          = $false
            DurationSeconds = $traitExec.DurationSeconds
            ErrorCount      = 1
            Summary         = $msg
            Details         = $detailLines
            Report          = $null
        }
    }

    $getJsonProp = {
        param($Obj, [string]$PropName, $DefaultValue)
        if ($null -ne $Obj -and $null -ne $Obj.PSObject.Properties[$PropName]) {
            return $Obj.PSObject.Properties[$PropName].Value
        }
        return $DefaultValue
    }

    $jsonPassed = [bool](& $getJsonProp $traitJson "passed" $false)
    $summaryObj = & $getJsonProp $traitJson "summary" $null
    $violations = @(& $getJsonProp $traitJson "violations" @())
    $jsonError = [string](& $getJsonProp $traitJson "error" "")

    $scannedFiles = [int](& $getJsonProp $summaryObj "scanned_files" 0)
    $testClasses = [int](& $getJsonProp $summaryObj "test_classes" 0)
    $unitClasses = [int](& $getJsonProp $summaryObj "unit_classes" 0)
    $integrationClasses = [int](& $getJsonProp $summaryObj "integration_classes" 0)
    $methodLevelClasses = [int](& $getJsonProp $summaryObj "method_level_classes" 0)
    $testMethods = [int](& $getJsonProp $summaryObj "test_methods" 0)
    $violationCount = [int](& $getJsonProp $summaryObj "violation_count" $violations.Count)

    $reportSummary = [PSCustomObject][ordered]@{
        passed               = $jsonPassed
        mode                 = [string](& $getJsonProp $traitJson "mode" "all")
        scanned_files        = $scannedFiles
        test_classes         = $testClasses
        unit_classes         = $unitClasses
        integration_classes  = $integrationClasses
        method_level_classes = $methodLevelClasses
        test_methods         = $testMethods
        violation_count      = $violationCount
    }

    if ($traitExec.ExitCode -ne 0 -or -not $jsonPassed -or $violationCount -gt 0) {
        $errCount = [Math]::Max($violationCount, 1)
        $detailLines = @()
        if (-not [string]::IsNullOrWhiteSpace($jsonError)) {
            $detailLines += $jsonError
        }
        foreach ($v in ($violations | Select-Object -First 20)) {
            $vFile = [string](& $getJsonProp $v "file" "")
            $vLine = [int](& $getJsonProp $v "line" 0)
            $vCode = [string](& $getJsonProp $v "code" "")
            $vClass = [string](& $getJsonProp $v "class_name" "")
            $vMethod = [string](& $getJsonProp $v "method_name" "")
            $vMsg = [string](& $getJsonProp $v "message" "")
            $targetSymbol = if (-not [string]::IsNullOrWhiteSpace($vMethod)) { "${vClass}.${vMethod}" } else { $vClass }
            $detailLines += ("{0}:{1} [{2}] {3} -> {4}" -f $vFile, $vLine, $vCode, $targetSymbol, $vMsg)
        }
        if ($violations.Count -gt 20) {
            $omitted = $violations.Count - 20
            $detailLines += "... 他 ${omitted} 件省略（詳細は python tools/check_test_traits.py --all を直接実行して確認してください）"
        }
        $msg = "テスト Trait カテゴリ検証違反を検出しました (対象クラス: ${testClasses}件, 違反: ${violationCount}件, 所要: $($traitExec.DurationSeconds)秒)。"
        return [PSCustomObject]@{
            Passed          = $false
            DurationSeconds = $traitExec.DurationSeconds
            ErrorCount      = $errCount
            Summary         = $msg
            Details         = $detailLines
            Report          = $reportSummary
        }
    }

    $msg = "テスト Trait カテゴリ検証合格 (対象クラス: ${testClasses}件 [Unit:${unitClasses}/Integration:${integrationClasses}/Method:${methodLevelClasses}], 違反: 0件, 所要: $($traitExec.DurationSeconds)秒)"
    return [PSCustomObject]@{
        Passed          = $true
        DurationSeconds = $traitExec.DurationSeconds
        ErrorCount      = 0
        Summary         = $msg
        Details         = @()
        Report          = $reportSummary
    }
}

function Invoke-SpecSyncGate {
    param(
        [Parameter(Mandatory = $true)][string]$RepoRootPath,
        [Parameter(Mandatory = $true)][string]$BaseCommit,
        [switch]$Full,
        [switch]$SkipSpecSync,
        [int]$TimeoutSeconds = 60
    )

    if ($SkipSpecSync -and -not $Full) {
        $msg = "-SkipSpecSync 指定によりスキップしました (最終ゲート・PR 作成前はスキップ禁止)。"
        return [PSCustomObject]@{
            Passed           = $true
            GateResult       = (New-GateResult -Name "spec_sync" -Status "SKIPPED" -DurationSeconds 0 -Summary $msg)
            ValidateExecuted = $false
            Report           = $null
        }
    }

    $specScript = Join-Path $RepoRootPath "tools\check_spec_sync.py"
    if (-not (Test-Path -LiteralPath $specScript)) {
        $msg = "tools/check_spec_sync.py が見つからないため仕様書同期検証に失敗しました。"
        return [PSCustomObject]@{
            Passed           = $false
            GateResult       = (New-GateResult -Name "spec_sync" -Status "FAILED" -DurationSeconds 0 -ErrorCount 1 -Summary $msg)
            ValidateExecuted = $false
            Report           = $null
        }
    }

    $specArgs = @("-B", $specScript, "--base", $BaseCommit, "--strict", "--json", "--repo-root", $RepoRootPath)
    $specExec = Invoke-ExternalCommand -FilePath "python" -ArgumentList $specArgs -WorkingDirectory $RepoRootPath -TimeoutSeconds $TimeoutSeconds

    if ($specExec.StartFailed) {
        $msg = "コマンド '$($specExec.FilePath)' の起動に失敗しました: $($specExec.StartError)"
        return [PSCustomObject]@{
            Passed           = $false
            GateResult       = (New-GateResult -Name "spec_sync" -Status "FAILED" -DurationSeconds $specExec.DurationSeconds -ErrorCount 1 -Summary $msg -Details @($specExec.Command, $specExec.StartError))
            ValidateExecuted = $false
            Report           = $null
        }
    }

    if ($specExec.TimedOut) {
        $msg = "仕様書同期チェックがタイムアウトしました。"
        return [PSCustomObject]@{
            Passed           = $false
            GateResult       = (New-GateResult -Name "spec_sync" -Status "FAILED" -DurationSeconds $specExec.DurationSeconds -ErrorCount 1 -Summary $msg)
            ValidateExecuted = $false
            Report           = $null
        }
    }

    $specJson = $null
    try {
        if (-not [string]::IsNullOrWhiteSpace($specExec.StdOut)) {
            $specJson = $specExec.StdOut | ConvertFrom-Json
        }
    }
    catch {
        $specJson = $null
    }

    if ($null -eq $specJson) {
        $msg = "check_spec_sync.py の出力解析に失敗しました (ExitCode=$($specExec.ExitCode))。"
        $detailLines = @(($specExec.StdOut + "`n" + $specExec.StdErr) -split "`r?`n" | Where-Object { $_.Trim() -ne "" } | Select-Object -Last 15)
        return [PSCustomObject]@{
            Passed           = $false
            GateResult       = (New-GateResult -Name "spec_sync" -Status "FAILED" -DurationSeconds $specExec.DurationSeconds -ErrorCount 1 -Summary $msg -Details $detailLines)
            ValidateExecuted = $false
            Report           = $null
        }
    }

    $getJsonProp = {
        param($Obj, [string]$PropName, $DefaultValue)
        if ($null -ne $Obj -and $null -ne $Obj.PSObject.Properties[$PropName]) {
            return $Obj.PSObject.Properties[$PropName].Value
        }
        return $DefaultValue
    }

    $primaryMissing = @(& $getJsonProp $specJson "primary_missing" @())
    $relatedMissing = @(& $getJsonProp $specJson "related_missing" @())
    $specChangedFiles = @(& $getJsonProp $specJson "changed_files" @())
    $hasDocChanges = (@($specChangedFiles | Where-Object { $_ -match '^(設計|\.agents)/' -or $_ -match '(?i)^(README|AGENTS)\.md$' }).Count -gt 0)
    $shouldValidateDocs = ([bool]$Full) -or $hasDocChanges

    $valDurationSec = 0.0
    $valFailed = $false
    $valFailureMsg = ""
    $missingSpecs = @()
    $brokenLinks = @()
    $tocMissingHrefs = @()
    $tocDuplicateHrefs = @()
    $tocErrorCount = 0
    $outsideSpecLinks = @()
    $outsideSpecLinkCount = 0

    if ($shouldValidateDocs) {
        $valArgs = @("-B", $specScript, "--validate", "--json", "--repo-root", $RepoRootPath)
        $valExec = Invoke-ExternalCommand -FilePath "python" -ArgumentList $valArgs -WorkingDirectory $RepoRootPath -TimeoutSeconds $TimeoutSeconds
        $valDurationSec = $valExec.DurationSeconds

        if ($valExec.StartFailed) {
            $valFailed = $true
            $valFailureMsg = "コマンド '$($valExec.FilePath)' の起動に失敗しました: $($valExec.StartError)"
        }
        elseif ($valExec.TimedOut) {
            $valFailed = $true
            $valFailureMsg = "仕様書・Markdown リンク切れ検証 (--validate) がタイムアウトしました。"
        }
        else {
            $valJson = $null
            try {
                if (-not [string]::IsNullOrWhiteSpace($valExec.StdOut)) {
                    $valJson = $valExec.StdOut | ConvertFrom-Json
                }
            }
            catch {
                $valJson = $null
            }

            if ($null -eq $valJson) {
                $valFailed = $true
                $valFailureMsg = "check_spec_sync.py --validate の出力解析に失敗しました (ExitCode=$($valExec.ExitCode))。"
            }
            else {
                $missingSpecs = @(& $getJsonProp $valJson "missing_specs" @())
                $brokenLinks = @(& $getJsonProp $valJson "broken_links" @())
                $tocMissingHrefs = @(& $getJsonProp $valJson "toc_missing_hrefs" @())
                $tocDuplicateHrefs = @(& $getJsonProp $valJson "toc_duplicate_hrefs" @())
                $tocErrorCount = [int](& $getJsonProp $valJson "toc_error_count" ($tocMissingHrefs.Count + $tocDuplicateHrefs.Count))
                $outsideSpecLinks = @(& $getJsonProp $valJson "outside_spec_links" @())
                $outsideSpecLinkCount = [int](& $getJsonProp $valJson "outside_spec_link_count" $outsideSpecLinks.Count)
                $valValid = [bool](& $getJsonProp $valJson "valid" $false)
                if ($valExec.ExitCode -ne 0 -or (-not $valValid) -or $missingSpecs.Count -gt 0 -or $tocErrorCount -gt 0 -or $brokenLinks.Count -gt 0 -or $outsideSpecLinkCount -gt 0) {
                    $valFailed = $true
                    $valFailureMsg = "仕様書パス不整合: $($missingSpecs.Count)件, toc.yml エラー (toc_error_count): ${tocErrorCount}件, Markdown リンク切れ: $($brokenLinks.Count)件, 設計外リンク (outside_spec_link_count): ${outsideSpecLinkCount}件"
                }
            }
        }
    }

    $gateDuration = [Math]::Round($specExec.DurationSeconds + $valDurationSec, 2)
    $syncFailed = ($specExec.ExitCode -ne 0 -or $primaryMissing.Count -gt 0)

    $reportSummary = [PSCustomObject][ordered]@{
        validate_executed       = $shouldValidateDocs
        primary_missing_count   = $primaryMissing.Count
        related_missing_count   = $relatedMissing.Count
        missing_specs_count     = $missingSpecs.Count
        toc_error_count         = $tocErrorCount
        broken_link_count       = $brokenLinks.Count
        outside_spec_link_count = $outsideSpecLinkCount
    }

    if ($syncFailed -or $valFailed) {
        $summaryParts = @()
        $detailLines = @()

        if ($syncFailed) {
            $summaryParts += "未更新の主要仕様書 (Primary): $($primaryMissing.Count)件"
            foreach ($item in $primaryMissing) {
                $triggers = ($item.triggered_by -join ", ")
                $detailLines += "Primary 未更新: $($item.spec) (トリガー: $triggers)"
            }
        }

        if ($valFailed) {
            if ($missingSpecs.Count -gt 0 -or $tocErrorCount -gt 0 -or $brokenLinks.Count -gt 0 -or $outsideSpecLinkCount -gt 0) {
                if ($missingSpecs.Count -gt 0) {
                    $summaryParts += "spec_map パス不整合: $($missingSpecs.Count)件"
                    foreach ($ms in $missingSpecs) {
                        $detailLines += "spec_map 存在しない仕様書: $ms"
                    }
                }
                if ($tocErrorCount -gt 0) {
                    $summaryParts += "toc.yml エラー (toc_error_count): ${tocErrorCount}件"
                    foreach ($tm in ($tocMissingHrefs | Select-Object -First 20)) {
                        $detailLines += "toc.yml 不正/不存在 href: 設計/toc.yml:$($tm.line) -> $($tm.href) ($($tm.reason))"
                    }
                    foreach ($td in ($tocDuplicateHrefs | Select-Object -First 20)) {
                        $detailLines += "toc.yml 重複 href: 設計/toc.yml:$($td.line) -> $($td.href) (初出: $($td.first_line)行目)"
                    }
                }
                if ($brokenLinks.Count -gt 0) {
                    $summaryParts += "Markdown 相対リンク切れ: $($brokenLinks.Count)件"
                    foreach ($bl in ($brokenLinks | Select-Object -First 20)) {
                        $detailLines += "リンク切れ: $($bl.source_file):$($bl.line) -> $($bl.target)"
                    }
                }
                if ($outsideSpecLinkCount -gt 0) {
                    $summaryParts += "設計/外相対リンク (outside_spec_link_count): ${outsideSpecLinkCount}件"
                    foreach ($ol in ($outsideSpecLinks | Select-Object -First 20)) {
                        $detailLines += "設計/外リンク: $($ol.source_file):$($ol.line) -> $($ol.target) (解決先: $($ol.resolved_path))"
                    }
                }
            }
            else {
                $summaryParts += $valFailureMsg
                $detailLines += $valFailureMsg
            }
        }

        $msg = ($summaryParts -join " / ") + "。"
        $totalErrCount = [Math]::Max($primaryMissing.Count + $missingSpecs.Count + $tocErrorCount + $brokenLinks.Count + $outsideSpecLinkCount, 1)
        return [PSCustomObject]@{
            Passed           = $false
            GateResult       = (New-GateResult -Name "spec_sync" -Status "FAILED" -DurationSeconds $gateDuration -ErrorCount $totalErrCount -WarningCount $relatedMissing.Count -Summary $msg -Details $detailLines)
            ValidateExecuted = $shouldValidateDocs
            Report           = $reportSummary
        }
    }

    $codeCount = @(& $getJsonProp $specJson "code_files" @()).Count
    $updatedCount = @(& $getJsonProp $specJson "updated_specs" @()).Count
    $linkNote = if ($shouldValidateDocs) { "リンク切れ: 0件, toc.yml エラー: 0件, 設計外リンク: 0件" } else { "リンク検証: スキップ (設計/.agents/README.md/AGENTS.md 変更なし)" }
    $msg = "仕様書同期 OK (変更コード: ${codeCount}件, 更新済み仕様書: ${updatedCount}件, 未更新 Primary: 0件, 参考 Related 未更新: $($relatedMissing.Count)件, ${linkNote})。"
    return [PSCustomObject]@{
        Passed           = $true
        GateResult       = (New-GateResult -Name "spec_sync" -Status "PASSED" -DurationSeconds $gateDuration -WarningCount 0 -ErrorCount 0 -Summary $msg)
        ValidateExecuted = $shouldValidateDocs
        Report           = $reportSummary
    }
}

$gateResults = New-Object System.Collections.Generic.List[object]
$overallPassed = $true
$cleanupSucceeded = $true
$cleanupResidualPaths = @()
$cleanupDiagnostics = @()
$cleanupOtherRunDirs = @()
$cleanupNonRunEntries = @()
$resolvedBaseRef = ""
$resolvedBaseCommit = ""
$buildLockWaitSeconds = 0.0
$testTraitsReport = $null
$licenseSyncReport = $null
$commitMessageReport = $null
$dddArchitectureReport = $null
$useCaseMappingReport = $null
$canonGuardReport = $null
$branchName = Get-CurrentBranchName -WorkingDirectory $repoRoot
$isWorktree = Test-IsGitWorktree -RepoPath $repoRoot
$buildLockMutexName = "Local\AudioEffector_VerifyLoop_BuildLock"

Write-Host "========================================================================" -ForegroundColor Cyan
Write-Host "  Audio Effector - 統合検証ハーネス (verify_loop.ps1)" -ForegroundColor Cyan
Write-Host "========================================================================" -ForegroundColor Cyan
Write-Host ("  リポジトリ : {0}{1}" -f $repoRoot, $(if ($isWorktree) { " (worktree)" } else { "" }))
if (-not [string]::IsNullOrWhiteSpace($branchName)) {
    Write-Host ("  ブランチ   : {0}" -f $branchName)
}
Write-Host ("  比較ベース : {0}" -f $BaseBranch)
Write-Host ("  モード     : {0}" -f $(if ($Full) { "Full (最終ゲート)" } elseif ($SkipSpecSync) { "Fast Iteration (SkipSpecSync)" } else { "Standard" }))
if (-not [string]::IsNullOrWhiteSpace($TestFilter)) {
    Write-Host ("  テスト絞り : {0}" -f $TestFilter)
}

try {
    # ==========================================================================
    # Preflight: 引数整合性・比較元コミットの事前解決
    # ==========================================================================
    $preflightOk = $true
    $preflightErrors = New-Object System.Collections.Generic.List[string]

    if ($Full -and -not [string]::IsNullOrWhiteSpace($TestFilter)) {
        $preflightOk = $false
        $preflightErrors.Add("-Full（最終ゲート）と -TestFilter の併用は禁止されています。最終ゲートでは全テストを実行してください。")
    }

    if ($BuildTimeoutSeconds -le 0) {
        $preflightOk = $false
        $preflightErrors.Add("-BuildTimeoutSeconds には 1 以上の整数を指定してください (指定値: $BuildTimeoutSeconds)。")
    }

    if ($TestTimeoutSeconds -le 0) {
        $preflightOk = $false
        $preflightErrors.Add("-TestTimeoutSeconds には 1 以上の整数を指定してください (指定値: $TestTimeoutSeconds)。")
    }

    if ($BuildLockTimeoutSeconds -le 0) {
        $preflightOk = $false
        $preflightErrors.Add("-BuildLockTimeoutSeconds には 1 以上の整数を指定してください (指定値: $BuildLockTimeoutSeconds)。")
    }

    if ($PythonTestTimeoutSeconds -le 0) {
        $preflightOk = $false
        $preflightErrors.Add("-PythonTestTimeoutSeconds には 1 以上の整数を指定してください (指定値: $PythonTestTimeoutSeconds)。")
    }

    $baseRes = Resolve-BaseMergeCommit -BaseRef $BaseBranch -PreferOriginBase:$PreferOriginBase -FetchBase:$FetchBase -WorkingDirectory $repoRoot
    if (-not $baseRes.Success) {
        $preflightOk = $false
        $preflightErrors.Add($baseRes.Error)
    }
    else {
        $resolvedBaseRef = $baseRes.ResolvedRef
        $resolvedBaseCommit = $baseRes.MergeBase
        Write-Host ("  比較元Ref  : {0}" -f $resolvedBaseRef)
        Write-Host ("  解決済Base : {0}" -f $resolvedBaseCommit)
    }

    if (-not $preflightOk) {
        $overallPassed = $false
        Write-GateHeader -Title "Preflight: 事前検証エラー"
        foreach ($err in $preflightErrors) {
            Write-Host "  [FAIL] $err" -ForegroundColor Red
        }
        $gateResults.Add((New-GateResult -Name "preflight" -Status "FAILED" -DurationSeconds 0 -ErrorCount $preflightErrors.Count -Summary ($preflightErrors -join " / ") -Details @($preflightErrors.ToArray())))
    }

    if ($preflightOk) {
    # ==========================================================================
    # Gate 1: 隔離ビルド検証 (build_rules.md 準拠・名前付き Mutex 直列化)
    # ==========================================================================
    Write-GateHeader -Title "Gate 1/10: 隔離ビルド検証 (dotnet build)"

    $lockRes = Invoke-WithBuildLock -MutexName $buildLockMutexName -TimeoutSeconds $BuildLockTimeoutSeconds -Bypass:$NoBuildLock -Action {
        param($LockInfo)

        if ($null -ne $LockInfo) {
            if ($LockInfo.WasAbandoned) {
                Write-Host "  [WARN] 前プロセスの異常終了により放棄されたビルドロック (AbandonedMutex) を検出し、所有権を引き継ぎました。" -ForegroundColor Yellow
            }
            elseif ($LockInfo.WaitSeconds -ge 0.1) {
                Write-Host ("  [INFO] 他の並列ビルド完了を待機し、ビルドロックを取得しました (待機: {0}秒)。" -f $LockInfo.WaitSeconds) -ForegroundColor DarkGray
            }
        }

        # 他ワークツリーとの MSBuild 共有ノード競合 (MSB4166) を防ぐため -nr:false を指定
        $buildArgs = @("build", $solutionPath) + $artifactsOutputArgs + @("-nr:false", "--nologo")
        $exec = Invoke-ExternalCommand -FilePath "dotnet" -ArgumentList $buildArgs -WorkingDirectory $repoRoot -TimeoutSeconds $BuildTimeoutSeconds

        $combined = ($exec.StdOut + "`n" + $exec.StdErr)
        # ソリューション構成変更直後などに WPF の .g.resources 生成で並列ノード間ファイルロック競合 (RG1000) が発生した場合、
        # 単一ノード (-m:1) で 1 回のみ安全リトライする（警告 0・エラー 0 の判定基準は一切緩和しない）
        if ($exec.ExitCode -ne 0 -and -not $exec.StartFailed -and -not $exec.TimedOut -and $combined -match 'error\s+RG1000:.*used by another process') {
            Write-Host "  [WARN] 並列ビルドで WPF リソースロック (RG1000) を検出しました。単一ノード (-m:1) でリトライします..." -ForegroundColor Yellow
            $retryArgs = @("build", $solutionPath) + $artifactsOutputArgs + @("-nr:false", "-m:1", "--nologo")
            $exec = Invoke-ExternalCommand -FilePath "dotnet" -ArgumentList $retryArgs -WorkingDirectory $repoRoot -TimeoutSeconds $BuildTimeoutSeconds
            $combined = ($exec.StdOut + "`n" + $exec.StdErr)
        }

        return [PSCustomObject]@{
            Exec     = $exec
            Combined = $combined
        }
    }

    $buildLockWaitSeconds = $lockRes.WaitSeconds

    if (-not $lockRes.Acquired) {
        $overallPassed = $false
        $msg = $lockRes.Error
        Write-Host "  [FAIL] $msg" -ForegroundColor Red
        $gateResults.Add((New-GateResult -Name "build" -Status "FAILED" -DurationSeconds $buildLockWaitSeconds -ErrorCount 1 -Summary $msg))
    }
    else {
    $buildExec = $lockRes.Result.Exec
    $buildCombined = $lockRes.Result.Combined
    $buildLines = $buildCombined -split "`r?`n"

    $warningLines = @($buildLines | Where-Object { $_ -match ':\s*warning\s+[A-Za-z]+\d+:' } | Select-Object -Unique)
    $errorLines = @($buildLines | Where-Object { $_ -match ':\s*error\s+[A-Za-z]+\d+:' } | Select-Object -Unique)

    $warningCount = $warningLines.Count
    $errorCount = $errorLines.Count

    # MSBuild サマリ行からも警告・エラー数を補完チェック
    if ($warningCount -eq 0 -and $buildCombined -match '(\d+)\s*(個の警告|Warning\(s\))') {
        $warningCount = [int]$Matches[1]
    }
    if ($errorCount -eq 0 -and $buildCombined -match '(\d+)\s*(エラー|Error\(s\))') {
        $errorCount = [int]$Matches[1]
    }

    # 現状ソリューションは既存警告 0 のため、警告 > 0 はデフォルトで失敗扱い (-StrictWarnings 指定時も同様)
    $enforceZeroWarnings = $true
    if ($StrictWarnings) {
        $enforceZeroWarnings = $true
    }

    if ($buildExec.StartFailed) {
        $overallPassed = $false
        $msg = "コマンド '$($buildExec.FilePath)' の起動に失敗しました: $($buildExec.StartError)"
        Write-Host "  [FAIL] $msg" -ForegroundColor Red
        $gateResults.Add((New-GateResult -Name "build" -Status "FAILED" -DurationSeconds $buildExec.DurationSeconds -ErrorCount 1 -Summary $msg -Details @($buildExec.Command, $buildExec.StartError)))
    }
    elseif ($buildExec.TimedOut) {
        $overallPassed = $false
        $msg = "ビルドがタイムアウトしました (${BuildTimeoutSeconds}秒超過)。プロセスツリーを強制終了しました。"
        Write-Host "  [FAIL] $msg" -ForegroundColor Red
        $tailLines = @($buildLines | Where-Object { $_.Trim() -ne "" } | Select-Object -Last 15)
        foreach ($d in $tailLines) { Write-Host "    $d" -ForegroundColor Red }
        $gateResults.Add((New-GateResult -Name "build" -Status "FAILED" -DurationSeconds $buildExec.DurationSeconds -WarningCount $warningCount -ErrorCount 1 -Summary $msg -Details $tailLines))
    }
    elseif ($buildExec.ExitCode -ne 0 -or $errorCount -gt 0) {
        $overallPassed = $false
        $msg = "ビルドに失敗しました (ExitCode=$($buildExec.ExitCode), Errors=$errorCount, Warnings=$warningCount)。"
        Write-Host "  [FAIL] $msg" -ForegroundColor Red
        $detailLines = @($errorLines | Select-Object -First 20)
        if ($detailLines.Count -eq 0) {
            $detailLines = @($buildLines | Where-Object { $_.Trim() -ne "" } | Select-Object -Last 20)
        }
        foreach ($d in $detailLines) { Write-Host "    $d" -ForegroundColor Red }
        $gateResults.Add((New-GateResult -Name "build" -Status "FAILED" -DurationSeconds $buildExec.DurationSeconds -WarningCount $warningCount -ErrorCount ([Math]::Max($errorCount, 1)) -Summary $msg -Details $detailLines))
    }
    elseif ($enforceZeroWarnings -and $warningCount -gt 0) {
        $overallPassed = $false
        $msg = "ビルド警告が $warningCount 件検出されました (警告 0 必須基準に違反)。"
        Write-Host "  [FAIL] $msg" -ForegroundColor Red
        $detailLines = @($warningLines | Select-Object -First 20)
        foreach ($d in $detailLines) { Write-Host "    $d" -ForegroundColor Yellow }
        $gateResults.Add((New-GateResult -Name "build" -Status "FAILED" -DurationSeconds $buildExec.DurationSeconds -WarningCount $warningCount -ErrorCount 0 -Summary $msg -Details $detailLines))
    }
    else {
        $msg = "隔離ビルド成功 (エラー: 0, 警告: $warningCount, 所要: $($buildExec.DurationSeconds)秒, ロック待機: ${buildLockWaitSeconds}秒)。"
        Write-Host "  [PASS] $msg" -ForegroundColor Green
        $gateResults.Add((New-GateResult -Name "build" -Status "PASSED" -DurationSeconds $buildExec.DurationSeconds -WarningCount $warningCount -ErrorCount 0 -Summary $msg))
    }
    }

    # ==========================================================================
    # Gate 2: 単体テスト検証 (ソリューション単位 dotnet test)
    # ==========================================================================
    Write-GateHeader -Title "Gate 2/10: 単体テスト検証 (dotnet test)"

    $buildPassed = ($gateResults[0].status -eq "PASSED")
    if (-not $buildPassed) {
        $msg = "ビルド失敗のため単体テストをスキップしました。"
        Write-Host "  [SKIP] $msg" -ForegroundColor Yellow
        $gateResults.Add((New-GateResult -Name "test" -Status "SKIPPED" -DurationSeconds 0 -Summary $msg))
    }
    else {
        $testResultsDir = Join-Path $agentBuildDir "TestResults"
        New-Item -ItemType Directory -Path $testResultsDir -Force | Out-Null

        $testArgs = @("test", $solutionPath) + $artifactsOutputArgs + @("--no-build", "--nologo", "--logger", "trx", "--results-directory", $testResultsDir)
        if (-not [string]::IsNullOrWhiteSpace($TestFilter)) {
            $testArgs += @("--filter", $TestFilter)
        }

        $testExec = Invoke-ExternalCommand -FilePath "dotnet" -ArgumentList $testArgs -WorkingDirectory $repoRoot -TimeoutSeconds $TestTimeoutSeconds
        $testCombined = ($testExec.StdOut + "`n" + $testExec.StdErr)
        $testLines = $testCombined -split "`r?`n"

        $failedTests = @($testLines | Where-Object { $_ -match '^\s*(失敗|Failed)\s+' } | Select-Object -First 20)
        $trxStats = Get-TrxTestCounts -ResultsDir $testResultsDir

        if ($testExec.StartFailed) {
            $overallPassed = $false
            $msg = "コマンド '$($testExec.FilePath)' の起動に失敗しました: $($testExec.StartError)"
            Write-Host "  [FAIL] $msg" -ForegroundColor Red
            $gateResults.Add((New-GateResult -Name "test" -Status "FAILED" -DurationSeconds $testExec.DurationSeconds -ErrorCount 1 -Summary $msg -Details @($testExec.Command, $testExec.StartError)))
        }
        elseif ($testExec.TimedOut) {
            $overallPassed = $false
            $msg = "単体テストがタイムアウトしました (${TestTimeoutSeconds}秒超過)。プロセスツリーを強制終了しました。"
            Write-Host "  [FAIL] $msg" -ForegroundColor Red
            $tailLines = @($testLines | Where-Object { $_.Trim() -ne "" } | Select-Object -Last 15)
            $gateResults.Add((New-GateResult -Name "test" -Status "FAILED" -DurationSeconds $testExec.DurationSeconds -ErrorCount 1 -Summary $msg -Details $tailLines))
        }
        elseif (-not [string]::IsNullOrWhiteSpace($trxStats.ParseError)) {
            $overallPassed = $false
            $msg = "テスト結果 (TRX) の集計に失敗しました: $($trxStats.ParseError)"
            Write-Host "  [FAIL] $msg" -ForegroundColor Red
            $gateResults.Add((New-GateResult -Name "test" -Status "FAILED" -DurationSeconds $testExec.DurationSeconds -ErrorCount 1 -Summary $msg))
        }
        elseif ($testExec.ExitCode -ne 0 -or $trxStats.Failed -gt 0) {
            $overallPassed = $false
            $msg = "単体テストに失敗しました (ExitCode=$($testExec.ExitCode), 実行: $($trxStats.Executed)件, 合格: $($trxStats.Passed)件, 失敗: $($trxStats.Failed)件, 所要: $($testExec.DurationSeconds)秒)。"
            Write-Host "  [FAIL] $msg" -ForegroundColor Red
            $detailLines = @()
            if ($failedTests.Count -gt 0) { $detailLines += $failedTests }
            if ($detailLines.Count -eq 0) {
                $detailLines = @($testLines | Where-Object { $_.Trim() -ne "" } | Select-Object -Last 20)
            }
            foreach ($d in $detailLines) { Write-Host "    $d" -ForegroundColor Red }
            $errCount = [Math]::Max($trxStats.Failed, [Math]::Max($failedTests.Count, 1))
            $gateResults.Add((New-GateResult -Name "test" -Status "FAILED" -DurationSeconds $testExec.DurationSeconds -ErrorCount $errCount -Summary $msg -Details $detailLines))
        }
        elseif ($trxStats.Executed -eq 0) {
            $overallPassed = $false
            $filterNote = if (-not [string]::IsNullOrWhiteSpace($TestFilter)) { " (フィルタ: $TestFilter)" } else { "" }
            $msg = "実行された単体テストが 0 件でした${filterNote} (TRX: $($trxStats.FileCount)件)。テストフィルタの誤記やテスト未検出を確認してください。"
            Write-Host "  [FAIL] $msg" -ForegroundColor Red
            $detailLines = @($testLines | Where-Object { $_.Trim() -ne "" } | Select-Object -Last 15)
            foreach ($d in $detailLines) { Write-Host "    $d" -ForegroundColor Red }
            $gateResults.Add((New-GateResult -Name "test" -Status "FAILED" -DurationSeconds $testExec.DurationSeconds -ErrorCount 1 -Summary $msg -Details $detailLines))
        }
        else {
            $skippedCount = [Math]::Max(0, $trxStats.Total - $trxStats.Executed)
            $testBaseMsg = "単体テスト合格 (実行: $($trxStats.Executed)件, 合格: $($trxStats.Passed)件, 失敗: 0件, スキップ: ${skippedCount}件, TRX: $($trxStats.FileCount)件, 所要: $($testExec.DurationSeconds)秒)"
            if ($Full) {
                $traitRes = Invoke-TestTraitsCheck -RepoRootPath $repoRoot -TimeoutSeconds 60
                $testTraitsReport = $traitRes.Report
                $gateDuration = [Math]::Round($testExec.DurationSeconds + $traitRes.DurationSeconds, 2)
                if (-not $traitRes.Passed) {
                    $overallPassed = $false
                    $msg = "${testBaseMsg} / $($traitRes.Summary)"
                    Write-Host "  [FAIL] $msg" -ForegroundColor Red
                    foreach ($d in @($traitRes.Details)) {
                        Write-Host "    - $d" -ForegroundColor Red
                    }
                    $gateResults.Add((New-GateResult -Name "test" -Status "FAILED" -DurationSeconds $gateDuration -ErrorCount $traitRes.ErrorCount -Summary $msg -Details @($traitRes.Details)))
                }
                else {
                    $msg = "${testBaseMsg} / $($traitRes.Summary)。"
                    Write-Host "  [PASS] $msg" -ForegroundColor Green
                    $gateResults.Add((New-GateResult -Name "test" -Status "PASSED" -DurationSeconds $gateDuration -Summary $msg))
                }
            }
            else {
                $msg = "${testBaseMsg}。"
                Write-Host "  [PASS] $msg" -ForegroundColor Green
                $gateResults.Add((New-GateResult -Name "test" -Status "PASSED" -DurationSeconds $testExec.DurationSeconds -Summary $msg))
            }
        }
    }

    # ==========================================================================
    # Gate 3: 仕様書同期検証 (check_spec_sync.py)
    # ==========================================================================
    Write-GateHeader -Title "Gate 3/10: 仕様書同期検証 (check_spec_sync.py)"

    $specGateRes = Invoke-SpecSyncGate -RepoRootPath $repoRoot -BaseCommit $resolvedBaseCommit -Full:$Full -SkipSpecSync:$SkipSpecSync -TimeoutSeconds 60
    $specGate = $specGateRes.GateResult
    $gateResults.Add($specGate)

    if (-not $specGateRes.Passed) {
        $overallPassed = $false
        Write-Host "  [FAIL] $($specGate.summary)" -ForegroundColor Red
        foreach ($line in @($specGate.details)) {
            Write-Host "    - $line" -ForegroundColor Red
        }
    }
    elseif ($specGate.status -eq "SKIPPED") {
        Write-Host "  [SKIP] $($specGate.summary)" -ForegroundColor Yellow
    }
    else {
        Write-Host "  [PASS] $($specGate.summary)" -ForegroundColor Green
    }

    # ==========================================================================
    # Gate 4: XAML バインディング・インデクサ等価性検証 (check_equivalence.py)
    # ==========================================================================
    Write-GateHeader -Title "Gate 4/10: XAML バインディング等価性検証 (check_equivalence.py)"

    $changedFilesRes = Get-ChangedFiles -BaseCommit $resolvedBaseCommit
    if (-not $changedFilesRes.Success) {
        $overallPassed = $false
        $msg = "変更ファイルの取得に失敗しました: $($changedFilesRes.Error)"
        Write-Host "  [FAIL] $msg" -ForegroundColor Red
        $gateResults.Add((New-GateResult -Name "xaml_equivalence" -Status "FAILED" -DurationSeconds 0 -ErrorCount 1 -Summary $msg))
    }
    else {
    $changedFiles = @($changedFilesRes.Files)
    $changedXamlFiles = @($changedFiles | Where-Object { $_ -match '\.xaml$' })

    if (-not $Full -and $changedXamlFiles.Count -eq 0) {
        $msg = "XAML ファイルの変更がないためスキップしました (-Full 指定で強制実行可能)。"
        Write-Host "  [SKIP] $msg" -ForegroundColor Yellow
        $gateResults.Add((New-GateResult -Name "xaml_equivalence" -Status "SKIPPED" -DurationSeconds 0 -Summary $msg))
    }
    else {
        $equivScript = Join-Path $repoRoot "tools\check_equivalence.py"
        $equivArgs = @("-B", $equivScript, "--xaml", "--indexer", "--json")
        $equivExec = Invoke-ExternalCommand -FilePath "python" -ArgumentList $equivArgs -WorkingDirectory $repoRoot -TimeoutSeconds 60

        if ($equivExec.StartFailed) {
            $overallPassed = $false
            $msg = "コマンド '$($equivExec.FilePath)' の起動に失敗しました: $($equivExec.StartError)"
            Write-Host "  [FAIL] $msg" -ForegroundColor Red
            $gateResults.Add((New-GateResult -Name "xaml_equivalence" -Status "FAILED" -DurationSeconds $equivExec.DurationSeconds -ErrorCount 1 -Summary $msg -Details @($equivExec.Command, $equivExec.StartError)))
        }
        elseif ($equivExec.TimedOut) {
            $overallPassed = $false
            $msg = "XAML 等価性チェックがタイムアウトしました。"
            Write-Host "  [FAIL] $msg" -ForegroundColor Red
            $gateResults.Add((New-GateResult -Name "xaml_equivalence" -Status "FAILED" -DurationSeconds $equivExec.DurationSeconds -ErrorCount 1 -Summary $msg))
        }
        else {
            $equivItems = $null
            try {
                if (-not [string]::IsNullOrWhiteSpace($equivExec.StdOut)) {
                    $parsed = $equivExec.StdOut | ConvertFrom-Json
                    $equivItems = @($parsed)
                }
            }
            catch {
                $equivItems = $null
            }

            if ($null -eq $equivItems) {
                $overallPassed = $false
                $msg = "check_equivalence.py の出力解析に失敗しました (ExitCode=$($equivExec.ExitCode))。"
                Write-Host "  [FAIL] $msg" -ForegroundColor Red
                $detailLines = @(($equivExec.StdOut + "`n" + $equivExec.StdErr) -split "`r?`n" | Where-Object { $_.Trim() -ne "" } | Select-Object -Last 15)
                $gateResults.Add((New-GateResult -Name "xaml_equivalence" -Status "FAILED" -DurationSeconds $equivExec.DurationSeconds -ErrorCount 1 -Summary $msg -Details $detailLines))
            }
            else {
                $failItems = @($equivItems | Where-Object { $_.status -eq "FAIL" })
                $bindingWarns = @($equivItems | Where-Object { $_.status -eq "WARN" -and $_.category -ne "XAML Indexer Boundary" })
                $indexerWarns = @($equivItems | Where-Object { $_.status -eq "WARN" -and $_.category -eq "XAML Indexer Boundary" })

                # 変更された XAML ファイル内のインデクサ警告は、比較元と (ファイル, バインディング式, 出現件数) で照合し
                # 既存の式の行移動は許容しつつ、新たに増加した警告のみ失敗扱いとする
                $newIndexerWarns = @()
                $baseCompareError = ""
                if ($changedXamlFiles.Count -gt 0 -and $indexerWarns.Count -gt 0) {
                    $baseCountsRes = Get-BaseXamlIndexerKeyCounts -BaseCommit $resolvedBaseCommit -RelativePaths $changedXamlFiles
                    if (-not $baseCountsRes.Success) {
                        $baseCompareError = $baseCountsRes.Error
                    }
                    else {
                        $remainingBaseCounts = @{}
                        foreach ($k in $baseCountsRes.Counts.Keys) {
                            $remainingBaseCounts[$k] = [int]$baseCountsRes.Counts[$k]
                        }

                        foreach ($iw in $indexerWarns) {
                            $relPath = ""
                            if (-not [string]::IsNullOrWhiteSpace($iw.file_path)) {
                                $normFull = $iw.file_path.Replace("\", "/")
                                $normRoot = $repoRoot.Replace("\", "/").TrimEnd("/") + "/"
                                if ($normFull.StartsWith($normRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
                                    $relPath = $normFull.Substring($normRoot.Length)
                                }
                                else {
                                    $relPath = $normFull
                                }
                            }
                            if ($changedXamlFiles -contains $relPath) {
                                $rawBinding = ""
                                foreach ($d in @($iw.details)) {
                                    if ($d -match '^バインディング式:\s*(.+)$') {
                                        $rawBinding = $Matches[1].Trim()
                                        break
                                    }
                                }
                                $key = "{0}|{1}|{2}" -f $relPath.ToLowerInvariant(), $iw.item_name, $rawBinding
                                if ($remainingBaseCounts.ContainsKey($key) -and $remainingBaseCounts[$key] -gt 0) {
                                    $remainingBaseCounts[$key] = $remainingBaseCounts[$key] - 1
                                }
                                else {
                                    $newIndexerWarns += $iw
                                }
                            }
                        }
                    }
                }

                $blockingCount = $failItems.Count + $bindingWarns.Count + $newIndexerWarns.Count
                if (-not [string]::IsNullOrWhiteSpace($baseCompareError)) {
                    $overallPassed = $false
                    $msg = "比較元 XAML 警告の照合に失敗しました: $baseCompareError"
                    Write-Host "  [FAIL] $msg" -ForegroundColor Red
                    $gateResults.Add((New-GateResult -Name "xaml_equivalence" -Status "FAILED" -DurationSeconds $equivExec.DurationSeconds -ErrorCount 1 -Summary $msg))
                }
                elseif ($equivExec.ExitCode -ne 0 -or $blockingCount -gt 0) {
                    $overallPassed = $false
                    $msg = "XAML バインディング検証で問題が検出されました (FAIL: $($failItems.Count), Binding WARN: $($bindingWarns.Count), 新規 Indexer WARN: $($newIndexerWarns.Count))。"
                    Write-Host "  [FAIL] $msg" -ForegroundColor Red
                    $detailLines = @()
                    foreach ($item in ($failItems + $bindingWarns + $newIndexerWarns)) {
                        $line = "[$($item.status)] $($item.category): $($item.message)"
                        $detailLines += $line
                        Write-Host "    - $line" -ForegroundColor Red
                    }
                    $gateResults.Add((New-GateResult -Name "xaml_equivalence" -Status "FAILED" -DurationSeconds $equivExec.DurationSeconds -WarningCount ($bindingWarns.Count + $indexerWarns.Count) -ErrorCount $blockingCount -Summary $msg -Details $detailLines))
                }
                else {
                    $existingIndexerCount = $indexerWarns.Count
                    $msg = "XAML バインディング検証合格 (FAIL: 0, Binding WARN: 0, 既存 Indexer WARN: ${existingIndexerCount}件, 所要: $($equivExec.DurationSeconds)秒)。"
                    Write-Host "  [PASS] $msg" -ForegroundColor Green
                    $gateResults.Add((New-GateResult -Name "xaml_equivalence" -Status "PASSED" -DurationSeconds $equivExec.DurationSeconds -WarningCount $existingIndexerCount -ErrorCount 0 -Summary $msg))
                }
            }
        }
    }
    }

    # ==========================================================================
    # Gate 5: Python ツール単体テスト検証 (tools/tests)
    # ==========================================================================
    Write-GateHeader -Title "Gate 5/10: Python ツール単体テスト検証 (unittest)"

    if (-not $changedFilesRes.Success) {
        $overallPassed = $false
        $msg = "変更ファイルの取得に失敗したため Python ツールテスト対象を判定できません: $($changedFilesRes.Error)"
        Write-Host "  [FAIL] $msg" -ForegroundColor Red
        $gateResults.Add((New-GateResult -Name "python_tools_test" -Status "FAILED" -DurationSeconds 0 -ErrorCount 1 -Summary $msg))
    }
    else {
        $pyRes = Invoke-PythonToolsTestGate -RepoRootPath $repoRoot -ChangedFiles @($changedFilesRes.Files) -Full:$Full -TimeoutSeconds $PythonTestTimeoutSeconds -StreamProgress $true -HeartbeatIntervalSeconds 15
        $pyGate = $pyRes.GateResult
        $gateResults.Add($pyGate)

        if (-not $pyRes.Passed) {
            $overallPassed = $false
            Write-Host "  [FAIL] $($pyGate.summary)" -ForegroundColor Red
            foreach ($line in @($pyGate.details)) {
                Write-Host "    $line" -ForegroundColor Red
            }
        }
        elseif ($pyGate.status -eq "SKIPPED") {
            Write-Host "  [SKIP] $($pyGate.summary)" -ForegroundColor Yellow
        }
        else {
            Write-Host "  [PASS] $($pyGate.summary)" -ForegroundColor Green
        }
    }

    # ==========================================================================
    # Gate 6: サードパーティライセンス記載同期検証 (check_license_sync.py)
    # ==========================================================================
    Write-GateHeader -Title "Gate 6/10: サードパーティライセンス記載同期検証 (check_license_sync.py)"

    if (-not $changedFilesRes.Success) {
        $overallPassed = $false
        $msg = "変更ファイルの取得に失敗したためライセンス記載同期チェックを実行できません: $($changedFilesRes.Error)"
        Write-Host "  [FAIL] $msg" -ForegroundColor Red
        $gateResults.Add((New-GateResult -Name "license_sync" -Status "FAILED" -DurationSeconds 0 -ErrorCount 1 -Summary $msg))
    }
    else {
        $licRes = Invoke-LicenseSyncGate -RepoRootPath $repoRoot -BaseCommit $resolvedBaseCommit -ChangedFiles @($changedFilesRes.Files) -Full:$Full -SkipLicenseSync:$SkipLicenseSync -StrictAllLicenses:$StrictAllLicenses -TimeoutSeconds 60
        $licenseSyncReport = $licRes.Report
        $licGate = $licRes.GateResult
        $gateResults.Add($licGate)

        if (-not $licRes.Passed) {
            $overallPassed = $false
            Write-Host "  [FAIL] $($licGate.summary)" -ForegroundColor Red
            foreach ($d in @($licGate.details)) {
                Write-Host "    - $d" -ForegroundColor Red
            }
        }
        elseif ($licGate.status -eq "SKIPPED") {
            Write-Host "  [SKIP] $($licGate.summary)" -ForegroundColor Yellow
        }
        else {
            Write-Host "  [PASS] $($licGate.summary)" -ForegroundColor Green
            foreach ($d in @($licGate.details | Select-Object -First 10)) {
                Write-Host "    [WARN] $d" -ForegroundColor Yellow
            }
        }
    }

    # ==========================================================================
    # Gate 7: コミットメッセージ規約検証 (check_commit_messages.py)
    # ==========================================================================
    Write-GateHeader -Title "Gate 7/10: コミットメッセージ規約検証 (check_commit_messages.py)"

    $commitRes = Invoke-CommitMessageGate -RepoRootPath $repoRoot -BaseCommit $resolvedBaseCommit -Full:$Full -SkipCommitMessageCheck:$SkipCommitMessageCheck -TimeoutSeconds 30
    $commitMessageReport = $commitRes.Report
    $commitGate = $commitRes.GateResult
    $gateResults.Add($commitGate)

    if (-not $commitRes.Passed) {
        $overallPassed = $false
        Write-Host "  [FAIL] $($commitGate.summary)" -ForegroundColor Red
        foreach ($d in @($commitGate.details)) {
            Write-Host "    - $d" -ForegroundColor Red
        }
    }
    elseif ($commitGate.status -eq "SKIPPED") {
        Write-Host "  [SKIP] $($commitGate.summary)" -ForegroundColor Yellow
    }
    else {
        Write-Host "  [PASS] $($commitGate.summary)" -ForegroundColor Green
        foreach ($d in @($commitGate.details | Select-Object -First 10)) {
            Write-Host "    [WARN] $d" -ForegroundColor Yellow
        }
    }

    # ==========================================================================
    # Gate 8: DDD・アーキテクチャ境界検証 (check_ddd_architecture.py)
    # ==========================================================================
    Write-GateHeader -Title "Gate 8/10: DDD・アーキテクチャ境界検証 (check_ddd_architecture.py)"

    if (-not $changedFilesRes.Success) {
        $overallPassed = $false
        $msg = "変更ファイルの取得に失敗したため DDD・アーキテクチャ境界検証を実行できません: $($changedFilesRes.Error)"
        Write-Host "  [FAIL] $msg" -ForegroundColor Red
        $gateResults.Add((New-GateResult -Name "ddd_architecture" -Status "FAILED" -DurationSeconds 0 -ErrorCount 1 -Summary $msg))
    }
    else {
        $dddRes = Invoke-DddArchitectureGate -RepoRootPath $repoRoot -BaseCommit $resolvedBaseCommit -ChangedFiles @($changedFilesRes.Files) -Full:$Full -SkipDddCheck:$SkipDddCheck -StrictAllDdd:$StrictAllDdd -TimeoutSeconds 60
        $dddArchitectureReport = $dddRes.Report
        $dddGate = $dddRes.GateResult
        $gateResults.Add($dddGate)

        if (-not $dddRes.Passed) {
            $overallPassed = $false
            Write-Host "  [FAIL] $($dddGate.summary)" -ForegroundColor Red
            foreach ($d in @($dddGate.details)) {
                Write-Host "    - $d" -ForegroundColor Red
            }
        }
        elseif ($dddGate.status -eq "SKIPPED") {
            Write-Host "  [SKIP] $($dddGate.summary)" -ForegroundColor Yellow
        }
        else {
            Write-Host "  [PASS] $($dddGate.summary)" -ForegroundColor Green
            foreach ($d in @($dddGate.details | Select-Object -First 10)) {
                Write-Host "    [WARN] $d" -ForegroundColor Yellow
            }
        }
    }

    # ==========================================================================
    # Gate 9: ユースケース⇔アプリケーション層対応検証 (check_usecase_app_mapping.py)
    # ==========================================================================
    Write-GateHeader -Title "Gate 9/10: ユースケース⇔アプリケーション層対応検証 (check_usecase_app_mapping.py)"

    if (-not $changedFilesRes.Success) {
        $overallPassed = $false
        $msg = "変更ファイルの取得に失敗したためユースケース⇔アプリケーション層対応検証を実行できません: $($changedFilesRes.Error)"
        Write-Host "  [FAIL] $msg" -ForegroundColor Red
        $gateResults.Add((New-GateResult -Name "usecase_app_mapping" -Status "FAILED" -DurationSeconds 0 -ErrorCount 1 -Summary $msg))
    }
    else {
        $ucRes = Invoke-UseCaseMappingGate -RepoRootPath $repoRoot -BaseCommit $resolvedBaseCommit -ChangedFiles @($changedFilesRes.Files) -Full:$Full -SkipUseCaseMappingCheck:$SkipUseCaseMappingCheck -StrictAllUseCaseMapping:$StrictAllUseCaseMapping -TimeoutSeconds 60
        $useCaseMappingReport = $ucRes.Report
        $ucGate = $ucRes.GateResult
        $gateResults.Add($ucGate)

        if (-not $ucRes.Passed) {
            $overallPassed = $false
            Write-Host "  [FAIL] $($ucGate.summary)" -ForegroundColor Red
            foreach ($d in @($ucGate.details)) {
                Write-Host "    - $d" -ForegroundColor Red
            }
        }
        elseif ($ucGate.status -eq "SKIPPED") {
            Write-Host "  [SKIP] $($ucGate.summary)" -ForegroundColor Yellow
        }
        else {
            Write-Host "  [PASS] $($ucGate.summary)" -ForegroundColor Green
            foreach ($d in @($ucGate.details | Select-Object -First 10)) {
                Write-Host "    [WARN] $d" -ForegroundColor Yellow
            }
        }
    }

    # ==========================================================================
    # Gate 10: 原典保護・整合検証 (check_canon_guard.py)
    # ==========================================================================
    Write-GateHeader -Title "Gate 10/10: 原典保護・整合検証 (check_canon_guard.py)"

    if (-not $changedFilesRes.Success) {
        $overallPassed = $false
        $msg = "変更ファイルの取得に失敗したため原典保護・整合検証を実行できません: $($changedFilesRes.Error)"
        Write-Host "  [FAIL] $msg" -ForegroundColor Red
        $gateResults.Add((New-GateResult -Name "canon_guard" -Status "FAILED" -DurationSeconds 0 -ErrorCount 1 -Summary $msg))
    }
    else {
        $canonRes = Invoke-CanonGuardGate -RepoRootPath $repoRoot -BaseCommit $resolvedBaseCommit -ChangedFiles @($changedFilesRes.Files) -Full:$Full -TimeoutSeconds 60
        $canonGuardReport = $canonRes.Report
        $canonGate = $canonRes.GateResult
        $gateResults.Add($canonGate)

        if (-not $canonRes.Passed) {
            $overallPassed = $false
            Write-Host "  [FAIL] $($canonGate.summary)" -ForegroundColor Red
            foreach ($d in @($canonGate.details)) {
                Write-Host "    - $d" -ForegroundColor Red
            }
        }
        elseif ($canonGate.status -eq "SKIPPED") {
            Write-Host "  [SKIP] $($canonGate.summary)" -ForegroundColor Yellow
        }
        else {
            Write-Host "  [PASS] $($canonGate.summary)" -ForegroundColor Green
            foreach ($d in @($canonGate.details | Select-Object -First 10)) {
                Write-Host "    [WARN] $d" -ForegroundColor Yellow
            }
        }
    }
    }
}
finally {
    # ==========================================================================
    # 後処理: 実行単位の隔離ビルド出力の確実なクリーンアップと実測検証
    # ==========================================================================
    $cleanupResult = Remove-AgentBuildDir -RunDirToRemove $agentBuildDir -RootDirToPrune $agentBuildRoot -Detailed
    $cleanupOtherRunDirs = @($cleanupResult.OtherRunDirs)
    $cleanupNonRunEntries = @($cleanupResult.NonRunEntries)
    $residualList = New-Object System.Collections.Generic.List[string]
    foreach ($rp in @($cleanupResult.ResidualPaths)) {
        if (-not [string]::IsNullOrWhiteSpace($rp) -and -not $residualList.Contains($rp)) {
            $residualList.Add($rp)
        }
    }
    $diagList = New-Object System.Collections.Generic.List[string]
    foreach ($dg in @($cleanupResult.Diagnostics)) {
        if (-not [string]::IsNullOrWhiteSpace($dg)) {
            $diagList.Add($dg)
        }
    }

    # クリーンアップ完了直後にも実パスを再実測し、残存していれば cleanup_succeeded = $false に厳密化する
    $finalRunDirExists = (-not [string]::IsNullOrWhiteSpace($agentBuildDir)) -and (Test-Path -LiteralPath $agentBuildDir)
    $finalRootDirExists = (-not [string]::IsNullOrWhiteSpace($agentBuildRoot)) -and (Test-Path -LiteralPath $agentBuildRoot)
    $finalRootEmpty = $false
    if ($finalRootDirExists) {
        $finalRootEntries = @(Get-ChildItem -LiteralPath $agentBuildRoot -Force -ErrorAction SilentlyContinue)
        $finalRootEmpty = ($finalRootEntries.Count -eq 0)
    }
    if ($finalRunDirExists -and -not $residualList.Contains($agentBuildDir)) {
        $residualList.Add($agentBuildDir)
        $diagList.Add("クリーンアップ後の実測で実行用ディレクトリ '$agentBuildDir' がなお残存しています。")
    }
    if ($finalRootEmpty -and -not $residualList.Contains($agentBuildRoot)) {
        $residualList.Add($agentBuildRoot)
        $diagList.Add("クリーンアップ後の実測で親ディレクトリ '$agentBuildRoot' が空のまま残存しています。")
    }

    $cleanupResidualPaths = @($residualList.ToArray())
    $cleanupDiagnostics = @($diagList.ToArray())
    $cleanupSucceeded = [bool]$cleanupResult.Succeeded -and (-not $finalRunDirExists) -and (-not $finalRootEmpty)
    $overallStopwatch.Stop()
}

if (-not $cleanupSucceeded) {
    $overallPassed = $false
    Write-Host ""
    Write-Host "  [FAIL] 一時ディレクトリ .agent_build の完全削除に失敗しました (cleanup_succeeded: false)。" -ForegroundColor Red
    foreach ($rp in @($cleanupResidualPaths | Select-Object -First 20)) {
        Write-Host ("    [RESIDUAL] {0}" -f $rp) -ForegroundColor Red
    }
    foreach ($dg in @($cleanupDiagnostics | Select-Object -First 20)) {
        Write-Host ("    [DIAG] {0}" -f $dg) -ForegroundColor Yellow
    }
}
elseif ($cleanupOtherRunDirs.Count -gt 0 -or $cleanupNonRunEntries.Count -gt 0) {
    Write-Host ""
    if ($cleanupOtherRunDirs.Count -gt 0) {
        Write-Host ("  [INFO] 他並列実行ディレクトリが残存しているため親 .agent_build の削除をスキップしました: {0}" -f ($cleanupOtherRunDirs -join ", ")) -ForegroundColor DarkGray
    }
    if ($cleanupNonRunEntries.Count -gt 0) {
        Write-Host ("  [WARN] 親 .agent_build 配下に run_* 以外の残存エントリがあります (誤削除防止のため保持): {0}" -f ($cleanupNonRunEntries -join ", ")) -ForegroundColor Yellow
    }
}

$totalDuration = [Math]::Round($overallStopwatch.Elapsed.TotalSeconds, 2)
$exitCode = if ($overallPassed) { 0 } else { 1 }

# ==============================================================================
# 最終サマリ表示 & JSON 出力
# ==============================================================================
Write-Host ""
Write-Host "========================================================================" -ForegroundColor Cyan
Write-Host "  検証サマリ (合計所要時間: ${totalDuration}秒)" -ForegroundColor Cyan
Write-Host "========================================================================" -ForegroundColor Cyan
foreach ($g in $gateResults) {
    $color = switch ($g.status) {
        "PASSED"  { "Green" }
        "SKIPPED" { "Yellow" }
        default   { "Red" }
    }
    Write-Host ("  [{0,-7}] {1,-18} ({2,6}s) | Warn:{3} Err:{4} | {5}" -f $g.status, $g.name, $g.duration_seconds, $g.warning_count, $g.error_count, $g.summary) -ForegroundColor $color
}
Write-Host "------------------------------------------------------------------------" -ForegroundColor DarkGray
if ($overallPassed -and $cleanupSucceeded) {
    $keepNotes = New-Object System.Collections.Generic.List[string]
    if ($cleanupOtherRunDirs.Count -gt 0) {
        $keepNotes.Add(("他並列実行残存: {0}件" -f $cleanupOtherRunDirs.Count))
    }
    if ($cleanupNonRunEntries.Count -gt 0) {
        $keepNotes.Add(("run_* 以外の残存: {0}件" -f $cleanupNonRunEntries.Count))
    }
    if ($keepNotes.Count -gt 0) {
        Write-Host ("  最終判定: PASS (終了コード: 0) / 自実行 .agent_build クリーンアップ済み ({0})" -f ($keepNotes -join ", ")) -ForegroundColor Green
    }
    else {
        Write-Host "  最終判定: PASS (終了コード: 0) / .agent_build クリーンアップ済み" -ForegroundColor Green
    }
}
else {
    $cleanupNote = if ($cleanupSucceeded) {
        $keepNotes = New-Object System.Collections.Generic.List[string]
        if ($cleanupOtherRunDirs.Count -gt 0) {
            $keepNotes.Add(("他並列実行残存: {0}件" -f $cleanupOtherRunDirs.Count))
        }
        if ($cleanupNonRunEntries.Count -gt 0) {
            $keepNotes.Add(("run_* 以外の残存: {0}件" -f $cleanupNonRunEntries.Count))
        }
        if ($keepNotes.Count -gt 0) {
            "自実行 .agent_build クリーンアップ済み ({0})" -f ($keepNotes -join ", ")
        }
        else {
            ".agent_build クリーンアップ済み"
        }
    }
    else {
        ".agent_build 残存あり (cleanup_succeeded: false)"
    }
    Write-Host "  最終判定: FAIL (終了コード: 1) / $cleanupNote" -ForegroundColor Red
}
Write-Host "========================================================================" -ForegroundColor Cyan

if (-not [string]::IsNullOrWhiteSpace($JsonOut)) {
    $resolvedJsonOut = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($JsonOut)
    $jsonParent = Split-Path -Parent $resolvedJsonOut
    if (-not [string]::IsNullOrWhiteSpace($jsonParent) -and -not (Test-Path -LiteralPath $jsonParent)) {
        New-Item -ItemType Directory -Path $jsonParent -Force | Out-Null
    }

    $reportObj = [PSCustomObject][ordered]@{
        timestamp               = (Get-Date).ToString("o")
        overall_passed          = $overallPassed
        exit_code               = $exitCode
        worktree_path           = $repoRoot
        branch_name             = $branchName
        base_branch             = $BaseBranch
        resolved_base_ref       = $resolvedBaseRef
        resolved_base_commit    = $resolvedBaseCommit
        build_lock_wait_seconds = $buildLockWaitSeconds
        full_mode               = [bool]$Full
        skip_spec_sync            = [bool]($SkipSpecSync -and -not $Full)
        skip_license_sync         = [bool]($SkipLicenseSync -and -not $Full)
        skip_commit_message_check = [bool]($SkipCommitMessageCheck -and -not $Full)
        skip_ddd_check              = [bool]($SkipDddCheck -and -not $Full)
        skip_usecase_mapping_check  = [bool]($SkipUseCaseMappingCheck -and -not $Full)
        test_filter                 = $TestFilter
        cleanup_succeeded           = $cleanupSucceeded
        cleanup_residual_paths      = @($cleanupResidualPaths)
        cleanup_diagnostics         = @($cleanupDiagnostics)
        total_duration_seconds      = $totalDuration
        test_traits                 = $testTraitsReport
        license_sync                = $licenseSyncReport
        commit_messages             = $commitMessageReport
        ddd_architecture            = $dddArchitectureReport
        usecase_app_mapping         = $useCaseMappingReport
        canon_guard                 = $canonGuardReport
        gates                       = @($gateResults.ToArray())
    }

    $jsonText = $reportObj | ConvertTo-Json -Depth 6
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($resolvedJsonOut, $jsonText, $utf8NoBom)
    Write-Host ("  JSON レポート出力先: {0}" -f $resolvedJsonOut) -ForegroundColor DarkGray
}

exit $exitCode
