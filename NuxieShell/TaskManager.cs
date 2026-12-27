using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NuxieShell;

// Which autostart entries the user switched off; the same registry record Windows keeps.
internal static class Startup
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    public static IEnumerable<(RegistryKey Root, string Name, string Command)> Entries()
    {
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var key = root.OpenSubKey(Run);
            if (key == null) continue;
            foreach (var name in key.GetValueNames())
                if (key.GetValue(name) is string command && command.Length > 0) yield return (root, name, command);
        }
    }

    public static bool Enabled(RegistryKey root, string name)
    {
        using var key = root.OpenSubKey(Approved);
        return key?.GetValue(name) is not byte[] { Length: > 0 } state || (state[0] & 1) == 0;
    }

    public static void Set(RegistryKey root, string name, bool enabled)
    {
        using var key = root.CreateSubKey(Approved);
        var state = new byte[12];
        state[0] = (byte)(enabled ? 2 : 3);
        key.SetValue(name, state, RegistryValueKind.Binary);
    }
}

// A scrolling line graph of the last minute, in the old green-on-black style.
internal sealed class Graph : FrameworkElement
{
    private readonly Queue<double> _values = new(Enumerable.Repeat(0.0, 60));
    private readonly Pen _line;
    private readonly Brush _fill;

    public Graph(Color color)
    {
        _line = new Pen(new SolidColorBrush(color), 1.5);
        _fill = new SolidColorBrush(Color.FromArgb(60, color.R, color.G, color.B));
        Margin = new Thickness(0, 2, 0, 8);
    }

    // max = null scales the graph to the largest value on screen.
    public void Add(double value, double? max = 100)
    {
        _values.Enqueue(value);
        _values.Dequeue();
        _max = max ?? Math.Max(1024, _values.Max());
        InvalidateVisual();
    }

    private double _max = 100;

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, w, h));
        var grid = new Pen(new SolidColorBrush(Color.FromRgb(0, 70, 40)), 1);
        for (var i = 1; i < 4; i++) dc.DrawLine(grid, new Point(0, h * i / 4), new Point(w, h * i / 4));
        for (var i = 1; i < 10; i++) dc.DrawLine(grid, new Point(w * i / 10, 0), new Point(w * i / 10, h));
        var points = _values.Select((v, i) => new Point(w * i / 59, h - Math.Clamp(v / _max, 0, 1) * (h - 2) - 1)).ToList();
        var area = new StreamGeometry();
        using (var c = area.Open())
        {
            c.BeginFigure(new Point(0, h), true, true);
            c.PolyLineTo(points, false, false);
            c.LineTo(new Point(w, h), false, false);
        }
        dc.DrawGeometry(_fill, null, area);
        for (var i = 1; i < points.Count; i++) dc.DrawLine(_line, points[i - 1], points[i]);
    }
}

