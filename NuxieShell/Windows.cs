using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NuxieShell;

internal class ShellWindow : Window
{
    protected IntPtr Handle { get; private set; }

    protected ShellWindow(bool transparent)
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        AllowsTransparency = transparent;
        Background = transparent ? Brushes.Transparent : Brushes.Black;
        FontFamily = new FontFamily("Segoe UI");
        Foreground = Skin.Text;
        UseLayoutRounding = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Handle = new WindowInteropHelper(this).Handle;
    }

    protected void AddExStyle(long flags) =>
        Native.SetWindowLongPtr(Handle, -20, (IntPtr)(Native.GetWindowLongPtr(Handle, -20).ToInt64() | flags));
}

internal sealed class DesktopWindow : ShellWindow
{
    private readonly WrapPanel _icons = new() { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Shell _shell;

    public double RightInset { set => _icons.Margin = new Thickness(10, 10, value, Shell.BarHeight + 10); }

    public DesktopWindow(Shell shell) : base(false)
    {
        _shell = shell;
        Title = "Nuxie Desktop";
        var root = new Grid();
        root.Children.Add(new Image { Source = Skin.Bitmap("wallpaper"), Stretch = Stretch.UniformToFill });
        root.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(96, 2, 3, 14)) });
        root.Children.Add(_icons);
        Content = root;

        var menu = new ContextMenu();
        menu.Items.Add(Item("Обновить", Refresh));
        menu.Items.Add(Item("Открыть папку рабочего стола", () => Shell.Run(Desktop)));
        menu.Items.Add(Item("Боковая панель", shell.ToggleSidebar));
        menu.Items.Add(Item("Диспетчер задач", () => Shell.Run("taskmgr.exe")));
        root.ContextMenu = menu;
        Refresh();
    }

    private static string Desktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    private static MenuItem Item(string text, Action click)
    {
        var item = new MenuItem { Header = text };
        item.Click += (_, _) => click();
        return item;
    }

    private void Refresh()
    {
        _icons.Children.Clear();
        Add("Компьютер", Native.StockIcon(94), () => Shell.Run("explorer.exe", "shell:MyComputerFolder"));
        Add("Корзина", Native.StockIcon(31), () => Shell.Run("explorer.exe", "shell:RecycleBinFolder"));
        try
        {
            var folders = new[] { Desktop, Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory) };
            foreach (var path in folders.Where(Directory.Exists).SelectMany(Directory.EnumerateFileSystemEntries).Take(60))
            {
                if ((File.GetAttributes(path) & FileAttributes.Hidden) != 0) continue;
                Add(Path.GetFileNameWithoutExtension(path), Native.FileIcon(path), () => Shell.Run(path));
            }
        }
        catch (Exception ex) { Program.Log(ex.Message); }
    }

    private void Add(string name, ImageSource icon, Action open)
    {
        var picture = Skin.Picture(icon, 32);
        var text = Skin.Label(name);
        text.TextAlignment = TextAlignment.Center;
        text.TextWrapping = TextWrapping.Wrap;
        text.MaxHeight = 34;
        var tile = new StackPanel();
        tile.Children.Add(picture);
        tile.Children.Add(text);
        var box = new Border { Width = 88, Height = 80, Padding = new Thickness(4, 6, 4, 2), Child = tile, Background = Brushes.Transparent, CornerRadius = new CornerRadius(5) };
        box.MouseEnter += (_, _) => box.Background = new SolidColorBrush(Color.FromArgb(70, 120, 160, 255));
        box.MouseLeave += (_, _) => box.Background = Brushes.Transparent;
        box.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) open(); };
        _icons.Children.Add(box);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        AddExStyle(0x80); // Tool window: hidden from Alt+Tab.
        HwndSource.FromHwnd(Handle).AddHook(StayAtBottom);
    }

    private static IntPtr StayAtBottom(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == 0x46) // WM_WINDOWPOSCHANGING
        {
            var pos = System.Runtime.InteropServices.Marshal.PtrToStructure<Native.WINDOWPOS>(l);
            pos.insertAfter = (IntPtr)1;
            pos.flags &= ~0x4u;
            System.Runtime.InteropServices.Marshal.StructureToPtr(pos, l, false);
        }
        return IntPtr.Zero;
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // Alt+F4 on the desktop must not leave the user without one.
        e.Cancel = !Application.Current.Dispatcher.HasShutdownStarted;
        base.OnClosing(e);
    }
}

