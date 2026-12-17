@echo off
REM Launcher for DesktopFence.
REM .NET 8 SDK/runtime is installed in the user profile (not system-wide),
REM so we point DOTNET_ROOT at it. Keep this file ASCII-only to avoid GBK issues.

set "DOTNET_ROOT=%USERPROFILE%\.dotnet"
set "EXE=%~dp0bin\Debug\net8.0-windows\DesktopFence.exe"

if not exist "%EXE%" (
    echo Executable not found: %EXE%
    echo Please build the project first, then run this script.
    pause
    exit /b 1
)

start "" "%EXE%"
