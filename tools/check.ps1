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
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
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

# ---- Network and battery helpers directly, so the fallback paths (no Wi-Fi/no battery, which is
# exactly what this runner has) are confirmed before even looking at the UI. ----
Add-Type -Path package\app\NuxieShell.dll -ErrorAction SilentlyContinue
$asm = [System.Reflection.Assembly]::LoadFrom("$PWD\package\app\NuxieShell.dll")
$netType = $asm.GetType('NuxieShell.Network')
$status = $netType.GetMethod('Current').Invoke($null, $null)
Note "1 network status: wifiPresent=$($status.WifiPresent) wifiOn=$($status.WifiOn) ssid=$($status.Ssid) wiredUp=$($status.WiredUp) wiredName=$($status.WiredName)"
$batType = $asm.GetType('NuxieShell.Battery')
$bstatus = $batType.GetMethod('Current').Invoke($null, $null)
Note "2 battery status: present=$($bstatus.Present) percent=$($bstatus.Percent) charging=$($bstatus.Charging)"
$plan = $batType.GetMethod('ActivePlan').Invoke($null, $null)
Note "3 active power plan: $plan"

# ---- UI: install, launch, open both flyouts ----
powershell -NoProfile -ExecutionPolicy Bypass -File package\Install.ps1 -Quiet -NoBrowser
Set-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon' AutoRestartShell 0
$exe = "$env:ProgramFiles\NuxieShell\NuxieShell.exe"
Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue
Start-Sleep 2
Start-Process $exe -ArgumentList '--shell'
Start-Sleep 15
Calm
Shot 30-taskbar
Click 870 757
Start-Sleep 1
Shot 31-network-menu
Click 500 400
$set = Start-Process $exe -ArgumentList '--app', 'settings', 'taskbar' -PassThru
Start-Sleep 6
Shot 32-settings-taskbar
Stop-Process -Id $set.Id -Force -ErrorAction SilentlyContinue
Note "4 done"
