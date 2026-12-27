using System.IO;
using System.Text.Json;
using System.Windows.Media;

namespace NuxieOS;

public sealed class ShellSettings
{
    public string GlassColor { get; set; } = "#FF397FC0";
    public double GlassOpacity { get; set; } = 0.78;
    public double UiScale { get; set; } = 1.0;
    public bool SidebarEnabled { get; set; } = false;
    public bool AnimationsEnabled { get; set; } = true;
    public string ThemeName { get; set; } = "Vista Blue";

    private static string FilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                     "NuxieOS", "settings.json");

    public static ShellSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<ShellSettings>(File.ReadAllText(FilePath)) ?? new();
        }
        catch { /* Invalid settings fall back to safe defaults. */ }
        return new ShellSettings();
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }

    public Color ParsedGlassColor()
    {
        try { return (Color)ColorConverter.ConvertFromString(GlassColor); }
        catch { return Color.FromRgb(57, 127, 192); }
    }
}