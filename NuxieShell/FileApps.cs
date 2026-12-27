using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NuxieShell;

internal static class FileOps
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd; public uint func; public IntPtr from, to; public ushort flags;
        public int aborted; public IntPtr mappings, title;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHFileOperation(ref SHFILEOPSTRUCT op);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern int SHEmptyRecycleBin(IntPtr h, string root, uint flags);

    public const uint Move = 1, Copy = 2, Delete = 3;

    // Windows' own file engine: progress, conflicts and the recycle bin come with it.
    public static void Run(uint func, IEnumerable<string> from, string to = null, ushort flags = 0x40)
    {
        var op = new SHFILEOPSTRUCT
        {
            func = func, flags = flags,
            from = Marshal.StringToHGlobalUni(string.Join("\0", from) + "\0\0"),
            to = to == null ? IntPtr.Zero : Marshal.StringToHGlobalUni(to + "\0\0")
        };
        SHFileOperation(ref op);
        Marshal.FreeHGlobal(op.from);
        if (op.to != IntPtr.Zero) Marshal.FreeHGlobal(op.to);
    }
}

internal class IconList : ListBox
{
    public IconList()
    {
        SelectionMode = SelectionMode.Extended;
        BorderThickness = new Thickness(0);
        var panel = new FrameworkElementFactory(typeof(WrapPanel));
        ItemsPanel = new ItemsPanelTemplate(panel);
        ScrollViewer.SetHorizontalScrollBarVisibility(this, ScrollBarVisibility.Disabled);
    }

    public ListBoxItem Add(string name, ImageSource icon, object tag, Action open = null)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Width = 180 };
        row.Children.Add(Skin.Picture(icon, 32));
        var text = Skin.Label(name, 12, Brushes.Black);
        text.Width = 138;
        text.Margin = new Thickness(8, 0, 0, 0);
        row.Children.Add(text);
        var item = new ListBoxItem { Content = row, Tag = tag, ToolTip = name, Padding = new Thickness(4) };
        if (open != null)
        {
            item.MouseDoubleClick += (_, _) => open();
            item.KeyDown += (_, e) => { if (e.Key == Key.Enter) { open(); e.Handled = true; } };
        }
        Items.Add(item);
        return item;
    }
}

