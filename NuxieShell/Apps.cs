using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace NuxieShell;

// Nuxie's own replacements for the programs that give away the underlying Windows.
// The originals stay installed; Nuxie simply stops linking to them.
internal static class Apps
{
    public sealed record App(string Id, string Name, Func<ImageSource> Icon, string[] Replaces);

    public static readonly App[] All = Available(new App[]
    {
        new("browser", "Nuxie Браузер", () => Icons.Browser, new[] { "msedge.exe", "iexplore.exe" }),
        new("explorer", "Проводник", () => Icons.Folder, new[] { "explorer.exe" }),
        new("notepad", "Блокнот", () => Icons.Notepad, new[] { "notepad.exe", "wordpad.exe" }),
        new("calc", "Калькулятор", () => Icons.Calculator, new[] { "calc.exe" }),
        new("paint", "Рисовалка", () => Icons.Paint, new[] { "mspaint.exe" }),
        new("taskmgr", "Диспетчер задач", () => Icons.TaskManager, new[] { "taskmgr.exe" }),
        new("control", "Панель управления", () => Icons.ControlPanel, new[] { "control.exe" }),
        new("settings", "Персонализация", () => Icons.Personalize, new string[0]),
        new("system", "О системе", () => Icons.SystemInfo, new[] { "winver.exe", "msinfo32.exe" }),
        new("terminal", "Командная строка", () => Icons.Terminal, new[] { "cmd.exe", "wt.exe" }),
    });

    // Without the downloaded browser, Edge stays where it is.
    private static App[] Available(App[] apps) => Browser.Installed ? apps : apps.Where(a => a.Id != "browser").ToArray();

    private static readonly string[] HiddenNames =
    {
        "Notepad", "Блокнот", "Calculator", "Калькулятор", "Paint", "WordPad", "Task Manager", "Диспетчер задач",
        "File Explorer", "Проводник", "Explorer", "Control Panel", "Панель управления", "Settings", "Параметры",
        "Command Prompt", "Командная строка", "System Information", "Сведения о системе"
    };

    // Returns the Nuxie app that stands in for a shortcut or program, or null.
    public static App Replacement(string path)
    {
        var target = path;
        var args = "";
        if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                var link = shell.CreateShortcut(path);
                target = (string)link.TargetPath;
                args = (string)link.Arguments;
            }
            catch (Exception ex) { Program.Log(ex.Message); }
        }
        // A shortcut with arguments means something specific, so it is left alone.
        var file = Path.GetFileName(target).ToLowerInvariant();
        if (args.Length == 0 && All.FirstOrDefault(a => a.Replaces.Contains(file)) is { } app) return app;
        return null;
    }

    public static bool Hidden(string name, string path) =>
        HiddenNames.Contains(name, StringComparer.OrdinalIgnoreCase) || Replacement(path) != null
        || (Browser.Installed && name is "Microsoft Edge" or "Internet Explorer" or "Supermium");

    public static void Start(string id, string argument = null)
    {
        if (id == "browser") { Browser.Start(argument); return; }
        if (id == "terminal")
        {
            // The classic console host, not Windows Terminal, and no version banner.
            Shell.Run("conhost.exe", "cmd.exe /k \"title Nuxie OS&cls&echo Nuxie OS 0.8\"");
            return;
        }
        try
        {
            var info = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false };
            info.ArgumentList.Add("--app");
            info.ArgumentList.Add(id);
            if (argument != null) info.ArgumentList.Add(argument);
            Process.Start(info);
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Nuxie OS"); }
    }

    // Opens a folder or file with the Nuxie program for it when there is one.
    public static void Open(string path)
    {
        if (Directory.Exists(path)) Start("explorer", path);
        else if (Replacement(path) is { } app) Start(app.Id);
        else switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".txt" or ".log" or ".ini" or ".md": Start("notepad", path); break;
            case ".png" or ".jpg" or ".jpeg" or ".bmp": Start("paint", path); break;
            default: Shell.Run(path); break;
        }
    }
}
