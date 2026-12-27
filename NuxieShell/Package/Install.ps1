#Requires -RunAsAdministrator
param([switch]$Quiet)
$ErrorActionPreference = 'Stop'
$target = Join-Path $env:ProgramFiles 'NuxieShell'
$winlogon = 'HKCU:\Software\Microsoft\Windows NT\CurrentVersion\Winlogon'
$theme = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
$backup = 'HKCU:\Software\NuxieShell'

Write-Host "Пользователь: $env:USERDOMAIN\$env:USERNAME (оболочка заменится только для него)"
if (-not $Quiet) {
    if ((Read-Host 'Заменить интерфейс Windows на Nuxie? Введите ДА') -ne 'ДА') { Write-Host 'Отменено.'; exit 1 }
}

try {
    Enable-ComputerRestore -Drive "$env:SystemDrive\"
    Checkpoint-Computer -Description 'Before Nuxie Shell' -RestorePointType MODIFY_SETTINGS
    Write-Host 'Точка восстановления: готово (или уже есть свежая).'
} catch {
    Write-Warning "Точку восстановления создать не удалось: $($_.Exception.Message)"
    if (-not $Quiet -and (Read-Host 'Продолжить без неё? (ДА/НЕТ)') -ne 'ДА') { exit 1 }
}

New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item (Join-Path $PSScriptRoot 'app\*') $target -Recurse -Force
Copy-Item (Join-Path $PSScriptRoot 'Restore-Windows.cmd') $target -Force
Copy-Item (Join-Path $PSScriptRoot 'Uninstall.ps1') $target -Force

# Remember the current theme once, so that it can be put back.
if (-not (Test-Path $backup)) {
    New-Item $backup -Force | Out-Null
    foreach ($name in 'AppsUseLightTheme', 'SystemUsesLightTheme') {
        $value = (Get-ItemProperty $theme -Name $name -ErrorAction SilentlyContinue).$name
        if ($null -ne $value) { New-ItemProperty $backup -Name $name -Value $value -PropertyType DWord | Out-Null }
    }
}
New-Item $theme -Force -ErrorAction SilentlyContinue | Out-Null
foreach ($name in 'AppsUseLightTheme', 'SystemUsesLightTheme') {
    New-ItemProperty $theme -Name $name -Value 0 -PropertyType DWord -Force | Out-Null
}

if (-not (Test-Path $winlogon)) { New-Item $winlogon -Force | Out-Null }
New-ItemProperty $winlogon -Name Shell -PropertyType String -Force -Value "`"$target\NuxieShell.exe`" --shell" | Out-Null

Write-Host ''
Write-Host 'Готово. Выйдите из системы и войдите снова.'
Write-Host 'Вернуть Windows: Ctrl+Alt+Shift+E или Пуск -> стрелка у «Завершение работы» -> Стандартный Windows.'
