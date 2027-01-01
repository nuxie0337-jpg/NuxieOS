using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace NuxieShell;

// Lets the Explorer browse inside a .zip file as if it were an ordinary folder, without ever
// extracting it to disk. A "virtual path" just looks like a real path one level deeper than
// the zip file itself - e.g. C:\Downloads\photos.zip\2024\a.jpg - so the rest of the Explorer
// (back/forward history, breadcrumbs, the address bar) needs no changes to carry these around.
internal static class Archive
{
    public static bool TrySplit(string path, out string zipPath, out string inner)
    {
        zipPath = null;
        inner = null;
        if (string.IsNullOrEmpty(path)) return false;
        var tail = new List<string>();
        var p = path;
        while (true)
        {
            if (p.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && File.Exists(p))
            {
                zipPath = p;
                tail.Reverse();
                inner = string.Join("/", tail);
                return true;
            }
            var parent = Path.GetDirectoryName(p);
            if (string.IsNullOrEmpty(parent) || parent == p) return false;
            tail.Add(Path.GetFileName(p));
            p = parent;
        }
    }

    public static bool IsInside(string path) => TrySplit(path, out _, out _);

    public static List<Entry> List(string zipPath, string inner)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var prefix = inner.Length == 0 ? "" : inner + "/";
        var seenFolders = new HashSet<string>();
        var result = new List<Entry>();
        foreach (var e in zip.Entries)
        {
            var name = e.FullName.Replace('\\', '/');
            if (!name.StartsWith(prefix, StringComparison.Ordinal) || name.Length == prefix.Length) continue;
            var rest = name[prefix.Length..];
            var slash = rest.IndexOf('/');
            if (slash >= 0)
            {
                var folder = rest[..slash];
                if (folder.Length == 0 || !seenFolders.Add(folder)) continue;
                result.Add(new Entry { Path_ = Path.Combine(zipPath, prefix + folder), Name = folder, IsFolder = true, Type = "Папка с файлами" });
            }
            else if (rest.Length > 0)
            {
                result.Add(new Entry
                {
                    Path_ = Path.Combine(zipPath, prefix + rest), Name = rest, IsFolder = false,
                    Size = e.Length, Modified = SafeTime(e),
                    Type = Path.GetExtension(rest) is { Length: > 1 } ext ? "Файл " + ext[1..].ToUpperInvariant() : "Файл"
                });
            }
        }
        return result;
    }

    private static DateTime? SafeTime(ZipArchiveEntry e)
    {
        try { return e.LastWriteTime.DateTime; } catch { return null; }
    }

    // A read-only copy for opening a single file with its usual program.
    public static string ExtractToTemp(string zipPath, string inner)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var entry = zip.GetEntry(inner) ?? throw new FileNotFoundException("Не найдено в архиве: " + inner);
        var dir = Path.Combine(Path.GetTempPath(), "NuxieZip", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, Path.GetFileName(inner));
        entry.ExtractToFile(target, true);
        return target;
    }

    // Extracts whichever of these virtual paths (files or folders, all from the same zip) out
    // to a real folder, keeping their relative layout.
    public static void ExtractOut(string zipPath, IEnumerable<string> inners, string destFolder)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        foreach (var inner in inners)
        {
            var prefix = inner + "/";
            var matched = false;
            foreach (var e in zip.Entries)
            {
                var name = e.FullName.Replace('\\', '/');
                string rel;
                if (name == inner) rel = Path.GetFileName(inner);
                else if (name.StartsWith(prefix, StringComparison.Ordinal))
                    rel = Path.Combine(Path.GetFileName(inner), name[prefix.Length..].Replace('/', Path.DirectorySeparatorChar));
                else continue;
                matched = true;
                var target = Path.Combine(destFolder, rel);
                if (name.EndsWith("/")) { Directory.CreateDirectory(target); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                e.ExtractToFile(target, true);
            }
            if (!matched) throw new FileNotFoundException("Не найдено в архиве: " + inner);
        }
    }
}
