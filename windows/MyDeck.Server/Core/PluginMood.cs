using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MyDeck.Server.Core;

/// <summary>
/// Kartın bilgisi yolunda değilken nasıl görüneceği: wait (ilk bilgi bekleniyor), old (son bilgi duruyor ama eskidi), fail (bilgi yok).
/// Bilgi yolundayken hiç olmaz.
/// </summary>
public sealed record PluginMood(string Kind)
{
    /// <summary>Beklerken: kartın en son hangi biçimde çizildiği.</summary>
    public string? Shape { get; init; }
    public string Age { get; init; } = "";
    public string AgeShort { get; init; } = "";
    public string Title { get; init; } = "";
    public string Hint { get; init; } = "";
    /// <summary>İpucu sığmazsa yazılacak kısası.</summary>
    public string? HintShort { get; init; }
    public string Icon { get; init; } = "E7BA";
    /// <summary>bad ya da warn; warn, kartın ayarından düzelecek şeyler içindir.</summary>
    public string Tone { get; init; } = "bad";
    /// <summary>Karta dokununca yeniden denensin mi.</summary>
    public bool Tap { get; init; }
    public bool Busy { get; init; }
    /// <summary>Komutun yazdığı hata, olduğu gibi; yalnız düzenleyicide görünür.</summary>
    public string? Raw { get; init; }

    public JsonObject ToJson()
    {
        if (Kind == "wait") return new() { ["k"] = Kind, ["f"] = Shape };
        if (Kind == "old") return new() { ["k"] = Kind, ["a"] = Age, ["s"] = AgeShort };
        var png = IconRenderer.Render("glyph:" + Icon, 72, "#FFFFFF");
        return new()
        {
            ["k"] = Kind, ["t"] = Title, ["h"] = Hint, ["hs"] = HintShort, ["c"] = Tone, ["i"] = png is null ? null : Convert.ToBase64String(png),
            ["tap"] = Tap, ["b"] = Busy,
        };
    }
}

/// <summary>Bir bilginin son okumaları nasıl gitti.</summary>
sealed class PluginHealth
{
    public DateTime LastOk;
    /// <summary>Aralıksız başarısızlığın başladığı an.</summary>
    public DateTime Since;
    public int Misses;
    public string Kind = "other";
    public string Why = "";
    public bool Trying;
    public string Shown = "";

    /// <summary>Tek seferlik aksama gösterilmez.</summary>
    public bool Down => Misses >= 2;
    public bool Old(DateTime now) => Down && now - LastOk >= TimeSpan.FromMinutes(1);

    /// <summary>Kartta görünen bir şey değişti mi; dakika ilerledikçe de değişir.</summary>
    public string Stamp(DateTime now) => $"{Kind}|{Down}|{Old(now)}|{(int)(now - LastOk).TotalMinutes}|{(int)(now - Since).TotalMinutes}|{Trying}";

    static readonly Regex Net = new(@"refused|timed? ?out|resolve|no such host|unreachable|unable to connect|name or service|getaddrinfo|econn|enotfound|connection|network|bağlan|ulaş",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string KindOf(string error) => Net.IsMatch(error) ? "net" : "other";
}

/// <summary>Kartların en son hangi biçimde çizildiği. Açılışta boş kart yerine o biçimin kalıbı görünsün diye saklanır.</summary>
sealed class PluginShapes
{
    readonly string _file;
    readonly Dictionary<string, string> _all;
    readonly object _lock = new();

    public PluginShapes(string file)
    {
        _file = file;
        try { _all = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file)) ?? new(); }
        catch { _all = new(); }
    }

    // Anahtarda kullanıcının yazdığı adres ya da şifre olabilir, o yüzden dosyaya özeti yazılır
    static string Name(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16];

    public string? Get(string key) { lock (_lock) return _all.GetValueOrDefault(Name(key)); }

    public void Put(string key, string shape)
    {
        lock (_lock)
        {
            if (_all.GetValueOrDefault(Name(key)) == shape) return;
            _all[Name(key)] = shape;
            Save();
        }
    }

    public void Keep(IEnumerable<string> keys)
    {
        var names = keys.Select(Name).ToHashSet();
        lock (_lock)
        {
            var gone = _all.Keys.Where(k => !names.Contains(k)).ToList();
            if (gone.Count == 0) return;
            foreach (var k in gone) _all.Remove(k);
            Save();
        }
    }

    void Save() { try { File.WriteAllText(_file, JsonSerializer.Serialize(_all)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
}
