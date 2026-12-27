using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NuxieOS;

public partial class MainWindow : Window
{
    private ShellSettings _settings = ShellSettings.Load();
    // Refreshing a digital clock once per 30 seconds is sufficient and avoids needless UI work.
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(30) };

    public MainWindow()
    {
        InitializeComponent();
        LoadSharedWallpaper();
        ApplySettings();
        UpdateClock();
        _clock.Tick += (_, _) => UpdateClock();
        _clock.Start();
    }

    private void LoadSharedWallpaper()
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.UriSource = new Uri("pack://application:,,,/Assets/NuxieMidnightWallpaper.png");
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.DecodePixelWidth = 1923;
        bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        bitmap.EndInit();
        bitmap.Freeze();
        DesktopWallpaper.Source = bitmap;
        SidebarWallpaper.Source = bitmap; // Reuse the same frozen bitmap; no second decode.
    }

    private void UpdateClock()
    {
        var now = DateTime.Now;
        TaskClock.Text = now.ToString("HH:mm") + Environment.NewLine + now.ToString("dd.MM.yyyy");
        SideClock.Text = now.ToString("HH:mm");
        SideDate.Text = now.ToString("dddd, d MMMM");
    }

    public void ApplySettings()
    {
        var c = _settings.ParsedGlassColor();
        var glass = new SolidColorBrush(Color.FromArgb(
            (byte)(Math.Clamp(_settings.GlassOpacity, .1, 1) * 255), c.R, c.G, c.B));
        glass.Freeze();
        Taskbar.Background = glass;
        Sidebar.Background = glass;
        Sidebar.Visibility = _settings.SidebarEnabled ? Visibility.Visible : Visibility.Collapsed;
        SidebarColumn.Width = _settings.SidebarEnabled ? new GridLength(238) : new GridLength(0);
        // Keep layout scale local to the desktop content instead of scaling the full window chrome.
        Root.LayoutTransform = new ScaleTransform(
            Math.Clamp(_settings.UiScale, .8, 1.4), Math.Clamp(_settings.UiScale, .8, 1.4));
    }

    private void ControlCenter_Click(object sender, RoutedEventArgs e)
    {
        StartPopup.IsOpen = false;
        var panel = new ControlCenterWindow(_settings) { Owner = this };
        if (panel.ShowDialog() == true)
        {
            _settings = panel.Result;
            _settings.Save();
            ApplySettings();
        }
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        StartPopup.PlacementTarget = (UIElement)sender;
        StartPopup.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
        StartPopup.IsOpen = !StartPopup.IsOpen;
    }

    private void StartSearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            var query = StartSearchBox.Text.Trim();
            if (!string.IsNullOrWhiteSpace(query))
                Launch("https://www.bing.com/search?q=" + Uri.EscapeDataString(query));
        }
    }

    private void OpenComputer_Click(object sender, RoutedEventArgs e)
    {
        StartPopup.IsOpen = false;
        Launch("explorer.exe", "shell:MyComputerFolder");
    }

    private void OpenRecycle_Click(object sender, RoutedEventArgs e) => Launch("explorer.exe", "shell:RecycleBinFolder");
    private void Browser_Click(object sender, RoutedEventArgs e) { StartPopup.IsOpen = false; Launch("https://www.bing.com"); }
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private static void Launch(string target, string args = "")
    {
        try { Process.Start(new ProcessStartInfo(target, args) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Nuxie OS", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    protected override void OnClosed(EventArgs e)
    {
        _clock.Stop();
        base.OnClosed(e);
    }
}