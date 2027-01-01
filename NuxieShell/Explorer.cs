using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Path = System.IO.Path;

namespace NuxieShell;

// One line of a folder listing.
internal sealed class Entry
{
    public string Path_ { get; init; }
    public string Name { get; init; }
    public bool IsFolder { get; init; }
    public bool IsDrive { get; init; }
    public DateTime? Modified { get; init; }
    public long? Size { get; init; }
    public string Type { get; init; }
    public string Where => Path.GetDirectoryName(Path_);

    private ImageSource _icon;
    // Made when first shown, so long folders open at once. Pictures show themselves.
    public ImageSource Icon => _icon ??= IsDrive ? Icons.Drive : IsFolder ? Icons.Folder
        : Pictures.Is(Path_) && Size < 30_000_000 ? Pictures.Load(Path_, 96) ?? Icons.ForPath(Path_) : Icons.ForPath(Path_);

    public string SizeText => Size is { } n ? Format(n) : "";

    public static string Format(long n) => n < 1024 ? n + " Б" : n < 1 << 20 ? $"{n / 1024.0:0} КБ"
        : n < 1 << 30 ? $"{n / 1048576.0:0.0} МБ" : $"{n / 1073741824.0:0.0} ГБ";

    public static Entry From(FileSystemInfo info) => new()
    {
        Path_ = info.FullName, Name = info.Name, IsFolder = info is DirectoryInfo, Modified = info.LastWriteTime,
        Size = info is FileInfo f ? f.Length : null,
        Type = info is DirectoryInfo ? "Папка с файлами" : info.Extension.Length > 1 ? "Файл " + info.Extension[1..].ToUpperInvariant() : "Файл"
    };
}

// What one tab remembers.
internal sealed class Place
{
    public string Path = ExplorerWindow.Computer;
    public readonly Stack<string> Back = new(), Forward = new();
}

internal sealed class ExplorerWindow : AeroWindow
{
    public const string Computer = "Компьютер";

