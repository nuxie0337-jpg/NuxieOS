using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NuxieShell;

internal static class Skin
{
    private static readonly Dictionary<string, BitmapSource> Cache = new();
    public static readonly Brush Text = Freeze(Color.FromRgb(232, 238, 255));
    public static readonly Brush Dim = Freeze(Color.FromRgb(150, 164, 200));

    private static Brush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public static void Font(string family, params Window[] windows)
    {
        foreach (var window in windows) window.FontFamily = new FontFamily(string.IsNullOrWhiteSpace(family) ? "Segoe UI" : family);
    }

    public static BitmapSource Bitmap(string name)
    {
        if (Cache.TryGetValue(name, out var found)) return found;
        var image = new BitmapImage();
        image.BeginInit();
        image.UriSource = new Uri("pack://application:,,,/Assets/" + name + ".png");
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.EndInit();
        image.Freeze();
        return Cache[name] = image;
    }

    // A bundled .ico, such as one of NuxieOS's own Midnight Aero icons - unlike Bitmap(), not
    // cached forever under one name, since several icon sets can share these short names.
    // These are multi-resolution icons (16px up to 256px in the same file); loading one as a
    // plain BitmapImage decodes whichever frame happens to be first in the file, which for this
    // set is the tiny 16px one blown up and blurry. Picking the largest frame instead is what
    // every normal icon viewer does.
    public static BitmapSource Icon(string path)
    {
        if (Cache.TryGetValue(path, out var found)) return found;
        var info = Application.GetResourceStream(new Uri("pack://application:,,,/" + path));
        using var stream = info.Stream;
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var frame = decoder.Frames.OrderByDescending(f => f.PixelWidth).First();
        frame.Freeze();
        return Cache[path] = frame;
    }

    // The Start button: the Aero orb normally, or the user's own flat round icon in simple mode -
    // that one has no separate hover/pressed art, so it just stays itself either way.
    public static BitmapSource Orb(string state) => Settings.Load().SimpleDesign ? Bitmap("orb_simple") : Bitmap("orb_" + state);

    // Blends a panel's own fill straight toward the accent colour, instead of washing a
    // translucent layer of it over a fixed dark glass texture (which always read as a faint,
    // muddy tint no matter how saturated the chosen colour was). tint is the 0-180 slider value;
    // at its top the panel becomes the accent colour outright.
    public static Brush Recolor(Color accent, double tint)
    {
        var strength = Math.Clamp(tint, 0, 180) / 180.0;
        var bg = Color.FromRgb(10, 12, 24);
        byte Mix(byte b, byte a) => (byte)Math.Round(b + (a - b) * strength);
        return new SolidColorBrush(Color.FromRgb(Mix(bg.R, accent.R), Mix(bg.G, accent.G), Mix(bg.B, accent.B)));
    }

    // A lighter tint of the chassis colour, for panels nested inside it (sidebar gadget cards)
    // so they read as raised surfaces tied to the chosen accent, instead of the fixed dark tile
    // the old glass art drew regardless of colour - which is what made them look like flat dark
    // patches once the chassis itself actually took on the accent colour.
    public static Brush CardFill(Color accent, double tint)
    {
        var bg = ((SolidColorBrush)Recolor(accent, tint)).Color;
        byte Lighten(byte c) => (byte)Math.Min(255, c + 22);
        return new SolidColorBrush(Color.FromRgb(Lighten(bg.R), Lighten(bg.G), Lighten(bg.B)));
    }

    public static Image Picture(ImageSource source, double size)
    {
        var image = new Image { Source = source, Width = size, Height = size };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }

    public static TextBlock Label(string text, double size = 12, Brush color = null) => new()
    {
        Text = text, FontSize = size, Foreground = color ?? Text,
        TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
    };

    public static StackPanel Row(ImageSource icon, string text, double iconSize = 24)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        if (icon != null) { var i = Picture(icon, iconSize); i.Margin = new Thickness(0, 0, 8, 0); row.Children.Add(i); }
        row.Children.Add(Label(text));
        return row;
    }
}

// A bitmap frame stretched in nine slices, so corners stay sharp at any size.
internal class Frame9 : Decorator
{
    private BitmapSource _skin;
    private readonly int _slice;
    private readonly Dictionary<BitmapSource, ImageSource[]> _parts = new();

    public Frame9(string skin, int slice) { _skin = Skin.Bitmap(skin); _slice = slice; }

    public void Use(string skin) { _skin = Skin.Bitmap(skin); InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        if (!_parts.TryGetValue(_skin, out var parts))
        {
            parts = new ImageSource[9];
            int w = _skin.PixelWidth, h = _skin.PixelHeight, s = _slice;
            int[] xs = { 0, s, w - s, w }, ys = { 0, s, h - s, h };
            for (var i = 0; i < 9; i++)
            {
                int cx = i % 3, cy = i / 3;
                parts[i] = new CroppedBitmap(_skin, new Int32Rect(xs[cx], ys[cy], xs[cx + 1] - xs[cx], ys[cy + 1] - ys[cy]));
            }
            _parts[_skin] = parts;
        }
        var sx = Math.Min(_slice, RenderSize.Width / 2);
        var sy = Math.Min(_slice, RenderSize.Height / 2);
        double[] px = { 0, sx, RenderSize.Width - sx, RenderSize.Width }, py = { 0, sy, RenderSize.Height - sy, RenderSize.Height };
        var guides = new GuidelineSet(px, py);
        dc.PushGuidelineSet(guides);
        for (var i = 0; i < 9; i++)
        {
            int cx = i % 3, cy = i / 3;
            var r = new Rect(px[cx], py[cy], Math.Max(0, px[cx + 1] - px[cx]), Math.Max(0, py[cy + 1] - py[cy]));
            if (r.Width > 0 && r.Height > 0) dc.DrawImage(parts[i], r);
        }
        dc.Pop();
    }
}

internal sealed class GlassButton : Frame9
{
    private bool _down, _active;
    public event Action Click;

    public GlassButton(UIElement content, Action click = null) : base("btn", 10)
    {
        Child = new Border { Padding = new Thickness(10, 5, 10, 5), Child = content, Background = Brushes.Transparent };
        Margin = new Thickness(2);
        Cursor = System.Windows.Input.Cursors.Hand;
        if (click != null) Click += click;
        MouseEnter += (_, _) => Paint();
        MouseLeave += (_, _) => { _down = false; Paint(); };
        MouseLeftButtonDown += (_, e) => { _down = true; Paint(); e.Handled = true; };
        MouseLeftButtonUp += (_, e) =>
        {
            var fire = _down;
            _down = false; Paint(); e.Handled = true;
            if (fire) Click?.Invoke();
        };
    }

    public bool Active { set { if (_active != value) { _active = value; Paint(); } } }

    private void Paint() => Use(_down || _active ? "btn_down" : IsMouseOver ? "btn_hover" : "btn");
}
