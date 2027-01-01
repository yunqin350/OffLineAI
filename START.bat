@echo off
chcp 65001 >nul
setlocal
set "ROOT=%~dp0"
if not exist "%ROOT%launcher.ps1" (
  echo 找不到 launcher.ps1，请确认 U 盘文件完整。
  pause
  exit /b 1
)
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%ROOT%launcher.ps1" %*
set "RC=%ERRORLEVEL%"
if not "%RC%"=="0" (
  echo.
  echo 启动未成功，错误码 %RC%。请查看 logs 目录下的日志，或阅读 docs 中的使用说明。
  pause
)
exit /b %RC%
