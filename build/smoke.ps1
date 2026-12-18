param(
    [Parameter(Mandatory=$true)][string]$ExePath,
    [int]$TimeoutMs = 15000
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $ExePath)) {
    Write-Output "SMOKE FAIL: exe not found: $ExePath"
    exit 2
}

$exe = (Resolve-Path -LiteralPath $ExePath).Path
Write-Output ("SMOKE EXE: " + $exe)
Write-Output ("SMOKE SIZE_BYTES: " + (Get-Item -LiteralPath $exe).Length)

$sw = [System.Diagnostics.Stopwatch]::StartNew()
$proc = Start-Process -FilePath $exe -PassThru
$procId = $proc.Id
Write-Output ("SMOKE PID: " + $procId)

$windowMs = -1
while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
    Start-Sleep -Milliseconds 100
    try { $proc.Refresh() } catch { }
    if ($proc.HasExited) {
        Write-Output ("SMOKE FAIL: process exited early, code=" + $proc.ExitCode + ", ms=" + $sw.ElapsedMilliseconds)
        exit 3
    }
    if ($proc.MainWindowHandle -ne [IntPtr]::Zero) {
        $windowMs = $sw.ElapsedMilliseconds
        break
    }
}

if ($windowMs -lt 0) {
    Write-Output "SMOKE FAIL: no main window within timeout"
    try { $proc.Kill() } catch { }
    exit 4
}

Write-Output ("SMOKE WINDOW_MS: " + $windowMs)
Write-Output ("SMOKE WINDOW_TITLE: " + $proc.MainWindowTitle)

# Check for outbound TCP connections owned by this process
$tcp = @(Get-NetTCPConnection -OwningProcess $procId -State Established -ErrorAction SilentlyContinue)
Write-Output ("SMOKE TCP_ESTABLISHED: " + $tcp.Count)
foreach ($c in $tcp) {
    Write-Output ("SMOKE TCP: " + $c.RemoteAddress + ":" + $c.RemotePort)
}

# Let it stay alive a few seconds to catch delayed crashes
Start-Sleep -Seconds 4
try { $proc.Refresh() } catch { }
if ($proc.HasExited) {
    Write-Output ("SMOKE FAIL: crashed after window shown, code=" + $proc.ExitCode)
    exit 5
}
Write-Output "SMOKE ALIVE_AFTER_4S: YES"
Write-Output ("SMOKE WS_MB: " + [math]::Round($proc.WorkingSet64 / 1MB, 1))
Write-Output ("SMOKE PRIVATE_MB: " + [math]::Round($proc.PrivateMemorySize64 / 1MB, 1))

# Close gracefully
$closed = $proc.CloseMainWindow()
if ($closed) {
    $proc.WaitForExit(8000) | Out-Null
}
if (-not $proc.HasExited) {
    try { $proc.Kill() } catch { }
    $proc.WaitForExit(5000) | Out-Null
}
Start-Sleep -Milliseconds 500
$zombie = Get-Process -Id $procId -ErrorAction SilentlyContinue
if ($null -ne $zombie) {
    Write-Output "SMOKE WARN: process still present after close (possible zombie)"
    try { Stop-Process -Id $procId -Force -ErrorAction SilentlyContinue } catch { }
} else {
    Write-Output "SMOKE ZOMBIE: NONE"
}

Write-Output "SMOKE RESULT: OK"
exit 0
