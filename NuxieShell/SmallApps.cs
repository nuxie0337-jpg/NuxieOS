using System;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NuxieShell;

internal static class Ui
{
    public static Button Button(string text, Action click)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(8, 2, 8, 2) };
        button.Click += (_, _) => click();
        return button;
    }

    public static DockPanel WithTop(UIElement top, UIElement rest)
    {
        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        dock.Children.Add(top);
        dock.Children.Add(rest);
        return dock;
    }

    public static StackPanel Bar(params UIElement[] parts)
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4) };
        foreach (var part in parts) bar.Children.Add(part);
        return bar;
    }
}

internal sealed class NotepadWindow : AeroWindow
{
    private readonly TextBox _text = new()
    {
        AcceptsReturn = true, AcceptsTab = true, BorderThickness = new Thickness(0),
        FontFamily = new FontFamily("Consolas"), FontSize = 14,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
    };
    private string _file;
    private bool _dirty;
    private System.Text.Encoding _encoding = new System.Text.UTF8Encoding(false);

    public NotepadWindow(string file) : base("Блокнот", Icons.Notepad, 640, 440)
    {
        var bar = Ui.Bar(Ui.Button("Новый", New), Ui.Button("Открыть", Open), Ui.Button("Сохранить", () => Save()));
        Body = Ui.WithTop(bar, _text);
        if (file != null) Load(file); else Caption();
        _text.TextChanged += (_, _) => { _dirty = true; Caption(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) { Save(); e.Handled = true; } };
        Closing += (_, e) => e.Cancel = !MayDiscard();
        Loaded += (_, _) => _text.Focus();
    }

    private void Caption() => SetTitle((_dirty ? "*" : "") + (_file == null ? "Безымянный" : Path.GetFileName(_file)) + " — Блокнот");

    private bool MayDiscard()
    {
        if (!_dirty) return true;
        var answer = MessageBox.Show(this, "Сохранить изменения?", "Блокнот", MessageBoxButton.YesNoCancel);
        return answer == MessageBoxResult.No || (answer == MessageBoxResult.Yes && Save());
    }

