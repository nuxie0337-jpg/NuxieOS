#Requires -RunAsAdministrator
$target = Join-Path $env:ProgramFiles 'NuxieShell'
& "$env:ComSpec" /c "`"$target\Restore-Windows.cmd`""
Start-Sleep 2
Set-Location $env:TEMP
Remove-Item -LiteralPath $target -Recurse -Force
Remove-Item -LiteralPath 'HKCU:\Software\NuxieShell' -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath 'HKLM:\SOFTWARE\NuxieShell' -Recurse -Force -ErrorAction SilentlyContinue
Write-Host 'Nuxie удалён.'
