using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Media;

namespace NuxieShell;

// Gives every program's window the Nuxie frame colours, as far as Windows allows from outside:
// caption, text and border colour and square corners. The buttons stay the system's, and
// programs that draw their own title bar (browsers, Office) only get the border.
internal static class Frames
{
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);

    private const int Corner = 33, Border = 34, Caption = 35, Text = 36, Default = unchecked((int)0xFFFFFFFF);
    private static readonly Dictionary<IntPtr, uint> Done = new(); // Window and the process that owns it.

    private static void Set(IntPtr h, int attribute, int value) => DwmSetWindowAttribute(h, attribute, ref value, 4);

    private static int Ref(Color c) => c.R | c.G << 8 | c.B << 16;

    public static void Apply(Settings s)
    {
        if (!s.ThemeWindows) { Reset(); return; }
        foreach (var gone in Done.Keys.Where(h => !IsWindow(h)).ToList()) Done.Remove(gone);
        var skip = s.WindowExceptions.Split(new[] { ',', ';', ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Replace(".exe", "", StringComparison.OrdinalIgnoreCase)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var accent = s.AccentColor();
        var light = accent.R * .3 + accent.G * .59 + accent.B * .11 > 150;
        var me = (uint)Environment.ProcessId;
        Native.EnumWindows((h, _) =>
        {
            // Only visible windows that have a title bar.
            if (!Native.IsWindowVisible(h) || (Native.GetWindowLongPtr(h, -16).ToInt64() & 0x00C00000) != 0x00C00000) return true;
            Native.GetWindowThreadProcessId(h, out var pid);
            if (pid == me || Done.TryGetValue(h, out var known) && known == pid) return true;
            Done[h] = pid;
            if (skip.Count > 0)
            {
                try { using var p = Process.GetProcessById((int)pid); if (skip.Contains(p.ProcessName)) return true; }
                catch { }
            }
            Set(h, Caption, Ref(accent));
            Set(h, Text, Ref(light ? Colors.Black : Colors.White));
            Set(h, Border, Ref(Color.FromRgb((byte)(accent.R / 2), (byte)(accent.G / 2), (byte)(accent.B / 2))));
            Set(h, Corner, s.SquareWindows ? 1 : 0);
            return true;
        }, IntPtr.Zero);
    }

    // Puts Windows' own colours back, also used when leaving Nuxie or after a settings change.
    public static void Reset()
    {
        foreach (var h in Done.Keys.Where(IsWindow))
        {
            Set(h, Caption, Default);
            Set(h, Text, Default);
            Set(h, Border, Default);
            Set(h, Corner, 0);
        }
        Done.Clear();
    }
}
