@echo off
chcp 65001 >nul
setlocal
set "ROOT=%~dp0"
if not exist "%ROOT%launcher.ps1" (
  echo 找不到 launcher.ps1，请确认 U 盘文件完整。
  exit /b 1
)
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%ROOT%launcher.ps1" -Stop
if "%ERRORLEVEL%"=="0" echo 服务已停止，可以安全弹出 U 盘了。
exit /b 0
