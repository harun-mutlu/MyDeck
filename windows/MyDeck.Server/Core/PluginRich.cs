using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MyDeck.Server.Core;

public sealed record RichItem(string Name, string? Value, string? State, double? Percent)
{
    // Satırın değişmeyen kimliği: eklentinin verdiği "id", yoksa adı. Kart ayarları buna bağlanır.
    public string? Source { get; init; }
    public string Key => Source ?? Name;

    /// <summary>Kartta yazan değer; eklenti yazı göndermediyse yüzdenin kendisi.</summary>
    public string Text => Value ?? (Percent is { } p ? L.Turkish ? $"%{Math.Round(p * 100)}" : $"{Math.Round(p * 100)}%" : "");
}

/// <summary>
/// Eklentinin hazır düzenlerden biriyle gösterdiği bilgi. Eklenti yalnız yazı, sayı ve resim gönderir;
/// çizimi MyDeck ve tablet yapar.
/// </summary>
public sealed class PluginRich : IEquatable<PluginRich>
{
    public const int MaxItems = 24, MaxPoints = 60;
    const int ImageSide = 1024, MaxImageBytes = 20 * 1024 * 1024;

    // Düzen ve kart ayarlarında seçilebilen çizimleri; ilk sıradaki varsayılan
    static readonly Dictionary<string, string[]> Views = new()
    {
        ["summary"] = new[] { "summary" },
        ["values"] = new[] { "values", "rings", "list" },
        ["list"] = new[] { "list" },
        ["graph"] = new[] { "graph", "number" },
        ["image"] = new[] { "cover", "whole" },
        ["status"] = new[] { "status", "list" },
    };

    public string Layout { get; private init; } = "";
    public string? State { get; private init; }
    public string? Status { get; private init; }
    public IReadOnlyList<RichItem> Items { get; private init; } = Array.Empty<RichItem>();
    public string? NumberName { get; private init; }
    public string? Unit { get; private init; }
    public string? Empty { get; private init; }
    public string? Note { get; private init; }
    public byte[]? Image { get; private init; }
    public IReadOnlyList<double?>? Points { get; private init; }
    public string? Span { get; private init; }

    // Kartın grafik ayarları: line, bars ya da boş (içi dolu); ortalama çizgisinin değeri; en yüksek yazılsın mı
    public string? GraphStyle { get; private init; }
    public double? Mean { get; private init; }
    public bool? Peak { get; private init; }

    string? _wire;
    // Tablete giden hali. İki okumanın aynı olup olmadığı da buna bakılarak anlaşılır.
    string Wire => _wire ??= Build().ToJsonString();

    public JsonObject ToJson() => JsonNode.Parse(Wire)!.AsObject();
    public bool Equals(PluginRich? o) => o is not null && (ReferenceEquals(this, o) || o.Wire == Wire);
    public override bool Equals(object? o) => Equals(o as PluginRich);
    public override int GetHashCode() => Wire.GetHashCode();

    public static bool Known(string? layout) => layout is not null && Views.ContainsKey(layout);
    public string[] ViewKeys => Views[Layout];
    public string View(string? wanted) => wanted is not null && ViewKeys.Contains(wanted) ? wanted : ViewKeys[0];

    JsonObject Build()
    {
        var items = new JsonArray();
        foreach (var i in Items)
        {
            var a = new JsonArray(i.Name, i.Value, i.State, i.Percent);
            if (i.Key != i.Name) a.Add(i.Key);
            items.Add(a);
        }
        var o = new JsonObject { ["k"] = Layout, ["st"] = State, ["tx"] = Status, ["it"] = items, ["nn"] = NumberName, ["u"] = Unit, ["em"] = Empty, ["nt"] = Note, ["sp"] = Span };
        if (GraphStyle is not null || Mean is not null || Peak is not null) o["gs"] = new JsonObject { ["s"] = GraphStyle, ["m"] = Mean, ["p"] = Peak };
        if (Points is not null) { var a = new JsonArray(); foreach (var x in Points) a.Add(x); o["g"] = a; }
        if (Image is not null) o["im"] = Convert.ToBase64String(Image);
        return o;
    }

