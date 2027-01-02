using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows.Media;

namespace NuxieShell;

// Everything the user can change. The shell watches the file, so edits made by the
// settings program apply at once.
public sealed class Settings
{
    // Panels
    public double BarHeight { get; set; } = 46;
    public bool TaskLabels { get; set; } = true;
    public bool ClockSeconds { get; set; }

    // Sidebar. Dock: programs leave room for it, like the taskbar. Window: it floats and can be moved.
    public bool Sidebar { get; set; } = true;
    public double SidebarWidth { get; set; } = 190;
    public bool SidebarLeft { get; set; }
    public bool SidebarFloating { get; set; }
    public bool SidebarOnTop { get; set; } = true;
    public double FloatX { get; set; } = -1;
    public double FloatY { get; set; } = 40;
    public double FloatHeight { get; set; } = 520;
    public double SidebarOpacity { get; set; } = 1;
    public List<string> Gadgets { get; set; }

    // Look
    public string Accent { get; set; } = "#1E2D5C";
    // 0 used to be the default, which meant picking a new accent colour changed nothing you
    // could actually see on the taskbar or sidebar unless you also found and raised this
    // slider yourself. A visible default makes "pick a colour" do something out of the box.
    public double Tint { get; set; } = 70;
    public string Font { get; set; } = "Segoe UI";
    public double IconSize { get; set; } = 32;
    // "system" reads Aero-era icons out of Windows itself (see Icons.cs); "midnight" is
    // NuxieOS's own bundled icon set.
    public string IconTheme { get; set; } = "system";
    // A flatter, Windows-10-style look: no glass gradient on window title bars, and the
    // user's own round Start button instead of the Aero orb.
    public bool SimpleDesign { get; set; }
    public List<string> Favorites { get; set; } = new();

    // Free desktop icon layout: a saved {x, y} per icon (keyed the same way Desktop.cs keys a
    // tile - its file path, or "nuxie:Name" for Nuxie's own icons), so icons stay wherever the
    // user last dragged them instead of snapping back into an auto-flow grid.
    public Dictionary<string, double[]> IconPositions { get; set; } = new();

    // Desktop folders the user asked to make invisible (blank name, blank icon) from the
    // Personalize app. Nuxie-side only: this hides a folder in NuxieOS's own desktop and
    // Explorer, not in stock Windows Explorer.
    public List<string> InvisibleFolders { get; set; } = new();

    // Whether a dragged icon snaps onto a fixed grid (classic "align to grid") instead of
    // landing wherever it was dropped. Toggled from the desktop's right-click menu.
    public bool SnapIcons { get; set; }

    // Wallpaper and slides
    public string Wallpaper { get; set; } = "";
    public string WallpaperFit { get; set; } = "UniformToFill";
    public double WallpaperDim { get; set; } = 96;
    public string SlideFolder { get; set; } = "";
    public int SlideSeconds { get; set; } = 30;
    public bool SlidesAsWallpaper { get; set; }

    // Other programs' windows
    public bool ThemeWindows { get; set; } = true;
    public bool SquareWindows { get; set; } = true;
    public string WindowExceptions { get; set; } = "";

    // Fun stuff. Jiggle only ever touches Nuxie's own windows: faking it in someone
    // else's window would need the same cross-process hooking the frame colouring can't do either.
    public bool WindowJiggle { get; set; }
    public string LockScreen { get; set; } = "";

    // Only ever shown when a battery is physically present; this just lets a laptop owner hide it.
    public bool ShowBattery { get; set; } = true;

    public static readonly string[] AllGadgets = { "clock", "calendar", "slides", "system" };

    public IReadOnlyList<string> ShownGadgets() => (Gadgets ?? AllGadgets.ToList()).Where(AllGadgets.Contains).Distinct().ToList();

    public Color AccentColor()
    {
        try { return (Color)ColorConverter.ConvertFromString(Accent); }
        catch { return Color.FromRgb(30, 45, 92); }
    }

    public static string FilePath => Path.Combine(Program.DataDir, "settings.json");

    // Icons.cs and AeroWindow now call Load() on practically every frame (once per icon, once
    // per window activation), which used to mean a fresh disk read and JSON parse each time -
    // wasteful, and occasionally raced a concurrent write from the settings program and came
    // back with a half-written file, silently falling back to plain defaults for that one call
    // only. Memoizing on the file's own last-write time makes repeated calls free and makes a
    // torn read fall back to the last known-good settings instead of defaults.
    private static Settings _cache;
    private static DateTime _cacheStamp;

    public static Settings Load()
    {
        try
        {
            var stamp = File.GetLastWriteTimeUtc(FilePath);
            if (_cache != null && stamp == _cacheStamp) return _cache;
            var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
            _cache = settings;
            _cacheStamp = stamp;
            return settings;
        }
        catch { return _cache ?? new Settings(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Program.DataDir);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this));
            File.Move(temp, FilePath, true); // The shell never sees a half-written file.
        }
        catch (Exception ex) { Program.Log(ex.Message); }
    }

    // Changes one thing without undoing what another Nuxie process saved meanwhile.
    public static Settings Change(Action<Settings> change)
    {
        var settings = Load();
        change(settings);
        settings.Save();
        return settings;
    }
}
