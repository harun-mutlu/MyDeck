using System.Globalization;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;

namespace MyDeck.Server.Core;

public sealed record Place(string Name, string Detail, double Lat, double Lon);

/// <summary>Hava durumu için şehir arar (Open-Meteo). Hesap ya da anahtar istemez.</summary>
public static class CitySearch
{
    // Servis bundan kısa yazıda yalnızca birebir aynı adı buluyor.
    public const int MinLength = 3;

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern int GetUserDefaultGeoName(StringBuilder name, int size);

    static string HomeCountry()
    {
        try { var sb = new StringBuilder(16); return GetUserDefaultGeoName(sb, sb.Capacity) > 0 ? sb.ToString() : ""; }
        catch (EntryPointNotFoundException) { return ""; }
    }

    public static async Task<List<Place>> FindAsync(string query, CancellationToken ct = default)
    {
        // "Kadıköy, İstanbul": virgülden sonrası sonuçları daraltır.
        var parts = query.Split(',', 2, StringSplitOptions.TrimEntries);
        if (parts[0].Length < MinLength) return new();
        var home = HomeCountry();
        var url = "https://geocoding-api.open-meteo.com/v1/search?count=100&format=json&language=" + L.Lang + "&name=" + Uri.EscapeDataString(parts[0]);
        var pages = await Task.WhenAll(home.Length == 2
            ? new[] { Http.GetStringAsync(url, ct), Http.GetStringAsync(url + "&countryCode=" + home, ct) }
            : new[] { Http.GetStringAsync(url, ct) });
        var hits = pages.SelectMany(p => JsonNode.Parse(p)?["results"] as JsonArray ?? new JsonArray()).OfType<JsonNode>();
        return Rank(hits, parts[0], parts.Length > 1 ? parts[1] : "", home);
    }

    public static List<Place> Rank(IEnumerable<JsonNode> hits, string name, string within, string home)
    {
        string S(JsonNode n, string k) => n[k]?.GetValue<string>() ?? "";
        var q = Fold(name);
        var w = Fold(within);
        return hits
            .Where(n => S(n, "feature_code").StartsWith("PPL", StringComparison.Ordinal))
            .Select(n =>
            {
                var city = S(n, "name");
                var f = Fold(city);
                // İlçe ve il merkezlerinin nüfusu çoğu zaman yazmıyor; adları bağlı oldukları yerle aynı.
                var center = f == Fold(S(n, "admin2")) || f == Fold(S(n, "admin1"));
                var score = Math.Log10(Math.Max(100, n["population"]?.GetValue<double>() ?? 0));
                if (center) score = Math.Max(score, 5);
                if (S(n, "country_code") == home) score += 2;
                if (f == q) score += 0.5;
                if (f.StartsWith(q, StringComparison.Ordinal)) score += 10;
                var detail = string.Join(", ", new[] { S(n, "admin2"), S(n, "admin1"), S(n, "country").Replace("Türkiye Cumhuriyeti", "Türkiye") }
                    .Where(x => x.Length > 0 && Fold(x) != f).Distinct());
                return (Score: score, Place: new Place(city, detail, n["latitude"]!.GetValue<double>(), n["longitude"]!.GetValue<double>()));
            })
            .Where(x => w.Length == 0 || Fold(x.Place.Detail).Contains(w, StringComparison.Ordinal))
            .OrderByDescending(x => x.Score)
            .Select(x => x.Place)
            .DistinctBy(p => (p.Name, p.Detail))
            .Take(7).ToList();
    }

    /// <summary>Büyük/küçük harf ve işaret farkını kaldırır: "Çankırı" ile "cankiri" aynı olur.</summary>
    static string Fold(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(c == 'ı' ? 'i' : char.ToLowerInvariant(c));
        return sb.ToString();
    }
}
