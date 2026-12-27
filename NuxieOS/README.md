# Nuxie OS Preview 0.4 — Midnight Aero

This package updates the Nuxie desktop prototype with the exact user-supplied 1923×1080 wallpaper,
a two-column Vista-inspired Start menu, the supplied three-state Start Orb, and a compact dark-glass taskbar.

## Included
- User wallpaper: `Assets/NuxieMidnightWallpaper.png` (original image, no edits).
- Start Orb states: normal / hover / pressed, from the supplied sprite.
- Start menu: two-column Vista-style layout matching the approved concept.
- Midnight Aero taskbar: full width, 66 DIP high, orb inset 10 DIP from the left, quick-launch icons,
  active desktop label, and right-aligned tray/clock.
- Nuxie Control Center and saved settings from Preview 0.3.
- Optional sidebar remains disabled by default.

## Memory-conscious choices
- The wallpaper is decoded once and shared between desktop and optional sidebar.
- The bitmap is frozen and loaded with `BitmapCacheOption.OnLoad`.
- Clock refresh interval is 30 seconds, not every second.
- No continuously running animations, video, or web content.
- Sidebar content is collapsed when disabled.

WPF itself has a non-trivial runtime memory footprint; this prototype is not a minimal native shell.
Actual RAM use must be measured on the target Nano11 machine.

## Build and run
Requirements: Windows 10/11 x64 and .NET 8 SDK.
```powershell
dotnet restore
dotnet build -c Release
dotnet run
```
Self-contained publish:
```powershell
dotnet publish -c Release -r win-x64 --self-contained true
```
Output: `bin/Release/net8.0-windows/win-x64/publish`.

## Important installation warning
This is a desktop application preview, not a finished replacement for Explorer.exe.
Do not replace the Winlogon shell, disable Explorer, or remove recovery components.
The project does not modify Windows version reporting, kernel files, or anti-cheat checks.
Keep the normal desktop available until a future native shell build has been tested with
a recovery route on the exact Nano11 installation.

## Next engineering work before shell replacement
- Native DWM composition and actual Aero glass blur.
- Proper window/task enumeration and activation.
- File manager and system settings modules.
- Multi-monitor, UAC, sleep/resume, task switching, and crash recovery testing.
- Measured RAM profiling on the user's actual device.


## Подробное руководство на русском
См. [`GUIDE_RU.md`](GUIDE_RU.md): системные требования, проверка .NET, сборка, публикация, первый запуск, настройка, необязательный автозапуск, ограничения совместимости и удаление.
