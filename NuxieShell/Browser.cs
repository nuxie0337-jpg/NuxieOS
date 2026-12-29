using System;
using System.Diagnostics;
using System.IO;
using System.Windows;

namespace NuxieShell;

// Nuxie Browser is Supermium (a Chromium fork) with a Nuxie theme, start page and its own profile.
// The installer downloads it; nothing of it is built or stored here.
internal static class Browser
{
    private static string Home => Path.GetDirectoryName(Environment.ProcessPath);
    public static string Folder => Path.Combine(Home, "Supermium");
    private static string Exe => Path.Combine(Folder, "chrome.exe");
    public static bool Installed => File.Exists(Exe);

    public static void Start(string url = null)
    {
        try
        {
            var info = new ProcessStartInfo(Exe) { UseShellExecute = false };
            var extensions = Path.Combine(Home, "BrowserExt");
            foreach (var flag in new[]
            {
                "--user-data-dir=" + Path.Combine(Program.DataDir, "Browser"),
                "--no-first-run", "--no-default-browser-check",
                // The classic look of older Chrome versions.
                "--classic-omnibox", "--classic-omnibox-border", "--compact-ui",
                "--enable-features=SupermiumCustomTabs",
                "--disable-features=DownloadBubble,TabHoverCards,PowerBookmarksSidePanel,DisableLoadExtensionCommandLineSwitch",
                // Supermium is a Chromium fork built for ageing hardware; on some GPUs/drivers its
                // GPU process crashes outright (STATUS_STACK_BUFFER_OVERRUN). That crash is inside
                // Supermium's own prebuilt binary, not something this project can patch - the one
                // thing within reach is avoiding the GPU process entirely, which costs smoothness
                // but is far more stable on exactly this kind of machine.
                "--disable-gpu", "--disable-software-rasterizer",
                "--load-extension=" + Path.Combine(extensions, "theme") + "," + Path.Combine(extensions, "newtab")
            })
                info.ArgumentList.Add(flag);
            // Named outright: on a first run the tab opens before the start page extension is ready.
            info.ArgumentList.Add(url ?? new Uri(Path.Combine(extensions, "newtab", "newtab.html")).AbsoluteUri);
            Process.Start(info);
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Nuxie Браузер"); }
    }
}
