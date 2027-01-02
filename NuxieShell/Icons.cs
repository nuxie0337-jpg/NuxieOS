using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NuxieShell;

// Aero-era icons that current Windows still carries inside its own files. They are read at
// run time, so no Microsoft bitmaps are shipped with Nuxie.
internal static class Icons
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIcons(string file, int index, int cx, int cy, IntPtr[] icons, int[] ids, uint count, uint flags);

    private static readonly Dictionary<string, ImageSource> Cache = new();

    private static bool Midnight => Settings.Load().IconTheme == "midnight";

    private static ImageSource M(string name) => Skin.Icon("Assets/MidnightAero/" + name + ".ico");

    public static ImageSource Get(string file, int index)
    {
        var key = file + "," + index;
        if (Cache.TryGetValue(key, out var found)) return found;
        var handle = new IntPtr[1];
        PrivateExtractIcons(Path.Combine(Environment.SystemDirectory, file), index, 48, 48, handle, new int[1], 1, 0);
        ImageSource image = null;
        if (handle[0] != IntPtr.Zero)
        {
            var bitmap = Imaging.CreateBitmapSourceFromHIcon(handle[0], Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bitmap.Freeze();
            Native.DestroyIcon(handle[0]);
            image = bitmap;
        }
        return Cache[key] = image ?? Native.StockIcon(2);
    }

    public static ImageSource Computer => Midnight ? M("Computer") : Get("mstsc.exe", 10);
    public static ImageSource Folder => Midnight ? M("Folder") : Get("main.cpl", 12);
    public static ImageSource Drive => Midnight ? M("Drive") : Get("wmploc.dll", 81);
    public static ImageSource Disc => Midnight ? M("Drive") : Get("wmploc.dll", 7);
    public static ImageSource Notepad => Midnight ? M("Notepad") : Get("notepad.exe", 0);
    public static ImageSource TaskManager => Get("mstsc.exe", 9);
    public static ImageSource ControlPanel => Midnight ? M("Settings") : Get("main.cpl", 7);
    public static ImageSource Terminal => Midnight ? M("Terminal") : Get("cmd.exe", 0);
    public static ImageSource SystemInfo => Midnight ? M("Settings") : Get("sysdm.cpl", 0);
    public static ImageSource Paint => Get("mstsc.exe", 12);
    public static ImageSource Picture => Midnight ? M("Pictures") : Get("inetcpl.cpl", 58);
    public static ImageSource Page => Get("inetcpl.cpl", 14);
    public static ImageSource Browser => Midnight ? M("Browser") : Get("inetcpl.cpl", 5);
    public static ImageSource Personalize => Midnight ? M("Settings") : Get("themecpl.dll", 0);

    // NuxieOS's own icons for roles the system doesn't have a matching Aero bitmap for.
    public static ImageSource Downloads => Midnight ? M("Downloads") : Folder;
    public static ImageSource Documents => Midnight ? M("Documents") : Folder;
    public static ImageSource Music => Midnight ? M("Music") : Folder;
    public static ImageSource Video => Midnight ? M("Video") : Folder;
    public static ImageSource DriveC => Midnight ? M("DriveC") : Drive;
    public static ImageSource Network => Midnight ? M("Network") : Computer;
    public static ImageSource User => Midnight ? M("User") : Get("mstsc.exe", 10);
    public static ImageSource Search => Midnight ? M("Search") : Get("inetcpl.cpl", 14);
    public static ImageSource Mail => Midnight ? M("Mail") : Browser;
    public static ImageSource Messages => Midnight ? M("Messages") : Browser;
    public static ImageSource Camera => Midnight ? M("Camera") : Picture;
    public static ImageSource Gallery => Midnight ? M("Gallery") : Picture;
    public static ImageSource Games => Midnight ? M("Games") : Get("mstsc.exe", 12);
    public static ImageSource Player => Midnight ? M("Player") : Get("wmploc.dll", 49);
    public static ImageSource Audio => Midnight ? M("Audio") : Get("wmploc.dll", 49);
    public static ImageSource Clock => Midnight ? M("Clock") : Get("mstsc.exe", 9);
    public static ImageSource Favorites => Midnight ? M("Favorites") : Get("main.cpl", 7);

    // No Aero recycle bin or calculator survives in the system, so these two are drawn here -
    // unless the Midnight Aero set is on, which brought its own of both.
    private static ImageSource _bin, _calc;

    public static ImageSource RecycleBin => Midnight ? M("RecycleBin") : _bin ??= Draw(dc =>
    {
        var glass = new LinearGradientBrush(Color.FromArgb(230, 225, 242, 255), Color.FromArgb(210, 110, 155, 205), 0);
        var rim = new Pen(new SolidColorBrush(Color.FromRgb(70, 105, 150)), 1.5);
        dc.DrawGeometry(glass, rim, Geometry.Parse("M9,11 L39,11 L35,43 Q24,47 13,43 Z"));
        dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(70, 100, 140)), rim, new Point(24, 11), 15, 4.5);
        var shine = new Pen(new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)), 2.5);
        dc.DrawLine(shine, new Point(15, 19), new Point(17, 39));
        dc.DrawLine(shine, new Point(21, 20), new Point(22, 41));
    });

    public static ImageSource RecycleBinFull => Midnight ? M("RecycleBinFull") : RecycleBin;

    public static ImageSource Calculator => Midnight ? M("Calculator") : _calc ??= Draw(dc =>
    {
        var body = new LinearGradientBrush(Color.FromRgb(214, 228, 248), Color.FromRgb(105, 132, 180), 45);
        var edge = new Pen(new SolidColorBrush(Color.FromRgb(55, 75, 115)), 1.5);
        dc.DrawRoundedRectangle(body, edge, new Rect(9, 3, 30, 42), 4, 4);
        dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(195, 235, 205), Color.FromRgb(130, 190, 150), 90), edge, new Rect(13, 7, 22, 9));
        for (var i = 0; i < 9; i++)
            dc.DrawRoundedRectangle(i == 8 ? Brushes.Orange : Brushes.White, edge, new Rect(13 + i % 3 * 8, 20 + i / 3 * 8, 6, 6), 1, 1);
    });

    private static ImageSource Draw(Action<DrawingContext> paint)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) paint(dc);
        var bitmap = new RenderTargetBitmap(48, 48, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    // A fully see-through placeholder, for a desktop folder the user asked Personalize to make
    // invisible - paired with a blank label, it leaves nothing visible to click on by accident.
    private static ImageSource _blank;
    public static ImageSource Blank
    {
        get
        {
            if (_blank != null) return _blank;
            var bitmap = new WriteableBitmap(1, 1, 96, 96, PixelFormats.Pbgra32, null);
            bitmap.Freeze();
            return _blank = bitmap;
        }
    }

    public static ImageSource ForPath(string path)
    {
        if (Directory.Exists(path)) return Folder;
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".txt" or ".log" or ".ini" or ".md" => Notepad,
            ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" => Picture,
            ".mp3" or ".wav" or ".wma" or ".flac" => Get("wmploc.dll", 49),
            ".mp4" or ".avi" or ".mkv" or ".wmv" => Get("wmploc.dll", 47),
            ".exe" or ".lnk" or ".url" when File.Exists(path) => Native.FileIcon(path),
            _ => Page
        };
    }
}
