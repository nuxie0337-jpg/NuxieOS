#Requires -RunAsAdministrator
param([switch]$Quiet, [switch]$NoBrowser, [switch]$ForImage, [string]$Confirm = '')
$ErrorActionPreference = 'Stop'
$target = Join-Path $env:ProgramFiles 'NuxieShell'
$theme = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
$backup = 'HKCU:\Software\NuxieShell'

# -ForImage makes Nuxie the default shell for every account on this machine (current user,
# every existing one, and any created later) instead of just the person running the installer.
# That is meant for a from-scratch Windows image you are building yourself (an unattended
# install or a custom ISO), not for someone else's running computer, so it needs a second,
# explicit, typed confirmation beyond -Quiet -- a plain double-click of Install.cmd can never
# reach it, since Install.cmd never passes -ForImage.
$phrase = 'ДА, ЭТО ДЛЯ ISO-СБОРКИ'
$allUsers = $false
if ($ForImage) {
    if ($Confirm -ne $phrase) {
        Write-Host 'Режим -ForImage делает Nuxie оболочкой по умолчанию для ВСЕХ учётных записей компьютера -- нынешней, уже существующих и будущих, -- а не только для вас. Это для сборки собственного образа Windows, а не для чужого компьютера.'
        if ($Quiet) { Write-Host "Без интерактивного ввода передайте также -Confirm '$phrase'."; exit 1 }
        if ((Read-Host "Наберите в точности: $phrase") -ne $phrase) { Write-Host 'Отменено.'; exit 1 }
    }
    $allUsers = $true
}
$winlogon = if ($allUsers) { 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon' } else { 'HKCU:\Software\Microsoft\Windows NT\CurrentVersion\Winlogon' }

if ($allUsers) { Write-Host 'Устанавливается для ВСЕХ пользователей этого образа/компьютера.' }
else { Write-Host "Пользователь: $env:USERDOMAIN\$env:USERNAME (оболочка заменится только для него)" }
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
Copy-Item (Join-Path $PSScriptRoot 'Update.cmd') $target -Force
Copy-Item (Join-Path $PSScriptRoot 'BrowserExt') $target -Recurse -Force

# Nuxie Browser: the official Supermium release, checked against its published SHA-256.
if (-not $NoBrowser -and -not (Test-Path (Join-Path $target 'Supermium\chrome.exe'))) {
    $url = 'https://github.com/win32ss/supermium/releases/download/v150-r4/supermium_150_64_nonsetup.zip'
    $hash = '0012EEBEBD28308D1B188EA0E10B0AE6E52CE5C8EC56039C26E4383E9AEE63A9'
    $temp = Join-Path $env:TEMP ([guid]::NewGuid())
    try {
        Write-Host 'Скачиваю браузер (около 180 МБ)...'
        New-Item -ItemType Directory $temp | Out-Null
        $zip = Join-Path $temp 'supermium.zip'
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        $ProgressPreference = 'SilentlyContinue'
        Invoke-WebRequest $url -OutFile $zip -UseBasicParsing
        if ((Get-FileHash $zip -Algorithm SHA256).Hash -ne $hash) { throw 'контрольная сумма не совпала' }
        Expand-Archive $zip $temp
        Copy-Item (Join-Path $temp 'Supermium') $target -Recurse -Force
    } catch {
        Write-Warning "Браузер не установлен: $($_.Exception.Message). Остальное установится без него."
    } finally {
        Remove-Item $temp -Recurse -Force -ErrorAction SilentlyContinue
    }
}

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

if ($allUsers) {
    # Keeps whatever this image shipped with (normally explorer.exe) so Restore-Windows.cmd
    # and Uninstall.ps1 can put the machine-wide default back, same as the per-user backup above.
    $machineBackup = 'HKLM:\SOFTWARE\NuxieShell'
    if (-not (Test-Path $machineBackup)) {
        New-Item $machineBackup -Force | Out-Null
        $previous = (Get-ItemProperty $winlogon -Name Shell -ErrorAction SilentlyContinue).Shell
        if (-not $previous) { $previous = 'explorer.exe' }
        New-ItemProperty $machineBackup -Name DefaultShell -PropertyType String -Value $previous | Out-Null
    }
}
if (-not (Test-Path $winlogon)) { New-Item $winlogon -Force | Out-Null }
New-ItemProperty $winlogon -Name Shell -PropertyType String -Force -Value "`"$target\NuxieShell.exe`" --shell" | Out-Null

Write-Host ''
Write-Host 'Готово. Выйдите из системы и войдите снова.'
Write-Host 'Вернуть Windows: Ctrl+Alt+Shift+E или Пуск -> стрелка у «Завершение работы» -> Стандартный Windows.'