internal sealed class ProcessRow : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler PropertyChanged;
    public int Id { get; init; }
    public string Name { get; init; }
    public string Description { get; set; } = "";
    public string FilePath { get; set; }
    public TimeSpan Time;
    public ulong Bytes;

    private double _cpu, _memory, _disk;
    private string _kind = "Фоновый";

    public string Kind { get => _kind; set => Set(ref _kind, value, nameof(Kind)); }
    public double Cpu { get => _cpu; set => Set(ref _cpu, value, nameof(Cpu)); }
    public double Memory { get => _memory; set => Set(ref _memory, value, nameof(Memory)); }
    public double Disk { get => _disk; set => Set(ref _disk, value, nameof(Disk)); }

    private void Set<T>(ref T field, T value, string name)
    {
        if (Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

internal sealed record StartupRow(string Name, string State, string Command, string Scope, RegistryKey Root);
internal sealed record ServiceRow(string Name, string Title, string State);

internal sealed class TaskManagerWindow : AeroWindow
{
    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS { public ulong reads, writes, others, readBytes, writeBytes, otherBytes; }
    [DllImport("kernel32.dll")] private static extern bool GetProcessIoCounters(IntPtr process, out IO_COUNTERS counters);

    private static readonly string[] Critical = { "csrss", "wininit", "winlogon", "services", "lsass", "smss", "dwm", "svchost", "System" };

    private readonly ObservableCollection<ProcessRow> _rows = new();
    private readonly DataGrid _processes, _startup, _services;
    private readonly TextBox _search = new() { Width = 180, Padding = new Thickness(2), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TabControl _tabs = new() { Margin = new Thickness(4, 0, 4, 0) };
    private readonly TextBlock _status = Skin.Label("", 11, Brushes.DimGray);
    private readonly Graph _cpuGraph = new(Color.FromRgb(60, 230, 90)), _ramGraph = new(Color.FromRgb(80, 180, 255)),
        _diskGraph = new(Color.FromRgb(230, 200, 60)), _netGraph = new(Color.FromRgb(240, 110, 200));
    private readonly TextBlock _cpuText = Head(), _ramText = Head(), _diskText = Head(), _netText = Head();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private TimeSpan _last;
    private long _idle, _total, _net = -1;

    public TaskManagerWindow(string tab) : base("Диспетчер задач", Icons.TaskManager, 700, 500)
    {
        _processes = Table(("Имя", "Name", 170, null), ("Тип", "Kind", 90, null), ("ЦП", "Cpu", 60, "{0:0.0} %"),
            ("Память", "Memory", 85, "{0:0.0} МБ"), ("Диск", "Disk", 80, "{0:0.0} МБ/с"), ("ИД", "Id", 55, "{0}"), ("Описание", "Description", 200, null));
        var view = (ListCollectionView)CollectionViewSource.GetDefaultView(_rows);
        view.Filter = o => o is ProcessRow r && (_search.Text.Length == 0
            || r.Name.Contains(_search.Text, StringComparison.CurrentCultureIgnoreCase)
            || r.Description.Contains(_search.Text, StringComparison.CurrentCultureIgnoreCase)
            || r.Id.ToString() == _search.Text);
        view.IsLiveSorting = true;
        foreach (var name in new[] { "Kind", "Cpu", "Memory", "Disk" }) view.LiveSortingProperties.Add(name);
        view.SortDescriptions.Add(new SortDescription("Memory", ListSortDirection.Descending));
        _processes.ItemsSource = view;
        _processes.Columns[3].SortDirection = ListSortDirection.Descending;
        Menu(_processes, ("Снять задачу", () => Kill(false)), ("Завершить дерево процессов", () => Kill(true)), ("Открыть расположение файла", Locate));

        _startup = Table(("Имя", "Name", 160, null), ("Состояние", "State", 90, null), ("Для кого", "Scope", 80, null), ("Команда", "Command", 320, null));
        Menu(_startup, ("Включить", () => SetStartup(true)), ("Отключить", () => SetStartup(false)));
        _services = Table(("Имя", "Name", 150, null), ("Описание", "Title", 300, null), ("Состояние", "State", 100, null));
        Menu(_services, ("Запустить", () => Service("start")), ("Остановить", () => Service("stop")), ("Обновить", FillServices));

        var performance = new Grid { Margin = new Thickness(8) };
        for (var i = 0; i < 2; i++) { performance.ColumnDefinitions.Add(new ColumnDefinition()); performance.RowDefinitions.Add(new RowDefinition()); }
        var graphs = new[] { (_cpuText, _cpuGraph), (_ramText, _ramGraph), (_diskText, _diskGraph), (_netText, _netGraph) };
        for (var i = 0; i < 4; i++)
        {
            var cell = Ui.WithTop(graphs[i].Item1, graphs[i].Item2);
            cell.Margin = new Thickness(4);
            Grid.SetRow(cell, i / 2);
            Grid.SetColumn(cell, i % 2);
            performance.Children.Add(cell);
        }

        foreach (var (header, content) in new (string, UIElement)[]
            { ("Процессы", _processes), ("Производительность", performance), ("Автозагрузка", _startup), ("Службы", _services) })
            _tabs.Items.Add(new TabItem { Header = header, Content = content });
        _tabs.SelectedIndex = tab switch { "performance" => 1, "startup" => 2, "services" => 3, _ => 0 };

        var tools = new DockPanel { Margin = new Thickness(4) };
        var end = Ui.Button("Снять задачу", () => Kill(false));
        var run = Ui.Button("Новая задача…", NewTask);
        DockPanel.SetDock(run, Dock.Left);
        tools.Children.Add(run);
        DockPanel.SetDock(end, Dock.Right);
        tools.Children.Add(end);
        _search.HorizontalAlignment = HorizontalAlignment.Right;
        _search.Margin = new Thickness(0, 0, 8, 0);
        _search.ToolTip = "Поиск по имени или ИД";
        var find = Skin.Label("Поиск:", 12, Brushes.Black);
        find.HorizontalAlignment = HorizontalAlignment.Right;
        find.Margin = new Thickness(0, 0, 6, 0);
        var field = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        field.Children.Add(find);
        field.Children.Add(_search);
        tools.Children.Add(field);
        _search.TextChanged += (_, _) => view.Refresh();
        _search.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Down or Key.Enter) || _processes.Items.Count == 0) return;
            _processes.SelectedIndex = 0;
            _processes.UpdateLayout();
            (_processes.ItemContainerGenerator.ContainerFromIndex(0) as DataGridRow)?.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            e.Handled = true;
        };
        _processes.PreviewKeyDown += (_, e) => { if (e.Key == Key.Delete) { Kill(false); e.Handled = true; } };
        _tabs.SelectionChanged += (_, e) =>
        {
            if (e.Source != _tabs) return;
            end.IsEnabled = _search.IsEnabled = _tabs.SelectedIndex == 0;
            if (_tabs.SelectedIndex == 2) FillStartup();
            if (_tabs.SelectedIndex == 3) FillServices();
        };

        _status.Margin = new Thickness(8, 4, 8, 4);
        var dock = new DockPanel();
        DockPanel.SetDock(tools, Dock.Top);
        dock.Children.Add(tools);
        DockPanel.SetDock(_status, Dock.Bottom);
        dock.Children.Add(_status);
        dock.Children.Add(_tabs);
        Body = dock;

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        timer.Tick += (_, _) => Sample();
        timer.Start();
        Sample();
        if (_tabs.SelectedIndex == 2) FillStartup();
        if (_tabs.SelectedIndex == 3) FillServices();
        Loaded += (_, _) => _search.Focus();
    }

    private static TextBlock Head() => new() { FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis };

    private static DataGrid Table(params (string Header, string Path, double Width, string Format)[] columns)
    {
        var grid = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, SelectionMode = DataGridSelectionMode.Single,
            HeadersVisibility = DataGridHeadersVisibility.Column, GridLinesVisibility = DataGridGridLinesVisibility.None,
            Background = Brushes.White, BorderThickness = new Thickness(0), CanUserResizeRows = false
        };
        foreach (var (header, path, width, format) in columns)
            grid.Columns.Add(new DataGridTextColumn { Header = header, Width = width, Binding = new Binding(path) { StringFormat = format, Mode = BindingMode.OneWay } });
        // Numbers are most interesting from the top, so the first click sorts them downwards.
        grid.Sorting += (_, e) =>
        {
            if (e.Column.SortDirection == null && ((DataGridTextColumn)e.Column).Binding is Binding { StringFormat: not null } b && b.Path.Path != "Id")
                e.Column.SortDirection = ListSortDirection.Ascending;
        };
        return grid;
    }

    private static void Menu(DataGrid grid, params (string Text, Action Run)[] items)
    {
        var menu = new ContextMenu();
        foreach (var (text, action) in items)
        {
            var item = new MenuItem { Header = text };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        grid.ContextMenu = menu;
        // A right click selects the row under the pointer first.
        grid.PreviewMouseRightButtonDown += (_, e) =>
        {
            var node = e.OriginalSource as DependencyObject;
            while (node is Visual && node is not DataGridRow) node = VisualTreeHelper.GetParent(node);
            if (node is DataGridRow row) row.IsSelected = true;
        };
    }

    private void Sample()
    {
        var now = _clock.Elapsed;
        var seconds = Math.Max(.1, (now - _last).TotalSeconds);
        var first = _last == TimeSpan.Zero;
        _last = now;

        var windows = Native.TaskWindows().Select(w => { Native.GetWindowThreadProcessId(w.Handle, out var pid); return (int)pid; }).ToHashSet();
        var known = _rows.ToDictionary(r => r.Id);
        var alive = new HashSet<int>();
        double io = 0;
        var threads = 0;
        foreach (var process in Process.GetProcesses())
            using (process)
            {
                if (process.Id == 0) continue; // The idle process is not a program.
                alive.Add(process.Id);
                if (known.TryGetValue(process.Id, out var row) && row.Name != process.ProcessName) { _rows.Remove(row); row = null; }
                var added = row == null;
                row ??= new ProcessRow { Id = process.Id, Name = process.ProcessName };
                if (added)
                {
                    try
                    {
                        row.FilePath = process.MainModule.FileName;
                        row.Description = FileVersionInfo.GetVersionInfo(row.FilePath).FileDescription ?? "";
                    }
                    catch { } // Protected processes hide their file.
                }
                row.Kind = windows.Contains(process.Id) || process.Id == Environment.ProcessId ? "Приложение" : "Фоновый";
                try
                {
                    threads += process.Threads.Count;
                    row.Memory = process.WorkingSet64 / 1048576.0;
                    var time = process.TotalProcessorTime;
                    row.Cpu = added ? 0 : Math.Max(0, (time - row.Time).TotalSeconds / seconds / Environment.ProcessorCount * 100);
                    row.Time = time;
                    if (GetProcessIoCounters(process.Handle, out var counters))
                    {
                        var bytes = counters.readBytes + counters.writeBytes;
                        var delta = added || bytes < row.Bytes ? 0 : bytes - row.Bytes;
                        row.Disk = delta / seconds / 1048576.0;
                        row.Bytes = bytes;
                        io += delta / seconds;
                    }
                }
                catch { }
                if (added) _rows.Add(row);
            }
        foreach (var gone in _rows.Where(r => !alive.Contains(r.Id)).ToList()) _rows.Remove(gone);

        Native.GetSystemTimes(out var idle, out var kernel, out var user);
        var total = kernel + user;
        var cpu = total > _total && !first ? Math.Clamp(100 - 100.0 * (idle - _idle) / (total - _total), 0, 100) : 0;
        (_idle, _total) = (idle, total);
        var memory = new Native.MEMORYSTATUSEX();
        Native.GlobalMemoryStatusEx(memory);
        var used = (memory.totalPhys - memory.availPhys) / 1073741824.0;
        long net = 0;
        foreach (var card in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (card.OperationalStatus != OperationalStatus.Up || card.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            var s = card.GetIPStatistics();
            net += s.BytesReceived + s.BytesSent;
        }
        var speed = _net < 0 ? 0 : Math.Max(0, net - _net) / seconds;
        _net = net;

        _cpuGraph.Add(cpu);
        _ramGraph.Add(memory.load);
        _diskGraph.Add(io, null);
        _netGraph.Add(speed, null);
        var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
        _cpuText.Text = $"ЦП  {cpu:0} %   потоков {threads}";
        _ramText.Text = $"Память  {used:0.0} из {memory.totalPhys / 1073741824.0:0.0} ГБ ({memory.load} %)";
        _diskText.Text = $"Ввод-вывод  {io / 1048576:0.0} МБ/с";
        _netText.Text = $"Сеть  {speed / 1024:0} КБ/с";
        _status.Text = $"Процессов: {alive.Count}     ЦП: {cpu:0} %     Память: {memory.load} %     Время работы: {(int)up.TotalHours}:{up:mm\\:ss}";
    }

    private void Kill(bool tree)
    {
        if (_tabs.SelectedIndex != 0 || _processes.SelectedItem is not ProcessRow row) return;
        if (Critical.Contains(row.Name, StringComparer.OrdinalIgnoreCase) && MessageBox.Show(this,
            $"{row.Name} — системный процесс. Завершение может привести к сбою Windows. Продолжить?", "Диспетчер задач",
            MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try { using var p = Process.GetProcessById(row.Id); p.Kill(tree); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Диспетчер задач"); }
        Sample();
    }

    private void Locate()
    {
        if (_processes.SelectedItem is ProcessRow { FilePath: { } path }) Apps.Start("explorer", Path.GetDirectoryName(path));
    }

    private void NewTask()
    {
        var command = Ask(this, "Новая задача: программа, папка или адрес", "");
        if (command == null) return;
        if (Directory.Exists(command)) Apps.Start("explorer", command);
        else Shell.Run(command);
    }

    private void FillStartup()
    {
        try
        {
            _startup.ItemsSource = Startup.Entries().Select(e => new StartupRow(e.Name, Startup.Enabled(e.Root, e.Name) ? "Включено" : "Отключено",
                e.Command, e.Root == Registry.CurrentUser ? "Мне" : "Всем", e.Root)).ToList();
        }
        catch (Exception ex) { Program.Log(ex.Message); }
    }

    private void SetStartup(bool enabled)
    {
        if (_startup.SelectedItem is not StartupRow row) return;
        try { Startup.Set(row.Root, row.Name, enabled); }
        catch (UnauthorizedAccessException) { MessageBox.Show(this, "Запись для всех пользователей может менять только администратор.", "Диспетчер задач"); }
        FillStartup();
    }

    private void FillServices()
    {
        try
        {
            _services.ItemsSource = ServiceController.GetServices().Select(s =>
            {
                using (s) return new ServiceRow(s.ServiceName, s.DisplayName, s.Status == ServiceControllerStatus.Running ? "Работает" : "Остановлена");
            }).OrderBy(s => s.Name).ToList();
        }
        catch (Exception ex) { Program.Log(ex.Message); }
    }

    // Changing a service needs administrator rights, so Windows asks for them here.
    private void Service(string verb)
    {
        if (_services.SelectedItem is not ServiceRow row) return;
        try
        {
            using var p = Process.Start(new ProcessStartInfo("sc.exe", $"{verb} \"{row.Name}\"")
                { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
            p?.WaitForExit(10000);
        }
        catch (Win32Exception) { } // The user declined.
        FillServices();
    }
}
