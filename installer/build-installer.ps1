param(
    [string]$DotnetExe = "dotnet",
    [string]$FfmpegExe = "ffmpeg.exe",
    [string]$IsccExe = "C:\Program Files (x86)\Inno Setup 6\ISCC.exe"
)

$ErrorActionPreference = "Stop"
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$projPath = Join-Path (Split-Path -Parent $scriptDir) "sourcecode\AudioWave.Player.csproj"
$publishDir = Join-Path $scriptDir "publish"
$issPath = Join-Path $scriptDir "AudioWavePlayer.iss"

Write-Host "[1/3] Publishing self-contained win-x64 Release build..." -ForegroundColor Cyan
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
& $DotnetExe publish $projPath -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true -p:DebugType=none -p:DebugSymbols=false -o $publishDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

Write-Host "[2/3] Bundling FFmpeg..." -ForegroundColor Cyan
$resolvedFfmpeg = if (Test-Path $FfmpegExe) { (Resolve-Path $FfmpegExe).Path } else { (Get-Command $FfmpegExe -ErrorAction SilentlyContinue).Source }
if (-not $resolvedFfmpeg -or -not (Test-Path $resolvedFfmpeg)) { throw "ffmpeg.exe not found (pass -FfmpegExe <path> or add FFmpeg to PATH)" }
$ffmpegDest = Join-Path $publishDir "ffmpeg"
New-Item -ItemType Directory -Force $ffmpegDest | Out-Null
Copy-Item $resolvedFfmpeg (Join-Path $ffmpegDest "ffmpeg.exe") -Force

Write-Host "[3/3] Compiling Inno Setup installer..." -ForegroundColor Cyan
& $IsccExe $issPath
if ($LASTEXITCODE -ne 0) { throw "ISCC failed with exit code $LASTEXITCODE" }

Write-Host "Done! Installer ready in $(Join-Path $scriptDir 'Output')" -ForegroundColor Green