    sealed record Ready(string Key, PluginRich Card);
    Ready? _made;

    /// <summary>Kartın kendi ayarlarını uygular: satırlar, uyarı sınırları, grafik.</summary>
    public PluginRich For(PluginSpec s, PluginHistory? history)
    {
        // Düzenleyici kartı sık sık yeniden çizer; ayar ve bilgi aynıysa hesap tekrarlanmaz
        var key = JsonSerializer.Serialize(new { s.Rows, s.Limits, s.Graph });
        if (_made is { } m && m.Key == key) return m.Card;
        var items = Limited(Arrange(Items, s.Rows), s.Limits);
        var (state, status) = (State, Status);
        if (s.Limits is not null && Layout is "summary" && Items.Any(i => i.Percent is not null && s.Limits.ContainsKey(i.Key)))
        {
            // Özetin genel durumu da yeni sınırlara uyar. Satırlardan gelmeyen bir sorunu (sunucuya ulaşılamadı gibi) eklenti bilir, ona dokunulmaz.
            var worst = items.Any(i => i.State == "bad") ? "bad" : items.Any(i => i.State == "warn") ? "warn" : null;
            var fromRows = State is not ("bad" or "warn") || Items.Any(i => i.State == State);
            if (fromRows && worst != (State is "bad" or "warn" ? State : null))
            {
                state = worst ?? "good";
                var first = items.FirstOrDefault(i => i.State == worst);
                var below = first is not null && s.Limits.FirstOrDefault(l => first.Key == l.Key).Value?.Below == true;
                status = worst is null ? T("All good") : below ? T("{0} is low", first!.Name) : worst == "bad" ? T("{0} is too high", first!.Name) : T("{0} is high", first!.Name);
            }
        }
        var (points, span, mean) = (Points, Span, (double?)null);
        if (Points is not null)
        {
            if (s.Graph?.Minutes is { } min && history is not null) (points, span) = history.Window(min);
            if (s.Graph?.Mean == true && points!.Any(p => p is not null)) mean = Math.Round(points!.Where(p => p is not null).Average(p => p!.Value), 2);
            if (Layout == "graph" && s.Limits?.GetValueOrDefault(NumberKey) is { } lim)
                state = points!.Count > 0 && points[^1] is { } now ? lim.State(now) : null;
        }
        var made = new PluginRich
        {
            Layout = Layout, State = state, Status = status, Items = items, NumberName = NumberName, Unit = Unit, Empty = Empty, Note = Note,
            Image = Image, _stamp = _stamp, Points = points, Span = span,
            GraphStyle = s.Graph?.Style, Mean = mean, Peak = s.Graph?.Peak,
        };
        _made = new Ready(key, made);
        return made;
    }

    /// <summary>Grafikteki sayının sınırı bu adla saklanır; satır adlarıyla karışmaz.</summary>
    public const string NumberKey = "#";

    static List<RichItem> Arrange(IReadOnlyList<RichItem> items, List<RichRow>? rows)
    {
        if (rows is null) return items.ToList();
        var left = items.ToList();
        var made = new List<RichItem>();
        foreach (var r in rows)
        {
            var i = left.FindIndex(x => x.Key == r.Key);
            if (i < 0) continue;
            if (r.Hide != true) made.Add(string.IsNullOrWhiteSpace(r.Name) ? left[i] : left[i] with { Name = r.Name.Trim(), Source = left[i].Key });
            left.RemoveAt(i);
        }
        // Eklentinin sonradan eklediği satırlar sona gelir
        made.AddRange(left);
        return made;
    }

