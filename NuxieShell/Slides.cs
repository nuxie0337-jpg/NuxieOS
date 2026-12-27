using System;
using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NuxieShell;

internal static class Pictures
{
    public static bool Is(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".bmp" or ".gif";

    // Loads without keeping the file open; null when there is nothing usable.
    public static BitmapImage Load(string path, int width)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path);
            image.DecodePixelWidth = width;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) { Program.Log(ex.Message); return null; }
    }
}

// The slideshow: one list of pictures that feeds the sidebar gadget and, if wished, the wallpaper.
internal sealed class Slideshow
{
    private readonly Shell _shell;
    private readonly DispatcherTimer _timer = new();
    private string[] _files = Array.Empty<string>();
    private int _index;
    private string _folder;
    private int _seconds = -1;

    public event Action Changed;
    public string Current { get; private set; }
    public bool Paused { get; private set; }

    public Slideshow(Shell shell)
    {
        _shell = shell;
        _timer.Tick += (_, _) => Step(1);
    }

    public string Folder => Directory.Exists(_shell.Settings.SlideFolder)
        ? _shell.Settings.SlideFolder : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);

    public void Apply()
    {
        var seconds = _shell.Settings.SlideSeconds;
        if (seconds != _seconds)
        {
            _seconds = seconds;
            _timer.Stop();
            if (seconds > 0) _timer.Interval = TimeSpan.FromSeconds(Math.Max(3, seconds));
            if (seconds > 0 && !Paused) _timer.Start();
        }
        if (Folder != _folder) { _folder = Folder; _index = 0; Scan(); Show(); }
        else Show();
    }

    private void Scan()
    {
        try { _files = Directory.EnumerateFiles(Folder).Where(Pictures.Is).OrderBy(f => f).Take(2000).ToArray(); }
        catch (Exception ex) { Program.Log(ex.Message); _files = Array.Empty<string>(); }
    }

    public void Step(int by)
    {
        Scan();
        if (_files.Length > 0) _index = ((_index + by) % _files.Length + _files.Length) % _files.Length;
        Show();
        if (_timer.IsEnabled) { _timer.Stop(); _timer.Start(); }
    }

    public void TogglePause()
    {
        Paused = !Paused;
        if (Paused) _timer.Stop(); else if (_seconds > 0) _timer.Start();
        Changed?.Invoke();
    }

    private string _wall;

    private void Show()
    {
        if (_index >= _files.Length) _index = 0;
        Current = _files.Length > 0 ? _files[_index] : null;
        Changed?.Invoke();
        var wanted = _shell.Settings.SlidesAsWallpaper ? Current : null;
        if (wanted == _wall) return;
        _wall = wanted;
        var image = Pictures.Load(wanted, 3840) ?? Pictures.Load(_shell.Settings.Wallpaper, 3840);
        _shell.SetWallpaper(image ?? Skin.Bitmap("wallpaper"));
    }
}
