using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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

    public void Inset(double right, double bottom) => _icons.Margin = new Thickness(10, 10, right, bottom + 10);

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
        menu.Items.Add(Item("Открыть папку рабочего стола", () => Apps.Start("explorer", Desktop)));
        menu.Items.Add(Item("Боковая панель", shell.ToggleSidebar));
        menu.Items.Add(Item("Диспетчер задач", () => Apps.Start("taskmgr")));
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
        Add("Компьютер", Icons.Computer, () => Apps.Start("explorer"));
        Add("Корзина", Icons.RecycleBin, () => Apps.Start("bin"));
        foreach (var app in Apps.All.Where(x => x.Id != "explorer" && x.Id != "system"))
            Add(app.Name, app.Icon(), () => Apps.Start(app.Id));
        try
        {
            var folders = new[] { Desktop, Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory) };
            foreach (var path in folders.Where(Directory.Exists).SelectMany(Directory.EnumerateFileSystemEntries).Take(60))
            {
                if ((File.GetAttributes(path) & FileAttributes.Hidden) != 0) continue;
                // A shortcut to a replaced program is already covered by the Nuxie icon above.
                if (Apps.Hidden(Path.GetFileNameWithoutExtension(path), path)) continue;
                Add(Path.GetFileNameWithoutExtension(path), Icons.ForPath(path), () => Apps.Open(path));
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
    private FrameworkElement _content;

    public void Scale(double s) => _content.LayoutTransform = new ScaleTransform(s, s);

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
        var wasOpen = false;
        orb.MouseLeftButtonDown += (_, _) => { wasOpen = shell.StartWasOpen; orb.Source = Skin.Bitmap("orb_pressed"); };
        orb.MouseLeftButtonUp += (_, _) => { orb.Source = Skin.Bitmap("orb_hover"); if (wasOpen) shell.CloseStart(); else shell.ToggleStart(); };
        dock.Children.Add(orb);

        var show = new GlassButton(new Border { Width = 2 }, shell.ShowDesktop) { ToolTip = "Свернуть все окна" };
        DockPanel.SetDock(show, Dock.Right);
        dock.Children.Add(show);

        var tray = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 10, 0) };
        tray.Children.Add(Tray("Звук", () => Shell.Run("sndvol.exe")));
        tray.Children.Add(Tray("Сеть", () => Shell.Run("rundll32.exe", "shell32.dll,Control_RunDLL ncpa.cpl")));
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

        _content = dock;
        var root = new Grid();
        root.Children.Add(new Frame9("taskbar", 1) { Child = dock });
        var grip = Grip.Create(Cursors.SizeNS, () => shell.Resize(bar: Grip.Bottom(this) - Grip.Pointer(this).Y), shell.EndResize);
        grip.Height = 5;
        grip.VerticalAlignment = VerticalAlignment.Top;
        root.Children.Add(grip);
        Content = root;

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

// A flat menu line that lights up with a glass bitmap under the pointer.
internal sealed class MenuRow : Grid
{
    public MenuRow(UIElement content, Action click, double height = 32)
    {
        Height = height;
        Background = Brushes.Transparent;
        Cursor = Cursors.Hand;
        var glow = new Frame9("btn_hover", 10) { Opacity = 0 };
        Children.Add(glow);
        Children.Add(new Border { Padding = new Thickness(8, 0, 8, 0), Child = content });
        MouseEnter += (_, _) => glow.Opacity = 1;
        MouseLeave += (_, _) => glow.Opacity = 0;
        MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
    }
}

// Two columns: programs, "all programs" and search on the left; places and power on the right.
internal sealed class StartMenuWindow : ShellWindow
{
    private const int Frequent = 9;
    private static readonly string[] Favourites =
        { "Nuxie Браузер", "Проводник", "Блокнот", "Калькулятор", "Рисовалка", "Диспетчер задач", "Командная строка", "Панель управления", "О системе" };

    private readonly StackPanel _programs = new();
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
    private readonly TextBox _search = new();
    private readonly TextBlock _allText = Skin.Label("Все программы");
    private readonly Popup _power = new() { AllowsTransparency = true, StaysOpen = false, Placement = PlacementMode.Right };
    private readonly List<(string Name, string Path)> _all = new();
    private readonly Dictionary<string, ImageSource> _icons = new();
    private Dictionary<string, int> _uses = new();
    private bool _showAll;

    private static string UsesFile => Path.Combine(Program.DataDir, "uses.json");

    public StartMenuWindow(Shell shell) : base(true)
    {
        Title = "Nuxie Start";
        Topmost = true;
        Width = 474; Height = 540;
        try { _uses = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(UsesFile)) ?? new(); }
        catch { }

