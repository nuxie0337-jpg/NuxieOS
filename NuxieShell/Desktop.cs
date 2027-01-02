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
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.IO.Path;

namespace NuxieShell;

internal sealed class DesktopWindow : ShellWindow
{
    private sealed class Tile : Border
    {
        public string Name_;
        public string FilePath; // Null for Nuxie's own icons, which cannot be moved or deleted.
        public Action Open;
        public bool Selected;
        public void Paint() => Background = Selected ? new SolidColorBrush(Color.FromArgb(110, 110, 160, 255))
            : IsMouseOver ? new SolidColorBrush(Color.FromArgb(55, 120, 160, 255)) : Brushes.Transparent;
        public string Key => FilePath ?? "nuxie:" + Name_;
    }

    // A Canvas, not a WrapPanel: icons keep whatever position the user dragged them to instead
    // of snapping back into an auto-flow grid. New icons with no saved position still get
    // auto-placed into the next free grid slot, the same top-down-then-next-column order the
    // old WrapPanel used, so a fresh desktop still looks tidy.
    private readonly Canvas _icons = new();
    private readonly Image _back = new(), _front = new();
    private readonly Border _dim = new();
    private readonly Canvas _overlay = new() { IsHitTestVisible = false };
    private readonly Rectangle _band = new()
    {
        Fill = new SolidColorBrush(Color.FromArgb(60, 90, 150, 255)), Stroke = new SolidColorBrush(Color.FromRgb(130, 180, 255)),
        StrokeThickness = 1, Visibility = Visibility.Collapsed
    };
    private readonly Grid _root = new() { Background = Brushes.Black, Focusable = true };
    private readonly Shell _shell;
    private Point _from;
    private bool _banding;
    private HashSet<Tile> _before = new();
    private Tile _anchor;
    private Point? _press;
    private FileSystemWatcher[] _watchers;
    private readonly DispatcherTimer _later = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private double _insetLeft = 10, _insetTop = 10, _insetRight, _insetBottom;
    private bool _draggingIcon;
    private Dictionary<Tile, Point> _dragStarts = new();

    public void Inset(double left, double right, double bottom)
    {
        _insetLeft = left + 10; _insetTop = 10; _insetRight = right; _insetBottom = bottom + 10;
    }

    public DesktopWindow(Shell shell) : base(false)
    {
        _shell = shell;
        Title = "Nuxie Desktop";
        _back.Stretch = _front.Stretch = Stretch.UniformToFill;
        _overlay.Children.Add(_band);
        foreach (var layer in new UIElement[] { _back, _front, _dim, _icons, _overlay }) _root.Children.Add(layer);
        Content = _root;

        _root.MouseLeftButtonDown += StartBand;
        _root.MouseMove += MoveBand;
        _root.MouseLeftButtonUp += (_, _) => EndBand();
        _root.LostMouseCapture += (_, _) => EndBand();
        _root.MouseRightButtonUp += (_, e) => { Select(null); OpenMenu(EmptyMenu()); e.Handled = true; };
        _root.AllowDrop = true;
        _root.Drop += (_, e) => DropInto(e, Desktop);
        PreviewKeyDown += Keys;

        _later.Tick += (_, _) => { _later.Stop(); Refresh(); };
        _watchers = Folders.Where(Directory.Exists).Select(folder =>
        {
            var w = new FileSystemWatcher(folder) { EnableRaisingEvents = true };
            FileSystemEventHandler changed = (_, _) => Dispatcher.BeginInvoke(new Action(() => { _later.Stop(); _later.Start(); }));
            w.Created += changed; w.Deleted += changed;
            w.Renamed += (s, e) => changed(s, e);
            return w;
        }).ToArray();
        Apply();
    }

