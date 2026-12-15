using System.IO;
using System.Text.Json;

namespace ClipMarker.Models;

public sealed class AppSettings
{
    public string DataDirectory { get; set; } = Path.Combine(AppContext.BaseDirectory, "data");
    public string CacheDirectory { get; set; } = @"X:\build-cache\clipmarker-cache";
    public string FfmpegPath { get; set; } = string.Empty;
    public string LastExportDirectory { get; set; } = string.Empty;
    public string ExportNameTemplate { get; set; } = "{video}_{index}_{start}-{end}_{tag}";
    public string ExportConflictPolicy { get; set; } = "rename"; // rename | skip | overwrite
    public double DefaultVolume { get; set; } = 80;

    public static string SettingsFilePath =>
        Path.Combine(AppContext.BaseDirectory, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                var json = File.ReadAllText(SettingsFilePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json);
                if (loaded != null) return Normalize(loaded);
            }
        }
        catch { }

        return Normalize(new AppSettings());
    }

    public void Save()
    {
        var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(SettingsFilePath, json);
    }

    private static AppSettings Normalize(AppSettings s)
    {
        if (string.IsNullOrWhiteSpace(s.DataDirectory))
            s.DataDirectory = Path.Combine(AppContext.BaseDirectory, "data");
        if (string.IsNullOrWhiteSpace(s.CacheDirectory))
            s.CacheDirectory = Directory.Exists(@"X:\")
                ? @"X:\build-cache\clipmarker-cache"
                : Path.Combine(s.DataDirectory, "cache");
        return s;
    }
}
