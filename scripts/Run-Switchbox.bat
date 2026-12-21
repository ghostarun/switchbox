@echo off
setlocal
title Switchbox Launcher

:: Check if .NET 10 Desktop Runtime (x64) is installed
dotnet --list-runtimes 2>nul | findstr /I "Microsoft.WindowsDesktop.App 10." >nul
if %errorlevel%==0 (
    start "" "%~dp0Switchbox.exe"
    exit /b 0
)

echo.
echo [Switchbox] .NET 10 Desktop Runtime (x64) is required and was not found.
echo Attempting automatic install via Windows winget (official Microsoft package)...
echo.

where winget >nul 2>nul
if %errorlevel%==0 (
    winget install --id Microsoft.DotNet.DesktopRuntime.10 --exact --accept-source-agreements --accept-package-agreements
    if %errorlevel%==0 (
        echo.
        echo [Switchbox] Runtime installed! Launching Switchbox...
        start "" "%~dp0Switchbox.exe"
        exit /b 0
    )
)

echo.
echo Could not auto-install via winget. Opening official Microsoft .NET 10 download page...
start "" "https://dotnet.microsoft.com/en-us/download/dotnet/10.0"
pause
exit /b 1
