using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NuxieShell;

public sealed class Settings
{
    public bool Sidebar { get; set; } = true;
    public double SidebarWidth { get; set; } = 190;
    public double BarHeight { get; set; } = 46;

    private static string File_ => Path.Combine(Program.DataDir, "settings.json");

    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(File_)) ?? new Settings(); }
        catch { return new Settings(); }
    }

    public void Save()
    {
        try { Directory.CreateDirectory(Program.DataDir); File.WriteAllText(File_, JsonSerializer.Serialize(this)); }
        catch (Exception ex) { Program.Log(ex.Message); }
    }
}

internal sealed class Shell
{
    public double BarHeight => Math.Clamp(Settings.BarHeight, 36, 80);
    public double SidebarWidth => Math.Clamp(Settings.SidebarWidth, 140, 340);

    private readonly Application _app;
    public bool ShellMode { get; }
    public Settings Settings { get; } = Settings.Load();

    private DesktopWindow _desktop;
    private TaskbarWindow _bar;
    private StartMenuWindow _start;
    private SidebarWindow _side;
    private IntPtr _hook;
    private Native.HookProc _hookProc; // Kept alive for the lifetime of the hook.
    private bool _winDown, _winUsed;

    public Shell(Application app, bool shellMode) { _app = app; ShellMode = shellMode; }

    public void Start()
    {
        _desktop = new DesktopWindow(this);
        _bar = new TaskbarWindow(this);
        _start = new StartMenuWindow(this);
        _side = new SidebarWindow(this);
        _desktop.ShowActivated = _bar.ShowActivated = _side.ShowActivated = false;
        _desktop.Show();
        _side.Owner = _desktop; // An owned window always stays above its owner: sidebar over wallpaper.
        _bar.Show();
        if (Settings.Sidebar) _side.Show();
        Layout();
        SystemEvents.DisplaySettingsChanged += (_, _) => _app.Dispatcher.BeginInvoke(new Action(Layout));
        _app.Exit += (_, _) => { if (_hook != IntPtr.Zero) Native.UnhookWindowsHookEx(_hook); };

        if (!ShellMode) return;
        var metrics = new Native.MINIMIZEDMETRICS { cbSize = 20, iWidth = 154, iArrange = 8 }; // ARW_HIDE
        if (!Native.SetMinimized(0x2C, 20, ref metrics, 0)) Program.Log("Minimized metrics were not applied");
        // Windows hides minimized windows only once a task manager window is registered.
        var taskbar = new WindowInteropHelper(_bar).Handle;
        Native.SetTaskmanWindow(taskbar);
        Native.RegisterShellHookWindow(taskbar);
        _hookProc = Keyboard;
        _hook = Native.SetWindowsHookEx(13, _hookProc, Native.GetModuleHandle(null), 0);
        SignalReady();
        StartupItems();
    }

    private static double Scale(Window w) =>
        PresentationSource.FromVisual(w)?.CompositionTarget?.TransformToDevice.M11 ?? 1;

    // Called while a panel edge is being dragged; the work area follows when the drag ends.
    public void Resize(double? sidebar = null, double? bar = null)
    {
        if (sidebar is { } w) Settings.SidebarWidth = Math.Clamp(w, 140, 340);
        if (bar is { } h) Settings.BarHeight = Math.Clamp(h, 36, 80);
        Layout(false);
    }

    public void EndResize() { Settings.Save(); Layout(); }

    public void Layout() => Layout(true);

    private void Layout(bool workArea)
    {
        double w = SystemParameters.PrimaryScreenWidth, h = SystemParameters.PrimaryScreenHeight;
        // Preview mode leaves the Windows taskbar alone and stays inside the normal work area.
        var bottom = ShellMode ? h : SystemParameters.WorkArea.Bottom;
        _desktop.Left = 0; _desktop.Top = 0; _desktop.Width = w; _desktop.Height = bottom;
        _bar.Left = 0; _bar.Top = bottom - BarHeight; _bar.Width = w; _bar.Height = BarHeight;
        _side.Left = w - SidebarWidth; _side.Top = 0; _side.Width = SidebarWidth; _side.Height = bottom - BarHeight;
        _start.Left = 2; _start.Top = bottom - BarHeight - _start.Height;
        _bar.Scale(BarHeight / 46);
        _side.Scale(SidebarWidth / 190);
        _desktop.Inset(Settings.Sidebar ? SidebarWidth : 0, BarHeight);
        if (!ShellMode || !workArea) return;
        var s = Scale(_bar);
        var area = new Native.RECT
        {
            R = (int)Math.Round((w - (Settings.Sidebar ? SidebarWidth : 0)) * s),
            B = (int)Math.Round((h - BarHeight) * s)
        };
        Native.SetWorkArea(0x2F, 0, ref area, 2);
    }

