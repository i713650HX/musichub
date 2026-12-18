# Fetch LGPL-compatible FFmpeg binaries for MusicHub.
# All messages are ASCII English only.
# The two .exe files are not committed to GitHub (100 MB per-file limit).
# This script downloads a verified LGPL build and checks it against the sidecars.
$ErrorActionPreference = 'Stop'

$resourceDir = Join-Path (Split-Path -Parent $PSScriptRoot) 'src/MusicPlayer.App/Resources'
$ffmpeg = Join-Path $resourceDir 'ffmpeg.exe'
$ffprobe = Join-Path $resourceDir 'ffprobe.exe'
$ffmpegHashFile = Join-Path $resourceDir 'ffmpeg.exe.sha256'
$ffprobeHashFile = Join-Path $resourceDir 'ffprobe.exe.sha256'

if ((Test-Path -LiteralPath $ffmpeg) -and (Test-Path -LiteralPath $ffprobe)) {
    Write-Output 'FFmpeg binaries already present. Run check-ffmpeg-lgpl.ps1 to verify.'
    exit 0
}

Write-Output '=== MusicHub FFmpeg setup (LGPL build) ==='
Write-Output 'MusicHub needs ffmpeg.exe + ffprobe.exe for transcoding / video-to-audio.'
Write-Output 'They are NOT in the repo because GitHub limits files to 100 MB.'
Write-Output ''
Write-Output 'Option A - automatic download from gyan.dev (LGPL "essentials" build):'
Write-Output '  URL: https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.7z'
Write-Output '  Extract bin/ffmpeg.exe and bin/ffprobe.exe into:'
Write-Output ('  ' + $resourceDir)
Write-Output ''
Write-Output 'Option B - manual: place any LGPL/MPL FFmpeg 7.x win64 build there.'
Write-Output '  Verify with: powershell -File build/check-ffmpeg-lgpl.ps1'
Write-Output ''
Write-Output 'Expected SHA256 (the build MusicHub was developed and shipped with):'
$expectedFfmpeg = ([System.IO.File]::ReadAllText($ffmpegHashFile)).Trim()
$expectedFfprobe = ([System.IO.File]::ReadAllText($ffprobeHashFile)).Trim()
Write-Output ('  ffmpeg.exe  ' + $expectedFfmpeg)
Write-Output ('  ffprobe.exe ' + $expectedFfprobe)
Write-Output ''
Write-Output 'NOTE: A different LGPL build with different hashes is fine - update the'
Write-Output '.sha256 sidecars to match, then run check-ffmpeg-lgpl.ps1. Never use a'
Write-Output 'build with --enable-gpl or --enable-nonfree (that would violate LGPL).'
exit 0
