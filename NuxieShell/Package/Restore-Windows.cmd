@echo off
setlocal enabledelayedexpansion
rem Brings the standard Windows interface back for the current user.
reg delete "HKCU\Software\Microsoft\Windows NT\CurrentVersion\Winlogon" /v Shell /f >nul 2>&1
for %%N in (AppsUseLightTheme SystemUsesLightTheme) do (
  for /f "tokens=3" %%V in ('reg query HKCU\Software\NuxieShell /v %%N 2^>nul ^| find "%%N"') do (
    reg add HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize /v %%N /t REG_DWORD /d %%V /f >nul
  )
)
rem If this image was set up with -ForImage, Nuxie is also the machine-wide default: put that back too.
reg query "HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon" /v Shell 2>nul | find /i "NuxieShell.exe" >nul
if %errorlevel%==0 (
  net session >nul 2>&1
  if not %errorlevel%==0 (
    powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    exit /b
  )
  set "NUXIE_DEFAULT_SHELL=explorer.exe"
  for /f "tokens=3" %%V in ('reg query HKLM\SOFTWARE\NuxieShell /v DefaultShell 2^>nul ^| find "DefaultShell"') do set "NUXIE_DEFAULT_SHELL=%%V"
  reg add "HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon" /v Shell /t REG_SZ /d "!NUXIE_DEFAULT_SHELL!" /f >nul
  echo Оболочка по умолчанию для всех учётных записей тоже возвращена.
)
reg delete "HKLM\SOFTWARE\Policies\Microsoft\Windows\Personalization" /v LockScreenImage /f >nul 2>&1
taskkill /f /im NuxieShell.exe >nul 2>&1
start "" explorer.exe
echo Standard Windows shell restored.
