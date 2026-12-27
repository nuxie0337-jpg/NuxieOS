@echo off
rem Brings the standard Windows interface back. Administrator rights are not needed.
reg delete "HKCU\Software\Microsoft\Windows NT\CurrentVersion\Winlogon" /v Shell /f >nul 2>&1
for %%N in (AppsUseLightTheme SystemUsesLightTheme) do (
  for /f "tokens=3" %%V in ('reg query HKCU\Software\NuxieShell /v %%N 2^>nul ^| find "%%N"') do (
    reg add HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize /v %%N /t REG_DWORD /d %%V /f >nul
  )
)
taskkill /f /im NuxieShell.exe >nul 2>&1
start "" explorer.exe
echo Standard Windows shell restored.
