@echo off
chcp 65001 >nul
if not exist "%~dp0app\NuxieShell.exe" (
  echo Здесь нет самой программы: это исходный код, а не готовый архив.
  echo Скачайте NuxieOS-*.zip из раздела Releases на GitHub и распакуйте целиком.
  pause
  exit /b 1
)
net session >nul 2>&1
if %errorlevel% neq 0 (
  powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
  exit /b
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install.ps1"
pause
