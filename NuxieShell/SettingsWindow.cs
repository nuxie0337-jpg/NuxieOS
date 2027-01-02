using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NuxieShell;

// «Персонализация»: every change is saved at once and the shell applies it within a second.
internal sealed class SettingsWindow : AeroWindow
{
    private Settings _s = Settings.Load();
    private readonly TabControl _tabs = new() { Margin = new Thickness(6) };
    private readonly List<Action<Settings>> _changes = new();
    private readonly DispatcherTimer _write = new() { Interval = TimeSpan.FromMilliseconds(150) };

    public SettingsWindow(string tab) : base("Персонализация", Icons.Personalize, 560, 520)
    {
        _write.Tick += (_, _) => Flush();
        Closed += (_, _) => Flush();
        Body = _tabs;
        Build();
        _tabs.SelectedIndex = tab switch { "wallpaper" => 1, "sidebar" => 2, "taskbar" => 3, "windows" => 4, "lock" => 5, _ => 0 };
    }

    // Sliders send many values; they are written together.
    private void Set(Action<Settings> change)
    {
        change(_s);
        _changes.Add(change);
        _write.Stop();
        _write.Start();
    }

    private void Flush()
    {
        _write.Stop();
        if (_changes.Count == 0) return;
        var changes = _changes.ToList();
        _changes.Clear();
        _s = Settings.Change(s => changes.ForEach(c => c(s)));
    }

