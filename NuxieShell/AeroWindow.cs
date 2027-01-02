using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace NuxieShell;

// A window with its own glass frame, so Nuxie programs never show the Windows 11 title bar.
internal class AeroWindow : Window
{
    private const double Caption = 30;
    private readonly Border _body = new() { Background = Brushes.White };
    private readonly Border _frame;
    private readonly TextBlock _title = Skin.Label("", 12, Brushes.White);

    protected UIElement Body { set => _body.Child = value; }

    public AeroWindow(string title, ImageSource icon, double width, double height)
    {
        Title = title;
        Icon = icon;
        // Never larger than the free part of the screen, or the edges end up out of reach.
        MinWidth = 260; MinHeight = 180;
        Width = Math.Min(width, SystemParameters.WorkArea.Width);
        Height = Math.Min(height, SystemParameters.WorkArea.Height);
        WindowStyle = WindowStyle.None;
        FontFamily = new FontFamily("Segoe UI");
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = Caption, ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false
        });

        var bar = new DockPanel { Height = Caption };
        var close = CaptionButton("✕", Color.FromRgb(200, 70, 55), Close);
        var max = CaptionButton("▢", Color.FromRgb(90, 130, 200), () =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);
        var min = CaptionButton("—", Color.FromRgb(90, 130, 200), () => WindowState = WindowState.Minimized);
        foreach (var button in new[] { close, max, min }) { DockPanel.SetDock(button, Dock.Right); bar.Children.Add(button); }
        var picture = Skin.Picture(icon, 18);
        picture.Margin = new Thickness(8, 0, 6, 0);
        DockPanel.SetDock(picture, Dock.Left);
        bar.Children.Add(picture);
        _title.Effect = new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 0, BlurRadius = 8, Color = Colors.Black };
        bar.Children.Add(_title);

        var dock = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        dock.Children.Add(bar);
        _body.Margin = new Thickness(6, 0, 6, 6);
        dock.Children.Add(_body);
        _frame = new Border { BorderBrush = new SolidColorBrush(Color.FromRgb(15, 22, 45)), BorderThickness = new Thickness(1), Child = dock };
        Content = _frame;
        _title.Text = title;
        RefreshAccent();
        // The glass used to be painted once from whatever the accent was when the window
        // opened, so a window left open while you picked a new colour never caught up.
        // Re-reading it costs nothing and Activated fires every time you come back to it.
        Activated += (_, _) => { _frame.Opacity = 1; RefreshAccent(); };
        Deactivated += (_, _) => _frame.Opacity = .9;

        if (Settings.Load().WindowJiggle) SetUpJiggle();
    }

    private string _accentKey;

    private void RefreshAccent()
    {
        var settings = Settings.Load();
        var key = settings.Accent + "|" + settings.SimpleDesign;
        if (key == _accentKey) return;
        _accentKey = key;
        var accent = settings.AccentColor();
        if (settings.SimpleDesign)
        {
            // Windows 10 flattened the title bar to one solid colour; no gradient, no shine.
            _frame.Background = new SolidColorBrush(accent);
            return;
        }
        Color Shade(double k) => k >= 0
            ? Color.FromRgb((byte)(accent.R + (255 - accent.R) * k), (byte)(accent.G + (255 - accent.G) * k), (byte)(accent.B + (255 - accent.B) * k))
            : Color.FromRgb((byte)(accent.R * (1 + k)), (byte)(accent.G * (1 + k)), (byte)(accent.B * (1 + k)));
        var glass = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, Caption), MappingMode = BrushMappingMode.Absolute };
        glass.GradientStops.Add(new GradientStop(Shade(.45), 0));
        glass.GradientStops.Add(new GradientStop(Shade(.18), .5));
        glass.GradientStops.Add(new GradientStop(Shade(0), .52));
        glass.GradientStops.Add(new GradientStop(Shade(.15), 1));
        _frame.Background = glass;
    }

    // A playful wobble while dragging, like a window on a spring - rotation plus a squash-and-
    // stretch along the way it's moving, for a genuinely jelly-like look rather than a plain
    // tilt. Cosmetic only, and only ever on Nuxie's own windows - there is no safe way to reach
    // into someone else's (that would need hooking their process or replacing DWM outright).
    private readonly RotateTransform _wobble = new();
    private readonly ScaleTransform _squash = new(1, 1);
    private double _lastLeft;
    private readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromMilliseconds(90) };

    private void SetUpJiggle()
    {
        _frame.RenderTransformOrigin = new Point(.5, 0);
        _frame.RenderTransform = new TransformGroup { Children = { _squash, _wobble } };
        _settle.Tick += (_, _) => { _settle.Stop(); Spring(0); };
        LocationChanged += (_, _) =>
        {
            if (WindowState != WindowState.Normal) return;
            var delta = Left - _lastLeft;
            _lastLeft = Left;
            Spring(Math.Clamp(delta * 1.6, -14, 14));
            _settle.Stop();
            _settle.Start();
        };
        SourceInitialized += (_, _) => _lastLeft = Left;
    }

    private void Spring(double angle)
    {
        var ms = angle == 0 ? 260 : 90;
        var ease = new System.Windows.Media.Animation.BackEase { Amplitude = .6, EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        _wobble.BeginAnimation(RotateTransform.AngleProperty, new System.Windows.Media.Animation.DoubleAnimation(angle, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease });
        var pull = Math.Clamp(Math.Abs(angle) / 14.0, 0, 1); // how hard this swing is, 0..1
        _squash.BeginAnimation(ScaleTransform.ScaleXProperty, new System.Windows.Media.Animation.DoubleAnimation(1 + pull * .12, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease });
        _squash.BeginAnimation(ScaleTransform.ScaleYProperty, new System.Windows.Media.Animation.DoubleAnimation(1 - pull * .08, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease });
    }

    protected void SetTitle(string title) => Title = _title.Text = title;

    private static UIElement CaptionButton(string mark, Color color, Action click)
    {
        // Flat in the simple, Windows-10-style look - no gradient there, to match the rest
        // of the flattened chrome; the usual glossy two-stop gradient otherwise.
        Brush fill = Settings.Load().SimpleDesign
            ? new SolidColorBrush(Color.FromArgb(200, color.R, color.G, color.B))
            : new LinearGradientBrush(Color.FromArgb(210, color.R, color.G, color.B), Color.FromArgb(120, color.R, color.G, color.B), 90);
        var button = new Border
        {
            Width = mark == "✕" ? 44 : 28, Height = 20, Margin = new Thickness(0, 0, mark == "✕" ? 6 : 1, 6),
            CornerRadius = new CornerRadius(0, 0, 4, 4), BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(150, 220, 235, 255)),
            Background = fill,
            Child = new TextBlock { Text = mark, Foreground = Brushes.White, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        button.MouseEnter += (_, _) => button.Opacity = .75;
        button.MouseLeave += (_, _) => button.Opacity = 1;
        button.MouseLeftButtonUp += (_, _) => click();
        return button;
    }

    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int size; public Native.RECT monitor, work; public int flags; }
    [StructLayout(LayoutKind.Sequential)] private struct MINMAXINFO { public int rx, ry, maxW, maxH, x, y, minW, minH, trackW, trackH; }
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        var square = 1; // DWMWCP_DONOTROUND
        DwmSetWindowAttribute(handle, 33, ref square, 4);
        HwndSource.FromHwnd(handle).AddHook(FitWorkArea);
    }

    // A borderless window would otherwise maximize over the taskbar.
    private static IntPtr FitWorkArea(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg != 0x24) return IntPtr.Zero; // WM_GETMINMAXINFO
        var info = new MONITORINFO { size = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(MonitorFromWindow(h, 2), ref info)) return IntPtr.Zero;
        var size = Marshal.PtrToStructure<MINMAXINFO>(l);
        size.x = info.work.L - info.monitor.L;
        size.y = info.work.T - info.monitor.T;
        size.maxW = info.work.R - info.work.L;
        size.maxH = info.work.B - info.work.T;
        Marshal.StructureToPtr(size, l, false);
        return IntPtr.Zero;
    }

    // Asks for one line of text; returns null when cancelled.
    public static string Ask(Window owner, string question, string value)
    {
        var dialog = new AeroWindow(question, Icons.Page, 340, 140) { Owner = owner, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false };
        var box = new TextBox { Text = value, Margin = new Thickness(10, 10, 10, 8), Padding = new Thickness(3) };
        var ok = new Button { Content = "ОК", Width = 80, IsDefault = true, Margin = new Thickness(0, 0, 6, 0) };
        var cancel = new Button { Content = "Отмена", Width = 80, IsCancel = true };
        ok.Click += (_, _) => dialog.DialogResult = true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(10, 0, 10, 10) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var stack = new StackPanel();
        stack.Children.Add(box);
        stack.Children.Add(buttons);
        dialog.Body = stack;
        dialog.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return dialog.ShowDialog() == true && box.Text.Trim().Length > 0 ? box.Text.Trim() : null;
    }

    // Same, but the characters are hidden -- for a Wi-Fi passphrase and the like.
    public static string AskPassword(Window owner, string question)
    {
        var dialog = new AeroWindow(question, Icons.Page, 340, 140) { Owner = owner, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false };
        var box = new PasswordBox { Margin = new Thickness(10, 10, 10, 8), Padding = new Thickness(3) };
        var ok = new Button { Content = "ОК", Width = 80, IsDefault = true, Margin = new Thickness(0, 0, 6, 0) };
        var cancel = new Button { Content = "Отмена", Width = 80, IsCancel = true };
        ok.Click += (_, _) => dialog.DialogResult = true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(10, 0, 10, 10) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var stack = new StackPanel();
        stack.Children.Add(box);
        stack.Children.Add(buttons);
        dialog.Body = stack;
        dialog.Loaded += (_, _) => box.Focus();
        return dialog.ShowDialog() == true ? box.Password : null;
    }
}
