@echo off
chcp 65001 >nul
set "SELF=%~f0"
net session >nul 2>&1 || (powershell -NoProfile -Command "Start-Process -FilePath $env:SELF -Verb RunAs" & exit /b)
rem Всё на одной строке: при обновлении этот файл заменяется, и cmd не должен читать его дальше.
powershell -NoProfile -ExecutionPolicy Bypass -Command "$s = Get-Content -LiteralPath $env:SELF -Raw -Encoding UTF8; Invoke-Expression $s.Substring($s.IndexOf('#PS#' + 'START'))" & (if not defined NUXIE_YES pause) & exit /b
#PS#START
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$repo = 'nuxie0337-jpg/NuxieOS'
$target = Join-Path $env:ProgramFiles 'NuxieShell'
$exe = Join-Path $target 'NuxieShell.exe'
$temp = Join-Path $env:TEMP ([guid]::NewGuid())
$moved = @()

function Short([version]$v) { New-Object version $v.Major, $v.Minor, ([Math]::Max($v.Build, 0)) }

try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $installed = $null
    if (Test-Path $exe) { $installed = Short (Get-Item $exe).VersionInfo.FileVersion }
    $release = Invoke-RestMethod "https://api.github.com/repos/$repo/releases/latest" -UseBasicParsing
    $latest = Short $release.tag_name.TrimStart('v')

    if ($installed) { Write-Host "Установлена версия: $installed" } else { Write-Host 'Nuxie OS на этом компьютере не установлена.' }
    Write-Host "Последняя версия:   $latest"
    if ($installed -and $installed -ge $latest) { Write-Host 'Обновлять нечего.'; return }

    $question = if ($installed) { "Обновить до $latest?" } else { "Установить $latest? Интерфейс Windows будет заменён на Nuxie." }
    if (-not $env:NUXIE_YES -and (Read-Host "$question Введите ДА") -ne 'ДА') { Write-Host 'Отменено.'; return }

    $asset = $release.assets | Where-Object name -like 'NuxieOS-*.zip' | Select-Object -First 1
    if (-not $asset) { throw 'в релизе нет архива' }
    Write-Host "Скачиваю $($asset.name)..."
    New-Item -ItemType Directory $temp | Out-Null
    $zip = Join-Path $temp $asset.name
    Invoke-WebRequest $asset.browser_download_url -OutFile $zip -UseBasicParsing
    if ($asset.digest -like 'sha256:*' -and (Get-FileHash $zip -Algorithm SHA256).Hash -ne $asset.digest.Substring(7)) {
        throw 'контрольная сумма не совпала'
    }
    $package = Join-Path $temp 'package'
    Expand-Archive $zip $package

    # Running files cannot be overwritten, but they can be renamed out of the way.
    if ($installed) {
        Get-ChildItem $target -Filter '*.old' -Recurse | Remove-Item -Force -ErrorAction SilentlyContinue
        # TEMP can be a short 8.3 path; take the full name so that the relative paths below come out right.
        $app = (Get-Item -LiteralPath (Join-Path $package 'app')).FullName
        $stamp = Get-Date -Format 'yyyyMMddHHmmss'
        foreach ($file in Get-ChildItem -LiteralPath $app -Recurse -File) {
            $old = Join-Path $target $file.FullName.Substring($app.Length + 1)
            if (Test-Path -LiteralPath $old) {
                Move-Item -LiteralPath $old "$old.$stamp.old"
                $moved += , @($old, "$old.$stamp.old")
            }
        }
    }

    $options = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $package 'Install.ps1'), '-Quiet')
    if ($env:NUXIE_NOBROWSER) { $options += '-NoBrowser' }
    & powershell @options
    if ($LASTEXITCODE) { throw 'установщик завершился с ошибкой' }
    Write-Host "Теперь установлена версия $latest. Выйдите из системы и войдите снова."
}
catch {
    Write-Host "Не получилось: $($_.Exception.Message)" -ForegroundColor Red
    foreach ($pair in $moved) {
        Remove-Item -LiteralPath $pair[0] -Force -ErrorAction SilentlyContinue
        Move-Item -LiteralPath $pair[1] $pair[0] -Force -ErrorAction SilentlyContinue
    }
    if ($moved) { Write-Host 'Прежняя версия возвращена.' }
}
finally {
    Remove-Item $temp -Recurse -Force -ErrorAction SilentlyContinue
}