    static List<RichItem> Limited(List<RichItem> items, Dictionary<string, RichLimit>? limits) =>
        limits is null ? items : items.Select(i => i.Percent is { } p && limits.GetValueOrDefault(i.Key) is { } l ? i with { State = l.State(Math.Round(p * 100, 1)) } : i).ToList();

    /// <summary>Tek değer gösteren eski tabletler ve "yalnız son değer" görünümü için.</summary>
    public (string Value, string? Sub) Plain()
    {
        if (Points?.LastOrDefault(x => x is not null) is { } n && Layout == "graph") return ((Format(n) + " " + Unit).Trim(), null);
        if (Status is not null) return (Status, null);
        // Durum kartında sorunlu olan varsa önce o söylenir
        if (Layout == "status" && (Items.FirstOrDefault(i => i.State == "bad") ?? Items.FirstOrDefault(i => i.State == "warn")) is { } worst)
            return worst.Text is { Length: > 0 } w ? (w, worst.Name) : (worst.Name, null);
        if (Items.Count > 0) return Items[0].Text is { Length: > 0 } v ? (v, Items[0].Name) : (Items[0].Name, null);
        return (Empty ?? Note ?? "—", null);
    }

    public static string Format(double n) => Math.Abs(n) >= 100 ? Math.Round(n).ToString("0", L.Culture) : n.ToString("0.#", L.Culture);

    static string? Str(JsonNode? n, int max)
    {
        if (n is not JsonValue) return null;
        var s = n.ToString().ReplaceLineEndings(" ").Trim();
        return s.Length == 0 ? null : s.Length > max ? s[..max] : s;
    }

    static double? Num(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) && double.IsFinite(d) ? d : null;

    static string? StateOf(JsonNode? n) => Str(n, 10) is "good" or "warn" or "bad" or "wait" ? n!.ToString().Trim() : null;

    public static PluginRich? Parse(JsonObject o, string dir, PluginHistory history, PluginRich? before)
    {
        if (Str(o["layout"], 20) is not { } layout || !Known(layout)) return null;
        var items = new List<RichItem>();
        foreach (var n in (o["items"] as JsonArray)?.Take(MaxItems) ?? Array.Empty<JsonNode?>())
        {
            if (Str(n, 80) is { } only) { items.Add(new RichItem(only, null, null, null)); continue; }
            if (n is not JsonObject i || Str(i["name"], 80) is not { } name) continue;
            items.Add(new RichItem(name, Str(i["value"], 40), StateOf(i["state"]), Num(i["percent"]) is { } p ? Math.Clamp(p, 0, 1) : null) { Source = Str(i["id"], 80) });
        }

        // "number": null yazmak "şu an okunamadı" demektir ve grafikte boşluk bırakır
        var graph = layout == "graph" || (layout == "summary" && o.ContainsKey("number"));
        var (points, span) = graph ? history.Add(Num(o["number"])) : (null, null);
        var (image, stamp) = layout == "image" ? LoadImage(Str(o["image"], 400), dir, before) : (null, null);
        return new PluginRich
        {
            Layout = layout, State = StateOf(o["state"]), Status = Str(o["status"], 60), Items = items,
            NumberName = Str(o["numberName"], 40), Unit = Str(o["unit"], 12), Empty = Str(o["empty"], 80), Note = Str(o["note"], 40),
            Points = points, Span = span, Image = image, _stamp = stamp,
        };
    }

    string? _stamp;

