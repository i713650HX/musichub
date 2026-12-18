param(
    [Parameter(Mandatory=$true)][string]$ExePath
)
$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $ExePath).Path
$proc = Start-Process -FilePath $exe -PassThru
$procId = $proc.Id
$deadline = (Get-Date).AddSeconds(12)
while ((Get-Date) -lt $deadline) {
    Start-Sleep -Milliseconds 150
    try { $proc.Refresh() } catch { }
    if ($proc.MainWindowHandle -ne [IntPtr]::Zero) { break }
}
Start-Sleep -Seconds 2
$shared = @()
$tempExtract = @()
try {
    foreach ($m in $proc.Modules) {
        $p = $m.FileName
        if ($p -like '*\dotnet\shared\*') { $shared += $p }
        if ($p -like '*\.net\*') { $tempExtract += $p }
    }
} catch { Write-Output "MODULES_READ_WARN: $($_.Exception.Message)" }
Write-Output ("SHARED_FRAMEWORK_MODULES: " + $shared.Count)
foreach ($p in $shared) { Write-Output ("  SHARED: " + $p) }
Write-Output ("TEMP_EXTRACT_MODULES: " + $tempExtract.Count)
foreach ($p in ($tempExtract | Select-Object -First 6)) { Write-Output ("  TEMP: " + $p) }
try { $proc.CloseMainWindow() | Out-Null; $proc.WaitForExit(6000) | Out-Null } catch { }
if (-not $proc.HasExited) { try { $proc.Kill() } catch { } }
if ($shared.Count -eq 0) {
    Write-Output "CONTAINMENT: SELF_CONTAINED (no shared framework modules loaded)"
    exit 0
} else {
    Write-Output "CONTAINMENT: FRAMEWORK_DEPENDENT (shared framework modules detected)"
    exit 1
}
