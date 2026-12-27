using System.Windows;
using System.Windows.Controls;

namespace NuxieOS;

public partial class ControlCenterWindow : Window
{
    public ShellSettings Result { get; private set; }

    public ControlCenterWindow(ShellSettings current)
    {
        InitializeComponent();
        Result = new ShellSettings
        {
            GlassColor = current.GlassColor,
            GlassOpacity = current.GlassOpacity,
            UiScale = current.UiScale,
            SidebarEnabled = current.SidebarEnabled,
            AnimationsEnabled = current.AnimationsEnabled,
            ThemeName = current.ThemeName
        };
        ColorBox.Text = Result.GlassColor;
        OpacitySlider.Value = Result.GlassOpacity;
        ScaleSlider.Value = Result.UiScale;
        SidebarCheck.IsChecked = Result.SidebarEnabled;
        AnimationsCheck.IsChecked = Result.AnimationsEnabled;
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        var candidate = ColorBox.Text.Trim();
        try { _ = System.Windows.Media.ColorConverter.ConvertFromString(candidate); }
        catch
        {
            MessageBox.Show("Enter a valid color, for example #FF397FC0.", "Nuxie Control Center",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        Result.GlassColor = candidate;
        Result.GlassOpacity = OpacitySlider.Value;
        Result.UiScale = ScaleSlider.Value;
        Result.SidebarEnabled = SidebarCheck.IsChecked == true;
        Result.AnimationsEnabled = AnimationsCheck.IsChecked == true;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    private void SystemInfo_Click(object sender, RoutedEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:about") { UseShellExecute = true }); }
        catch { }
    }
}