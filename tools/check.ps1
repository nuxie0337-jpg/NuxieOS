New-Item -ItemType Directory -Force shots | Out-Null
function Note($t) { $t | Add-Content shots/result.txt -Encoding utf8 }
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
Invoke-WebRequest https://github.com/nuxie0337-jpg/NuxieOS/releases/download/v0.8.0/NuxieOS-0.8.zip -OutFile release.zip -UseBasicParsing
Expand-Archive release.zip release
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class W {
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
}
public static class M {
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
  $bmp.Save("$PWD\shots\$name.png"); $g.Dispose(); $bmp.Dispose()
}
function Click($x, $y) { [M]::SetCursorPos($x, $y) | Out-Null; [M]::mouse_event(2,0,0,0,[UIntPtr]::Zero); [M]::mouse_event(4,0,0,0,[UIntPtr]::Zero); Start-Sleep 1 }
function RClick($x, $y) { [M]::SetCursorPos($x, $y) | Out-Null; [M]::mouse_event(8,0,0,0,[UIntPtr]::Zero); [M]::mouse_event(16,0,0,0,[UIntPtr]::Zero); Start-Sleep 1 }

$oobe = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\OOBE'
New-Item $oobe -Force | Out-Null
New-ItemProperty $oobe -Name DisablePrivacyExperience -Value 1 -PropertyType DWord -Force | Out-Null
function Calm { Get-Process WWAHost, UserOOBEBroker, CloudExperienceHostBroker, msoobe, wsl, WindowsTerminal, OpenConsole -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2 }

powershell -NoProfile -ExecutionPolicy Bypass -File release\Install.ps1 -Quiet -NoBrowser
Set-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon' AutoRestartShell 0
$exe = "$env:ProgramFiles\NuxieShell\NuxieShell.exe"
Note "installed: $((Get-Item $exe).VersionInfo.FileVersion)"
Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue
Start-Sleep 2
Start-Process $exe -ArgumentList '--shell'
Start-Sleep 15
Calm
Shot 01-desktop

# Desktop context menu
RClick 500 400
Shot 02-desktop-menu
Click 200 200

# Charmap for window-frame coloring
Start-Process charmap.exe
Start-Sleep 3
Calm
Shot 03-frame-color

# Explorer
$p1 = Start-Process $exe -ArgumentList '--app', 'explorer', 'C:\' -PassThru
Start-Sleep 6
Shot 04-explorer
Stop-Process -Id $p1.Id -Force -ErrorAction SilentlyContinue

# Settings: look, wallpaper/slides, sidebar, lock screen
$p2 = Start-Process $exe -ArgumentList '--app', 'settings' -PassThru
Start-Sleep 5
Shot 05-settings-look
Stop-Process -Id $p2.Id -Force -ErrorAction SilentlyContinue
$p3 = Start-Process $exe -ArgumentList '--app', 'settings', 'sidebar' -PassThru
Start-Sleep 5
Shot 06-settings-sidebar
Stop-Process -Id $p3.Id -Force -ErrorAction SilentlyContinue
$p4 = Start-Process $exe -ArgumentList '--app', 'settings', 'lock' -PassThru
Start-Sleep 5
Shot 07-settings-lock
Stop-Process -Id $p4.Id -Force -ErrorAction SilentlyContinue

# Network flyout
Click 870 757
Start-Sleep 1
Shot 08-network-menu
Click 500 300

# Floating sidebar + task manager
$p5 = Start-Process $exe -ArgumentList '--app', 'taskmgr' -PassThru
Start-Sleep 4
Shot 09-taskmgr
Stop-Process -Id $p5.Id -Force -ErrorAction SilentlyContinue

Note "done"
