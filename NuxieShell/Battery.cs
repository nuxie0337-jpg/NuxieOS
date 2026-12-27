using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NuxieShell;

// GetSystemPowerStatus is the same call the system battery flyout itself is built on.
// On a desktop machine (and on this project's own test runner, which is a VM with no
// battery) it reports "no system battery", and that is exactly the signal used to decide
// whether to show the icon at all.
internal static class Battery
{
    public sealed record Status(bool Present, int Percent, bool Charging, TimeSpan? Remaining);

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public int BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

    public static Status Current()
    {
        if (!GetSystemPowerStatus(out var s) || s.BatteryFlag == 128 || s.BatteryFlag == 255) return new Status(false, 0, false, null);
        var percent = s.BatteryLifePercent <= 100 ? s.BatteryLifePercent : 0;
        var charging = (s.BatteryFlag & 8) != 0 || s.ACLineStatus == 1 && percent < 100;
        TimeSpan? remaining = s.BatteryLifeTime >= 0 && !charging ? TimeSpan.FromSeconds(s.BatteryLifeTime) : null;
        return new Status(true, percent, charging, remaining);
    }

    // The three schemes every Windows install ships with; a GUID survives a language change,
    // a display name doesn't. A custom plan the person made themselves isn't offered here --
    // only these three, to keep the flyout to one click instead of a whole picker.
    public static readonly (string Name, string Guid)[] Plans =
    {
        ("Экономия энергии", "a1841308-3541-4fab-bc81-f71556f20b4a"),
        ("Сбалансированная", "381b4222-f694-41f0-9685-ff5bb260df2e"),
        ("Высокая производительность", "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"),
    };

    public static string ActivePlan()
    {
        var text = Run("/getactivescheme");
        foreach (var (name, guid) in Plans) if (text.Contains(guid, StringComparison.OrdinalIgnoreCase)) return name;
        return null;
    }

    public static bool SetPlan(string guid) => Run($"/setactive {guid}") != null;

    // powercfg listens to the console code page too, same as netsh.
    private static string Run(string args)
    {
        try
        {
            var info = new ProcessStartInfo("cmd.exe", $"/c chcp 65001>nul && powercfg {args}")
            {
                RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = System.Text.Encoding.UTF8
            };
            using var p = Process.Start(info);
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit(5000);
            return text;
        }
        catch (Exception ex) { Program.Log(ex.Message); return null; }
    }
}