    // Pressing the orb takes the focus from the open menu, which hides it before the click is complete.
    public bool StartWasOpen => _start.IsVisible || Environment.TickCount64 - _start.HiddenAt < 250;
    public void CloseStart() => _start.Hide();

    public void ToggleStart()
    {
        if (_start.IsVisible) { _start.Hide(); return; }
        _start.Open();
    }

    public void ToggleSidebar()
    {
        Settings.Sidebar = !Settings.Sidebar;
        Settings.Save();
        if (Settings.Sidebar) _side.Show(); else _side.Hide();
        Layout();
    }

    public void ShowDesktop()
    {
        foreach (var w in Native.TaskWindows()) Native.ShowWindow(w.Handle, 6);
    }

    public void ReturnToExplorer()
    {
        var answer = MessageBox.Show("Вернуть стандартный интерфейс Windows?", "Nuxie OS",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        if (ShellMode)
        {
            var area = new Native.RECT { R = Native.GetSystemMetrics(0), B = Native.GetSystemMetrics(1) };
            Native.SetWorkArea(0x2F, 0, ref area, 2);
            Program.RestoreExplorer();
        }
        _app.Shutdown(0);
    }

    public static void Run(string target, string args = "")
    {
        try { Process.Start(new ProcessStartInfo(target, args) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Nuxie OS", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private IntPtr Keyboard(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var key = Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(lParam);
            var down = wParam == (IntPtr)0x100 || wParam == (IntPtr)0x104;
            if (key.vk == 0x5B || key.vk == 0x5C)
            {
                if (down && !_winDown) { _winDown = true; _winUsed = false; }
                else if (!down)
                {
                    _winDown = false;
                    if (!_winUsed) _app.Dispatcher.BeginInvoke(new Action(ToggleStart));
                }
            }
            else if (down && _winDown)
            {
                _winUsed = true;
                Action action = key.vk switch
                {
                    'E' => () => Apps.Start("explorer"),
                    'I' => () => Apps.Start("control"),
                    'R' => RunDialog,
                    'D' => ShowDesktop,
                    _ => null
                };
                if (action != null) { _app.Dispatcher.BeginInvoke(action); return (IntPtr)1; }
            }
            else if (down && key.vk == 0x1B && Held(0x11) && Held(0x10))
            {
                _app.Dispatcher.BeginInvoke(new Action(() => Apps.Start("taskmgr")));
                return (IntPtr)1;
            }
            else if (down && key.vk == 'E' && Held(0x11) && Held(0x12) && Held(0x10))
            {
                _app.Dispatcher.BeginInvoke(new Action(ReturnToExplorer));
                return (IntPtr)1;
            }
        }
        return Native.CallNextHookEx(_hook, code, wParam, lParam);
    }

    private static bool Held(int vk) => (Native.GetAsyncKeyState(vk) & 0x8000) != 0;

    public static void RunDialog() =>
        Run("rundll32.exe", "shell32.dll,#61");

    private static void SignalReady()
    {
        // Lets the logon "Welcome" screen disappear at once.
        var ready = Native.OpenEvent(2, false, "msgina: ShellReadyEvent");
        if (ready == IntPtr.Zero) return;
        Native.SetEvent(ready);
        Native.CloseHandle(ready);
    }

    // Explorer normally starts these programs at logon, so the replacement shell has to.
    private static void StartupItems()
    {
        var marker = Path.Combine(Program.DataDir, "startup.txt");
        var session = Process.GetCurrentProcess().SessionId + ":" +
                      DateTime.Now.AddMilliseconds(-Environment.TickCount64).ToString("yyyyMMddHH");
        try
        {
            if (File.Exists(marker) && File.ReadAllText(marker) == session) return;
            Directory.CreateDirectory(Program.DataDir);
            File.WriteAllText(marker, session);
        }
        catch { }
        Try(() => Process.Start(new ProcessStartInfo("ctfmon.exe") { UseShellExecute = true }));
        foreach (var root in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            using var key = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            if (key == null) continue;
            foreach (var name in key.GetValueNames())
                if (key.GetValue(name) is string command && command.Length > 0 && Startup.Enabled(root, name))
                    Try(() => Process.Start(new ProcessStartInfo("cmd.exe", "/c start \"\" " + command)
                        { UseShellExecute = false, CreateNoWindow = true }));
        }
        foreach (var folder in new[] { Environment.SpecialFolder.Startup, Environment.SpecialFolder.CommonStartup })
        {
            var path = Environment.GetFolderPath(folder);
            if (!Directory.Exists(path)) continue;
            foreach (var file in Directory.GetFiles(path, "*.lnk"))
                Try(() => Process.Start(new ProcessStartInfo(file) { UseShellExecute = true }));
        }
    }

    private static void Try(Action action)
    {
        try { action(); }
        catch (Exception ex) { Program.Log(ex.Message); }
    }
}