internal sealed class TaskbarWindow : ShellWindow
{
    private readonly StackPanel _tasks = new() { Orientation = Orientation.Horizontal };
    private readonly Dictionary<IntPtr, (GlassButton Button, TextBlock Text)> _buttons = new();
    private readonly TextBlock _clock = Skin.Label("", 12);

    public TaskbarWindow(Shell shell) : base(true)
    {
        Title = "Nuxie Taskbar";
        Topmost = true;
        var dock = new DockPanel();

        var orb = Skin.Picture(Skin.Bitmap("orb_normal"), 44);
        orb.Cursor = Cursors.Hand;
        orb.Margin = new Thickness(6, 1, 8, 1);
        orb.MouseEnter += (_, _) => orb.Source = Skin.Bitmap("orb_hover");
        orb.MouseLeave += (_, _) => orb.Source = Skin.Bitmap("orb_normal");
        orb.MouseLeftButtonDown += (_, _) => orb.Source = Skin.Bitmap("orb_pressed");
        orb.MouseLeftButtonUp += (_, _) => { orb.Source = Skin.Bitmap("orb_hover"); shell.ToggleStart(); };
        dock.Children.Add(orb);

        var show = new GlassButton(new Border { Width = 2 }, shell.ShowDesktop) { ToolTip = "Свернуть все окна" };
        DockPanel.SetDock(show, Dock.Right);
        dock.Children.Add(show);

        var tray = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 10, 0) };
        tray.Children.Add(Tray("Звук", () => Shell.Run("sndvol.exe")));
        tray.Children.Add(Tray("Сеть", () => Shell.Run("control.exe", "ncpa.cpl")));
        _clock.TextAlignment = TextAlignment.Center;
        _clock.Margin = new Thickness(10, 0, 0, 0);
        tray.Children.Add(_clock);
        DockPanel.SetDock(tray, Dock.Right);
        dock.Children.Add(tray);

        dock.Children.Add(new ScrollViewer
        {
            Content = _tasks,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        });

        var frame = new Frame9("taskbar", 1) { Child = dock };
        Content = frame;

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        timer.Tick += (_, _) => Update();
        timer.Start();
        Update();
    }

    private static GlassButton Tray(string text, Action click) =>
        new(Skin.Label(text, 11), click) { Height = 30, VerticalAlignment = VerticalAlignment.Center };

    private void Update()
    {
        _clock.Text = DateTime.Now.ToString("HH:mm\ndd.MM.yyyy");
        var windows = Native.TaskWindows();
        var alive = windows.Select(w => w.Handle).ToHashSet();
        foreach (var gone in _buttons.Keys.Where(h => !alive.Contains(h)).ToList())
        {
            _tasks.Children.Remove(_buttons[gone].Button);
            _buttons.Remove(gone);
        }
        var foreground = Native.GetForegroundWindow();
        foreach (var (handle, title) in windows)
        {
            if (!_buttons.TryGetValue(handle, out var entry))
            {
                var row = Skin.Row(Native.WindowIcon(handle), title);
                var text = (TextBlock)row.Children[^1];
                text.Width = 130;
                var button = new GlassButton(row) { Height = 38, VerticalAlignment = VerticalAlignment.Center };
                var h = handle;
                button.Click += () => Switch(h);
                _tasks.Children.Add(button);
                _buttons[handle] = entry = (button, text);
            }
            entry.Text.Text = title;
            entry.Button.ToolTip = title;
            entry.Button.Active = handle == foreground;
        }
    }

    private static void Switch(IntPtr h)
    {
        if (Native.IsIconic(h)) { Native.ShowWindow(h, 9); Native.SetForegroundWindow(h); }
        else if (Native.GetForegroundWindow() == h) Native.ShowWindow(h, 6);
        else Native.SetForegroundWindow(h);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        AddExStyle(0x08000080); // No-activate tool window, so the active program keeps focus.
    }
}

internal sealed class StartMenuWindow : ShellWindow
{
    private readonly StackPanel _programs = new();
    private readonly TextBox _search = new();
    private readonly List<(string Name, string Path)> _all = new();
    private readonly Dictionary<string, ImageSource> _icons = new();

