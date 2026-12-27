New-Item -ItemType Directory -Force shots | Out-Null
function Note($t) { $t | Add-Content shots/result.txt -Encoding utf8 }
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
Invoke-WebRequest https://github.com/nuxie0337-jpg/NuxieOS/releases/download/v0.6.0/NuxieOS-0.6.zip -OutFile old.zip -UseBasicParsing
Expand-Archive old.zip old
powershell -NoProfile -ExecutionPolicy Bypass -File old\Install.ps1 -Quiet -NoBrowser
$exe = "$env:ProgramFiles\NuxieShell\NuxieShell.exe"
Note "1 installed: $((Get-Item $exe).VersionInfo.FileVersion)"
Start-Process $exe -ArgumentList '--shell'
Start-Sleep 15
Note "2 old shell processes: $(@(Get-Process NuxieShell).Count)"
$ErrorActionPreference = 'Continue'
Note "TEMP: $env:TEMP"
$env:NUXIE_YES = '1'; $env:NUXIE_NOBROWSER = '1'
$copy = "$env:TEMP\папка с пробелом (1)"
New-Item -ItemType Directory $copy | Out-Null
Copy-Item NuxieShell\Package\Update.cmd $copy
[Console]::OutputEncoding = [Text.Encoding]::UTF8
Note "3 first run:"; Note (& cmd /c "`"$copy\Update.cmd`"" 2>&1)
Note "4 installed: $((Get-Item $exe).VersionInfo.FileVersion); processes alive: $(@(Get-Process NuxieShell -ErrorAction SilentlyContinue).Count)"
Note "5 second run:"; Note (& cmd /c "`"$copy\Update.cmd`"" 2>&1)
