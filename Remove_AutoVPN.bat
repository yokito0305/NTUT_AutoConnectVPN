@echo off
setlocal
if not exist "%~dp0AutoVPN.exe" (
    echo AutoVPN.exe is missing. See README.md for manual removal.
    pause
    exit /b 1
)
start "" /d "%SystemRoot%" "%~dp0AutoVPN.exe" --remove
exit /b