    private void Load(string file)
    {
        try
        {
            if (new FileInfo(file).Length > 20_000_000) throw new IOException("Файл слишком большой для Блокнота.");
            var bytes = File.ReadAllBytes(file);
            // UTF-8 when the bytes are valid UTF-8, otherwise the Russian ANSI code page.
            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
            var bom = bytes.Length > 2 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            _encoding = new System.Text.UTF8Encoding(bom, true);
            if (bytes.Length > 1 && bytes[0] == 0xFF && bytes[1] == 0xFE) _encoding = System.Text.Encoding.Unicode;
            else try { _encoding.GetString(bytes); }
            catch (ArgumentException) { _encoding = System.Text.Encoding.GetEncoding(1251); }
            using var reader = new StreamReader(new MemoryStream(bytes), _encoding);
            _text.Text = reader.ReadToEnd();
            _file = file;
            _dirty = false;
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Блокнот"); }
        Caption();
    }

    private void New()
    {
        if (!MayDiscard()) return;
        _text.Text = "";
        _file = null;
        _dirty = false;
        Caption();
    }

    private void Open()
    {
        if (!MayDiscard()) return;
        var dialog = new OpenFileDialog { Filter = "Текст|*.txt;*.log;*.ini;*.md|Все файлы|*.*" };
        if (dialog.ShowDialog(this) == true) Load(dialog.FileName);
    }

    private bool Save()
    {
        if (_file == null)
        {
            var dialog = new SaveFileDialog { Filter = "Текст|*.txt|Все файлы|*.*", DefaultExt = ".txt" };
            if (dialog.ShowDialog(this) != true) return false;
            _file = dialog.FileName;
        }
        try { File.WriteAllText(_file, _text.Text, _encoding); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Блокнот"); return false; }
        _dirty = false;
        Caption();
        return true;
    }
}

internal sealed class CalculatorWindow : AeroWindow
{
    private readonly TextBox _line = new()
    {
        FontSize = 26, TextAlignment = TextAlignment.Right, IsReadOnly = true, Margin = new Thickness(6),
        Padding = new Thickness(4), Background = new SolidColorBrush(Color.FromRgb(226, 240, 228))
    };
    private string _expression = "";

    public CalculatorWindow() : base("Калькулятор", Icons.Calculator, 280, 380)
    {
        ResizeMode = ResizeMode.CanMinimize;
        var grid = new UniformGrid { Columns = 4, Margin = new Thickness(4) };
        foreach (var key in new[] { "C", "⌫", "%", "/", "7", "8", "9", "*", "4", "5", "6", "-", "1", "2", "3", "+", "±", "0", ".", "=" })
        {
            var button = new Button { Content = key, FontSize = 18, Margin = new Thickness(2), Focusable = false };
            button.Click += (_, _) => Press(key);
            grid.Children.Add(button);
        }
        Body = Ui.WithTop(_line, grid);
        TextInput += (_, e) => { foreach (var c in e.Text) if ("0123456789.+-*/%=,".Contains(c)) Press(c == ',' ? "." : c.ToString()); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Press("=");
            else if (e.Key == Key.Back) Press("⌫");
            else if (e.Key == Key.Escape) Press("C");
        };
        Show_();
    }

    private void Show_() => _line.Text = _expression.Length == 0 ? "0" : _expression;

    private void Press(string key)
    {
        if (_expression == "Ошибка") _expression = "";
        switch (key)
        {
            case "C": _expression = ""; break;
            case "⌫": if (_expression.Length > 0) _expression = _expression[..^1]; break;
            case "=": _expression = Evaluate(_expression); break;
            case "%": _expression = Evaluate("(" + _expression + ")/100"); break;
            case "±": _expression = Evaluate("-(" + _expression + ")"); break;
            default: if (_expression.Length < 40) _expression += key; break;
        }
        Show_();
    }

    private static string Evaluate(string expression)
    {
        try
        {
            // Every number becomes a decimal-point literal, so division is never integral.
            var floating = System.Text.RegularExpressions.Regex.Replace(expression, @"\d+(\.\d*)?",
                m => m.Value.Contains('.') ? m.Value + "0" : m.Value + ".0");
            var value = Convert.ToDouble(new DataTable().Compute(floating, null), CultureInfo.InvariantCulture);
            return double.IsFinite(value) ? value.ToString("0.##########", CultureInfo.InvariantCulture) : "Ошибка";
        }
        catch { return "Ошибка"; }
    }
}

internal sealed class PaintWindow : AeroWindow
{
    private readonly InkCanvas _canvas = new() { Width = 1200, Height = 800, Background = Brushes.White };

    public PaintWindow(string file) : base("Рисовалка", Icons.Paint, 760, 520)
    {
        var bar = Ui.Bar(Ui.Button("Открыть", Open), Ui.Button("Сохранить", Save), Ui.Button("Очистить", () => _canvas.Strokes.Clear()),
            Ui.Button("Ластик", () => _canvas.EditingMode = InkCanvasEditingMode.EraseByStroke));
        foreach (var color in new[] { Colors.Black, Colors.Red, Colors.Orange, Colors.Green, Colors.Blue, Colors.Purple })
        {
            var swatch = new Button { Width = 22, Height = 22, Margin = new Thickness(2, 0, 0, 0), Background = new SolidColorBrush(color) };
            swatch.Click += (_, _) => { _canvas.EditingMode = InkCanvasEditingMode.Ink; _canvas.DefaultDrawingAttributes.Color = color; };
            bar.Children.Add(swatch);
        }
        var size = new Slider { Minimum = 1, Maximum = 30, Value = 3, Width = 100, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        size.ValueChanged += (_, _) => _canvas.DefaultDrawingAttributes.Width = _canvas.DefaultDrawingAttributes.Height = size.Value;
        bar.Children.Add(size);
        _canvas.DefaultDrawingAttributes.Width = _canvas.DefaultDrawingAttributes.Height = 3;
        Body = Ui.WithTop(bar, new ScrollViewer
        {
            Content = _canvas, Background = Brushes.Gray,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        });
        if (file != null) Load(file);
    }

    private void Load(string file)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(file);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            _canvas.Strokes.Clear();
            _canvas.Width = image.PixelWidth;
            _canvas.Height = image.PixelHeight;
            _canvas.Background = new ImageBrush(image);
            SetTitle(Path.GetFileName(file) + " — Рисовалка");
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Рисовалка"); }
    }

    private void Open()
    {
        var dialog = new OpenFileDialog { Filter = "Картинки|*.png;*.jpg;*.jpeg;*.bmp" };
        if (dialog.ShowDialog(this) == true) Load(dialog.FileName);
    }

    private void Save()
    {
        var dialog = new SaveFileDialog { Filter = "PNG|*.png", DefaultExt = ".png" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var bitmap = new RenderTargetBitmap((int)_canvas.Width, (int)_canvas.Height, 96, 96, PixelFormats.Pbgra32);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
                dc.DrawRectangle(new VisualBrush(_canvas), null, new Rect(0, 0, _canvas.Width, _canvas.Height));
            bitmap.Render(visual);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(dialog.FileName);
            png.Save(stream);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Рисовалка"); }
    }
}

internal sealed class TaskManagerWindow : AeroWindow
{
    private sealed record Row(string Name, int Id, long Memory)
    {
        public override string ToString() => $"{Name,-34} {Id,7} {Memory / 1048576.0,9:0.0} МБ";
    }

    private readonly ListBox _list = new() { FontFamily = new FontFamily("Consolas"), BorderThickness = new Thickness(0) };

    public TaskManagerWindow() : base("Диспетчер задач", Icons.TaskManager, 520, 440)
    {
        Body = Ui.WithTop(Ui.Bar(Ui.Button("Завершить процесс", Kill), Ui.Button("Обновить", Fill)), _list);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) => Fill();
        timer.Start();
        Fill();
    }

    private void Fill()
    {
        var selected = (_list.SelectedItem as Row)?.Id;
        var rows = Process.GetProcesses().Select(p =>
        {
            using (p) return new Row(p.ProcessName, p.Id, p.WorkingSet64);
        }).OrderByDescending(r => r.Memory).ToList();
        _list.ItemsSource = rows;
        _list.SelectedItem = rows.FirstOrDefault(r => r.Id == selected);
    }

    private void Kill()
    {
        if (_list.SelectedItem is not Row row) return;
        if (MessageBox.Show(this, $"Завершить {row.Name}?", "Диспетчер задач", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        try { using var p = Process.GetProcessById(row.Id); p.Kill(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Диспетчер задач"); }
        Fill();
    }
}

internal sealed class SystemWindow : AeroWindow
{
    public SystemWindow() : base("О системе", Icons.SystemInfo, 460, 320)
    {
        var memory = new Native.MEMORYSTATUSEX();
        Native.GlobalMemoryStatusEx(memory);
        using var cpu = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        var stack = new StackPanel { Margin = new Thickness(20) };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        head.Children.Add(Skin.Picture(Skin.Bitmap("orb_normal"), 56));
        head.Children.Add(new TextBlock { Text = "Nuxie OS 0.7", FontSize = 26, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        stack.Children.Add(head);
        foreach (var (name, value) in new[]
        {
            ("Процессор", cpu?.GetValue("ProcessorNameString") as string ?? "—"),
            ("Память", $"{memory.totalPhys / 1073741824.0:0.0} ГБ"),
            ("Компьютер", Environment.MachineName),
            ("Пользователь", Environment.UserName)
        })
            stack.Children.Add(new TextBlock { Text = name + ": " + value, Margin = new Thickness(0, 3, 0, 3), TextWrapping = TextWrapping.Wrap });
        Body = stack;
    }
}

internal sealed class ControlPanelWindow : AeroWindow
{
    public ControlPanelWindow() : base("Панель управления", Icons.ControlPanel, 640, 420)
    {
        var list = new IconList();
        void Add(string name, ImageSource icon, Action open) => list.Add(name, icon, null, open);
        void Applet(string name, string file, int index, string cpl) => Add(name, Icons.Get(file, index), () => Shell.Run("rundll32.exe", "shell32.dll,Control_RunDLL " + cpl));

        // Classic applets that still draw their own old dialogs.
        Applet("Программы и компоненты", "appwiz.cpl", 0, "appwiz.cpl");
        Applet("Сетевые подключения", "ncpa.cpl", 0, "ncpa.cpl");
        Applet("Звук", "mmsys.cpl", 0, "mmsys.cpl");
        Applet("Мышь", "main.cpl", 0, "main.cpl");
        Applet("Дата и время", "timedate.cpl", 0, "timedate.cpl");
        Applet("Электропитание", "powercfg.cpl", 0, "powercfg.cpl");
        Applet("Свойства системы", "sysdm.cpl", 0, "sysdm.cpl");
        Applet("Свойства обозревателя", "inetcpl.cpl", 5, "inetcpl.cpl");
        Add("Диспетчер устройств", Icons.Get("devmgr.dll", 5), () => Shell.Run("devmgmt.msc"));
        Add("Диспетчер задач", Icons.TaskManager, () => Apps.Start("taskmgr"));
        Add("О системе", Icons.SystemInfo, () => Apps.Start("system"));
        Body = list;
    }
}
