New-Item -ItemType Directory -Force shots | Out-Null
dotnet publish NuxieShell/NuxieShell.csproj -c Release -r win-x64 --self-contained true -o package/app | Out-Null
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
public static class W {
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
}
'@
[W]::SetProcessDPIAware() | Out-Null
function Shot($name) {
  $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
  $bmp.Save("$PWD\shots\$name.png"); $g.Dispose(); $bmp.Dispose()
}
function Mouse($f) { Add-Type -AssemblyName System.Windows.Forms; [System.Windows.Forms.Cursor]::Position = [System.Windows.Forms.Cursor]::Position }
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class M {
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, uint d, UIntPtr e);
}
'@
function Click($x, $y) { [M]::SetCursorPos($x, $y) | Out-Null; [M]::mouse_event(2,0,0,0,[UIntPtr]::Zero); [M]::mouse_event(4,0,0,0,[UIntPtr]::Zero); Start-Sleep 1 }
$oobe = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\OOBE'
New-Item $oobe -Force | Out-Null
New-ItemProperty $oobe -Name DisablePrivacyExperience -Value 1 -PropertyType DWord -Force | Out-Null
function Calm { Get-Process WWAHost, UserOOBEBroker, CloudExperienceHostBroker, msoobe, wsl, WindowsTerminal, OpenConsole -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2 }
function Drag($x1,$y1,$x2,$y2) {
  [M]::SetCursorPos($x1,$y1) | Out-Null; [M]::mouse_event(2,0,0,0,[UIntPtr]::Zero); Start-Sleep -Milliseconds 150
  for ($i=1; $i -le 6; $i++) { [M]::SetCursorPos($x1+($x2-$x1)*$i/6, $y1+($y2-$y1)*$i/6) | Out-Null; Start-Sleep -Milliseconds 40 }
  [M]::mouse_event(4,0,0,0,[UIntPtr]::Zero); Start-Sleep 1
}

# ---- 1: -ForImage must refuse without the exact phrase, quietly or not ----
powershell -NoProfile -ExecutionPolicy Bypass -File package\Install.ps1 -Quiet -ForImage *> shots/forimage-noconfirm.txt
Note "1 -ForImage without -Confirm, exit code: $LASTEXITCODE"
Note "1b HKLM shell untouched: $((Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon' -Name Shell -ErrorAction SilentlyContinue).Shell)"

# ---- 2: a plain Install.cmd call never has -ForImage, so it can never trigger it; install for just this user ----
powershell -NoProfile -ExecutionPolicy Bypass -File package\Install.ps1 -Quiet -NoBrowser
if ($LASTEXITCODE) { throw 'Install failed' }
Note "2 HKLM shell after ordinary install: $((Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon' -Name Shell -ErrorAction SilentlyContinue).Shell)"
Note "2b HKCU shell: $((Get-ItemProperty 'HKCU:\Software\Microsoft\Windows NT\CurrentVersion\Winlogon' -Name Shell -ErrorAction SilentlyContinue).Shell)"
powershell -NoProfile -ExecutionPolicy Bypass -File "$env:ProgramFiles\NuxieShell\Uninstall.ps1" *> $null

# ---- 3: -ForImage with the right phrase sets HKLM for everyone, and remembers the old default ----
powershell -NoProfile -ExecutionPolicy Bypass -File package\Install.ps1 -Quiet -NoBrowser -ForImage -Confirm 'ДА, ЭТО ДЛЯ ISO-СБОРКИ'
if ($LASTEXITCODE) { throw 'Image install failed' }
Note "3 HKLM shell after -ForImage: $((Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon' -Name Shell).Shell)"
Note "3b remembered default: $((Get-ItemProperty 'HKLM:\SOFTWARE\NuxieShell' -Name DefaultShell).DefaultShell)"
Note "3c HKCU shell (should be empty, not set per-user): $((Get-ItemProperty 'HKCU:\Software\Microsoft\Windows NT\CurrentVersion\Winlogon' -Name Shell -ErrorAction SilentlyContinue).Shell)"
$restoreOutput = & "$env:ProgramFiles\NuxieShell\Restore-Windows.cmd" 2>&1
Start-Sleep 2
Note "4 Restore-Windows.cmd output: $($restoreOutput -join ' | ')"
Note "4b HKLM shell after Restore-Windows.cmd: $((Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon' -Name Shell).Shell)"

# ---- 5: lock screen + jiggle, in a normal per-user install ----
Set-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon' AutoRestartShell 0
powershell -NoProfile -ExecutionPolicy Bypass -File package\Install.ps1 -Quiet -NoBrowser
Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue
Start-Sleep 3
$data = "$env:LOCALAPPDATA\NuxieShell"
New-Item -ItemType Directory -Force $data | Out-Null
'{"WindowJiggle": true}' | Set-Content "$data\settings.json" -Encoding ascii
$bmp = New-Object System.Drawing.Bitmap 400, 300
$g = [System.Drawing.Graphics]::FromImage($bmp); $g.Clear([System.Drawing.Color]::Teal); $g.Dispose()
$bmp.Save("C:\lock.png"); $bmp.Dispose()
$exe = "$env:ProgramFiles\NuxieShell\NuxieShell.exe"
Start-Process $exe -ArgumentList '--shell'
Start-Sleep 18
Calm
$p = Start-Process $exe -ArgumentList '--app', 'explorer', 'C:\' -PassThru
Start-Sleep 8
Shot 20-before-jiggle
Drag 60 16 400 90
Shot 21-mid-jiggle
Start-Sleep 1
Shot 22-after-settle
Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue

reg add "HKLM\SOFTWARE\Policies\Microsoft\Windows\Personalization" /v LockScreenImage /t REG_SZ /d C:\lock.png /f | Out-Null
Note "6 lock screen key before clearing: $((Get-ItemProperty 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\Personalization' -Name LockScreenImage -ErrorAction SilentlyContinue).LockScreenImage)"
$p = Start-Process $exe -ArgumentList '--app', 'settings', 'lock' -PassThru
Start-Sleep 6
Shot 23-settings-lock
Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
if (Test-Path "$data\log.txt") { Copy-Item "$data\log.txt" shots/shell-log.txt }