internal sealed class ExplorerWindow : AeroWindow
{
    private const string Computer = "Компьютер";
    private readonly IconList _list = new();
    private readonly TextBox _address = new() { VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock _status = Skin.Label("", 11, Brushes.DimGray);
    private readonly Stack<string> _back = new();
    private string _path = Computer;

    public ExplorerWindow(string start) : base("Проводник", Icons.Folder, 720, 480)
    {
        var tools = new DockPanel { Margin = new Thickness(4) };
        foreach (var (text, action) in new (string, Action)[] { ("← Назад", Back), ("↑ Вверх", Up), ("Создать папку", NewFolder) })
        {
            var button = new Button { Content = text, Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(8, 2, 8, 2) };
            button.Click += (_, _) => action();
            DockPanel.SetDock(button, Dock.Left);
            tools.Children.Add(button);
        }
        tools.Children.Add(_address);
        _address.KeyDown += (_, e) => { if (e.Key == Key.Enter) Go(_address.Text.Trim()); };

        var places = new ListBox { Width = 150, BorderThickness = new Thickness(0, 0, 1, 0), Background = new SolidColorBrush(Color.FromRgb(238, 243, 251)) };
        foreach (var (name, path, icon) in new (string, string, ImageSource)[]
        {
            (Computer, Computer, Icons.Computer),
            ("Рабочий стол", Folder(Environment.SpecialFolder.DesktopDirectory), Icons.Folder),
            ("Документы", Folder(Environment.SpecialFolder.MyDocuments), Icons.Folder),
            ("Загрузки", Path.Combine(Folder(Environment.SpecialFolder.UserProfile), "Downloads"), Icons.Folder),
            ("Изображения", Folder(Environment.SpecialFolder.MyPictures), Icons.Picture),
            ("Музыка", Folder(Environment.SpecialFolder.MyMusic), Icons.Get("wmploc.dll", 19))
        })
        {
            var item = new ListBoxItem { Content = Black(Skin.Row(icon, name, 18)), Padding = new Thickness(4) };
            item.PreviewMouseLeftButtonUp += (_, _) => Go(path);
            places.Items.Add(item);
        }

        var menu = new ContextMenu();
        foreach (var (text, action) in new (string, Action)[]
        {
            ("Копировать", () => ToClipboard(false)), ("Вырезать", () => ToClipboard(true)), ("Вставить", Paste),
            ("Переименовать", Rename), ("Удалить в корзину", Delete), ("Обновить", Fill)
        })
        {
            var item = new MenuItem { Header = text };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        _list.ContextMenu = menu;
        PreviewKeyDown += (_, e) =>
        {
            if (_address.IsKeyboardFocused) return;
            var ctrl = Keyboard.Modifiers == ModifierKeys.Control;
            if (e.Key == Key.Delete) Delete();
            else if (e.Key == Key.F2) Rename();
            else if (e.Key == Key.F5) Fill();
            else if (e.Key == Key.Back) Up();
            else if (ctrl && e.Key == Key.C) ToClipboard(false);
            else if (ctrl && e.Key == Key.X) ToClipboard(true);
            else if (ctrl && e.Key == Key.V) Paste();
            else return;
            e.Handled = true;
        };

        var dock = new DockPanel();
        DockPanel.SetDock(tools, Dock.Top);
        dock.Children.Add(tools);
        _status.Margin = new Thickness(8, 3, 8, 3);
        DockPanel.SetDock(_status, Dock.Bottom);
        dock.Children.Add(_status);
        DockPanel.SetDock(places, Dock.Left);
        dock.Children.Add(places);
        dock.Children.Add(_list);
        Body = dock;
        if (start != null && Directory.Exists(start)) _path = start;
        Fill();
    }

    private static UIElement Black(StackPanel row)
    {
        ((TextBlock)row.Children[^1]).Foreground = Brushes.Black;
        return row;
    }

    private static string Folder(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder);

    private string[] Selected => _list.SelectedItems.Cast<ListBoxItem>().Select(i => (string)i.Tag).ToArray();

    private void Go(string path)
    {
        if (path != Computer && !Directory.Exists(path))
        {
            if (File.Exists(path)) Apps.Open(path);
            return;
        }
        _back.Push(_path);
        _path = path;
        Fill();
    }

    private void Back()
    {
        if (_back.Count == 0) return;
        _path = _back.Pop();
        Fill();
    }

    private void Up()
    {
        if (_path != Computer) Go(Path.GetDirectoryName(_path) ?? Computer);
    }

    private void Fill()
    {
        _list.Items.Clear();
        _address.Text = _path;
        SetTitle(_path == Computer ? Computer : Path.GetFileName(_path) is { Length: > 0 } n ? n : _path);
        try
        {
            if (_path == Computer)
            {
                foreach (var drive in DriveInfo.GetDrives())
                {
                    var root = drive.Name;
                    var name = drive.IsReady ? $"{root} свободно {drive.AvailableFreeSpace / 1073741824.0:0} ГБ" : root;
                    _list.Add(name, drive.DriveType == DriveType.CDRom ? Icons.Disc : Icons.Drive, root, () => Go(root));
                }
            }
            else
            {
                var options = new EnumerationOptions { IgnoreInaccessible = true };
                var entries = Directory.GetDirectories(_path, "*", options).Concat(Directory.GetFiles(_path, "*", options));
                foreach (var entry in entries.Take(1500))
                {
                    var path = entry;
                    _list.Add(Path.GetFileName(path), Icons.ForPath(path), path, () => { if (Directory.Exists(path)) Go(path); else Apps.Open(path); });
                }
            }
            _status.Text = "Объектов: " + _list.Items.Count;
        }
        catch (Exception ex) { _status.Text = ex.Message; }
    }

    private void NewFolder()
    {
        if (_path == Computer) return;
        var name = Ask(this, "Имя новой папки", "Новая папка");
        if (name == null) return;
        try { Directory.CreateDirectory(Path.Combine(_path, name)); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Nuxie OS"); }
        Fill();
    }

    private void Rename()
    {
        if (_path == Computer || Selected.Length != 1) return;
        var old = Selected[0];
        var name = Ask(this, "Новое имя", Path.GetFileName(old));
        if (name == null || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return;
        try { Directory.Move(old, Path.Combine(_path, name)); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Nuxie OS"); }
        Fill();
    }

    private void Delete()
    {
        if (_path == Computer || Selected.Length == 0) return;
        // Recycle bin, with a warning if something is too big for it.
        FileOps.Run(FileOps.Delete, Selected, null, 0x40 | 0x4000);
        Fill();
    }

    private void ToClipboard(bool cut)
    {
        if (_path == Computer || Selected.Length == 0) return;
        var files = new StringCollection();
        files.AddRange(Selected);
        var data = new DataObject();
        data.SetFileDropList(files);
        data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(cut ? 2 : 5)));
        Clipboard.SetDataObject(data, true);
    }

    private void Paste()
    {
        if (_path == Computer || !Clipboard.ContainsFileDropList()) return;
        var cut = Clipboard.GetData("Preferred DropEffect") is MemoryStream s && s.ReadByte() == 2;
        FileOps.Run(cut ? FileOps.Move : FileOps.Copy, Clipboard.GetFileDropList().Cast<string>(), _path, (ushort)(cut ? 0x40 : 0x48));
        if (cut) Clipboard.Clear();
        Fill();
    }
}

internal sealed class RecycleBinWindow : AeroWindow
{
    private readonly IconList _list = new();

    public RecycleBinWindow() : base("Корзина", Icons.RecycleBin, 600, 380)
    {
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4) };
        foreach (var (text, action) in new (string, Action)[] { ("Восстановить", Restore), ("Очистить корзину", Empty), ("Обновить", Fill) })
        {
            var button = new Button { Content = text, Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(8, 2, 8, 2) };
            button.Click += (_, _) => action();
            tools.Children.Add(button);
        }
        var dock = new DockPanel();
        DockPanel.SetDock(tools, Dock.Top);
        dock.Children.Add(tools);
        dock.Children.Add(_list);
        Body = dock;
        Fill();
    }

    private void Fill()
    {
        _list.Items.Clear();
        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            foreach (var item in shell.NameSpace(10).Items())
                _list.Add((string)item.Name, (bool)item.IsFolder ? Icons.Folder : Icons.Page, (object)item);
        }
        catch (Exception ex) { Program.Log(ex.Message); }
    }

    private void Restore()
    {
        foreach (var entry in _list.SelectedItems.Cast<ListBoxItem>().ToArray())
        {
            dynamic item = entry.Tag;
            try { item.InvokeVerb("undelete"); }
            catch (Exception ex) { Program.Log(ex.Message); }
        }
        Fill();
    }

    private void Empty()
    {
        FileOps.SHEmptyRecycleBin(IntPtr.Zero, null, 0); // Asks for confirmation itself.
        Fill();
    }
}
