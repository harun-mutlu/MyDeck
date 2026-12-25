using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MyDeck.Server.Core;

// Paylaşılabilir tema dosyası (.mydecktheme). Yalnızca görünüm taşır; komut, düğme ya da dosya yolu içermez.
public static class ThemeFile
{
    public const string Extension = ".mydecktheme";
    const string Kind = "mydeck-theme";
    const long MaxJson = 64 * 1024;
    const long MaxWallpaper = 300L * 1024 * 1024;

    static readonly string[] WallpaperExts =
        { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".mp4", ".mov", ".webm", ".mkv", ".avi", ".m4v" };

    sealed class Doc
    {
        public string? Format { get; set; }
        public int Version { get; set; } = 1;
        public Theme? Theme { get; set; }
    }

    static Theme Clone(Theme t) => JsonSerializer.Deserialize<Theme>(JsonSerializer.Serialize(t, Profile.Json), Profile.Json)!;

    public static bool HasWallpaper(Theme t) => !string.IsNullOrWhiteSpace(t.Wallpaper) && File.Exists(t.Wallpaper);

    public static void Save(Theme theme, string target, bool withWallpaper)
    {
        var copy = Clone(theme);
        var wall = withWallpaper && HasWallpaper(theme) ? theme.Wallpaper : null;
        copy.Wallpaper = null;
        var tmp = target + ".tmp";
        try
        {
            File.Delete(tmp);
            using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(zip.CreateEntry("theme.json").Open()))
                    w.Write(JsonSerializer.Serialize(new Doc { Format = Kind, Theme = copy }, Profile.Json));
                if (wall is not null) zip.CreateEntryFromFile(wall, "wallpaper" + Path.GetExtension(wall).ToLowerInvariant(), CompressionLevel.Fastest);
            }
            File.Move(tmp, target, overwrite: true);
        }
        finally { try { File.Delete(tmp); } catch (IOException) { } }
    }

    // Dosyada duvar kâğıdı yoksa dönen temanın Wallpaper alanı boştur.
    public static Theme Load(string source, string configDir)
    {
        try
        {
            using var zip = ZipFile.OpenRead(source);
            var entry = zip.GetEntry("theme.json");
            if (entry is null || entry.Length > MaxJson) throw Bad();
            Doc? doc;
            using (var s = entry.Open()) doc = JsonSerializer.Deserialize<Doc>(s, Profile.Json);
            if (doc?.Format != Kind || doc.Theme is not { } t) throw Bad();
            t.Wallpaper = null;
            Check(t);

            var wall = zip.Entries.FirstOrDefault(e => e.FullName == e.Name && Path.GetFileNameWithoutExtension(e.Name) == "wallpaper"
                && WallpaperExts.Contains(Path.GetExtension(e.Name).ToLowerInvariant()));
            if (wall is not null)
            {
                if (wall.Length > MaxWallpaper) throw new InvalidDataException(T("The wallpaper in this theme is too large."));
                t.Wallpaper = Extract(wall, Path.Combine(configDir, "temalar"));
            }
            return t;
        }
        catch (JsonException) { throw Bad(); }
        catch (InvalidDataException ex) when (ex.Source == "System.IO.Compression") { throw Bad(); }
    }

    static InvalidDataException Bad() => new(T("This isn't a MyDeck theme, or the file is damaged."));

    static string Extract(ZipArchiveEntry e, string dir)
    {
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            e.ExtractToFile(tmp);
            string hash;
            using (var s = File.OpenRead(tmp)) hash = Convert.ToHexString(SHA256.HashData(s))[..16].ToLowerInvariant();
            var dest = Path.Combine(dir, hash + Path.GetExtension(e.Name).ToLowerInvariant());
            if (!File.Exists(dest)) File.Move(tmp, dest);
            return dest;
        }
        finally { try { File.Delete(tmp); } catch (IOException) { } }
    }

    static void Check(Theme t)
    {
        foreach (var c in new[] { t.Background, t.Tile, t.TileBorder, t.Text, t.SubText, t.Accent, t.Press })
            if (c is null || !Regex.IsMatch(c, "^#[0-9A-Fa-f]{6}$")) throw Bad();
        t.Radius = Math.Clamp(t.Radius, 0, 30);
        t.Gap = Math.Clamp(t.Gap, 0, 24);
        if (t.Margin is { } m) t.Margin = Math.Clamp(m, 0, 40);
        t.WallpaperDim = Math.Clamp(t.WallpaperDim, 0, 80);
        t.CardGlass = Math.Clamp(t.CardGlass, 0, 80);
        t.Normalize();
    }
}