    static (byte[]?, string?) LoadImage(string? path, string dir, PluginRich? before)
    {
        if (path is null) return (null, null);
        var file = new FileInfo(Path.Combine(dir, path));
        if (!file.Exists) throw new InvalidDataException(T("The picture wasn't found: {0}", Path.GetFileName(path)));
        if (file.Length > MaxImageBytes) throw new InvalidDataException(T("The picture is bigger than 20 MB."));
        var stamp = $"{file.FullName}|{file.LastWriteTimeUtc.Ticks}|{file.Length}";
        if (before?._stamp == stamp) return (before.Image, stamp);
        try
        {
            using var src = System.Drawing.Image.FromStream(new MemoryStream(File.ReadAllBytes(file.FullName)));
            var k = Math.Min(1.0, (double)ImageSide / Math.Max(src.Width, src.Height));
            using var small = new Bitmap(Math.Max(1, (int)(src.Width * k)), Math.Max(1, (int)(src.Height * k)), PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(small))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(src, new Rectangle(0, 0, small.Width, small.Height));
            }
            using var prm = new EncoderParameters(1);
            prm.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 82L);
            using var ms = new MemoryStream();
            small.Save(ms, ImageCodecInfo.GetImageEncoders().First(e => e.FormatID == ImageFormat.Jpeg.Guid), prm);
            return (ms.ToArray(), stamp);
        }
        catch (Exception ex) when (ex is ArgumentException or OutOfMemoryException or System.Runtime.InteropServices.ExternalException)
        {
            throw new InvalidDataException(T("The picture couldn't be opened: {0}", Path.GetFileName(path)));
        }
    }
}

/// <summary>Grafik için son okumalar. Eklenti yalnız o anki sayıyı söyler, geçmişi MyDeck tutar.</summary>
public sealed class PluginHistory
{
    readonly List<(DateTime At, double? Value)> _list = new();

    public (IReadOnlyList<double?> Points, string? Span) Add(double? value, DateTime? at = null)
    {
        lock (_list)
        {
            var now = at ?? DateTime.UtcNow;
            _list.Add((now, value is { } v ? Math.Round(v, 2) : null));
            // Yarım saatlik geçmiş durur; seyrek okuyan eklentide en az son 60 okuma
            var old = 0;
            while (_list.Count - old > PluginRich.MaxPoints && now - _list[old].At > TimeSpan.FromMinutes(31)) old++;
            _list.RemoveRange(0, Math.Max(old, _list.Count - 2000));
            var last = _list.GetRange(Math.Max(0, _list.Count - PluginRich.MaxPoints), Math.Min(_list.Count, PluginRich.MaxPoints));
            return (last.Select(x => x.Value).ToList(), SpanText(last[^1].At - last[0].At));
        }
    }

    /// <summary>Son dakikalar. Nokta çoksa eşit zaman dilimlerine bölünür; her dilimden ortalamadan en çok sapan değer kalır ki ani çıkışlar silinmesin.</summary>
    public (IReadOnlyList<double?> Points, string? Span) Window(int minutes)
    {
        lock (_list)
        {
            if (_list.Count == 0) return (Array.Empty<double?>(), null);
            var end = _list[^1].At;
            var part = _list.Where(x => end - x.At <= TimeSpan.FromMinutes(minutes)).ToList();
            var span = SpanText(end - part[0].At);
            if (part.Count <= PluginRich.MaxPoints) return (part.Select(x => x.Value).ToList(), span);
            var mean = part.Where(x => x.Value is not null).Select(x => x.Value!.Value).DefaultIfEmpty(0).Average();
            var slice = TimeSpan.FromMinutes(minutes).Ticks / (PluginRich.MaxPoints - 1);
            var made = part.GroupBy(x => x.At.Ticks / slice).OrderBy(x => x.Key)
                .Select(x => x.Where(y => y.Value is not null).OrderByDescending(y => Math.Abs(y.Value!.Value - mean)).Select(y => y.Value).FirstOrDefault()).ToList();
            made[^1] = part[^1].Value;
            return (made, span);
        }
    }

    public bool Any { get { lock (_list) return _list.Count > 0; } }

    static string? SpanText(TimeSpan t) =>
        t.TotalSeconds < 1 ? null :
        t.TotalSeconds < 90 ? T("last {0} s", (int)Math.Round(t.TotalSeconds)) :
        t.TotalMinutes < 90 ? T("last {0} min", (int)Math.Round(t.TotalMinutes)) : T("last {0} h", (int)Math.Round(t.TotalHours));
}