    private StackPanel Page(string name)
    {
        var stack = new StackPanel { Margin = new Thickness(12) };
        _tabs.Items.Add(new TabItem { Header = name, Content = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } });
        return stack;
    }

    private static void Head(Panel page, string text) =>
        page.Children.Add(new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 4) });

    private void Check(Panel page, string text, bool value, Action<Settings, bool> set)
    {
        var box = new CheckBox { Content = text, IsChecked = value, Margin = new Thickness(0, 3, 0, 3) };
        box.Click += (_, _) => Set(s => set(s, box.IsChecked == true));
        page.Children.Add(box);
    }

    private void Range(Panel page, string text, double min, double max, double value, Action<Settings, double> set, string unit = "")
    {
        var label = new TextBlock { Width = 210 };
        var slider = new Slider { Minimum = min, Maximum = max, Value = value, Width = 240, TickFrequency = max <= 1 ? .05 : 1, IsSnapToTickEnabled = true };
        void Caption() => label.Text = text + ": " + (max <= 1 ? Math.Round(slider.Value * 100) + " %" : Math.Round(slider.Value) + unit);
        slider.ValueChanged += (_, _) => { Caption(); var v = slider.Value; Set(s => set(s, v)); };
        Caption();
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3) };
        row.Children.Add(label);
        row.Children.Add(slider);
        page.Children.Add(row);
    }

    private void Choice(Panel page, string text, (string Label, string Value)[] options, string value, Action<Settings, string> set)
    {
        var box = new ComboBox { Width = 240 };
        foreach (var (label, v) in options) box.Items.Add(new ComboBoxItem { Content = label, Tag = v, IsSelected = v == value });
        box.SelectionChanged += (_, _) => { if (box.SelectedItem is ComboBoxItem item) Set(s => set(s, (string)item.Tag)); };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3) };
        row.Children.Add(new TextBlock { Text = text, Width = 210, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(box);
        page.Children.Add(row);
    }

    // A path with buttons to choose and to clear it.
    private void PathRow(Panel page, string current, string fallback, Func<string> choose, Action<Settings, string> set)
    {
        var text = new TextBlock { Text = current.Length > 0 ? current : fallback, Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
        page.Children.Add(text);
        var bar = Ui.Bar(Ui.Button("Выбрать…", () =>
        {
            if (choose() is not { } path) return;
            text.Text = path;
            Set(s => set(s, path));
        }), Ui.Button("По умолчанию", () => { text.Text = fallback; Set(s => set(s, "")); }));
        bar.Margin = new Thickness(0);
        page.Children.Add(bar);
    }

    private void Build()
    {
        var look = Page("Оформление");
        Head(look, "Цвет оформления");
        var swatches = new WrapPanel();
        var hex = new TextBox { Text = _s.Accent, Width = 90, VerticalContentAlignment = VerticalAlignment.Center };
        foreach (var color in new[] { "#1E2D5C", "#0B5394", "#0F6B6B", "#2F6B2A", "#7A5C00", "#9A3B12", "#8B1E3F", "#5B2A86", "#3A3A3A", "#101014", "#C9D8F0" })
        {
            var swatch = new Button { Width = 30, Height = 30, Margin = new Thickness(0, 0, 4, 4), Background = (Brush)new BrushConverter().ConvertFromString(color), ToolTip = color };
            swatch.Click += (_, _) => hex.Text = color;
            swatches.Children.Add(swatch);
        }
        look.Children.Add(swatches);
        hex.TextChanged += (_, _) =>
        {
            var value = hex.Text.Trim();
            if (System.Text.RegularExpressions.Regex.IsMatch(value, "^#[0-9A-Fa-f]{6}$")) Set(s => s.Accent = value);
        };
        var own = new StackPanel { Orientation = Orientation.Horizontal };
        own.Children.Add(new TextBlock { Text = "Свой цвет (#RRGGBB): ", VerticalAlignment = VerticalAlignment.Center });
        own.Children.Add(hex);
        look.Children.Add(own);
        Range(look, "Окраска панелей этим цветом", 0, 180, _s.Tint, (s, v) => s.Tint = v);
        Head(look, "Шрифт и значки");
        Choice(look, "Шрифт панелей и меню",
            new[] { "Segoe UI", "Tahoma", "Verdana", "Calibri", "Trebuchet MS", "Georgia", "Consolas", "Comic Sans MS" }.Select(f => (f, f)).ToArray(),
            _s.Font, (s, v) => s.Font = v);
        Range(look, "Значки рабочего стола", 24, 64, _s.IconSize, (s, v) => s.IconSize = v, " px");
        Choice(look, "Набор значков",
            new[] { ("Системные (Aero)", "system"), ("Midnight Aero (свои значки Nuxie)", "midnight") },
            _s.IconTheme, (s, v) => s.IconTheme = v);
        Check(look, "Упрощённый вид (как в Windows 10): без эффекта стекла на окнах, свой значок «Пуск»",
            _s.SimpleDesign, (s, v) => s.SimpleDesign = v);
        Head(look, "Невидимые папки рабочего стола");
        look.Children.Add(new TextBlock
        {
            Text = "Создаёт папку на рабочем столе без имени и без значка. Остальное содержимое рабочего стола не меняется.",
            TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 4)
        });
        var invisibleList = new StackPanel();
        look.Children.Add(Ui.Button("Создать невидимую папку", CreateInvisibleFolder));
        look.Children.Add(invisibleList);
        RebuildInvisibleList(invisibleList);

        var wall = Page("Обои и слайды");
        Head(wall, "Обои");
        PathRow(wall, _s.Wallpaper, "Фирменные обои Nuxie", () =>
        {
            var dialog = new OpenFileDialog { Filter = "Картинки|*.png;*.jpg;*.jpeg;*.bmp;*.gif" };
            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        }, (s, v) => s.Wallpaper = v);
        Choice(wall, "Расположение", new[] { ("Заполнить", "UniformToFill"), ("По размеру", "Uniform"), ("Растянуть", "Fill"), ("По центру", "None") },
            _s.WallpaperFit, (s, v) => s.WallpaperFit = v);
        Range(wall, "Затемнение обоев", 0, 220, _s.WallpaperDim, (s, v) => s.WallpaperDim = v);
        Head(wall, "Слайд-шоу");
        PathRow(wall, _s.SlideFolder, "Папка «Изображения»", () =>
        {
            var dialog = new OpenFolderDialog();
            return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
        }, (s, v) => s.SlideFolder = v);
        Choice(wall, "Менять слайды", new[] { ("Только вручную", "0"), ("Каждые 5 секунд", "5"), ("Каждые 15 секунд", "15"),
                ("Каждые 30 секунд", "30"), ("Каждую минуту", "60"), ("Каждые 5 минут", "300"), ("Каждые 30 минут", "1800") },
            _s.SlideSeconds.ToString(), (s, v) => s.SlideSeconds = int.Parse(v));
        Check(wall, "Показывать слайды и на рабочем столе вместо обоев", _s.SlidesAsWallpaper, (s, v) => s.SlidesAsWallpaper = v);

        var side = Page("Боковая панель");
        Check(side, "Показывать боковую панель", _s.Sidebar, (s, v) => s.Sidebar = v);
        Head(side, "Режим");
        Choice(side, "Взаимодействие с окнами", new[] { ("Как панель задач: окна уступают место", "dock"), ("Отдельное окно: можно двигать", "window") },
            _s.SidebarFloating ? "window" : "dock", (s, v) => s.SidebarFloating = v == "window");
        Choice(side, "Сторона (в первом режиме)", new[] { ("Справа", "right"), ("Слева", "left") }, _s.SidebarLeft ? "left" : "right", (s, v) => s.SidebarLeft = v == "left");
        Check(side, "Отдельное окно держать поверх остальных", _s.SidebarOnTop, (s, v) => s.SidebarOnTop = v);
        Range(side, "Ширина", 140, 340, _s.SidebarWidth, (s, v) => s.SidebarWidth = v, " px");
        Range(side, "Непрозрачность", .3, 1, _s.SidebarOpacity, (s, v) => s.SidebarOpacity = v);
        Head(side, "Гаджеты и их порядок");
        Gadgets(side);

        var bar = Page("Панель задач");
        Range(bar, "Высота", 36, 80, _s.BarHeight, (s, v) => s.BarHeight = v, " px");
        Check(bar, "Подписи на кнопках окон", _s.TaskLabels, (s, v) => s.TaskLabels = v);
        Check(bar, "Секунды в часах", _s.ClockSeconds, (s, v) => s.ClockSeconds = v);
        Check(bar, "Значок батареи (только пока на компьютере есть батарея)", _s.ShowBattery, (s, v) => s.ShowBattery = v);

        var windows = Page("Окна программ");
        Check(windows, "Красить рамки и заголовки чужих окон в цвет оформления", _s.ThemeWindows, (s, v) => s.ThemeWindows = v);
        Check(windows, "Прямые углы вместо скруглённых", _s.SquareWindows, (s, v) => s.SquareWindows = v);
        Head(windows, "Не трогать программы (имена через запятую)");
        var skip = new TextBox { Text = _s.WindowExceptions };
        skip.TextChanged += (_, _) => { var v = skip.Text; Set(s => s.WindowExceptions = v); };
        windows.Children.Add(skip);
        windows.Children.Add(new TextBlock
        {
            Text = "Кнопки «свернуть, развернуть, закрыть» у чужих окон остаются системными. Программы со своим заголовком (браузеры, Office) получают только цвет рамки. Окна программ, запущенных от администратора, не меняются.",
            TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 10, 0, 0)
        });
        Head(windows, "Окна Nuxie");
        Check(windows, "Желейный эффект при перетаскивании (нужен перезапуск окна)", _s.WindowJiggle, (s, v) => s.WindowJiggle = v);

        var fun = Page("Экран блокировки");
        Head(fun, "Картинка экрана блокировки Windows");
        var lockText = new TextBlock { Text = _s.LockScreen.Length > 0 ? _s.LockScreen : "Обычная", Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
        fun.Children.Add(lockText);
        var lockBar = Ui.Bar(
            Ui.Button("Выбрать…", () =>
            {
                var dialog = new OpenFileDialog { Filter = "Картинки|*.png;*.jpg;*.jpeg;*.bmp" };
                if (dialog.ShowDialog(this) != true) return;
                if (!LockScreen.Apply(dialog.FileName)) { MessageBox.Show("Нужны права администратора, и нужно подтвердить запрос UAC.", "Nuxie OS"); return; }
                lockText.Text = dialog.FileName;
                Set(s => s.LockScreen = dialog.FileName);
            }),
            Ui.Button("Обычная", () =>
            {
                if (!LockScreen.Clear()) { MessageBox.Show("Нужны права администратора, и нужно подтвердить запрос UAC.", "Nuxie OS"); return; }
                lockText.Text = "Обычная";
                Set(s => s.LockScreen = "");
            }));
        lockBar.Margin = new Thickness(0);
        fun.Children.Add(lockBar);
        fun.Children.Add(new TextBlock
        {
            Text = "Меняет системную картинку блокировки через тот же ключ реестра, которым пользуется сама Windows (Параметры -> Персонализация -> Экран блокировки на выпусках с групповой политикой). Каждое изменение спрашивает подтверждение UAC, потому что правит системный, а не ваш собственный параметр.",
            TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 10, 0, 0)
        });
    }

    private void Gadgets(Panel page)
    {
        var names = new Dictionary<string, string> { ["clock"] = "Часы", ["calendar"] = "Календарь", ["slides"] = "Слайды", ["system"] = "Система" };
        var list = new StackPanel();
        page.Children.Add(list);
        void Fill()
        {
            list.Children.Clear();
            var shown = _s.ShownGadgets().ToList();
            foreach (var id in shown.Concat(Settings.AllGadgets.Except(shown)).ToList())
            {
                var box = new CheckBox { Content = names[id], IsChecked = shown.Contains(id), Width = 140, VerticalAlignment = VerticalAlignment.Center };
                box.Click += (_, _) =>
                {
                    var next = shown.ToList();
                    if (box.IsChecked == true) next.Add(id); else next.Remove(id);
                    Set(s => s.Gadgets = next);
                    Fill();
                };
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 1) };
                row.Children.Add(box);
                foreach (var (mark, by) in new[] { ("▲", -1), ("▼", 1) })
                {
                    var i = shown.IndexOf(id);
                    var move = Ui.Button(mark, () =>
                    {
                        var next = shown.ToList();
                        (next[i], next[i + by]) = (next[i + by], next[i]);
                        Set(s => s.Gadgets = next);
                        Fill();
                    });
                    move.IsEnabled = i >= 0 && i + by >= 0 && i + by < shown.Count;
                    row.Children.Add(move);
                }
                list.Children.Add(row);
            }
        }
        Fill();
    }

    // The desktop draws a folder whose path is in InvisibleFolders with a blank name and a
    // blank icon (see Desktop.cs); nothing here touches the folder's real name on disk, so
    // there's no risk from blank or exotic Unicode filenames.
    private static string DesktopDir => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    private void CreateInvisibleFolder()
    {
        var name = "Новая папка";
        var path = Path.Combine(DesktopDir, name);
        for (var i = 2; Directory.Exists(path) || File.Exists(path); i++) path = Path.Combine(DesktopDir, name + " (" + i + ")");
        try { Directory.CreateDirectory(path); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Nuxie OS"); return; }
        Set(s => s.InvisibleFolders.Add(path));
        RebuildInvisibleList(_invisibleList);
    }

    private StackPanel _invisibleList;

    private void RebuildInvisibleList(StackPanel list)
    {
        _invisibleList = list;
        list.Children.Clear();
        foreach (var path in _s.InvisibleFolders.Where(Directory.Exists).ToList())
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
            row.Children.Add(new TextBlock { Text = path, Width = 340, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(Ui.Button("Показать", () => { Set(s => s.InvisibleFolders.Remove(path)); RebuildInvisibleList(list); }));
            list.Children.Add(row);
        }
    }
}
