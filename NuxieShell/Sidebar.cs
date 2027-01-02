using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NuxieShell;

// Longhorn-style sidebar: analog clock, calendar, slideshow and system meter.
internal sealed class SidebarWindow : ShellWindow
{
    private readonly RotateTransform _hour = new(), _minute = new(), _second = new();
    private readonly TextBlock _digital = Skin.Label("", 16), _day = Skin.Label("", 34), _month = Skin.Label("", 12, Skin.Dim);
    private readonly Image _photo = new() { Height = 108, Stretch = Stretch.UniformToFill };
    private readonly TextBlock _cpuText = Skin.Label(""), _ramText = Skin.Label(""), _slideName = Skin.Label("", 10, Skin.Dim);
    private readonly Image _cpuBar = Bar(), _ramBar = Bar();
    private readonly StackPanel _panel = new() { Margin = new Thickness(10) };
    private readonly Dictionary<string, UIElement> _gadgets = new();
    // See Windows.cs: the panel's own fill now blends to the accent colour; the glass
    // texture rides on top as a faint highlight, hidden in the flat "simple" look.
    private readonly Border _fill = new() { IsHitTestVisible = false };
    private Frame9 _glass;
    private readonly System.Windows.Controls.Primitives.Thumb _move, _width, _height;
    private readonly GlassButton _pause;
    private readonly TextBlock _pauseMark = Skin.Label("❚❚", 10);
    private readonly Shell _shell;
    private long _idle, _total;
    private Point _grab;

    private const double Meter = 146;

