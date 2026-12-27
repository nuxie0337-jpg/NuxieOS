using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using Microsoft.Win32;

namespace NuxieShell;

public static class Program
{
    public const string WinlogonKey = @"Software\Microsoft\Windows NT\CurrentVersion\Winlogon";

    public static string DataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NuxieShell");

    [STAThread]
    public static int Main(string[] args)
    {
        var mode = args.Length > 0 ? args[0] : "";
        if (mode == "--shell") return Supervise();
        if (mode == "--restore") { RestoreExplorer(); return 0; }
        if (mode == "--app" && args.Length > 1) return RunApp(args[1], args.Length > 2 ? args[2] : null);
        return RunUi(mode == "--ui");
    }

    // The process Winlogon starts. It only watches the UI process, so a crash never leaves a black screen.
    private static int Supervise()
    {
        using var mutex = new Mutex(true, "NuxieShell.Supervisor", out var first);
        if (!first) return 0;
        var crashes = 0;
        while (true)
        {
            var started = DateTime.UtcNow;
            int code;
            try
            {
                using var ui = Process.Start(new ProcessStartInfo(Environment.ProcessPath, "--ui") { UseShellExecute = false });
                ui.WaitForExit();
                code = ui.ExitCode;
            }
            catch (Exception ex) { Log(ex.ToString()); code = -1; }
            if (code == 0) return 0; // Logoff, shutdown, or a deliberate return to Explorer.
            if (DateTime.UtcNow - started > TimeSpan.FromMinutes(2)) crashes = 0;
            Log("UI exited with code " + code);
            if (++crashes >= 3) { RestoreExplorer(); return 1; }
        }
    }

    public static void RestoreExplorer()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(WinlogonKey, writable: true);
            key?.DeleteValue("Shell", false);
        }
        catch (Exception ex) { Log(ex.ToString()); }
        try { Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true }); }
        catch (Exception ex) { Log(ex.ToString()); }
    }

    private static int RunUi(bool shellMode)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) =>
        {
            Log(e.Exception.ToString());
            e.Handled = false;
        };
        UseAeroTheme(app);
        var shell = new Shell(app, shellMode);
        app.Startup += (_, _) => shell.Start();
        app.SessionEnding += (_, _) => app.Shutdown(0);
        return app.Run();
    }

    // Each Nuxie program is its own process, so a fault in one never takes the shell down.
    private static int RunApp(string id, string argument)
    {
        if (id == "browser") { Browser.Start(argument); return 0; }
        var app = new Application();
        UseAeroTheme(app);
        app.DispatcherUnhandledException += (_, e) =>
        {
            Log(e.Exception.ToString());
            MessageBox.Show(e.Exception.Message, "Nuxie OS");
            e.Handled = true;
        };
        Window window = id switch
        {
            "explorer" => new ExplorerWindow(argument),
            "bin" => new RecycleBinWindow(),
            "notepad" => new NotepadWindow(argument),
            "calc" => new CalculatorWindow(),
            "paint" => new PaintWindow(argument),
            "taskmgr" => new TaskManagerWindow(argument),
            "system" => new SystemWindow(),
            "settings" => new SettingsWindow(argument),
            _ => new ControlPanelWindow()
        };
        return app.Run(window);
    }

    // The Windows 7 control theme that ships with WPF.
    private static void UseAeroTheme(Application app) =>
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/PresentationFramework.Aero;component/themes/aero.normalcolor.xaml", UriKind.Relative)
        });

    public static void Log(string text)
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            File.AppendAllText(Path.Combine(DataDir, "log.txt"), DateTime.Now.ToString("s") + " " + text + Environment.NewLine);
        }
        catch { }
    }
}
