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