    private readonly ListView _list = new() { BorderThickness = new Thickness(0), SelectionMode = SelectionMode.Extended };
    private readonly TabControl _tabs = new() { BorderThickness = new Thickness(0), Padding = new Thickness(0) };
    private readonly StackPanel _crumbs = new() { Orientation = Orientation.Horizontal };
    private readonly TextBox _address = new() { Visibility = Visibility.Collapsed, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBox _search = new() { Width = 150, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "Поиск в этой папке и вложенных" };
    private readonly CheckBox _inContent = new() { Content = "в тексте файлов", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), ToolTip = "Искать ещё и внутри текстовых файлов, не только по имени" };
    private readonly TreeView _tree = new() { BorderThickness = new Thickness(0), Background = new SolidColorBrush(Color.FromRgb(238, 243, 251)) };
    private readonly TextBlock _status = Skin.Label("", 11, Brushes.DimGray);
    private readonly Border _preview = new() { Width = 200, Padding = new Thickness(8), Visibility = Visibility.Collapsed, BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1, 0, 0, 0) };
    private readonly Button _back, _forward, _up;
    private readonly CheckBox _hidden = new() { Content = "Скрытые", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
    private readonly TreeViewItem _favoritesRoot = new() { Header = TreeHeader("Избранное", Icons.Favorites), IsExpanded = true };
    private Button _newFolder, _cut, _copy, _paste, _delete;
    private readonly DispatcherTimer _later = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private FileSystemWatcher _watcher;
    private CancellationTokenSource _searching;
    private List<Entry> _entries = new();
    private string _sort = "Name";
    private bool _descending, _icons;
    private Point? _press;
    private GridViewColumn _where;

    private Place Here => (Place)((TabItem)_tabs.SelectedItem).Tag;
    private string Current => Here.Path;
    private bool InFolder => Current != Computer;
    private bool InArchive => Archive.IsInside(Current);
    private bool CanChange => InFolder && !InArchive;

    public ExplorerWindow(string start) : base("Проводник", Icons.Folder, 900, 560)
    {
        MinWidth = 560;
        _back = Ui.Button("←", () => Travel(Here.Back, Here.Forward));
        _forward = Ui.Button("→", () => Travel(Here.Forward, Here.Back));
        _up = Ui.Button("↑", Up);
        _back.ToolTip = "Назад (Alt+←)"; _forward.ToolTip = "Вперёд (Alt+→)"; _up.ToolTip = "Вверх (Alt+↑)";

        var navigation = new DockPanel { Margin = new Thickness(4, 4, 4, 2) };
        foreach (var button in new[] { _back, _forward, _up }) { DockPanel.SetDock(button, Dock.Left); navigation.Children.Add(button); }
        DockPanel.SetDock(_search, Dock.Right);
        navigation.Children.Add(_search);
        DockPanel.SetDock(_inContent, Dock.Right);
        navigation.Children.Add(_inContent);
        var lens = Skin.Label("Поиск:", 12, Brushes.DimGray);
        lens.Margin = new Thickness(8, 0, 4, 0);
        DockPanel.SetDock(lens, Dock.Right);
        navigation.Children.Add(lens);
        var bar = new Border { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Child = new Grid(), MinHeight = 24, Background = Brushes.White };
        var holder = (Grid)bar.Child;
        holder.Children.Add(new ScrollViewer { Content = _crumbs, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled });
        holder.Children.Add(_address);
        bar.MouseLeftButtonDown += (_, _) => EditAddress();
        navigation.Children.Add(bar);
        _address.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { _address.Visibility = Visibility.Collapsed; e.Handled = true; }
            if (e.Key != Key.Enter) return;
            var text = Environment.ExpandEnvironmentVariables(_address.Text.Trim().Trim('"'));
            _address.Visibility = Visibility.Collapsed;
            if (text == Computer || Directory.Exists(text)) Go(text == Computer ? text : Path.GetFullPath(text));
            else if (File.Exists(text)) Apps.Open(text);
            e.Handled = true;
        };
        _address.LostKeyboardFocus += (_, _) => _address.Visibility = Visibility.Collapsed;
        _search.KeyDown += (_, e) => { if (e.Key == Key.Enter) Search(); else if (e.Key == Key.Escape) { _search.Text = ""; Fill(); } };

        var view = new ComboBox { Width = 90, Margin = new Thickness(6, 0, 0, 0) };
        view.Items.Add("Таблица");
        view.Items.Add("Значки");
        view.SelectedIndex = 0;
        view.SelectionChanged += (_, _) => { _icons = view.SelectedIndex == 1; ApplyView(); Show(); };
        var pane = new CheckBox { Content = "Просмотр", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        pane.Click += (_, _) => { _preview.Visibility = pane.IsChecked == true ? Visibility.Visible : Visibility.Collapsed; Selection(); };
        _hidden.Click += (_, _) => Fill();
        _newFolder = Ui.Button("Новая папка", NewFolder);
        _cut = Ui.Button("Вырезать", () => Clip(true));
        _copy = Ui.Button("Копировать", () => Clip(false));
        _paste = Ui.Button("Вставить", Paste);
        _delete = Ui.Button("Удалить", () => Delete(false));
        var commands = Ui.Bar(Ui.Button("Новая вкладка", () => AddTab(Current)), _newFolder, _cut, _copy, _paste, _delete, view, _hidden, pane);
        commands.Margin = new Thickness(4, 2, 4, 4);

        _list.ContextMenu = new ContextMenu();
        _list.ContextMenuOpening += (_, _) => BuildMenu(_list.ContextMenu);
        _list.SelectionChanged += (_, _) => { Selection(); UpdateCommandState(); };
        _list.MouseDoubleClick += (_, e) => { if (ItemAt(e.OriginalSource) is { } entry) Open(entry); };
        _list.PreviewMouseLeftButtonDown += (_, e) => _press = ItemAt(e.OriginalSource) != null ? e.GetPosition(_list) : null;
        _list.PreviewMouseMove += StartDrag;
        _list.AllowDrop = true;
        _list.Drop += (_, e) => DropFiles(e, ItemAt(e.OriginalSource) is { IsFolder: true } f ? f.Path_ : InFolder ? Current : null);
        _list.AddHandler(GridViewColumnHeader.ClickEvent, new RoutedEventHandler((_, e) =>
        {
            if (e.OriginalSource is not GridViewColumnHeader { Column: { } column }) return;
            var key = (string)column.GetValue(FrameworkElement.TagProperty);
            _descending = key == _sort && !_descending;
            _sort = key;
            Show();
        }));
        ApplyView();

        _tree.SelectedItemChanged += (_, e) => { if (e.NewValue is TreeViewItem { Tag: string path } && path != Current) Go(path); };
        BuildTree();

        _tabs.SelectionChanged += (_, e) => { if (e.Source == _tabs && _tabs.SelectedItem != null) Fill(); };

        var top = new StackPanel();
        top.Children.Add(_tabs);
        top.Children.Add(navigation);
        top.Children.Add(commands);
        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        dock.Children.Add(top);
        _status.Margin = new Thickness(8, 3, 8, 3);
        DockPanel.SetDock(_status, Dock.Bottom);
        dock.Children.Add(_status);
        var middle = new Grid();
        middle.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190), MinWidth = 100 });
        middle.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        middle.ColumnDefinitions.Add(new ColumnDefinition());
        middle.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var splitter = new GridSplitter { Width = 4, HorizontalAlignment = HorizontalAlignment.Center, Background = Brushes.WhiteSmoke };
        Grid.SetColumn(splitter, 1);
        Grid.SetColumn(_list, 2);
        Grid.SetColumn(_preview, 3);
        foreach (var part in new UIElement[] { _tree, splitter, _list, _preview }) middle.Children.Add(part);
        dock.Children.Add(middle);
        Body = dock;

        PreviewKeyDown += Keys;
        MouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.XButton1) Travel(Here.Back, Here.Forward);
            if (e.ChangedButton == MouseButton.XButton2) Travel(Here.Forward, Here.Back);
        };
        _later.Tick += (_, _) => { _later.Stop(); if (_searching == null) Fill(true); };
        Closed += (_, _) => { _watcher?.Dispose(); _searching?.Cancel(); };
        AddTab(start != null && Directory.Exists(start) ? Path.GetFullPath(start) : Computer);
    }

    // ----- tabs and navigation -----

    private void AddTab(string path)
    {
        var place = new Place { Path = path };
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(new TextBlock { MaxWidth = 130, TextTrimming = TextTrimming.CharacterEllipsis });
        var close = new TextBlock { Text = "  ✕", Foreground = Brushes.Gray, Cursor = Cursors.Hand };
        header.Children.Add(close);
        var tab = new TabItem { Header = header, Tag = place };
        close.MouseLeftButtonDown += (_, e) => { e.Handled = true; CloseTab(tab); };
        _tabs.Items.Add(tab);
        _tabs.SelectedItem = tab;
    }

    private void CloseTab(TabItem tab)
    {
        if (_tabs.Items.Count == 1) { Close(); return; }
        _tabs.Items.Remove(tab);
    }

    private void Go(string path)
    {
        if (path != Computer && !Directory.Exists(path) && !Archive.IsInside(path)) return;
        if (path == Current) { Fill(); return; }
        Here.Back.Push(Current);
        Here.Forward.Clear();
        Here.Path = path;
        Fill();
    }

    private void Travel(Stack<string> from, Stack<string> to)
    {
        while (from.Count > 0)
        {
            var path = from.Pop();
            if (path != Computer && !Directory.Exists(path) && !Archive.IsInside(path)) continue;
            to.Push(Current);
            Here.Path = path;
            Fill();
            return;
        }
    }

    private void Up()
    {
        if (InFolder) Go(Path.GetDirectoryName(Current) ?? Computer);
    }

    private void EditAddress()
    {
        _address.Text = Current;
        _address.Visibility = Visibility.Visible;
        Dispatcher.BeginInvoke(new Action(() => { _address.Focus(); _address.SelectAll(); }), DispatcherPriority.Input);
    }

    private void Crumbs()
    {
        _crumbs.Children.Clear();
        var chain = new List<(string Name, string Path)>();
        for (var p = InFolder ? Current : null; p != null; p = Path.GetDirectoryName(p))
            chain.Insert(0, (Path.GetFileName(p) is { Length: > 0 } n ? n : p, p));
        chain.Insert(0, (Computer, Computer));
        foreach (var (name, path) in chain)
        {
            var crumb = new Button { Content = name + "  ▸", Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(5, 1, 3, 1) };
            crumb.Click += (_, _) => Go(path);
            _crumbs.Children.Add(crumb);
        }
    }

    private void BuildTree()
    {
        string F(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        _tree.Items.Add(_favoritesRoot);
        RebuildFavorites();
        _tree.Items.Add(Node("Рабочий стол", F(Environment.SpecialFolder.DesktopDirectory), Icons.Folder));
        _tree.Items.Add(Node("Документы", F(Environment.SpecialFolder.MyDocuments), Icons.Documents));
        _tree.Items.Add(Node("Загрузки", Path.Combine(F(Environment.SpecialFolder.UserProfile), "Downloads"), Icons.Downloads));
        _tree.Items.Add(Node("Изображения", F(Environment.SpecialFolder.MyPictures), Icons.Picture));
        _tree.Items.Add(Node("Музыка", F(Environment.SpecialFolder.MyMusic), Icons.Music));
        var computer = Node(Computer, Computer, Icons.Computer);
        // The drives go in first: expanding before that would look for a folder called "Компьютер".
        computer.Items.Clear();
        foreach (var drive in DriveInfo.GetDrives())
            computer.Items.Add(Node(drive.Name, drive.Name, drive.Name.StartsWith("C") ? Icons.DriveC : Icons.Drive));
        computer.IsExpanded = true;
        _tree.Items.Add(computer);
        var bin = new TreeViewItem { Header = TreeHeader("Корзина", Icons.RecycleBin) };
        bin.PreviewMouseLeftButtonUp += (_, _) => Apps.Start("bin");
        _tree.Items.Add(bin);
    }

    // Archives are browsed read-only - cutting, pasting or deleting inside one makes no sense,
    // since there's nothing on disk at that "path" to act on.
    private void UpdateCommandState()
    {
        _newFolder.IsEnabled = CanChange;
        _paste.IsEnabled = CanChange;
        _cut.IsEnabled = CanChange && Selected.Count > 0;
        _copy.IsEnabled = InFolder && Selected.Count > 0;
        _delete.IsEnabled = CanChange && Selected.Count > 0;
    }

    private void RebuildFavorites()
    {
        _favoritesRoot.Items.Clear();
        foreach (var path in Settings.Load().Favorites)
        {
            if (!Directory.Exists(path)) continue;
            var node = Node(Path.GetFileName(path) is { Length: > 0 } n ? n : path, path, Icons.Folder);
            var menu = new ContextMenu();
            menu.Items.Add(DesktopWindow.Item("Убрать из избранного", () => { Settings.Change(s => s.Favorites.Remove(path)); RebuildFavorites(); }));
            node.ContextMenu = menu;
            _favoritesRoot.Items.Add(node);
        }
    }

    private bool IsFavorite(string path) => Settings.Load().Favorites.Contains(path);

    private void ToggleFavorite(string path)
    {
        Settings.Change(s => { if (!s.Favorites.Remove(path)) s.Favorites.Add(path); });
        RebuildFavorites();
    }

    private static StackPanel TreeHeader(string name, ImageSource icon)
    {
        var row = Skin.Row(icon, name, 16);
        ((TextBlock)row.Children[^1]).Foreground = Brushes.Black;
        return row;
    }

    private TreeViewItem Node(string name, string path, ImageSource icon)
    {
        var node = new TreeViewItem { Header = TreeHeader(name, icon), Tag = path, AllowDrop = path != Computer };
        node.Items.Add(null); // Stands for children not read yet.
        node.Expanded += (_, e) =>
        {
            if (e.OriginalSource != node || node.Items.Count != 1 || node.Items[0] != null) return;
            node.Items.Clear();
            try
            {
                var options = new EnumerationOptions { IgnoreInaccessible = true };
                foreach (var folder in Directory.EnumerateDirectories(path, "*", options).Take(500))
                    node.Items.Add(Node(Path.GetFileName(folder), folder, Icons.Folder));
            }
            catch (Exception ex) { Program.Log(ex.Message); }
        };
        node.Drop += (_, e) => DropFiles(e, path);
        return node;
    }

    // ----- listing -----

    private void Fill(bool keepSelection = false)
    {
        _searching?.Cancel();
        _searching = null;
        if (!keepSelection) _search.Text = "";
        var selected = keepSelection ? Selected.ToHashSet() : new HashSet<string>();
        var name = !InFolder ? Computer : Path.GetFileName(Current) is { Length: > 0 } n ? n : Current;
        SetTitle(name);
        ((TextBlock)((StackPanel)((TabItem)_tabs.SelectedItem).Header).Children[0]).Text = name;
        Crumbs();
        _back.IsEnabled = Here.Back.Count > 0;
        _forward.IsEnabled = Here.Forward.Count > 0;
        _up.IsEnabled = InFolder;
        _entries = new List<Entry>();
        string problem = null;
        try
        {
            if (!InFolder)
                foreach (var drive in DriveInfo.GetDrives())
                    _entries.Add(new Entry
                    {
                        Path_ = drive.Name, IsFolder = true, IsDrive = true,
                        Name = drive.IsReady ? $"{(drive.VolumeLabel.Length > 0 ? drive.VolumeLabel : "Диск")} ({drive.Name.TrimEnd('\\')})" : drive.Name,
                        Type = drive.IsReady ? "Свободно " + Entry.Format(drive.AvailableFreeSpace) + " из " + Entry.Format(drive.TotalSize) : "Нет диска",
                        Size = drive.IsReady ? drive.TotalSize : null
                    });
            else if (Archive.TrySplit(Current, out var zip, out var inner))
                _entries = Archive.List(zip, inner);
            else
                _entries = new DirectoryInfo(Current).EnumerateFileSystemInfos("*", Options(false)).Take(5000).Select(Entry.From).ToList();
        }
        catch (Exception ex) { problem = ex.Message; }
        Show();
        foreach (var entry in _entries.Where(x => selected.Contains(x.Path_))) _list.SelectedItems.Add(entry);
        if (problem != null) _status.Text = problem;
        Watch();
        UpdateCommandState();
    }

    private EnumerationOptions Options(bool deep) => new()
    {
        IgnoreInaccessible = true, RecurseSubdirectories = deep,
        AttributesToSkip = _hidden.IsChecked == true ? 0 : FileAttributes.Hidden | FileAttributes.System
    };

    private void Watch()
    {
        _watcher?.Dispose();
        _watcher = null;
        if (!InFolder || InArchive) return;
        try
        {
            _watcher = new FileSystemWatcher(Current) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size };
            void Changed(object s, FileSystemEventArgs e) => Dispatcher.BeginInvoke(new Action(() => { _later.Stop(); _later.Start(); }));
            _watcher.Created += Changed; _watcher.Deleted += Changed; _watcher.Changed += Changed;
            _watcher.Renamed += (s, e) => Changed(s, e);
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) { Program.Log(ex.Message); }
    }

    private async void Search()
    {
        var query = _search.Text.Trim();
        if (query.Length == 0 || !InFolder || InArchive) { Fill(); return; }
        _searching?.Cancel();
        var cancel = _searching = new CancellationTokenSource();
        var root = Current;
        var options = Options(true);
        _status.Text = "Поиск…";
        var inContent = _inContent.IsChecked == true;
        try
        {
            var found = await Task.Run(() => new DirectoryInfo(root).EnumerateFileSystemInfos("*", options)
                .TakeWhile(_ => !cancel.IsCancellationRequested)
                .Where(i => i.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) || inContent && Contains(i, query))
                .Take(1000).Select(Entry.From).ToList());
            if (cancel.IsCancellationRequested) return;
            _entries = found;
            Show();
            _status.Text = "Найдено: " + found.Count;
        }
        catch (Exception ex) { _status.Text = ex.Message; }
    }

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".txt", ".log", ".ini", ".md", ".json", ".xml", ".cs", ".bat", ".ps1", ".cmd", ".csv", ".yml", ".yaml", ".html", ".css", ".js" };

    private static bool Contains(FileSystemInfo info, string query)
    {
        if (info is not FileInfo file || !TextExtensions.Contains(file.Extension) || file.Length > 5_000_000) return false;
        try { return File.ReadAllText(file.FullName).Contains(query, StringComparison.CurrentCultureIgnoreCase); }
        catch { return false; }
    }

    private void Show()
    {
        Func<Entry, object> key = _sort switch
        {
            "Modified" => e => e.Modified,
            "Type" => e => e.Type,
            "Size" => e => e.Size,
            _ => e => e.Name
        };
        if (_where != null) _where.Width = _searching != null ? 200 : 0;
        var folders = _entries.OrderByDescending(e => e.IsFolder);
        _list.ItemsSource = (_descending ? folders.ThenByDescending(key) : folders.ThenBy(key)).ToList();
        Selection();
    }

    private void ApplyView()
    {
        var item = new Style(typeof(ListViewItem));
        item.Setters.Add(new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        if (_icons)
        {
            _list.View = null;
            _list.ItemContainerStyle = null;
            _list.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(WrapPanel)));
            ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
            var tile = new FrameworkElementFactory(typeof(StackPanel));
            tile.SetValue(FrameworkElement.WidthProperty, 96.0);
            var picture = new FrameworkElementFactory(typeof(Image));
            picture.SetBinding(Image.SourceProperty, new Binding("Icon"));
            picture.SetValue(FrameworkElement.WidthProperty, 64.0);
            picture.SetValue(FrameworkElement.HeightProperty, 64.0);
            var label = new FrameworkElementFactory(typeof(TextBlock));
            label.SetBinding(TextBlock.TextProperty, new Binding("Name"));
            label.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Center);
            label.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
            label.SetValue(FrameworkElement.MaxHeightProperty, 34.0);
            tile.AppendChild(picture);
            tile.AppendChild(label);
            _list.ItemTemplate = new DataTemplate { VisualTree = tile };
            return;
        }
        _list.ItemTemplate = null;
        _list.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Auto);
        var grid = new GridView();
        var row = new FrameworkElementFactory(typeof(StackPanel));
        row.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        var small = new FrameworkElementFactory(typeof(Image));
        small.SetBinding(Image.SourceProperty, new Binding("Icon"));
        small.SetValue(FrameworkElement.WidthProperty, 18.0);
        small.SetValue(FrameworkElement.HeightProperty, 18.0);
        small.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 6, 0));
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding("Name"));
        row.AppendChild(small);
        row.AppendChild(text);
        grid.Columns.Add(Column("Имя", "Name", 250, new DataTemplate { VisualTree = row }, null));
        grid.Columns.Add(Column("Изменён", "Modified", 125, null, new Binding("Modified") { StringFormat = "dd.MM.yyyy HH:mm" }));
        grid.Columns.Add(Column("Тип", "Type", 120, null, new Binding("Type")));
        grid.Columns.Add(Column("Размер", "Size", 80, null, new Binding("SizeText")));
        grid.Columns.Add(_where = Column("Папка", "Name", 0, null, new Binding("Where"))); // Shown for search results.
        _list.View = grid;
    }

    private static GridViewColumn Column(string header, string key, double width, DataTemplate template, Binding binding)
    {
        var column = new GridViewColumn { Header = header, Width = width, CellTemplate = template, DisplayMemberBinding = binding };
        column.SetValue(FrameworkElement.TagProperty, key);
        return column;
    }

    // ----- selection and actions -----

    private List<Entry> Chosen => _list.SelectedItems.Cast<Entry>().ToList();
    private List<string> Selected => Chosen.Where(e => !e.IsDrive).Select(e => e.Path_).ToList();

    private Entry ItemAt(object source)
    {
        var node = source as DependencyObject;
        while (node is Visual && node is not ListViewItem) node = VisualTreeHelper.GetParent(node);
        return (node as ListViewItem)?.DataContext as Entry;
    }

    private void Selection()
    {
        var chosen = Chosen;
        var size = chosen.Where(e => !e.IsDrive).Sum(e => e.Size ?? 0);
        _status.Text = $"Объектов: {_list.Items.Count}" + (chosen.Count > 0 ? $"     Выбрано: {chosen.Count}" + (size > 0 ? $" ({Entry.Format(size)})" : "") : "");
        _preview.Child = null;
        if (_preview.Visibility != Visibility.Visible || chosen.Count != 1) return;
        var entry = chosen[0];
        var stack = new StackPanel();
        try
        {
            stack.Children.Add(Skin.Picture(Pictures.Is(entry.Path_) ? Pictures.Load(entry.Path_, 360) ?? entry.Icon : entry.Icon, 180));
            stack.Children.Add(new TextBlock { Text = entry.Name, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 2) });
            stack.Children.Add(new TextBlock { Text = entry.Type + "  " + entry.SizeText, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray });
            if (!entry.IsFolder && Path.GetExtension(entry.Path_).ToLowerInvariant() is ".txt" or ".log" or ".ini" or ".md" or ".json" or ".xml" or ".cs" or ".bat" or ".ps1")
            {
                var buffer = new char[1500];
                using var reader = new StreamReader(entry.Path_);
                var read = reader.ReadBlock(buffer);
                stack.Children.Add(new TextBlock { Text = new string(buffer, 0, read), FontFamily = new FontFamily("Consolas"), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
            }
        }
        catch (Exception ex) { Program.Log(ex.Message); }
        _preview.Child = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private void Open(Entry entry)
    {
        if (entry.IsFolder) { Go(entry.Path_); return; }
        if (!InArchive && entry.Path_.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) { Go(entry.Path_); return; }
        if (Archive.TrySplit(entry.Path_, out var zip, out var inner))
            FileActions.Try(() => Apps.Open(Archive.ExtractToTemp(zip, inner)));
        else Apps.Open(entry.Path_);
    }

    private void Clip(bool cut) => FileActions.ToClipboard(Selected, cut);

    private void Paste()
    {
        if (!CanChange) return;
        FileActions.Paste(Current);
        Fill(true);
    }

    private void Delete(bool permanent)
    {
        if (!CanChange || Selected.Count == 0) return;
        FileActions.Delete(Selected, permanent);
        Fill();
    }

    private void Rename()
    {
        if (CanChange && Selected.Count == 1 && FileActions.Rename(this, Selected[0])) Fill();
    }

    private void NewFolder()
    {
        if (CanChange && FileActions.NewFolder(this, Current)) Fill();
    }

    private void Compress() => FileActions.Try(() =>
    {
        var files = Selected;
        var target = FileActions.FreeName(Current, Path.GetFileNameWithoutExtension(files[0]) + ".zip");
        using var zip = ZipFile.Open(target, ZipArchiveMode.Create);
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var path in files)
        {
            if (File.Exists(path)) zip.CreateEntryFromFile(path, Path.GetFileName(path));
            else
                foreach (var file in Directory.EnumerateFiles(path, "*", options))
                    zip.CreateEntryFromFile(file, Path.GetRelativePath(Current, file).Replace('\\', '/'));
        }
    });

    private void Extract() => FileActions.Try(() =>
    {
        var file = Selected[0];
        var target = FileActions.FreeName(Current, Path.GetFileNameWithoutExtension(file));
        ZipFile.ExtractToDirectory(file, target); // Refuses entries that point outside the folder.
    });

    private void BuildMenu(ContextMenu menu)
    {
        menu.Items.Clear();
        void Add(string text, Action action, bool enabled = true) => menu.Items.Add(DesktopWindow.Item(text, () => { action(); }, enabled));
        var chosen = Chosen;
        if (chosen.Count > 0)
        {
            var first = chosen[0];
            var one = chosen.Count == 1;
            Add("Открыть", () => Open(first));
            if (first.IsFolder) Add("Открыть в новой вкладке", () => AddTab(first.Path_), one);
            if (first.IsFolder && !InArchive) Add(IsFavorite(first.Path_) ? "Убрать из избранного" : "Добавить в избранное", () => ToggleFavorite(first.Path_), one);
            if (_search.Text.Length > 0) Add("Расположение файла", () => Go(first.Where), one);
            menu.Items.Add(new Separator());
            if (InArchive)
            {
                Add("Копировать как путь", () => FileActions.Try(() => Clipboard.SetText(string.Join(Environment.NewLine, Selected))));
                if (Archive.TrySplit(Current, out var zip, out _))
                    Add("Извлечь сюда", () => FileActions.Try(() => Archive.ExtractOut(zip, Selected.Select(p => Archive.TrySplit(p, out _, out var e) ? e : null).Where(e => e != null), Path.GetDirectoryName(zip))));
                Add("Хеш SHA-256", () => ShowHash(first.Path_), one && !first.IsFolder);
            }
            else if (!first.IsDrive)
            {
                Add("Вырезать", () => Clip(true));
                Add("Копировать", () => Clip(false));
                Add("Копировать как путь", () => FileActions.Try(() => Clipboard.SetText(string.Join(Environment.NewLine, Selected))));
                menu.Items.Add(new Separator());
                if (InFolder) Add("Сжать в ZIP-архив", () => { Compress(); Fill(); });
                if (InFolder && one && first.Path_.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) Add("Извлечь всё", () => { Extract(); Fill(); });
                Add("Создать ярлык на рабочем столе", () => FileActions.Shortcut(first.Path_, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)), one);
                Add("Открыть в терминале", () => Shell.Run("conhost.exe", "cmd.exe /s /k \"cd /d \"" + (first.IsFolder ? first.Path_ : first.Where) + "\"\""), one);
                Add("Хеш SHA-256", () => ShowHash(first.Path_), one && !first.IsFolder);
                Add("Переименовать", Rename, one);
                Add("Удалить", () => Delete(false));
                menu.Items.Add(new Separator());
            }
            Add("Свойства", () => FileActions.Properties(first.Path_), one);
        }
        else
        {
            Add("Обновить", () => Fill());
            Add("Вставить", Paste, CanChange && Clipboard.ContainsFileDropList());
            Add("Новая папка", NewFolder, CanChange);
            Add("Новый текстовый документ", () => { FileActions.NewTextFile(Current); Fill(); }, CanChange);
            Add("Открыть командную строку здесь", () => Shell.Run("conhost.exe", "cmd.exe /s /k \"cd /d \"" + Current + "\"\""), CanChange);
            Add("Свойства папки", () => FileActions.Properties(Current), InFolder && !InArchive);
        }
    }

    private void ShowHash(string path) => FileActions.Try(() =>
    {
        using var sha = System.Security.Cryptography.SHA256.Create();
        byte[] hash;
        if (Archive.TrySplit(path, out var zip, out var inner))
        {
            using var archive = ZipFile.OpenRead(zip);
            using var stream = (archive.GetEntry(inner) ?? throw new FileNotFoundException(inner)).Open();
            hash = sha.ComputeHash(stream);
        }
        else
        {
            using var stream = File.OpenRead(path);
            hash = sha.ComputeHash(stream);
        }
        var text = Convert.ToHexString(hash).ToLowerInvariant();
        Clipboard.SetText(text);
        MessageBox.Show(text + "\n\n(скопировано в буфер обмена)", "SHA-256: " + Path.GetFileName(path));
    });

    private void Keys(object sender, KeyEventArgs e)
    {
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
        if (alt && key == Key.Left) Travel(Here.Back, Here.Forward);
        else if (alt && key == Key.Right) Travel(Here.Forward, Here.Back);
        else if (alt && key == Key.Up) Up();
        else if (alt && key == Key.D || ctrl && key == Key.L) EditAddress();
        else if (ctrl && key == Key.T) AddTab(Current);
        else if (ctrl && key == Key.W) CloseTab((TabItem)_tabs.SelectedItem);
        else if (ctrl && key == Key.F) _search.Focus();
        else if (key == Key.F5) Fill(true);
        else if (_address.IsKeyboardFocused || _search.IsKeyboardFocused) return; // Typing keeps its usual keys.
        else if (key == Key.Delete) Delete(shift);
        else if (key == Key.F2) Rename();
        else if (ctrl && key == Key.A) _list.SelectAll();
        else if (key == Key.Back) Travel(Here.Back, Here.Forward);
        else if (key == Key.Enter && Chosen.Count > 0) Open(Chosen[0]);
        else if (ctrl && key == Key.C) Clip(false);
        else if (ctrl && key == Key.X) Clip(true);
        else if (ctrl && key == Key.V) Paste();
        else if (ctrl && shift && key == Key.N) NewFolder();
        else return;
        e.Handled = true;
    }

    // ----- drag and drop -----

    private void StartDrag(object sender, MouseEventArgs e)
    {
        if (_press is not { } start || e.LeftButton != MouseButtonState.Pressed || Selected.Count == 0 || InArchive) return;
        var now = e.GetPosition(_list);
        if (Math.Abs(now.X - start.X) < 6 && Math.Abs(now.Y - start.Y) < 6) return;
        _press = null;
        DragDrop.DoDragDrop(_list, new DataObject(DataFormats.FileDrop, Selected.ToArray()), DragDropEffects.Copy | DragDropEffects.Move);
    }

    private void DropFiles(DragEventArgs e, string folder)
    {
        if (folder == null || folder == Computer || Archive.IsInside(folder) || e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        e.Handled = true;
        FileActions.Drop(files, folder, e.KeyStates);
        Fill(true);
    }
}
