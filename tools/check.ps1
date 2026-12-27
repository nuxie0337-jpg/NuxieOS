New-Item -ItemType Directory -Force shots | Out-Null
dotnet publish NuxieShell/NuxieShell.csproj -c Release -r win-x64 --self-contained true -o package/app | Out-Null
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
powershell -NoProfile -ExecutionPolicy Bypass -File package\Install.ps1 -Quiet -NoBrowser
if ($LASTEXITCODE) { throw 'Install failed' }
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class W {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, uint d, UIntPtr e);
  [DllImport("user32.dll", EntryPoint="SystemParametersInfoW")] public static extern bool Spi(uint a, uint p, ref RECT r, uint f);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
  public static string Front() { var s = new System.Text.StringBuilder(200); GetWindowText(GetForegroundWindow(), s, 200); return s.ToString(); }
  public static string WorkArea() { var r = new RECT(); Spi(0x30, 0, ref r, 0); return r.L + "," + r.T + "," + r.R + "," + r.B; }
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
function Note($text) { $text | Add-Content shots/result.txt -Encoding utf8 }
function Mouse($f) { [W]::mouse_event($f, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 200 }
function Move-To($x, $y) { [W]::SetCursorPos($x, $y) | Out-Null; Mouse 1 }
function Click($x, $y) { Move-To $x $y; Mouse 2; Mouse 4; Start-Sleep 1 }
function RClick($x, $y) { Move-To $x $y; Mouse 8; Mouse 16; Start-Sleep 2 }
function Send($keys) { [System.Windows.Forms.SendKeys]::SendWait($keys); Start-Sleep 2 }
function Calm { Get-Process wsl, WindowsTerminal, OpenConsole -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2 }
$data = "$env:LOCALAPPDATA\NuxieShell"
function Set-Setting($values) {
  New-Item -ItemType Directory -Force $data | Out-Null
  $s = @{}
  if (Test-Path "$data\settings.json") { (Get-Content "$data\settings.json" -Raw | ConvertFrom-Json).PSObject.Properties | ForEach-Object { $s[$_.Name] = $_.Value } }
  $values.GetEnumerator() | ForEach-Object { $s[$_.Key] = $_.Value }
  $s | ConvertTo-Json | Set-Content "$data\settings.json" -Encoding ascii
  Start-Sleep 4
}
$desk = [Environment]::GetFolderPath('DesktopDirectory')
Remove-Item "$desk\*", "$env:PUBLIC\Desktop\*" -Recurse -Force -ErrorAction SilentlyContinue
'a','b','c' | ForEach-Object { "text $_" | Set-Content "$desk\$_.txt" }
New-Item -ItemType Directory C:\slides, C:\testdir, C:\testdir\sub | Out-Null
foreach ($c in 'Red','Green','Blue') {
  $bmp = New-Object System.Drawing.Bitmap 800, 600
  $g = [System.Drawing.Graphics]::FromImage($bmp); $g.Clear([System.Drawing.Color]::$c)
  $bmp.Save("C:\slides\$c.png"); Copy-Item "C:\slides\$c.png" C:\testdir; $g.Dispose(); $bmp.Dispose()
}
'find me' | Set-Content C:\testdir\sub\needle.txt
'hello' | Set-Content C:\testdir\readme.txt

Set-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon' AutoRestartShell 0
Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue
Start-Sleep 3
$exe = "$env:ProgramFiles\NuxieShell\NuxieShell.exe"
Start-Process $exe -ArgumentList '--shell'
Start-Sleep 20
Calm
Note "1 workarea default: $([W]::WorkArea())"
Shot 01-desktop

# Rubber band from empty desktop over every icon, then copy.
Move-To 420 690; Mouse 2; Move-To 200 300; Move-To 2 2; Shot 02-band; Mouse 4; Start-Sleep 1
[System.Windows.Forms.Clipboard]::Clear()
Send '^c'
function Clip-Names { ([System.Windows.Forms.Clipboard]::GetFileDropList() | ForEach-Object { Split-Path $_ -Leaf }) -join ' ' }
Note "2 rubber band + Ctrl+C: $(Clip-Names)"
Shot 03-selected
Note "2a foreground: $([W]::Front())"
function Clip-Names { ([System.Windows.Forms.Clipboard]::GetFileDropList() | ForEach-Object { Split-Path $_ -Leaf }) -join ' ' }
Send '^c'; Note "2b second Ctrl+C: $(Clip-Names)"
Send '^a'; Send '^c'; Note "2c Ctrl+A, Ctrl+C: $(Clip-Names)"
Click 142 120; Send '^c'; Note "2d click one icon, Ctrl+C: $(Clip-Names)"
Note "2e foreground: $([W]::Front())"
RClick 500 300; Shot 04-empty-menu; Send '{ESC}'
# Right click the first file icon (second column).
RClick 142 50; Shot 05-icon-menu; Send '{ESC}'
Calm; Click 142 50; Send '{DEL}'; Start-Sleep 2
Note "3 after Delete on one icon, desktop: $((Get-ChildItem $desk | ForEach-Object Name) -join ' ')"

Set-Setting @{ SlideFolder = 'C:\slides'; SlideSeconds = 0; SlidesAsWallpaper = $true }
Shot 06-slides
Set-Setting @{ SidebarLeft = $true }
Note "4 workarea sidebar left: $([W]::WorkArea())"
$charmap = Start-Process charmap -PassThru
Start-Sleep 5
Set-Setting @{ Accent = '#8B1E3F'; Tint = 110 }
Calm
Shot 07-left-accent-charmap
Set-Setting @{ SidebarFloating = $true; FloatX = 600; FloatY = 60; FloatHeight = 500 }
Note "5 workarea floating: $([W]::WorkArea())"
Shot 08-floating
# Drag the floating sidebar by its top strip.
Move-To 690 66; Mouse 2; Move-To 560 120; Move-To 450 150; Mouse 4; Start-Sleep 2
$s = Get-Content "$data\settings.json" -Raw | ConvertFrom-Json
Note "6 floating position after drag: $($s.FloatX),$($s.FloatY) (was 600,60)"
Stop-Process -Id $charmap.Id -Force -ErrorAction SilentlyContinue
Set-Setting @{ SidebarFloating = $false; SidebarLeft = $false; SlidesAsWallpaper = $false; Accent = '#1E2D5C'; Tint = 0 }
Note "7 workarea docked right again: $([W]::WorkArea())"

$p = Start-Process $exe -ArgumentList '--app', 'explorer', 'C:\testdir' -PassThru
Start-Sleep 8; Calm
Shot 09-explorer
function Names { (Get-ChildItem C:\testdir | ForEach-Object Name) -join ', ' }
RClick 256 293; Send '{DOWN 5}'; Send '{ENTER}'
Note "8a after compress: $(Names)"
RClick 256 316; Send '{DOWN 6}'; Send '{ENTER}'
Note "8b after extract: $(Names); inside: $((Get-ChildItem C:\testdir\readme -ErrorAction SilentlyContinue | ForEach-Object Name) -join ', ')"
Click 693 177; Click 256 270
Shot 17-preview
Click 560 177; Shot 18a-view-list
Click 545 216
Shot 18-icons
Click 929 487; Shot 19-next-slide
Send '^+n'
Send '{ENTER}'
Note "8 new folder by Ctrl+Shift+N: $((Get-ChildItem C:\testdir -Directory | ForEach-Object Name) -join ', ')"
Send '^t'
Send '^f'; Send 'needle{ENTER}'
Shot 10-explorer-tab-search
Note "9 explorer alive: $(-not $p.HasExited)"
Stop-Process -Id $p.Id -Force
$n = 11
foreach ($tab in 'look', 'wallpaper', 'sidebar', 'windows') {
  $p = Start-Process $exe -ArgumentList '--app', 'settings', $tab -PassThru
  Start-Sleep 6; Calm
  Shot "$n-settings-$tab"; $n++
  Note "10 settings $tab alive: $(-not $p.HasExited)"
  Stop-Process -Id $p.Id -Force
}
$before = [W]::WorkArea()
Set-Setting @{ SidebarFloating = $true; FloatX = 500; FloatY = 80; SidebarOnTop = $false; SlidesAsWallpaper = $true }
Get-Process NuxieShell | Stop-Process -Force; Start-Sleep 3
Start-Process $exe -ArgumentList '--shell'; Start-Sleep 15; Calm
Note "12 after restart, floating not on top: workarea $([W]::WorkArea()) (docked was $before)"
Shot 15-after-restart
# Slide buttons on the floating sidebar, then ZIP and preview in the explorer.
$p = Start-Process $exe -ArgumentList '--app', 'explorer', 'C:\testdir' -PassThru
Start-Sleep 8; Calm
Send '^a'
Shot 16-explorer-selected
Stop-Process -Id $p.Id -Force
Note "11 shell processes: $(@(Get-Process NuxieShell).Count)"
if (Test-Path "$data\log.txt") { Copy-Item "$data\log.txt" shots/shell-log.txt }
