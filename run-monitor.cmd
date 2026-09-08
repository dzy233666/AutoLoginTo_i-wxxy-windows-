@echo off
chcp 65001 >nul
echo Running monitor in foreground. Close this window or press Ctrl+C to stop.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0monitor.ps1"
pause
