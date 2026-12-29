using System.Text.Json;

namespace SpeakerSync.App;

internal sealed class DevicePref
{
    public bool Selected { get; set; } = true;
    public int TrimMs { get; set; }
    public float GainDb { get; set; }
    public bool Expanded { get; set; }
    /// <summary>声道输出模式：Stereo / Left / Right / Mono。</summary>
    public string Channel { get; set; } = "Stereo";
}

internal sealed class AppSettings
{
    public bool AutoInclude { get; set; } = true;
    public int Volume { get; set; } = 70;
    public bool Loop { get; set; }
    public string? LastDirectory { get; set; }
    public Dictionary<string, DevicePref> Devices { get; set; } = new();

    private static string SettingsDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpeakerSync");

    private static string SettingsPath => Path.Combine(SettingsDirectory, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return new AppSettings();
            string json = File.ReadAllText(SettingsPath);
            AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            if (loaded == null) return new AppSettings();
            loaded.Devices ??= new Dictionary<string, DevicePref>();
            loaded.Volume = Math.Clamp(loaded.Volume, 0, 100);
            return loaded;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(SettingsDirectory);
            string json = JsonSerializer.Serialize(this, JsonOptions);
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
            // 配置保存失败不应影响播放。
        }
    }
}