    private static string Desktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    private static string[] Folders => new[] { Desktop, Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory) };

    public void Apply()
    {
        var s = _shell.Settings;
        _dim.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(s.WallpaperDim, 0, 220), 2, 3, 14));
        var fit = Enum.TryParse<Stretch>(s.WallpaperFit, out var parsed) ? parsed : Stretch.UniformToFill;
        _back.Stretch = _front.Stretch = fit;
        if (!s.SlidesAsWallpaper || _front.Source == null) SetWallpaper(Pictures.Load(s.Wallpaper, 3840) ?? Skin.Bitmap("wallpaper"));
        Refresh();
    }

    public void SetWallpaper(ImageSource image)
    {
        _back.Source = _front.Source;
        _front.Source = image;
        _front.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(600)));
    }

    public void Refresh()
    {
        var selected = Tiles.Where(t => t.Selected).Select(t => t.Key).ToHashSet();
        _icons.Children.Clear();
        _anchor = null;
        _nextSlot = 0;
        Add("Компьютер", Icons.Computer, () => Apps.Start("explorer"), null);
        Add("Корзина", Icons.RecycleBin, () => Apps.Start("bin"), null);
        foreach (var app in Apps.All.Where(x => x.Id is not ("explorer" or "system" or "settings")))
            Add(app.Name, app.Icon(), () => Apps.Start(app.Id), null);
        try
        {
            foreach (var path in Folders.Where(Directory.Exists).SelectMany(Directory.EnumerateFileSystemEntries).Take(150))
            {
                if ((File.GetAttributes(path) & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                // A shortcut to a replaced program is already covered by the Nuxie icon above.
                if (Apps.Hidden(Path.GetFileNameWithoutExtension(path), path)) continue;
                var invisible = _shell.Settings.InvisibleFolders.Contains(path);
                var name = invisible ? "" : Path.GetExtension(path).ToLowerInvariant() is ".lnk" or ".url" ? Path.GetFileNameWithoutExtension(path) : Path.GetFileName(path);
                var target = path;
                Add(name, invisible ? Icons.Blank : Icons.ForPath(path), () => Apps.Open(target), path);
            }
        }
        catch (Exception ex) { Program.Log(ex.Message); }
        foreach (var tile in Tiles.Where(t => selected.Contains(t.Key))) { tile.Selected = true; tile.Paint(); }
    }

    private IEnumerable<Tile> Tiles => _icons.Children.OfType<Tile>();
    private List<string> SelectedFiles => Tiles.Where(t => t.Selected && t.FilePath != null).Select(t => t.FilePath).ToList();

    // Where a freshly-added icon with no saved position goes: the same top-down,
    // next-column-when-full order the old WrapPanel laid icons out in.
    private int _nextSlot;

    private Point SnapToGrid(Point p, double tileW, double tileH)
    {
        var col = Math.Max(0, Math.Round((p.X - _insetLeft) / tileW));
        var row = Math.Max(0, Math.Round((p.Y - _insetTop) / tileH));
        return new Point(_insetLeft + col * tileW, _insetTop + row * tileH);
    }

    private void ToggleSnapIcons(bool on)
    {
        if (!on) { _shell.Change(s => s.SnapIcons = false); return; }
        // Align to grid: also tidies whatever is already on the desktop, the same way classic
        // Windows' "Align icons to grid" did, not just icons dragged from now on.
        var snapped = Tiles.ToDictionary(t => t.Key, t => SnapToGrid(new Point(Canvas.GetLeft(t), Canvas.GetTop(t)), t.Width, t.Height));
        _shell.Change(s => { s.SnapIcons = true; foreach (var (k, v) in snapped) s.IconPositions[k] = new[] { v.X, v.Y }; });
    }

    private Point AutoSlot(double tileWidth, double tileHeight)
    {
        // The very first Refresh() runs from the constructor, before Shell.Layout() has ever sized
        // this window or called Inset() - ActualHeight is still 0 at that point. Falling back to the
        // screen height keeps that first pass sane instead of cramming every icon into one row.
        var height = _root.ActualHeight > 0 ? _root.ActualHeight : SystemParameters.PrimaryScreenHeight;
        var rows = Math.Max(1, (int)((height - _insetTop - _insetBottom) / tileHeight));
        var col = _nextSlot / rows;
        var row = _nextSlot % rows;
        _nextSlot++;
        return new Point(_insetLeft + col * tileWidth, _insetTop + row * tileHeight);
    }

    private void Add(string name, ImageSource icon, Action open, string path)
    {
        var size = Math.Clamp(_shell.Settings.IconSize, 24, 64);
        var text = Skin.Label(name);
        text.TextAlignment = TextAlignment.Center;
        text.TextWrapping = TextWrapping.Wrap;
        text.MaxHeight = 34;
        text.Effect = new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 1, BlurRadius = 3, Color = Colors.Black };
        var stack = new StackPanel();
        stack.Children.Add(Skin.Picture(icon, size));
        stack.Children.Add(text);
        var tile = new Tile
        {
            Name_ = name, FilePath = path, Open = open, Width = size + 56, Height = size + 48,
            Padding = new Thickness(4, 6, 4, 2), Child = stack, Background = Brushes.Transparent, CornerRadius = new CornerRadius(5), ToolTip = name.Length > 0 ? name : null
        };
        var saved = _shell.Settings.IconPositions.TryGetValue(tile.Key, out var p) && p.Length == 2 ? new Point(p[0], p[1]) : AutoSlot(tile.Width, tile.Height);
        Canvas.SetLeft(tile, saved.X);
        Canvas.SetTop(tile, saved.Y);
        tile.MouseEnter += (_, _) => tile.Paint();
        tile.MouseLeave += (_, _) => tile.Paint();
        tile.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            Activate();
            _root.Focus();
            if (e.ClickCount == 2) { _press = null; open(); return; }
            var mods = Keyboard.Modifiers;
            if ((mods & ModifierKeys.Control) != 0) { tile.Selected = !tile.Selected; tile.Paint(); }
            else if ((mods & ModifierKeys.Shift) != 0 && _anchor != null)
            {
                var all = Tiles.ToList();
                int a = all.IndexOf(_anchor), b = all.IndexOf(tile);
                for (var i = 0; i < all.Count; i++) { all[i].Selected = i >= Math.Min(a, b) && i <= Math.Max(a, b); all[i].Paint(); }
                return;
            }
            else if (!tile.Selected) Select(tile);
            _anchor = tile;
            _press = e.GetPosition(_root);
        };
        // A free-form drag of the icon(s) themselves, not a file drag: lets icons go anywhere
        // on the desktop instead of snapping back into the auto-flow grid.
        tile.MouseMove += (_, e) =>
        {
            if (_press is not { } start || e.LeftButton != MouseButtonState.Pressed || !tile.Selected) return;
            var now = e.GetPosition(_root);
            if (!_draggingIcon)
            {
                if (Math.Abs(now.X - start.X) < 6 && Math.Abs(now.Y - start.Y) < 6) return;
                _draggingIcon = true;
                _dragStarts = Tiles.Where(t => t.Selected).ToDictionary(t => t, t => new Point(Canvas.GetLeft(t), Canvas.GetTop(t)));
                tile.CaptureMouse();
            }
            var dx = now.X - start.X;
            var dy = now.Y - start.Y;
            var snap = _shell.Settings.SnapIcons;
            foreach (var (t, origin) in _dragStarts)
            {
                var x = Math.Clamp(origin.X + dx, 0, Math.Max(0, _root.ActualWidth - t.Width));
                var y = Math.Clamp(origin.Y + dy, 0, Math.Max(0, _root.ActualHeight - t.Height));
                if (snap) { var p = SnapToGrid(new Point(x, y), t.Width, t.Height); (x, y) = (p.X, p.Y); }
                Canvas.SetLeft(t, x);
                Canvas.SetTop(t, y);
            }
        };
        tile.MouseLeftButtonUp += (_, e) =>
        {
            if (_draggingIcon)
            {
                tile.ReleaseMouseCapture();
                Settings.Change(s => { foreach (var t in _dragStarts.Keys) s.IconPositions[t.Key] = new[] { Canvas.GetLeft(t), Canvas.GetTop(t) }; });
                _draggingIcon = false;
            }
            else if (_press != null && Keyboard.Modifiers == ModifierKeys.None) Select(tile);
            _press = null;
            e.Handled = true;
        };
        tile.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            Activate();
            _root.Focus();
            if (!tile.Selected) Select(tile);
            OpenMenu(IconMenu(tile));
        };
        if (path != null && Directory.Exists(path))
        {
            tile.AllowDrop = true;
            tile.Drop += (_, e) => DropInto(e, path);
        }
        _icons.Children.Add(tile);
    }

    private static void DropInto(DragEventArgs e, string folder)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        e.Handled = true;
        // Letting icons go on the desktop itself must not move shared shortcuts into the user's folder.
        if (folder == Desktop && (e.KeyStates & DragDropKeyStates.ControlKey) == 0)
            files = files.Where(f => !Folders.Contains(Path.GetDirectoryName(f), StringComparer.OrdinalIgnoreCase)).ToArray();
        FileActions.Drop(files, folder, e.KeyStates);
    }

    private void Select(Tile only)
    {
        foreach (var tile in Tiles) { tile.Selected = tile == only; tile.Paint(); }
    }

    private void StartBand(object sender, MouseButtonEventArgs e)
    {
        Activate();
        _root.Focus();
        _from = e.GetPosition(_root);
        _before = (Keyboard.Modifiers & ModifierKeys.Control) != 0 ? Tiles.Where(t => t.Selected).ToHashSet() : new HashSet<Tile>();
        foreach (var tile in Tiles) { tile.Selected = _before.Contains(tile); tile.Paint(); }
        _banding = true;
        _root.CaptureMouse();
    }

    private void MoveBand(object sender, MouseEventArgs e)
    {
        if (!_banding) return;
        var area = new Rect(_from, e.GetPosition(_root));
        Canvas.SetLeft(_band, area.X);
        Canvas.SetTop(_band, area.Y);
        _band.Width = area.Width;
        _band.Height = area.Height;
        _band.Visibility = Visibility.Visible;
        foreach (var tile in Tiles)
        {
            var box = new Rect(tile.TranslatePoint(new Point(), _root), tile.RenderSize);
            tile.Selected = _before.Contains(tile) || area.IntersectsWith(box);
            tile.Paint();
        }
    }

    private void EndBand()
    {
        if (!_banding) return;
        _banding = false;
        _band.Visibility = Visibility.Collapsed;
        _root.ReleaseMouseCapture();
    }

    private void Keys(object sender, KeyEventArgs e)
    {
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        if (e.Key == Key.A && ctrl) foreach (var t in Tiles) { t.Selected = true; t.Paint(); }
        else if (e.Key == Key.Escape) Select(null);
        else if (e.Key == Key.Enter) foreach (var t in Tiles.Where(t => t.Selected).Take(10).ToList()) t.Open();
        else if (e.Key == Key.Delete) FileActions.Delete(SelectedFiles, shift);
        else if (e.Key == Key.F2 && SelectedFiles.Count == 1) FileActions.Rename(null, SelectedFiles[0]);
        else if (e.Key == Key.F5) Refresh();
        else if (e.Key == Key.C && ctrl) FileActions.ToClipboard(SelectedFiles, false);
        else if (e.Key == Key.X && ctrl) FileActions.ToClipboard(SelectedFiles, true);
        else if (e.Key == Key.V && ctrl) FileActions.Paste(Desktop);
        else return;
        e.Handled = true;
    }

    private void OpenMenu(ContextMenu menu)
    {
        menu.PlacementTarget = _root;
        menu.IsOpen = true;
    }

    public static MenuItem Item(string text, Action click, bool enabled = true)
    {
        var item = new MenuItem { Header = text, IsEnabled = enabled };
        item.Click += (_, _) => click();
        return item;
    }

    private ContextMenu IconMenu(Tile tile)
    {
        var menu = new ContextMenu();
        menu.Items.Add(Item("Открыть", tile.Open));
        var files = SelectedFiles;
        if (tile.FilePath == null)
        {
            if (tile.Name_ == "Корзина") menu.Items.Add(Item("Очистить корзину", () => FileOps.SHEmptyRecycleBin(IntPtr.Zero, null, 0)));
            if (tile.Name_ == "Компьютер") menu.Items.Add(Item("Свойства", () => Apps.Start("system")));
            return menu;
        }
        var one = files.Count == 1;
        menu.Items.Add(Item("Расположение файла", () => Apps.Start("explorer", Path.GetDirectoryName(tile.FilePath)), one));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Вырезать", () => FileActions.ToClipboard(files, true)));
        menu.Items.Add(Item("Копировать", () => FileActions.ToClipboard(files, false)));
        menu.Items.Add(Item("Копировать как путь", () => FileActions.Try(() => Clipboard.SetText(string.Join(Environment.NewLine, files)))));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Создать ярлык", () => FileActions.Shortcut(tile.FilePath, Desktop), one));
        menu.Items.Add(Item("Удалить", () => FileActions.Delete(files)));
        menu.Items.Add(Item("Переименовать", () => FileActions.Rename(null, tile.FilePath), one));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Свойства", () => FileActions.Properties(tile.FilePath), one));
        return menu;
    }

    private ContextMenu EmptyMenu()
    {
        var menu = new ContextMenu();
        var create = new MenuItem { Header = "Создать" };
        create.Items.Add(Item("Папку", () => FileActions.NewFolder(null, Desktop)));
        create.Items.Add(Item("Текстовый документ", () => FileActions.NewTextFile(Desktop)));
        menu.Items.Add(create);
        menu.Items.Add(Item("Вставить", () => FileActions.Paste(Desktop), Clipboard.ContainsFileDropList()));
        menu.Items.Add(Item("Обновить", Refresh));
        menu.Items.Add(Item("Открыть папку рабочего стола", () => Apps.Start("explorer", Desktop)));
        var snap = new MenuItem { Header = "Выравнивать значки по сетке", IsCheckable = true, IsChecked = _shell.Settings.SnapIcons };
        snap.Click += (_, _) => ToggleSnapIcons(snap.IsChecked == true);
        menu.Items.Add(snap);
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Следующий слайд", () => _shell.Slides.Step(1)));
        menu.Items.Add(Item("Боковая панель", _shell.ToggleSidebar));
        menu.Items.Add(Item("Персонализация", () => Apps.Start("settings")));
        menu.Items.Add(Item("Диспетчер задач", () => Apps.Start("taskmgr")));
        return menu;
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
