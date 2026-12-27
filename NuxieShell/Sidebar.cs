using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NuxieShell;

// Longhorn-style sidebar: analog clock, calendar, slideshow and system meter.
internal sealed class SidebarWindow : ShellWindow
{
    private readonly RotateTransform _hour = new(), _minute = new(), _second = new();
    private readonly TextBlock _digital = Skin.Label("", 16), _day = Skin.Label("", 34), _month = Skin.Label("", 12, Skin.Dim);
    private readonly Image _photo = new() { Height = 108, Stretch = Stretch.UniformToFill };
    private readonly TextBlock _cpuText = Skin.Label(""), _ramText = Skin.Label("");
    private readonly Image _cpuBar = Bar(), _ramBar = Bar();
    private FrameworkElement _panel;
    private long _idle, _total;
    private int _ticks, _slide;

    private const double Meter = 146;

    public SidebarWindow(Shell shell) : base(true)
    {
        Title = "Nuxie Sidebar";
        var panel = new StackPanel { Margin = new Thickness(10, 10, 10, 10) };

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
        var second = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        second.Tick += (_, _) => Hands();
        second.Start();
        _digital.HorizontalAlignment = HorizontalAlignment.Center;
        panel.Children.Add(Gadget("Часы", clock, _digital));

        _day.HorizontalAlignment = _month.HorizontalAlignment = HorizontalAlignment.Center;
        panel.Children.Add(Gadget("Календарь", _day, _month));
        panel.Children.Add(Gadget("Слайды", _photo));

        var meters = new StackPanel { Width = Meter };
        meters.Children.Add(_cpuText);
        meters.Children.Add(Track(_cpuBar));
        meters.Children.Add(_ramText);
        meters.Children.Add(Track(_ramBar));
        panel.Children.Add(Gadget("Система", meters));

        _panel = panel;
        var root = new Grid();
        root.Children.Add(new Frame9("sidebar", 4)
        {
            // Scrolls with the wheel when a wide sidebar makes the gadgets taller than the screen.
            Child = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden }
        });
        var grip = Grip.Create(System.Windows.Input.Cursors.SizeWE, () => shell.Resize(sidebar: Grip.Right(this) - Grip.Pointer(this).X), shell.EndResize);
        grip.Width = 6;
        grip.HorizontalAlignment = HorizontalAlignment.Left;
        root.Children.Add(grip);
        Content = root;
        _photo.Source = Skin.Bitmap("wallpaper");

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) => Update();
        timer.Start();
        Update();
    }

    private static Image Bar() => new() { Source = Skin.Bitmap("meter"), Stretch = Stretch.Fill, Height = 10, HorizontalAlignment = HorizontalAlignment.Left };

    private static UIElement Track(Image bar) =>
        new Frame9("inset", 6) { Height = 14, Margin = new Thickness(0, 3, 0, 8), Child = new Border { Padding = new Thickness(2), Child = bar } };

    private static UIElement Gadget(string title, params UIElement[] parts)
    {
        var stack = new StackPanel { Margin = new Thickness(10, 6, 10, 10) };
        var head = Skin.Label(title, 10, Skin.Dim);
        head.Margin = new Thickness(0, 0, 0, 6);
        stack.Children.Add(head);
        foreach (var part in parts) stack.Children.Add(part);
        return new Frame9("panel", 16) { Child = stack, Margin = new Thickness(0, 0, 0, 8), Opacity = .94 };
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

        if (++_ticks % 15 == 0) NextSlide();
    }

    private void Hands()
    {
        var now = DateTime.Now;
        _hour.Angle = (now.Hour % 12) * 30 + now.Minute * .5;
        _minute.Angle = now.Minute * 6 + now.Second * .1;
        _second.Angle = now.Second * 6;
        _digital.Text = now.ToString("HH:mm");
    }

    private void NextSlide()
    {
        try
        {
            var folder = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            var files = Directory.EnumerateFiles(folder).Where(f => new[] { ".jpg", ".jpeg", ".png", ".bmp" }
                .Contains(Path.GetExtension(f).ToLowerInvariant())).Take(100).ToArray();
            if (files.Length == 0) return;
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(files[_slide++ % files.Length]);
            image.DecodePixelWidth = 320;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            _photo.Source = image;
        }
        catch (Exception ex) { Program.Log(ex.Message); }
    }

    public void Scale(double s) => _panel.LayoutTransform = new ScaleTransform(s, s);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        AddExStyle(0x08000080); // No-activate, so it never covers the program in use.
    }
}
