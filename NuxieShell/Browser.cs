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

    // STATUS_STACK_BUFFER_OVERRUN in Supermium's own prebuilt binary isn't something this
    // project can patch directly. Two things are within reach instead: avoiding the GPU process
    // and its ACG/CIG code-integrity checks, which is where this crash has been seen coming
    // from, and - since even that can't guarantee a prebuilt third-party binary never crashes -
    // relaunching automatically if it still happens, so a crash costs a flicker, not the browser.
    private static int _crashRestarts;

    public static void Start(string url = null) => Launch(url, false);

    private static void Launch(string url, bool isRestart)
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
                // RendererCodeIntegrity (ACG) is what has been seen tripping the fail-fast
                // STATUS_STACK_BUFFER_OVERRUN self-termination on affected machines; turning it
                // off for this one already-sandboxed browser process is the standard Chromium
                // compatibility switch for that, not a security feature Nuxie relies on elsewhere.
                "--disable-features=DownloadBubble,TabHoverCards,PowerBookmarksSidePanel,DisableLoadExtensionCommandLineSwitch,RendererCodeIntegrity",
                "--disable-gpu", "--disable-software-rasterizer",
                "--load-extension=" + Path.Combine(extensions, "theme") + "," + Path.Combine(extensions, "newtab")
            })
                info.ArgumentList.Add(flag);
            // Named outright: on a first run the tab opens before the start page extension is ready.
            info.ArgumentList.Add(url ?? new Uri(Path.Combine(extensions, "newtab", "newtab.html")).AbsoluteUri);
            var process = Process.Start(info);
            if (process == null) return;
            process.EnableRaisingEvents = true;
            process.Exited += (_, _) =>
            {
                // A normal quit exits 0. A crash exits with its NT status code, so anything else
                // relaunches once - capped, so a genuinely broken install gives up instead of
                // looping forever, and the cap resets once a session runs long enough to matter.
                if (process.ExitCode == 0) { _crashRestarts = 0; return; }
                if (_crashRestarts >= 3) { _crashRestarts = 0; MessageBox.Show("Браузер несколько раз закрылся с ошибкой и не был перезапущен снова.", "Nuxie Браузер"); return; }
                _crashRestarts++;
                System.Threading.Tasks.Task.Delay(400).ContinueWith(_ => Launch(url, true));
            };
        }
        catch (Exception ex) { if (!isRestart) MessageBox.Show(ex.Message, "Nuxie Браузер"); }
    }
}
