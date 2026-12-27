using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NuxieShell;

internal sealed class Shell
{
    public double BarHeight => Math.Clamp(Settings.BarHeight, 36, 80);
    public double SidebarWidth => Math.Clamp(Settings.SidebarWidth, 140, 340);
    public Slideshow Slides { get; private set; }
    private DateTime _stamp;

    private readonly Application _app;
    public bool ShellMode { get; }
    public Settings Settings { get; private set; } = Settings.Load();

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
        Slides = new Slideshow(this);
        _desktop = new DesktopWindow(this);
        _bar = new TaskbarWindow(this);
        _start = new StartMenuWindow(this);
        _side = new SidebarWindow(this);
        _desktop.ShowActivated = _bar.ShowActivated = _side.ShowActivated = false;
        _desktop.Show();
        _bar.Show();
        if (Settings.Sidebar) _side.Show();
        _bar.Apply();
        _side.Apply();
        Slides.Apply();
        Layout();
        // Picks up settings saved by the settings program, and themes windows as they appear.
        var watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        watch.Tick += (_, _) =>
        {
            var stamp = File.GetLastWriteTimeUtc(Settings.FilePath);
            if (stamp != _stamp) { _stamp = stamp; ApplySettings(Settings.Load()); }
            if (ShellMode) { Frames.Apply(Settings); HideOverFullscreen(); }
        };
        _stamp = File.GetLastWriteTimeUtc(Settings.FilePath);
        watch.Start();
        _app.Exit += (_, _) => Frames.Reset();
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

    public void SetWallpaper(System.Windows.Media.ImageSource image) => _desktop.SetWallpaper(image);

    public void Change(Action<Settings> change)
    {
        var settings = Settings.Change(change);
        _stamp = File.GetLastWriteTimeUtc(Settings.FilePath);
        ApplySettings(settings);
    }

    private void ApplySettings(Settings settings)
    {
        Settings = settings;
        Frames.Reset(); // Colours may have changed; the next tick paints them again.
        Skin.Font(settings.Font, _desktop, _bar, _start, _side);
        if (settings.Sidebar) _side.Show(); else _side.Hide();
        _desktop.Apply();
        _bar.Apply();
        _side.Apply();
        Slides.Apply();
        Layout();
    }

    // A floating or docked sidebar gets out of the way of games and full-screen video.
    private void HideOverFullscreen()
    {
        if (!Settings.Sidebar) return;
        var h = Native.GetForegroundWindow();
        Native.GetWindowThreadProcessId(h, out var pid);
        var full = pid != Environment.ProcessId && Native.GetWindowRect(h, out var r)
            && r.L <= 0 && r.T <= 0 && r.R >= Native.GetSystemMetrics(0) && r.B >= Native.GetSystemMetrics(1)
            && (Native.GetWindowLongPtr(h, -16).ToInt64() & 0x00C00000) != 0x00C00000;
        if (full == _side.IsVisible) { if (full) _side.Hide(); else _side.Show(); }
    }

    // Called while a panel edge is being dragged; the work area follows when the drag ends.
    public void Resize(double? sidebar = null, double? bar = null)
    {
        if (sidebar is { } w) Settings.SidebarWidth = Math.Clamp(w, 140, 340);
        if (bar is { } h) Settings.BarHeight = Math.Clamp(h, 36, 80);
        Layout(false);
    }

    public void EndResize()
    {
        double width = Settings.SidebarWidth, height = Settings.BarHeight;
        Change(s => { s.SidebarWidth = width; s.BarHeight = height; });
    }

    public void Layout() => Layout(true);

    private void Layout(bool workArea)
    {
        double w = SystemParameters.PrimaryScreenWidth, h = SystemParameters.PrimaryScreenHeight;
        // Preview mode leaves the Windows taskbar alone and stays inside the normal work area.
        var bottom = ShellMode ? h : SystemParameters.WorkArea.Bottom;
        _desktop.Left = 0; _desktop.Top = 0; _desktop.Width = w; _desktop.Height = bottom;
        _bar.Left = 0; _bar.Top = bottom - BarHeight; _bar.Width = w; _bar.Height = BarHeight;

        var docked = Settings.Sidebar && !Settings.SidebarFloating;
        var left = docked && Settings.SidebarLeft ? SidebarWidth : 0;
        var right = docked && !Settings.SidebarLeft ? SidebarWidth : 0;
        _side.Width = SidebarWidth;
        if (Settings.SidebarFloating)
        {
            var height = Math.Clamp(Settings.FloatHeight, 160, bottom - BarHeight);
            _side.Height = height;
            _side.Left = Math.Clamp(Settings.FloatX < 0 ? w - SidebarWidth - 30 : Settings.FloatX, 0, w - SidebarWidth);
            _side.Top = Math.Clamp(Settings.FloatY, 0, Math.Max(0, bottom - BarHeight - 40));
        }
        else
        {
            _side.Left = Settings.SidebarLeft ? 0 : w - SidebarWidth;
            _side.Top = 0;
            _side.Height = bottom - BarHeight;
        }
        _side.Layer(!Settings.SidebarFloating || Settings.SidebarOnTop, new WindowInteropHelper(_desktop).Handle);
        _start.Left = left + 2; _start.Top = bottom - BarHeight - _start.Height;
        _bar.Scale(BarHeight / 46);
        _side.Scale(SidebarWidth / 190);
        _desktop.Inset(left, right, BarHeight);
        if (!ShellMode || !workArea) return;
        var s = Scale(_bar);
        var area = new Native.RECT
        {
            L = (int)Math.Round(left * s),
            R = (int)Math.Round((w - right) * s),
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

    public void ToggleSidebar() => Change(s => s.Sidebar = !s.Sidebar);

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
                    'I' => () => Apps.Start("settings"),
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
