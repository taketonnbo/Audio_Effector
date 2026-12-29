#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""tools/tests 配下で共有する常駐 PowerShell 5.1 セッションおよびテスト高速化ヘルパー。

各テストメソッドで毎回 powershell.exe を新規起動したり巨大な .ps1 の AST を再パースしたりする
オーバーヘッドを削減し、テスト件数・アサーション強度・分離性を維持したまま実行時間を短縮する。
"""

from __future__ import annotations

import atexit
import json
import re
import subprocess
import tempfile
import threading
import uuid
from pathlib import Path

_PARAM_SWITCH_RE = re.compile(r"^-[A-Za-z][A-Za-z0-9_]*$")
_INT_LITERAL_RE = re.compile(r"^-?\d+$")

_DAEMON_PS1 = r"""
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
try {
    [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
    $OutputEncoding = [System.Text.Encoding]::UTF8
    [Console]::InputEncoding = [System.Text.Encoding]::UTF8
}
catch {
}

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

while ($true) {
    $line = [Console]::In.ReadLine()
    if ($null -eq $line -or $line -eq '__AE_EXIT__') {
        break
    }
    if ([string]::IsNullOrWhiteSpace($line)) {
        continue
    }

    $req = $line | ConvertFrom-Json
    $mode = [string]$req.mode
    $token = [string]$req.token
    $scriptFile = [string]$req.script_file
    $cwd = [string]$req.cwd
    $outFile = [string]$req.out_file
    $errFile = [string]$req.err_file
    $infoFile = [string]$req.info_file
    $metaFile = [string]$req.meta_file

    $exitCode = 0
    $origLocation = (Get-Location).ProviderPath
    try {
        if (-not [string]::IsNullOrWhiteSpace($cwd)) {
            Set-Location -LiteralPath $cwd
        }
        $global:LASTEXITCODE = 0
        $ErrorActionPreference = 'Continue'
        if ($mode -eq 'preload') {
            . $scriptFile 1>$outFile 2>$errFile 6>$infoFile
        }
        else {
            & { & $scriptFile } 1>$outFile 2>$errFile 6>$infoFile
        }
        $ErrorActionPreference = 'Stop'
        if ($null -ne $global:LASTEXITCODE -and [int]$global:LASTEXITCODE -ne 0) {
            $exitCode = [int]$global:LASTEXITCODE
        }
        elseif (-not $?) {
            $exitCode = 1
        }
    }
    catch {
        $exitCode = 1
        try {
            [System.IO.File]::AppendAllText($errFile, ($_.Exception.ToString() + "`r`n"), [System.Text.Encoding]::Unicode)
        }
        catch {
        }
    }
    finally {
        $ErrorActionPreference = 'Stop'
        if (-not [string]::IsNullOrWhiteSpace($origLocation) -and (Test-Path -LiteralPath $origLocation)) {
            try {
                Set-Location -LiteralPath $origLocation
            }
            catch {
            }
        }
    }

    $metaJson = @{ exit_code = $exitCode } | ConvertTo-Json -Compress
    [System.IO.File]::WriteAllText($metaFile, $metaJson, $utf8NoBom)
    [Console]::Out.WriteLine("__AE_PS_DONE_${token}__")
    [Console]::Out.Flush()
}
"""


def _ps_single_quote(value: str) -> str:
    """PowerShell のシングルクォートリテラルに安全にエスケープする。"""
    return "'" + value.replace("'", "''") + "'"


def _format_ps1_cli_args(args: list[str]) -> str:
    """-File 互換の CLI 引数配列を PowerShell の & 呼び出し引数文字列へ変換する。"""
    tokens: list[str] = []
    for arg in args:
        if _PARAM_SWITCH_RE.fullmatch(arg) or _INT_LITERAL_RE.fullmatch(arg):
            tokens.append(arg)
        else:
            tokens.append(_ps_single_quote(arg))
    return " ".join(tokens)


def _read_utf16_or_utf8(path: Path) -> str:
    """PowerShell 5.1 のリダイレクト出力ファイル（UTF-16LE / UTF-8）を読み込む。"""
    if not path.is_file():
        return ""
    raw = path.read_bytes()
    if not raw:
        return ""
    if raw.startswith(b"\xff\xfe") or raw.startswith(b"\xfe\xff"):
        return raw.decode("utf-16", errors="replace")
    return raw.decode("utf-8-sig", errors="replace")


def _stop_process_tree(pid: int) -> None:
    """Windows 環境で指定 PID のプロセスツリーを確実に強制終了する。"""
    if pid <= 0:
        return
    try:
        subprocess.run(
            ["taskkill", "/PID", str(pid), "/T", "/F"],
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
            check=False,
        )
    except OSError:
        pass


class PowerShellSession:
    """1 つの常駐 PowerShell 5.1 プロセス上で複数スクリプト・関数を分離実行するセッション。"""

    def __init__(self) -> None:
        self._proc: subprocess.Popen[str] | None = None
        self._tmp_dir = tempfile.TemporaryDirectory(prefix="ae_ps_session_")
        self._work_dir = Path(self._tmp_dir.name)
        self._daemon_script = self._work_dir / "daemon.ps1"
        self._daemon_script.write_text(_DAEMON_PS1, encoding="utf-8-sig", newline="\r\n")
        self._lock = threading.Lock()
        self._closed = False
        self._loaded_ast_keys: set[tuple[str, tuple[str, ...]]] = set()
        self._preload_specs: list[tuple[Path, list[str]]] = []
        try:
            self._start()
        except Exception:
            self._terminate_proc()
            self._tmp_dir.cleanup()
            raise
        atexit.register(self.close)

    def _start(self) -> None:
        self._loaded_ast_keys.clear()
        self._proc = subprocess.Popen(
            [
                "powershell",
                "-NoProfile",
                "-ExecutionPolicy",
                "Bypass",
                "-File",
                str(self._daemon_script),
            ],
            stdin=subprocess.PIPE,
            stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT,
            text=True,
            encoding="utf-8",
            errors="replace",
            bufsize=1,
        )

    def _ensure_started_and_preloaded(self) -> None:
        """プロセス未起動・異常終了・タイムアウト再起動時に起動およびプリロード済み AST 関数を再適用する。"""
        if self._proc is None or self._proc.poll() is not None:
            self._start()
        for ps1_path, function_names in list(self._preload_specs):
            key = (str(ps1_path.resolve()), tuple(sorted(function_names)))
            if key not in self._loaded_ast_keys:
                self._load_ast_functions_unlocked(ps1_path, function_names, record=False)

    def close(self) -> None:
        """常駐 PowerShell プロセスと一時ディレクトリを確実に終了・削除する。"""
        atexit.unregister(self.close)
        with self._lock:
            if self._closed:
                return
            self._closed = True
            self._terminate_proc()
            try:
                self._tmp_dir.cleanup()
            except OSError:
                pass

    def _terminate_proc(self) -> None:
        proc = self._proc
        self._proc = None
        if proc is None:
            return
        if proc.poll() is None:
            try:
                if proc.stdin is not None:
                    proc.stdin.write("__AE_EXIT__\n")
                    proc.stdin.flush()
                    proc.stdin.close()
                proc.wait(timeout=3)
            except Exception:
                _stop_process_tree(proc.pid)
                try:
                    proc.wait(timeout=3)
                except Exception:
                    pass
        if proc.stdin is not None and not proc.stdin.closed:
            try:
                proc.stdin.close()
            except Exception:
                pass
        if proc.stdout is not None and not proc.stdout.closed:
            try:
                proc.stdout.close()
            except Exception:
                pass
        self._loaded_ast_keys.clear()

    def _exec_mode(
        self,
        mode: str,
        ps_body: str,
        cwd: Path | None = None,
        timeout: int = 60,
    ) -> subprocess.CompletedProcess[str]:
        if mode != "preload":
            self._ensure_started_and_preloaded()
        elif self._proc is None or self._proc.poll() is not None:
            self._start()
        assert self._proc is not None and self._proc.stdin is not None and self._proc.stdout is not None

        token = uuid.uuid4().hex
        marker = f"__AE_PS_DONE_{token}__"
        script_file = self._work_dir / f"cmd_{token}.ps1"
        out_file = self._work_dir / f"out_{token}.txt"
        err_file = self._work_dir / f"err_{token}.txt"
        info_file = self._work_dir / f"info_{token}.txt"
        meta_file = self._work_dir / f"meta_{token}.json"

        wrapped_script = (
            "Set-StrictMode -Version Latest\n"
            "$ErrorActionPreference = 'Stop'\n"
            "$global:LASTEXITCODE = 0\n"
            f"{ps_body}\n"
        )
        script_file.write_text(wrapped_script, encoding="utf-8-sig", newline="\r\n")

        req_line = json.dumps(
            {
                "mode": mode,
                "token": token,
                "script_file": str(script_file),
                "cwd": str(cwd) if cwd is not None else "",
                "out_file": str(out_file),
                "err_file": str(err_file),
                "info_file": str(info_file),
                "meta_file": str(meta_file),
            },
            ensure_ascii=False,
        )

        def _wait_marker() -> None:
            assert self._proc is not None and self._proc.stdout is not None
            for line in self._proc.stdout:
                if marker in line:
                    return

        try:
            self._proc.stdin.write(req_line + "\n")
            self._proc.stdin.flush()

            reader = threading.Thread(target=_wait_marker, daemon=True)
            reader.start()
            reader.join(timeout=timeout)
            if reader.is_alive():
                self._terminate_proc()
                raise subprocess.TimeoutExpired(cmd="powershell-session", timeout=timeout)

            exit_code = 1
            if meta_file.is_file():
                try:
                    exit_code = int(json.loads(meta_file.read_text(encoding="utf-8")).get("exit_code", 1))
                except (ValueError, json.JSONDecodeError):
                    exit_code = 1

            stdout_text = _read_utf16_or_utf8(out_file)
            info_text = _read_utf16_or_utf8(info_file)
            stderr_text = _read_utf16_or_utf8(err_file)

            # 通常サブプロセスの stdout と同様、Write-Host 出力 (stream 6) も stdout へ合流する
            if info_text:
                if stdout_text and not stdout_text.endswith("\n"):
                    stdout_text += "\n"
                stdout_text += info_text

            return subprocess.CompletedProcess(
                args=["powershell-session"],
                returncode=exit_code,
                stdout=stdout_text,
                stderr=stderr_text,
            )
        finally:
            for temp_path in (script_file, out_file, err_file, info_file, meta_file):
                try:
                    temp_path.unlink(missing_ok=True)
                except OSError:
                    pass

    def _load_ast_functions_unlocked(
        self,
        ps1_path: Path,
        function_names: list[str],
        *,
        record: bool = True,
    ) -> None:
        resolved_path = ps1_path.resolve()
        key = (str(resolved_path), tuple(sorted(function_names)))
        if key in self._loaded_ast_keys:
            return
        names_literal = ", ".join(_ps_single_quote(name) for name in function_names)
        escaped_path = _ps_single_quote(str(resolved_path))
        load_body = (
            "$__tokens = $null\n"
            "$__errors = $null\n"
            f"$__ast = [System.Management.Automation.Language.Parser]::ParseFile({escaped_path}, [ref]$__tokens, [ref]$__errors)\n"
            'if ($__errors.Count -gt 0) { throw "Parse errors: $($__errors | Out-String)" }\n'
            f"$__targetNames = @({names_literal})\n"
            "$__funcs = $__ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and ($__targetNames -contains $n.Name) }, $false)\n"
            "foreach ($__f in $__funcs) {\n"
            "    $__globalDef = [regex]::Replace($__f.Extent.Text, '^\\s*function\\s+([^\\s{(]+)', 'function global:$1')\n"
            "    Invoke-Expression $__globalDef\n"
            "}\n"
        )
        res = self._exec_mode("preload", load_body, timeout=30)
        if res.returncode != 0:
            raise RuntimeError(f"AST preload failed for {ps1_path}: {res.stdout}\n{res.stderr}")
        self._loaded_ast_keys.add(key)
        if record:
            self._preload_specs.append((resolved_path, list(function_names)))

    def preload_ast_functions(self, ps1_path: Path, function_names: list[str]) -> None:
        """指定 .ps1 から AST 抽出した関数群を常駐セッションのグローバルスコープへ一度だけ定義する。"""
        with self._lock:
            self._load_ast_functions_unlocked(ps1_path, function_names, record=True)

    def run_command(self, script: str, cwd: Path | None, timeout: int = 60) -> subprocess.CompletedProcess[str]:
        """常駐セッション上で PowerShell スクリプトを分離スコープ実行する。"""
        with self._lock:
            return self._exec_mode("run", script, cwd=cwd, timeout=timeout)

    def run_ps1_file(
        self,
        script_path: Path,
        args: list[str],
        cwd: Path,
        timeout: int = 60,
    ) -> subprocess.CompletedProcess[str]:
        """常駐セッション上で指定 .ps1 を -File 相当の引数・カレントディレクトリで実行する。"""
        arg_str = _format_ps1_cli_args(args)
        invocation = f"& {_ps_single_quote(str(script_path))}" + (f" {arg_str}" if arg_str else "")
        with self._lock:
            return self._exec_mode("run", invocation, cwd=cwd, timeout=timeout)
