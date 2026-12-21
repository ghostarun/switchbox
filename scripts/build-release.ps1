<#
.SYNOPSIS
  Build, test, audit, and publish CreepyVault portable single-file .exe + SHA256SUMS.txt.
  PowerShell 5.1 compatible. Blocks automatically if Overwatch, Valorant, or LoL is running.
#>
param(
  [string]$Version = ''
)

$ErrorActionPreference = 'Stop'

# 1. Hands-off while gaming preflight guard
$games = Get-Process -Name 'Overwatch','VALORANT-Win64-Shipping','VALORANT','League of Legends','LeagueClientUx' -ErrorAction SilentlyContinue
if ($games) {
  throw ('ABORTED: Active game detected -> ' + (($games | Select-Object -ExpandProperty ProcessName) -join ', '))
}

$RepoRoot = Split-Path -Parent $PSScriptRoot
$SrcProj = Join-Path $RepoRoot 'src\Switchbox\Switchbox.csproj'
if ([string]::IsNullOrWhiteSpace($Version)) {
  [xml]$projXml = Get-Content $SrcProj
  $Version = ($projXml.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1).Trim()
  if ([string]::IsNullOrWhiteSpace($Version)) { throw 'Could not read <Version> from Switchbox.csproj' }
}
$TestProj = Join-Path $RepoRoot 'tests\Switchbox.Tests\Switchbox.Tests.csproj'
$ReleaseDir = Join-Path $RepoRoot 'release'
$PublishTmp = Join-Path $RepoRoot 'artifacts\publish'

Write-Host '[1/4] Running security, crypto, and launcher test suite...' -ForegroundColor Cyan
dotnet run --project $TestProj -c Release
if ($LASTEXITCODE -ne 0) { throw "Tests failed with exit code $LASTEXITCODE" }

Write-Host '[2/4] Publishing portable single-file CreepyVault.exe (<1 MB)...' -ForegroundColor Cyan
if (Test-Path $PublishTmp) { Remove-Item -Recurse -Force $PublishTmp }
New-Item -ItemType Directory -Force -Path $ReleaseDir | Out-Null

dotnet publish $SrcProj -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true `
  -p:DebugType=none `
  -p:DebugSymbols=false `
  -o $PublishTmp
if ($LASTEXITCODE -ne 0) { throw "Publish failed with exit code $LASTEXITCODE" }

$ExeSrc = Join-Path $PublishTmp 'Switchbox.exe'
$ExeDst = Join-Path $ReleaseDir 'Switchbox.exe'
Copy-Item -Force $ExeSrc $ExeDst
Copy-Item -Force (Join-Path $RepoRoot 'scripts\Update-Switchbox.bat') (Join-Path $ReleaseDir 'Update-Switchbox.bat')

$ZipDst = Join-Path $ReleaseDir "Switchbox-v$Version-win-x64-portable.zip"
if (Test-Path $ZipDst) { Remove-Item -Force $ZipDst }

$StageDir = Join-Path $RepoRoot 'artifacts\zip-stage'
if (Test-Path $StageDir) { Remove-Item -Recurse -Force $StageDir }
New-Item -ItemType Directory -Force -Path $StageDir | Out-Null
Copy-Item -Force $ExeDst (Join-Path $StageDir 'Switchbox.exe')
Copy-Item -Force (Join-Path $RepoRoot 'scripts\Run-Switchbox.bat') (Join-Path $StageDir 'Run-Switchbox.bat')
Copy-Item -Force (Join-Path $RepoRoot 'scripts\Update-Switchbox.bat') (Join-Path $StageDir 'Update-Switchbox.bat')
Copy-Item -Force (Join-Path $RepoRoot 'README.md') (Join-Path $StageDir 'README.md')
Compress-Archive -Path (Join-Path $StageDir '*') -DestinationPath $ZipDst -Force

Write-Host '[3/4] Generating SHA256SUMS.txt...' -ForegroundColor Cyan
$shaLines = @()
foreach ($file in @($ExeDst, $ZipDst)) {
  $hash = (Get-FileHash -Path $file -Algorithm SHA256).Hash.ToLowerInvariant()
  $name = Split-Path -Leaf $file
  $shaLines += "$hash  $name"
}
$ShaPath = Join-Path $ReleaseDir 'SHA256SUMS.txt'
$utf8NoBom = [System.Text.UTF8Encoding]::new($false)
[System.IO.File]::WriteAllText($ShaPath, (($shaLines -join "`n") + "`n"), $utf8NoBom)

Write-Host '[4/4] Release summary:' -ForegroundColor Green
$exeSizeKb = [Math]::Round((Get-Item $ExeDst).Length / 1KB, 1)
$zipSizeKb = [Math]::Round((Get-Item $ZipDst).Length / 1KB, 1)
Write-Host ("  Switchbox.exe   : {0} KB" -f $exeSizeKb)
Write-Host ("  Portable ZIP    : {0} KB" -f $zipSizeKb)
Get-Content $ShaPath | ForEach-Object { Write-Host "  SHA256          : $_" }