        // Left pane
        var left = new DockPanel();
        var hint = Skin.Label("Найти программы и файлы", 12, Skin.Dim);
        hint.IsHitTestVisible = false;
        hint.FontStyle = FontStyles.Italic;
        hint.Margin = new Thickness(8, 0, 0, 0);
        _search.Background = Brushes.Transparent;
        _search.BorderThickness = new Thickness(0);
        _search.Foreground = Skin.Text;
        _search.CaretBrush = Skin.Text;
        _search.VerticalContentAlignment = VerticalAlignment.Center;
        _search.Padding = new Thickness(4, 0, 24, 0);
        _search.TextChanged += (_, _) => { hint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; Fill(); };
        _search.KeyDown += (_, e) => { if (e.Key == Key.Enter) OpenFirst(); };
        var lens = Skin.Picture(Skin.Bitmap("search"), 16);
        lens.HorizontalAlignment = HorizontalAlignment.Right;
        lens.Margin = new Thickness(0, 0, 8, 0);
        var field = new Grid();
        field.Children.Add(hint);
        field.Children.Add(_search);
        field.Children.Add(lens);
        var box = new Frame9("inset", 10) { Child = field, Height = 30, Margin = new Thickness(0, 6, 0, 0) };
        DockPanel.SetDock(box, Dock.Bottom);
        left.Children.Add(box);

        var allRow = new StackPanel { Orientation = Orientation.Horizontal };
        var mark = Skin.Picture(Skin.Bitmap("arrow"), 12);
        mark.Margin = new Thickness(4, 0, 12, 0);
        allRow.Children.Add(mark);
        allRow.Children.Add(_allText);
        var all = new MenuRow(allRow, () => { _showAll = !_showAll; _search.Text = ""; Fill(); });
        DockPanel.SetDock(all, Dock.Bottom);
        left.Children.Add(all);
        var line = Line();
        DockPanel.SetDock(line, Dock.Bottom);
        left.Children.Add(line);
        _scroll.Content = _programs;
        left.Children.Add(_scroll);

        // Right column
        var right = new DockPanel { Margin = new Thickness(8, 0, 0, 0) };
        var off = new DockPanel { Height = 30 };
        var more = new GlassButton(Skin.Picture(Skin.Bitmap("arrow"), 12), () => _power.IsOpen = true) { Width = 34 };
        DockPanel.SetDock(more, Dock.Right);
        off.Children.Add(more);
        off.Children.Add(new GlassButton(Skin.Label("Завершение работы"), () => { Hide(); Shell.Run("shutdown.exe", "/s /t 0"); }));
        DockPanel.SetDock(off, Dock.Bottom);
        right.Children.Add(off);

        var places = new StackPanel { Margin = new Thickness(0, 30, 0, 0) };
        string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        var profile = Folder(Environment.SpecialFolder.UserProfile);
        places.Children.Add(Link(Environment.UserName, () => Apps.Start("explorer", profile)));
        places.Children.Add(Link("Документы", () => Apps.Start("explorer", Folder(Environment.SpecialFolder.MyDocuments))));
        places.Children.Add(Link("Изображения", () => Apps.Start("explorer", Folder(Environment.SpecialFolder.MyPictures))));
        places.Children.Add(Link("Музыка", () => Apps.Start("explorer", Folder(Environment.SpecialFolder.MyMusic))));
        places.Children.Add(Line());
        places.Children.Add(Link("Загрузки", () => Apps.Start("explorer", Path.Combine(profile, "Downloads"))));
        places.Children.Add(Link("Компьютер", () => Apps.Start("explorer")));
        places.Children.Add(Line());
        places.Children.Add(Link("Панель управления", () => Apps.Start("control")));
        places.Children.Add(Link("Корзина", () => Apps.Start("bin")));
        places.Children.Add(Link("О системе", () => Apps.Start("system")));
        right.Children.Add(places);

        var choices = new StackPanel { Width = 190 };
        choices.Children.Add(Link("Выйти из системы", () => Shell.Run("shutdown.exe", "/l")));
        choices.Children.Add(Link("Заблокировать", () => Shell.Run("rundll32.exe", "user32.dll,LockWorkStation")));
        choices.Children.Add(Link("Перезагрузка", () => Shell.Run("shutdown.exe", "/r /t 0")));
        choices.Children.Add(Link("Стандартный Windows", shell.ReturnToExplorer));
        _power.Child = new Frame9("panel", 16) { Child = new Border { Padding = new Thickness(6), Child = choices } };
        _power.PlacementTarget = more;

