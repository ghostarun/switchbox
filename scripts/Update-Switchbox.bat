@echo off
setlocal
title Switchbox Updater (Separate from Offline App)
echo ============================================================
echo  Switchbox Standalone Updater (ghostarun/switchbox)
echo  Note: Switchbox.exe itself is 100%% offline / zero-network.
echo  This separate script fetches the latest GitHub Release and
echo  verifies its SHA-256 checksum before replacing Switchbox.exe.
echo ============================================================
echo.

powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$ErrorActionPreference = 'Stop'; ^
   $dir = '%~dp0'.TrimEnd('\'); ^
   $tmp = Join-Path $env:TEMP ('switchbox-update-' + [guid]::NewGuid().ToString('N')); ^
   New-Item -ItemType Directory -Path $tmp -Force | Out-Null; ^
   try { ^
     if (Get-Command gh -ErrorAction SilentlyContinue) { ^
       Write-Host 'Downloading latest release via GitHub CLI...' -ForegroundColor Cyan; ^
       gh release download --repo ghostarun/switchbox -p 'Switchbox.exe' -p 'SHA256SUMS.txt' -D $tmp; ^
       if ($LASTEXITCODE -ne 0) { throw 'gh release download failed.' } ^
     } else { ^
       Write-Host 'Checking latest public release on GitHub...' -ForegroundColor Cyan; ^
       $rel = Invoke-RestMethod 'https://api.github.com/repos/ghostarun/switchbox/releases/latest' -Headers @{ 'User-Agent' = 'Switchbox-Updater' }; ^
       $exeAsset = $rel.assets | Where-Object { $_.name -eq 'Switchbox.exe' } | Select-Object -First 1; ^
       $shaAsset = $rel.assets | Where-Object { $_.name -eq 'SHA256SUMS.txt' } | Select-Object -First 1; ^
       if (-not $exeAsset -or -not $shaAsset) { throw 'Release assets not found (if repo is private, install GitHub CLI: winget install GitHub.cli).' } ^
       Write-Host ('Downloading ' + $rel.tag_name + '...') -ForegroundColor Cyan; ^
       Invoke-WebRequest -Uri $exeAsset.browser_download_url -OutFile (Join-Path $tmp 'Switchbox.exe'); ^
       Invoke-WebRequest -Uri $shaAsset.browser_download_url -OutFile (Join-Path $tmp 'SHA256SUMS.txt'); ^
     } ^
     $expected = (Get-Content (Join-Path $tmp 'SHA256SUMS.txt') | Where-Object { $_ -match 'Switchbox\.exe$' } | Select-Object -First 1).Split(' ')[0].Trim().ToLowerInvariant(); ^
     $actual = (Get-FileHash (Join-Path $tmp 'Switchbox.exe') -Algorithm SHA256).Hash.ToLowerInvariant(); ^
     if ($expected -ne $actual) { throw ('SHA-256 MISMATCH! Expected ' + $expected + ', got ' + $actual) } ^
     Write-Host ('SHA-256 verified: ' + $actual) -ForegroundColor Green; ^
     Get-Process -Name 'Switchbox' -ErrorAction SilentlyContinue | Stop-Process -Force; ^
     Start-Sleep -Milliseconds 300; ^
     Copy-Item -Force (Join-Path $tmp 'Switchbox.exe') (Join-Path $dir 'Switchbox.exe'); ^
     Write-Host 'Updated Switchbox.exe successfully! Launching...' -ForegroundColor Green; ^
     Start-Process (Join-Path $dir 'Switchbox.exe'); ^
   } finally { ^
     Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue; ^
   }"

if errorlevel 1 (
  echo.
  echo Update failed. Press any key to close...
  pause >nul
)
