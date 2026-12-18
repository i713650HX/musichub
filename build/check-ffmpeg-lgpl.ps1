# LGPL compliance gate for the FFmpeg binaries embedded in MusicHub v3.
# All messages are ASCII English only.
$ErrorActionPreference = 'Stop'

$resourceDir = Join-Path (Split-Path -Parent $PSScriptRoot) 'src/MusicPlayer.App/Resources'
$ffmpeg = Join-Path $resourceDir 'ffmpeg.exe'
$ffprobe = Join-Path $resourceDir 'ffprobe.exe'
$ffmpegHashFile = Join-Path $resourceDir 'ffmpeg.exe.sha256'
$ffprobeHashFile = Join-Path $resourceDir 'ffprobe.exe.sha256'

foreach ($f in @($ffmpeg, $ffprobe, $ffmpegHashFile, $ffprobeHashFile)) {
    if (-not (Test-Path -LiteralPath $f -PathType Leaf)) {
        Write-Output ('GATE FAIL: missing file: ' + $f)
        exit 1
    }
}

# Gate 1: no GPL / nonfree build flags on either binary.
foreach ($exe in @($ffmpeg, $ffprobe)) {
    $name = Split-Path -Leaf $exe
    $version = & $exe -version 2>&1 | Out-String
    if ($version -match '--enable-gpl(?:[^a-z0-9]|$)') {
        Write-Output ('GATE FAIL: ' + $name + ' has --enable-gpl')
        exit 1
    }
    if ($version -match '--enable-nonfree(?:[^a-z0-9]|$)') {
        Write-Output ('GATE FAIL: ' + $name + ' has --enable-nonfree')
        exit 1
    }
    if ($version -notmatch '--enable-version3') {
        Write-Output ('GATE WARN: ' + $name + ' has no --enable-version3 flag')
    }
    Write-Output ('GATE OK: ' + $name + ' has no --enable-gpl / --enable-nonfree')
}

# Gate 2: embedded binaries match their SHA256 sidecars byte for byte.
foreach ($pair in @(@($ffmpeg, $ffmpegHashFile), @($ffprobe, $ffprobeHashFile))) {
    $exe = $pair[0]
    $hashFile = $pair[1]
    $name = Split-Path -Leaf $exe
    $expected = ([System.IO.File]::ReadAllText($hashFile)).Trim().ToLowerInvariant()
    if ($expected -notmatch '^[0-9a-f]{64}$') {
        Write-Output ('GATE FAIL: bad SHA256 sidecar format: ' + (Split-Path -Leaf $hashFile))
        exit 1
    }
    $actual = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actual -ne $expected) {
        Write-Output ('GATE FAIL: SHA256 mismatch for ' + $name)
        Write-Output ('  expected: ' + $expected)
        Write-Output ('  actual:   ' + $actual)
        exit 1
    }
    Write-Output ('GATE OK: ' + $name + ' SHA256 = ' + $actual)
}

Write-Output 'GATE RESULT: PASS (LGPL-compatible FFmpeg binaries)'
exit 0