        var grid = new Grid { Margin = new Thickness(8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(new Frame9("pane", 8) { Child = new Border { Padding = new Thickness(6), Child = left } });
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);

        // The account picture sticks out above the top edge of the menu.
        var face = new CroppedBitmap(Skin.Bitmap("wallpaper"), new Int32Rect(270, 290, 540, 540));
        var photo = Skin.Picture(face, 58);
        var avatar = new Frame9("btn_hover", 10)
        {
            Width = 66, Height = 66, Child = new Border { Padding = new Thickness(4), Child = photo },
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 0, 58, 0), Cursor = Cursors.Hand
        };
        avatar.MouseLeftButtonUp += (_, _) => { Hide(); Apps.Start("control"); };
        var root = new Grid();
        root.Children.Add(new Frame9("panel", 16) { Child = grid, Margin = new Thickness(0, 30, 0, 0) });
        root.Children.Add(avatar);
        Content = root;

        Deactivated += (_, _) => { _power.IsOpen = false; Hide(); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Hide(); };
        Scan();
        // Deactivated never fires if Windows refused the menu the focus, so also watch the foreground.
        var watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        watch.Tick += (_, _) =>
        {
            var now = Native.GetForegroundWindow();
            if (_before == IntPtr.Zero) _before = now;
            else if (now != _before && now != Handle && !_power.IsOpen) Hide();
        };
        IsVisibleChanged += (_, _) => { if (!IsVisible) HiddenAt = Environment.TickCount64; _before = IntPtr.Zero; watch.IsEnabled = IsVisible; };
    }

    public long HiddenAt { get; private set; } = -1000;
    private IntPtr _before; // The foreground window just after the menu opened.

    private static UIElement Line() =>
        new Border { Height = 1, Margin = new Thickness(6, 4, 6, 4), Background = new SolidColorBrush(Color.FromArgb(60, 170, 195, 255)) };

    private MenuRow Link(string text, Action action) =>
        new(Skin.Label(text), () => { _power.IsOpen = false; Hide(); action(); });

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
                if (Apps.Hidden(name, file)) continue;
                _all.Add((name, file));
            }
        foreach (var app in Apps.All) _all.Add((app.Name, "nuxie:" + app.Id));
        _all.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
    }

    // Most used first, then familiar accessories, then whatever else is installed.
    private IEnumerable<(string Name, string Path)> Matches()
    {
        var q = _search.Text.Trim();
        if (q.Length > 0) return _all.Where(a => a.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)).Take(40);
        if (_showAll) return _all;
        return _all.OrderByDescending(a => _uses.GetValueOrDefault(a.Name))
            .ThenBy(a => { var i = Array.IndexOf(Favourites, a.Name); return i < 0 ? int.MaxValue : i; })
            .Take(Frequent);
    }

    private void Fill()
    {
        _allText.Text = _showAll ? "Назад" : "Все программы";
        _programs.Children.Clear();
        _scroll.ScrollToTop();
        foreach (var (name, path) in Matches())
        {
            if (!_icons.TryGetValue(path, out var icon))
                _icons[path] = icon = path.StartsWith("nuxie:") ? Apps.All.First(a => a.Id == path[6..]).Icon() : Native.FileIcon(path);
            _programs.Children.Add(new MenuRow(Skin.Row(icon, name, 32), () => Launch(name, path), 40));
        }
    }

    private void Launch(string name, string path)
    {
        Hide();
        _uses[name] = _uses.GetValueOrDefault(name) + 1;
        try { Directory.CreateDirectory(Program.DataDir); File.WriteAllText(UsesFile, JsonSerializer.Serialize(_uses)); }
        catch (Exception ex) { Program.Log(ex.Message); }
        if (path.StartsWith("nuxie:")) Apps.Start(path[6..]); else Shell.Run(path);
    }

    private void OpenFirst()
    {
        var match = Matches().FirstOrDefault();
        var text = _search.Text.Trim();
        if (text.Length == 0) return;
        if (match.Path != null) Launch(match.Name, match.Path);
        else { Hide(); Shell.Run(text); }
    }

    public void Open()
    {
        Scan();
        _showAll = false;
        _search.Text = "";
        Fill();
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

// An invisible strip on a panel edge that can be dragged to resize the panel.
internal static class Grip
{
    public static Thumb Create(Cursor cursor, Action drag, Action done)
    {
        var area = new FrameworkElementFactory(typeof(Border));
        area.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)));
        var thumb = new Thumb { Cursor = cursor, Template = new ControlTemplate(typeof(Thumb)) { VisualTree = area }, Focusable = false };
        thumb.DragDelta += (_, _) => drag();
        thumb.DragCompleted += (_, _) => done();
        return thumb;
    }

    // Screen position of the mouse in window units; unaffected by the window moving under it.
    public static Point Pointer(Window w)
    {
        Native.GetCursorPos(out var p);
        var scale = PresentationSource.FromVisual(w).CompositionTarget.TransformFromDevice;
        return scale.Transform(new Point(p.X, p.Y));
    }

    public static double Bottom(Window w) => w.Top + w.Height;
    public static double Right(Window w) => w.Left + w.Width;
}