    public SidebarWindow(Shell shell) : base(true)
    {
        _shell = shell;
        Title = "Nuxie Sidebar";

        var clock = new Grid { Width = 148, Height = 148 };
        clock.Children.Add(Skin.Picture(Skin.Bitmap("clock_face"), 148));
        foreach (var (name, turn) in new[] { ("hand_hour", _hour), ("hand_min", _minute), ("hand_sec", _second) })
        {
            var hand = Skin.Picture(Skin.Bitmap(name), 148);
            hand.RenderTransformOrigin = new Point(.5, .5);
            hand.RenderTransform = turn;
            clock.Children.Add(hand);
        }
        clock.Children.Add(Skin.Picture(Skin.Bitmap("clock_cap"), 148));
        _digital.HorizontalAlignment = HorizontalAlignment.Center;
        _gadgets["clock"] = Gadget("Часы", clock, _digital);

        _day.HorizontalAlignment = _month.HorizontalAlignment = HorizontalAlignment.Center;
        _gadgets["calendar"] = Gadget("Календарь", _day, _month);

        _photo.Cursor = Cursors.Hand;
        _photo.MouseLeftButtonUp += (_, _) => { if (shell.Slides.Current is { } file) Apps.Start("paint", file); };
        var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        _pause = Small(_pauseMark, "Пауза", shell.Slides.TogglePause);
        controls.Children.Add(Small(Skin.Label("◀", 10), "Предыдущий слайд", () => shell.Slides.Step(-1)));
        controls.Children.Add(_pause);
        controls.Children.Add(Small(Skin.Label("▶", 10), "Следующий слайд", () => shell.Slides.Step(1)));
        controls.Children.Add(Small(Skin.Label("📁", 10), "Выбрать папку", ChooseFolder));
        controls.Children.Add(Small(Skin.Label("⚙", 10), "Настройки слайд-шоу", () => Apps.Start("settings", "wallpaper")));
        _slideName.HorizontalAlignment = HorizontalAlignment.Center;
        _gadgets["slides"] = Gadget("Слайды", _photo, _slideName, controls);
        shell.Slides.Changed += ShowSlide;

        var meters = new StackPanel { Width = Meter };
        meters.Children.Add(_cpuText);
        meters.Children.Add(Track(_cpuBar));
        meters.Children.Add(_ramText);
        meters.Children.Add(Track(_ramBar));
        _gadgets["system"] = Gadget("Система", meters);

        var root = new Grid();
        // The glass highlight is purely decorative (collapsed in simple mode) - the gadgets
        // themselves are a sibling, not its Child, so hiding the highlight doesn't take the
        // whole sidebar's content down with it.
        _glass = new Frame9("sidebar", 4) { IsHitTestVisible = false };
        var scroll = new ScrollViewer { Content = _panel, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        root.Children.Add(_fill);
        root.Children.Add(_glass);
        root.Children.Add(scroll);

        // In window mode the sidebar is moved by its top strip and sized by its edges.
        _move = Grip.Create(Cursors.SizeAll, () =>
        {
            var p = Grip.Pointer(this);
            Left = p.X - _grab.X;
            Top = Math.Max(0, p.Y - _grab.Y);
        }, () => shell.Change(s => { s.FloatX = Left; s.FloatY = Top; }));
        _move.DragStarted += (_, _) => { var p = Grip.Pointer(this); _grab = new Point(p.X - Left, p.Y - Top); };
        _move.Height = 14;
        _move.VerticalAlignment = VerticalAlignment.Top;
        _width = Grip.Create(Cursors.SizeWE, () =>
        {
            var p = Grip.Pointer(this);
            var left = shell.Settings.SidebarLeft && !shell.Settings.SidebarFloating;
            shell.Resize(sidebar: left || shell.Settings.SidebarFloating ? p.X - Left : Left + Width - p.X);
        }, shell.EndResize);
        _width.Width = 6;
        _height = Grip.Create(Cursors.SizeNS, () => Height = Math.Max(160, Grip.Pointer(this).Y - Top),
            () => shell.Change(s => s.FloatHeight = Height));
        _height.Height = 6;
        _height.VerticalAlignment = VerticalAlignment.Bottom;
        root.Children.Add(_move);
        root.Children.Add(_width);
        root.Children.Add(_height);
        Content = root;

        var menu = new ContextMenu();
        root.ContextMenu = menu;
        root.ContextMenuOpening += (_, _) =>
        {
            var s = shell.Settings;
            menu.Items.Clear();
            menu.Items.Add(DesktopWindow.Item(s.SidebarFloating ? "Режим: закрепить как панель задач" : "Режим: отдельное окно",
                () => shell.Change(x => x.SidebarFloating = !x.SidebarFloating)));
            if (s.SidebarFloating)
                menu.Items.Add(DesktopWindow.Item(s.SidebarOnTop ? "Не держать поверх окон" : "Держать поверх окон",
                    () => shell.Change(x => x.SidebarOnTop = !x.SidebarOnTop)));
            else
                menu.Items.Add(DesktopWindow.Item(s.SidebarLeft ? "Переместить вправо" : "Переместить влево",
                    () => shell.Change(x => x.SidebarLeft = !x.SidebarLeft)));
            menu.Items.Add(DesktopWindow.Item("Настроить гаджеты…", () => Apps.Start("settings", "sidebar")));
            menu.Items.Add(DesktopWindow.Item("Скрыть панель", shell.ToggleSidebar));
        };

        var second = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        second.Tick += (_, _) => Hands();
        second.Start();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) => Update();
        timer.Start();
        Update();
    }

    private static GlassButton Small(UIElement content, string hint, Action click) =>
        new(content, click) { ToolTip = hint, Margin = new Thickness(1, 4, 1, 0) };

