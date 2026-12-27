Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class I {
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern uint PrivateExtractIcons(string f, int i, int cx, int cy, IntPtr[] h, int[] id, uint n, uint fl);
  [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
}
'@
New-Item -ItemType Directory -Force icons | Out-Null
$files = 'imageres.dll','shell32.dll','main.cpl','mmsys.cpl','sysdm.cpl','timedate.cpl','powercfg.cpl','appwiz.cpl','ncpa.cpl','netshell.dll','devmgr.dll','themecpl.dll','powercpl.dll','accessibilitycpl.dll','usercpl.dll','mstsc.exe','cmd.exe','taskmgr.exe','notepad.exe','..\regedit.exe','..\explorer.exe','wmploc.dll','inetcpl.cpl','compstui.dll','wmp.dll','stobject.dll','shutdownux.dll','mmres.dll'
foreach ($f in $files) {
  $path = Join-Path "$env:SystemRoot\System32" $f
  $count = [I]::PrivateExtractIcons($path, 0, 0, 0, $null, $null, 0, 0)
  "$f $count" | Add-Content icons/list.txt
  if (-not $count) { continue }
  $name = Split-Path $f -Leaf
  for ($page = 0; $page * 100 -lt $count; $page++) {
    $bmp = New-Object System.Drawing.Bitmap 800, 700
    $g = [System.Drawing.Graphics]::FromImage($bmp); $g.Clear([System.Drawing.Color]::FromArgb(60,70,100))
    $font = New-Object System.Drawing.Font 'Segoe UI', 8
    for ($k = 0; $k -lt 100 -and $page*100+$k -lt $count; $k++) {
      $i = $page*100+$k; $h = [IntPtr[]]::new(1); $id = [int[]]::new(1)
      [void][I]::PrivateExtractIcons($path, $i, 48, 48, $h, $id, 1, 0)
      $x = ($k % 10)*80; $y = [math]::Floor($k/10)*70
      if ($h[0] -ne [IntPtr]::Zero) { $g.DrawIcon([System.Drawing.Icon]::FromHandle($h[0]), (New-Object System.Drawing.Rectangle ($x+16), $y, 48, 48)); [void][I]::DestroyIcon($h[0]) }
      $g.DrawString("$i", $font, [System.Drawing.Brushes]::White, ($x+30), ($y+50))
    }
    $bmp.Save("$PWD\icons\$name-$page.png"); $g.Dispose(); $bmp.Dispose()
  }
}