    public StartMenuWindow(Shell shell) : base(true)
    {
        Title = "Nuxie Start";
        Topmost = true;
        Width = 460; Height = 520;

        var left = new DockPanel();
        var hint = Skin.Label("Поиск программ и файлов", 12, Skin.Dim);
        hint.IsHitTestVisible = false;
        hint.Margin = new Thickness(8, 0, 0, 0);
        _search.Background = Brushes.Transparent;
        _search.BorderThickness = new Thickness(0);
        _search.Foreground = Skin.Text;
        _search.CaretBrush = Skin.Text;
        _search.VerticalContentAlignment = VerticalAlignment.Center;
        _search.Padding = new Thickness(4, 0, 4, 0);
        _search.TextChanged += (_, _) => { hint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; Filter(); };
        _search.KeyDown += (_, e) => { if (e.Key == Key.Enter) OpenFirst(); };
        var field = new Grid();
        field.Children.Add(hint);
        field.Children.Add(_search);
        var box = new Frame9("inset", 10) { Child = field, Height = 30, Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(box, Dock.Bottom);
        left.Children.Add(box);
        left.Children.Add(new ScrollViewer { Content = _programs, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });

        var right = new DockPanel { Margin = new Thickness(8, 0, 0, 0) };
        var power = new StackPanel();
        power.Children.Add(Link("Стандартный Windows", shell.ReturnToExplorer));
        power.Children.Add(Link("Заблокировать", () => Shell.Run("rundll32.exe", "user32.dll,LockWorkStation")));
        power.Children.Add(Link("Выйти из системы", () => Shell.Run("shutdown.exe", "/l")));
        power.Children.Add(Link("Перезагрузка", () => Shell.Run("shutdown.exe", "/r /t 0")));
        power.Children.Add(Link("Выключение", () => Shell.Run("shutdown.exe", "/s /t 0")));
        DockPanel.SetDock(power, Dock.Bottom);
        right.Children.Add(power);
        var places = new StackPanel();
        var user = Skin.Label(Environment.UserName, 18);
        user.Margin = new Thickness(8, 4, 0, 10);
        places.Children.Add(user);
        places.Children.Add(Link("Документы", () => Shell.Run("explorer.exe", "shell:Personal")));
        places.Children.Add(Link("Изображения", () => Shell.Run("explorer.exe", "shell:My Pictures")));
        places.Children.Add(Link("Музыка", () => Shell.Run("explorer.exe", "shell:My Music")));
        places.Children.Add(Link("Компьютер", () => Shell.Run("explorer.exe", "shell:MyComputerFolder")));
        places.Children.Add(Link("Панель управления", () => Shell.Run("control.exe")));
        places.Children.Add(Link("Выполнить...", Shell.RunDialog));
        places.Children.Add(Link("Боковая панель", shell.ToggleSidebar));
        right.Children.Add(places);

        var grid = new Grid { Margin = new Thickness(10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.35, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var paper = new Frame9("inset", 10) { Child = new Border { Padding = new Thickness(6), Child = left } };
        grid.Children.Add(paper);
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        Content = new Frame9("panel", 16) { Child = grid };

        Deactivated += (_, _) =>
        {
            // A click on the orb does not deactivate anything: the taskbar never takes focus.
            Hide();
        };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Hide(); };
        Scan();
    }

    private GlassButton Link(string text, Action action) =>
        new(Skin.Label(text), () => { Hide(); action(); }) { Height = 30 };

    private void Scan()
    {
        _all.Clear();
        var roots = new[] { Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.Programs };
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var root in roots.Select(Environment.GetFolderPath).Where(Directory.Exists))
            foreach (var file in Directory.EnumerateFiles(root, "*.lnk", options))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                if (name.Contains("Uninstall", StringComparison.OrdinalIgnoreCase) || _all.Any(a => a.Name == name)) continue;
                _all.Add((name, file));
            }
        _all.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
    }

    private IEnumerable<(string Name, string Path)> Matches()
    {
        var q = _search.Text.Trim();
        return _all.Where(a => a.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase));
    }

    private void Filter()
    {
        _programs.Children.Clear();
        foreach (var (name, path) in Matches().Take(40))
        {
            if (!_icons.TryGetValue(path, out var icon)) _icons[path] = icon = Native.FileIcon(path);
            var item = Link(name, () => Shell.Run(path));
            ((Border)item.Child).Child = Skin.Row(icon, name);
            item.Height = 36;
            _programs.Children.Add(item);
        }
    }

    private void OpenFirst()
    {
        var match = Matches().FirstOrDefault();
        var text = _search.Text.Trim();
        Hide();
        if (match.Path != null) Shell.Run(match.Path);
        else if (text.Length > 0) Shell.Run(text);
    }

    public void Open()
    {
        Scan();
        _search.Text = "";
        Filter();
        Show();
        // A lone Alt tap lets a background process take the foreground.
        Native.keybd_event(0x12, 0, 0, UIntPtr.Zero);
        Native.keybd_event(0x12, 0, 2, UIntPtr.Zero);
        Native.SetForegroundWindow(Handle);
        Activate();
        _search.Focus();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        AddExStyle(0x80);
    }
}