    private void ChooseFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Папка с картинками для слайд-шоу", InitialDirectory = _shell.Slides.Folder };
        if (dialog.ShowDialog() == true) _shell.Change(s => s.SlideFolder = dialog.FolderName);
    }

    private void ShowSlide()
    {
        var file = _shell.Slides.Current;
        _photo.Source = Pictures.Load(file, 320) ?? Skin.Bitmap("wallpaper");
        _slideName.Text = file == null ? "В папке нет картинок" : Path.GetFileName(file);
        _pauseMark.Text = _shell.Slides.Paused ? "▷" : "❚❚";
        _pause.ToolTip = _shell.Slides.Paused ? "Продолжить" : "Пауза";
    }

    public void Apply()
    {
        var s = _shell.Settings;
        _panel.Children.Clear();
        foreach (var name in s.ShownGadgets()) _panel.Children.Add(_gadgets[name]);
        Opacity = Math.Clamp(s.SidebarOpacity, .3, 1);
        _fill.Background = Skin.Recolor(s.AccentColor(), s.Tint);
        _glass.Opacity = .4;
        _glass.Visibility = s.SimpleDesign ? Visibility.Collapsed : Visibility.Visible;
        foreach (var card in _cards) card.Background = Skin.CardFill(s.AccentColor(), s.Tint);
        foreach (var g in _cardGlass) { g.Opacity = .3; g.Visibility = s.SimpleDesign ? Visibility.Collapsed : Visibility.Visible; }
        _move.Visibility = _height.Visibility = s.SidebarFloating ? Visibility.Visible : Visibility.Collapsed;
        // The width grip sits on the edge that faces the desktop.
        _width.HorizontalAlignment = s.SidebarFloating || s.SidebarLeft ? HorizontalAlignment.Right : HorizontalAlignment.Left;
    }

    private static Image Bar() => new() { Source = Skin.Bitmap("meter"), Stretch = Stretch.Fill, Height = 10, HorizontalAlignment = HorizontalAlignment.Left };

    private static UIElement Track(Image bar) =>
        new Frame9("inset", 6) { Height = 14, Margin = new Thickness(0, 3, 0, 8), Child = new Border { Padding = new Thickness(2), Child = bar } };

    // Each gadget's own card background and decorative highlight, kept so Apply() can recolour
    // them - they used to be a single Frame9 whose dark, fixed-colour art read as a flat dark
    // patch once the chassis around it actually took on the accent colour.
    private readonly List<Border> _cards = new();
    private readonly List<Frame9> _cardGlass = new();

    private UIElement Gadget(string title, params UIElement[] parts)
    {
        var stack = new StackPanel { Margin = new Thickness(10, 6, 10, 10) };
        var head = Skin.Label(title, 10, Skin.Dim);
        head.Margin = new Thickness(0, 0, 0, 6);
        stack.Children.Add(head);
        foreach (var part in parts) stack.Children.Add(part);

        var fill = new Border { CornerRadius = new CornerRadius(8), IsHitTestVisible = false };
        var glass = new Frame9("panel", 16) { IsHitTestVisible = false };
        _cards.Add(fill);
        _cardGlass.Add(glass);

        var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        grid.Children.Add(fill);
        grid.Children.Add(glass);
        grid.Children.Add(stack);
        return grid;
    }

    private void Update()
    {
        var now = DateTime.Now;
        var ru = CultureInfo.GetCultureInfo("ru-RU");
        Hands();
        _day.Text = now.Day.ToString();
        _month.Text = now.ToString("dddd, MMMM yyyy", ru);

        Native.GetSystemTimes(out var idle, out var kernel, out var user);
        var total = kernel + user; // Kernel time already includes idle time.
        var cpu = total > _total && _total > 0 ? 1 - (double)(idle - _idle) / (total - _total) : 0;
        (_idle, _total) = (idle, total);
        cpu = Math.Clamp(cpu, 0, 1);
        _cpuText.Text = "Процессор " + Math.Round(cpu * 100) + "%";
        _cpuBar.Width = Math.Max(2, cpu * (Meter - 4));

        var memory = new Native.MEMORYSTATUSEX();
        Native.GlobalMemoryStatusEx(memory);
        _ramText.Text = $"Память {(memory.totalPhys - memory.availPhys) / 1073741824.0:0.0} из {memory.totalPhys / 1073741824.0:0.0} ГБ";
        _ramBar.Width = Math.Max(2, memory.load / 100.0 * (Meter - 4));
    }

    private void Hands()
    {
        var now = DateTime.Now;
        _hour.Angle = (now.Hour % 12) * 30 + now.Minute * .5;
        _minute.Angle = now.Minute * 6 + now.Second * .1;
        _second.Angle = now.Second * 6;
        _digital.Text = now.ToString("HH:mm");
    }

    public void Scale(double s) => _panel.LayoutTransform = new ScaleTransform(s, s);

    // Dock mode stays above programs like the taskbar; a floating one may also lie on the desktop.
    public void Layer(bool onTop, IntPtr desktop)
    {
        if (Handle == IntPtr.Zero) return;
        Topmost = onTop;
        // An owned window always stays above its owner: sidebar over wallpaper, under programs.
        Native.SetWindowLongPtr(Handle, -8, onTop ? IntPtr.Zero : desktop);
        if (!onTop) Native.SetWindowPos(Handle, (IntPtr)0, 0, 0, 0, 0, 0x13);
    }

    public IntPtr Window_ => Handle;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        AddExStyle(0x08000080); // No-activate, so it never takes focus from the program in use.
    }
}
