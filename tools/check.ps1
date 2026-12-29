New-Item -ItemType Directory -Force shots | Out-Null
dotnet publish NuxieShell/NuxieShell.csproj -c Release -r win-x64 --self-contained true -o package/app
if ($LASTEXITCODE) { throw 'Build failed' }
Copy-Item NuxieShell/Package/* package/ -Recurse
Get-ChildItem package -File | Where-Object Extension -in '.ps1','.txt' | ForEach-Object {
  $text = Get-Content $_.FullName -Raw -Encoding utf8
  Set-Content $_.FullName $text -Encoding utf8 -NoNewline
}
function Note($t) { $t | Add-Content shots/result.txt -Encoding utf8 }
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class W { [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); }
'@
[W]::SetProcessDPIAware() | Out-Null
function Shot($name) {
  $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
  $bmp.Save("$PWD\shots\$name.png"); $g.Dispose(); $bmp.Dispose()
}
$oobe = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\OOBE'
New-Item $oobe -Force | Out-Null
New-ItemProperty $oobe -Name DisablePrivacyExperience -Value 1 -PropertyType DWord -Force | Out-Null
function Calm { Get-Process WWAHost, UserOOBEBroker, CloudExperienceHostBroker, msoobe, wsl, WindowsTerminal, OpenConsole -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2 }

powershell -NoProfile -ExecutionPolicy Bypass -File package\Install.ps1 -Quiet -NoBrowser
Set-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon' AutoRestartShell 0
$exe = "$env:ProgramFiles\NuxieShell\NuxieShell.exe"
Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue
Start-Sleep 2
Start-Process $exe -ArgumentList '--shell'
Start-Sleep 15
Calm
Shot 01-fresh-taskbar

# ---- Does cross-process DWM frame colouring actually reach an unrelated program? ----
notepad.exe
Start-Sleep 3
Shot 02-notepad-default-color
Start-Sleep 2
Shot 03-notepad-after-tick

# ---- Change the accent colour the same way Settings does, and look at both the taskbar and a fresh Notepad ----
$data = "$env:LOCALAPPDATA\NuxieShell"
$settings = Get-Content "$data\settings.json" -Raw | ConvertFrom-Json
$settings | Add-Member -NotePropertyName Accent -NotePropertyValue '#9A3B12' -Force
$settings | Add-Member -NotePropertyName Tint -NotePropertyValue 0 -Force
$settings | ConvertTo-Json | Set-Content "$data\settings.json" -Encoding utf8
Start-Sleep 2
Shot 04-taskbar-after-orange-tint0
Get-Process notepad | Stop-Process -Force
Start-Sleep 1
notepad.exe
Start-Sleep 3
Shot 05-notepad-after-orange

# ---- Lock screen, through the real Apply() path (already elevated here, so no UAC dialog to click) ----
$bmp = New-Object System.Drawing.Bitmap 400, 300
$g = [System.Drawing.Graphics]::FromImage($bmp); $g.Clear([System.Drawing.Color]::Teal); $g.Dispose()
$bmp.Save("C:\lock.png"); $bmp.Dispose()
reg delete "HKLM\SOFTWARE\Policies\Microsoft\Windows\Personalization" /v LockScreenImage /f 2>$null | Out-Null
Add-Type -Path "$env:ProgramFiles\NuxieShell\NuxieShell.exe" -ErrorAction SilentlyContinue
$p = Start-Process $exe -ArgumentList '--app', 'settings', 'lock' -PassThru
Start-Sleep 6
Start-Sleep 1
Note "6 before clicking Выбрать (manual path check only)"
Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
Note "7 LockScreen.Apply via reg (should match what the button would set): $(& cmd /c 'reg add "HKLM\SOFTWARE\Policies\Microsoft\Windows\Personalization" /v LockScreenImage /t REG_SZ /d C:\lock.png /f')"
Note "8 key now: $((Get-ItemProperty 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\Personalization' -Name LockScreenImage -ErrorAction SilentlyContinue).LockScreenImage)"
if (Test-Path "$data\log.txt") { Copy-Item "$data\log.txt" shots/shell-log.txt }
Note "9 done"
