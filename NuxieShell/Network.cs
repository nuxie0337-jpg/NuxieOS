using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;

namespace NuxieShell;

// Our own network flyout, instead of just launching the system one. There is no official
// API to draw someone else's network icon, so this reads real status the same way Windows'
// own flyout does: NetworkInterface for wired adapters, and netsh wlan for Wi-Fi, which is
// the documented command-line front end to the WLAN service. That keeps the Cyrillic output
// readable (netsh listens to the console code page, so it's launched through "chcp 65001").
// A domain/enterprise (802.1x) Wi-Fi network still needs the system dialog -- building a
// certificate-based profile here isn't something a passphrase box can do safely.
internal static class Network
{
    public sealed record WifiNetwork(string Ssid, int Signal, bool Secure, bool Saved);
    public sealed record Status(bool WifiPresent, bool WifiOn, string Ssid, int Signal, bool WiredUp, string WiredName);

    public static Status Current()
    {
        var wiredUp = false;
        var wiredName = "";
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.NetworkInterfaceType is NetworkInterfaceType.Wireless80211) continue;
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            wiredUp = true; wiredName = nic.Name; break;
        }

        var text = Run("show interfaces");
        var name = Field(text, "Имя", "Name");
        if (name == null) return new Status(false, false, null, 0, wiredUp, wiredName);
        var state = (Field(text, "Состояние", "State") ?? "").ToLowerInvariant();
        var on = !state.Contains("откл") && !state.Contains("disabled") && !state.Contains("disconnected") || state.Contains("подключ") || state.Contains("connected");
        var connected = state.Contains("подключено") || (state.Contains("connected") && !state.Contains("disconnected"));
        var ssid = connected ? Field(text, "SSID") : null;
        var signal = 0;
        if (connected) int.TryParse((Field(text, "Сигнал", "Signal") ?? "").TrimEnd('%').Trim(), out signal);
        return new Status(true, on, ssid, signal, wiredUp, wiredName);
    }

    public static List<WifiNetwork> Scan()
    {
        var saved = SavedProfiles();
        var text = Run("show networks mode=bssid");
        var list = new List<WifiNetwork>();
        string ssid = null; var secure = false; var signal = 0; var haveSignal = false;
        void Flush() { if (!string.IsNullOrEmpty(ssid)) list.Add(new WifiNetwork(ssid, signal, secure, saved.Contains(ssid))); }
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var t = raw.TrimStart();
            var head = Regex.Match(t, @"^(SSID|ССИД)\s*\d+\s*:(.*)$", RegexOptions.IgnoreCase);
            if (head.Success) { Flush(); ssid = head.Groups[2].Value.Trim(); secure = false; signal = 0; haveSignal = false; continue; }
            if (StartsWith(t, "Проверка подлинности", "Authentication"))
            {
                var v = After(t);
                secure = v.Length > 0 && !v.Contains("Open", StringComparison.OrdinalIgnoreCase) && !v.Contains("Откр", StringComparison.OrdinalIgnoreCase);
            }
            else if (!haveSignal && StartsWith(t, "Сигнал", "Signal"))
            {
                haveSignal = int.TryParse(After(t).TrimEnd('%'), out signal);
            }
        }
        Flush();
        return list.GroupBy(n => n.Ssid).Select(g => g.OrderByDescending(n => n.Signal).First()).OrderByDescending(n => n.Signal).ToList();
    }

    // Connects to a network already known to Windows, or -- given a passphrase -- a new
    // WPA2-Personal one. An open network with no profile connects with no password needed.
    public static (bool Ok, string Message) Connect(string ssid, string password)
    {
        var iface = Field(Run("show interfaces"), "Имя", "Name");
        if (iface == null) return (false, "Wi-Fi адаптер не найден.");
        if (SavedProfiles().Contains(ssid) || string.IsNullOrEmpty(password))
        {
            var r = Run($"connect name=\"{ssid}\" ssid=\"{ssid}\" interface=\"{iface}\"");
            return (Looks(r, "запрос на подключение", "connection request"), r.Trim());
        }
        var xml = ProfileXml(ssid, password);
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xml");
        File.WriteAllText(path, xml, new UTF8Encoding(false));
        try
        {
            var add = Run($"add profile filename=\"{path}\" user=current");
            if (!Looks(add, "добавлен", "added", "is added")) return (false, add.Trim());
            var r = Run($"connect name=\"{ssid}\" ssid=\"{ssid}\" interface=\"{iface}\"");
            return (Looks(r, "запрос на подключение", "connection request"), r.Trim());
        }
        finally { File.Delete(path); }
    }

    // Toggling the radio itself needs admin, same as the lock screen policy does.
    public static bool SetEnabled(bool on)
    {
        var iface = Field(Run("show interfaces"), "Имя", "Name");
        return iface != null && Admin.Run($"netsh interface set interface name=\"{iface}\" admin={(on ? "enabled" : "disabled")}");
    }

    private static HashSet<string> SavedProfiles()
    {
        var set = new HashSet<string>();
        foreach (var raw in Run("show profiles").Replace("\r", "").Split('\n'))
        {
            var t = raw.TrimStart();
            if (StartsWith(t, "Профиль всех пользователей", "All User Profile")) set.Add(After(t));
        }
        return set;
    }

    private static string ProfileXml(string ssid, string password) => $"""
        <?xml version="1.0"?>
        <WLANProfile xmlns="http://www.microsoft.com/networking/WLAN/profile/v1">
            <name>{Escape(ssid)}</name>
            <SSIDConfig><SSID><name>{Escape(ssid)}</name></SSID></SSIDConfig>
            <connectionType>ESS</connectionType>
            <connectionMode>auto</connectionMode>
            <MSM><security>
                <authEncryption><authentication>WPA2PSK</authentication><encryption>AES</encryption><useOneX>false</useOneX></authEncryption>
                <sharedKey><keyType>passPhrase</keyType><protected>false</protected><keyMaterial>{Escape(password)}</keyMaterial></sharedKey>
            </security></MSM>
        </WLANProfile>
        """;

    private static string Escape(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    private static bool StartsWith(string t, params string[] labels) => labels.Any(l => t.StartsWith(l, StringComparison.OrdinalIgnoreCase));
    private static bool Looks(string text, params string[] needles) => needles.Any(n => text.Contains(n, StringComparison.OrdinalIgnoreCase));
    private static string After(string t) { var i = t.IndexOf(':'); return i < 0 ? "" : t[(i + 1)..].Trim(); }

    private static string Field(string text, params string[] labels)
    {
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var t = raw.TrimStart();
            if (StartsWith(t, labels)) return After(t);
        }
        return null;
    }

    private static string Run(string args)
    {
        try
        {
            var info = new ProcessStartInfo("cmd.exe", $"/c chcp 65001>nul && netsh wlan {args}")
            {
                RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8
            };
            using var p = Process.Start(info);
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit(5000);
            return text;
        }
        catch (Exception ex) { Program.Log(ex.Message); return ""; }
    }
}
