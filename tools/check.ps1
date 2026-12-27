# Builds the shell, runs it in place of Explorer on a disposable runner and takes screenshots.
New-Item -ItemType Directory -Force shots | Out-Null
dotnet publish NuxieShell/NuxieShell.csproj -c Release -r win-x64 --self-contained true -o package/app 2>&1 | Tee-Object shots/build.log
if ($LASTEXITCODE) { throw 'Build failed' }
Copy-Item NuxieShell/Package/* package/ -Recurse
Get-ChildItem package -File | Where-Object Extension -in '.ps1','.txt' | ForEach-Object {
  $text = Get-Content $_.FullName -Raw -Encoding utf8
  Set-Content $_.FullName $text -Encoding utf8 -NoNewline
}
$oobe = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\OOBE'
New-Item $oobe -Force | Out-Null
New-ItemProperty $oobe -Name DisablePrivacyExperience -Value 1 -PropertyType DWord -Force | Out-Null
Get-Process WWAHost, UserOOBEBroker, CloudExperienceHostBroker, msoobe -ErrorAction SilentlyContinue | Stop-Process -Force
powershell -NoProfile -ExecutionPolicy Bypass -File package\Install.ps1 -Quiet
if ($LASTEXITCODE) { throw 'Install failed' }
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class W {
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, uint d, UIntPtr e);
}
'@
[W]::SetProcessDPIAware() | Out-Null
function Shot($name) {
  $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
  $bmp.Save("$PWD\shots\$name.png")
  $g.Dispose(); $bmp.Dispose()
}
function Key($vk, $up) { [W]::keybd_event($vk, 0, $up, [UIntPtr]::Zero) }
function Drag($x1, $y1, $x2, $y2) {
  [W]::SetCursorPos($x1, $y1) | Out-Null; Start-Sleep 1
  [W]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 300
  for ($i = 1; $i -le 10; $i++) {
    [W]::SetCursorPos($x1 + ($x2 - $x1) * $i / 10, $y1 + ($y2 - $y1) * $i / 10) | Out-Null
    [W]::mouse_event(1, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 100
  }
  [W]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep 3
}
Set-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon' AutoRestartShell 0
Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue
Start-Sleep 3
$exe = "$env:ProgramFiles\NuxieShell\NuxieShell.exe"
Start-Process $exe -ArgumentList '--shell'
Start-Sleep 25
function Calm { Get-Process wsl, WindowsTerminal, OpenConsole -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2 }
Calm
Key 0x5B 0; Key 0x44 0; Key 0x44 2; Key 0x5B 2
Start-Sleep 4
Shot desktop
"installed=$(Test-Path "$env:ProgramFiles\NuxieShell\Supermium\chrome.exe")" | Add-Content shots/apps.txt
Start-Process $exe -ArgumentList '--app', 'browser'
Start-Sleep 30
Calm
Shot browser-start
Get-ChildItem "$env:ProgramFiles\NuxieShell\Supermium\*.cmd" | ForEach-Object { "== $($_.Name)"; Get-Content $_.FullName } | Set-Content shots/supermium-cmd.txt
(New-Object -ComObject WScript.Shell).SendKeys('^t'); Start-Sleep 5
Shot browser-newtab
Start-Process $exe -ArgumentList '--app', 'browser', 'https://github.com/nuxie0337-jpg/NuxieOS'
Start-Sleep 20
Calm
Shot browser-site
"browser processes=$(@(Get-Process chrome -ErrorAction SilentlyContinue | Where-Object Path -like '*NuxieShell*').Count)" | Add-Content shots/apps.txt
$log = "$env:LOCALAPPDATA\NuxieShell\log.txt"
if (Test-Path $log) { Copy-Item $log shots/shell-log.txt }
