using System.Text.Json;

namespace MyDeck.Server.Core;

public sealed class AppSettings
{
    public string Language { get; set; } = "en";
    public bool StartMinimized { get; set; }
    public bool AutoUpdate { get; set; } = true;
    public string? SkippedVersion { get; set; }
    public string? WeatherCity { get; set; }
    public double? WeatherLat { get; set; }
    public double? WeatherLon { get; set; }
    public string? ObsHost { get; set; }
    public int? ObsPort { get; set; }
    public string? ObsPassword { get; set; }
    public string? HaUrl { get; set; }
    public string? HaToken { get; set; }
    public string? DiscordMode { get; set; }
    public string? DiscordToken { get; set; }
    public string? DiscordUser { get; set; }
    public string? DiscordMuteKeys { get; set; }
    public string? DiscordDeafenKeys { get; set; }

    static string? _path;
    static readonly object _saving = new();
    public static AppSettings Current { get; private set; } = new();

    public static void Load(string configDir)
    {
        _path = Path.Combine(configDir, "app.json");
        try
        {
            if (File.Exists(_path))
                Current = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path)) ?? new();
        }
        catch { Current = new(); }
    }

    public static void Save()
    {
        if (_path is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            lock (_saving)
            {
                // Yarıda kesilirse eski dosya sağlam kalsın diye önce yanına yazılır.
                File.WriteAllText(_path + ".new", JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true }));
                File.Move(_path + ".new", _path, true);
            }
        }
        catch { }
    }
}
