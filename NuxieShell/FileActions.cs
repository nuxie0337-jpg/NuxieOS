using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;

namespace NuxieShell;

// File operations shared by the desktop and the file manager.
internal static class FileActions
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHELLEXECUTEINFO
    {
        public int cbSize; public uint fMask; public IntPtr hwnd;
        public string lpVerb, lpFile, lpParameters, lpDirectory;
        public int nShow; public IntPtr hInstApp, lpIDList;
        public string lpClass; public IntPtr hkeyClass; public uint dwHotKey; public IntPtr hIcon, hProcess;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool ShellExecuteEx(ref SHELLEXECUTEINFO info);

    public static void ToClipboard(IReadOnlyCollection<string> paths, bool cut)
    {
        if (paths.Count == 0) return;
        var files = new StringCollection();
        files.AddRange(paths.ToArray());
        var data = new DataObject();
        data.SetFileDropList(files);
        data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(cut ? 2 : 5)));
        Try(() => Clipboard.SetDataObject(data, true));
    }

    public static void Paste(string folder) => Try(() =>
    {
        if (!Clipboard.ContainsFileDropList()) return;
        var cut = Clipboard.GetData("Preferred DropEffect") is MemoryStream s && s.ReadByte() == 2;
        Transfer(Clipboard.GetFileDropList().Cast<string>().ToArray(), folder, cut);
        if (cut) Clipboard.Clear();
    });

    // Copies or moves through Windows' own engine, which asks about conflicts itself.
    public static void Transfer(string[] paths, string folder, bool move)
    {
        var full = Path.TrimEndingDirectorySeparator(folder);
        var list = paths.Where(p =>
            !(move && string.Equals(Path.GetDirectoryName(p), full, StringComparison.OrdinalIgnoreCase)) &&
            !(full + "\\").StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (list.Length == 0) return;
        var sameFolder = list.Any(p => string.Equals(Path.GetDirectoryName(p), full, StringComparison.OrdinalIgnoreCase));
        FileOps.Run(move ? FileOps.Move : FileOps.Copy, list, folder, (ushort)(sameFolder ? 0x48 : 0x40));
    }

    // As in Explorer: the same drive moves, another drive copies; Ctrl and Shift override.
    public static void Drop(string[] files, string folder, DragDropKeyStates keys)
    {
        if (files.Length == 0) return;
        var move = string.Equals(Path.GetPathRoot(files[0]), Path.GetPathRoot(folder), StringComparison.OrdinalIgnoreCase);
        if ((keys & DragDropKeyStates.ControlKey) != 0) move = false;
        if ((keys & DragDropKeyStates.ShiftKey) != 0) move = true;
        Try(() => Transfer(files, folder, move));
    }

    // To the recycle bin unless permanent; Windows warns before anything is lost for good.
    public static void Delete(IReadOnlyCollection<string> paths, bool permanent = false)
    {
        if (paths.Count > 0) FileOps.Run(FileOps.Delete, paths, null, (ushort)(permanent ? 0 : 0x40 | 0x4000));
    }

    public static bool Rename(Window owner, string path)
    {
        var name = AeroWindow.Ask(owner, "Новое имя", Path.GetFileName(path));
        if (name == null || name == Path.GetFileName(path)) return false;
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            MessageBox.Show("Имя содержит недопустимые символы.", "Nuxie OS");
            return false;
        }
        var target = Path.Combine(Path.GetDirectoryName(path), name);
        return Try(() =>
        {
            if (Directory.Exists(path)) Directory.Move(path, target); else File.Move(path, target);
        });
    }

    public static string FreeName(string folder, string name)
    {
        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        var path = Path.Combine(folder, name);
        for (var i = 2; File.Exists(path) || Directory.Exists(path); i++) path = Path.Combine(folder, $"{stem} ({i}){ext}");
        return path;
    }

    public static bool NewFolder(Window owner, string folder)
    {
        var name = AeroWindow.Ask(owner, "Имя новой папки", "Новая папка");
        return name != null && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
               && Try(() => Directory.CreateDirectory(FreeName(folder, name)));
    }

    public static bool NewTextFile(string folder) =>
        Try(() => File.Create(FreeName(folder, "Новый текстовый документ.txt")).Dispose());

    public static void Shortcut(string path, string folder) => Try(() =>
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        var link = shell.CreateShortcut(FreeName(folder, Path.GetFileNameWithoutExtension(path) + " — ярлык.lnk"));
        link.TargetPath = path;
        link.Save();
    });

    public static void Properties(string path)
    {
        var info = new SHELLEXECUTEINFO { lpVerb = "properties", lpFile = path, nShow = 5, fMask = 0x0C };
        info.cbSize = Marshal.SizeOf<SHELLEXECUTEINFO>();
        ShellExecuteEx(ref info);
    }

    public static bool Try(Action action)
    {
        try { action(); return true; }
        catch (Exception ex)
        {
            Program.Log(ex.Message);
            MessageBox.Show(ex.Message, "Nuxie OS", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }
}
