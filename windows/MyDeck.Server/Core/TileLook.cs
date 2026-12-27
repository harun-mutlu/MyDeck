using MyDeck.Server.Editor;

namespace MyDeck.Server.Core;

// Tek bir kartın görünüm ayarları. Boş kalan her şey temadan gelir; hiç dokunulmamış kartta Look da boştur.
public sealed class TileLook
{
    public TextLook? Text { get; set; }
    public BackLook? Back { get; set; }
    public FrameLook? Frame { get; set; }
    public IconLook? Icon { get; set; }

    public const int DefaultDim = 35;

    /// <summary>Sınır dışı değerleri düzeltir; geriye ayar kalmadıysa boş döner.</summary>
    public static TileLook? Clean(TileLook? l)
    {
        if (l is null) return null;
        static int? In(int? v, int min, int max, int? none = null) => v is not { } x ? null : Math.Clamp(x, min, max) is var c && c == none ? null : c;
        static string? One(string? v, params string[] of) => of.Contains(v) ? v : null;
        static string? Col(string? v) => Ui.ParseColor(v) is { } c ? Ui.Hex(c) : null;
        if (l.Text is { } t)
        {
            t.Size = In(t.Size, 90, 150, 100);
            t.Weight = One(t.Weight, "thin", "bold");
            t.Align = One(t.Align, "left", "center", "right");
            t.Color = Col(t.Color);
            if (t.Hide != true) t.Hide = null;
            if (t is { Size: null, Weight: null, Align: null, Color: null, Hide: null }) l.Text = null;
        }
        if (l.Back is { } b)
        {
            b.Type = One(b.Type, "solid", "gradient", "image");
            b.Color = Col(b.Color); b.Color2 = Col(b.Color2);
            if (b.Angle is not (90 or 180)) b.Angle = null;
            b.Dim = In(b.Dim, 0, 80, DefaultDim);
            b.Fill = In(b.Fill, 0, 100);
            if (b.Type is null) l.Back = b.Fill is null ? null : new BackLook { Fill = b.Fill };
        }
        if (l.Frame is { } f)
        {
            f.Style = One(f.Style, "classic", "flat", "outline", "gloss", "shadow", "frost");
            f.Color = Col(f.Color);
            f.Line = In(f.Line, 0, 6);
            f.Radius = In(f.Radius, 0, 48);
            if (f is { Style: null, Color: null, Line: null, Radius: null }) l.Frame = null;
        }
        if (l.Icon is { } i)
        {
            i.Size = In(i.Size, 60, 220, 100);
            i.Place = One(i.Place, "top", "bottom", "left", "right", "only");
            if (i is { Size: null, Place: null }) l.Icon = null;
        }
        return l is { Text: null, Back: null, Frame: null, Icon: null } ? null : l;
    }

    /// <summary>Kartın çizileceği tema: genel tema, üstüne kartın kendi ayarları. average: arka plan resminin ortalama rengi.</summary>
    public Theme Apply(Theme theme, string? average)
    {
        var th = theme.Copy();
        if (Back?.Type is not null)
        {
            var tile = Back.Type switch
            {
                "image" => Ui.ParseColor(average) ?? Color.FromArgb(20, 22, 26),
                "gradient" => Ui.Mix(Back.First, Back.Second, 0.5f),
                _ => Back.First,
            };
            // Yazı rengi seçilmemişse zemine göre açık ya da koyu yazı
            var light = 0.3f * tile.R + 0.59f * tile.G + 0.11f * tile.B > 150;
            (th.Tile, th.Text, th.SubText) = (Ui.Hex(tile), light ? "#1B1E24" : "#F2F4F7", light ? "#565C68" : "#A9B0BD");
        }
        if (Ui.ParseColor(Text?.Color) is { } ink)
        {
            th.Text = Ui.Hex(ink);
            th.SubText = Ui.Hex(Ui.Mix(ink, Ui.ParseColor(th.Tile) ?? Deck.Card, 0.35f));
        }
        th.Style = StyleOf(theme);
        if (Frame?.Line is { } line) th.Line = line;
        if (Frame?.Radius is { } r) th.Radius = r;
        return th;
    }

    string? StyleOf(Theme th) => Frame?.Style switch { null => th.Style, "classic" => null, var s => s };

    public static string? StyleOf(Tile t, Theme th) => t.Look is { } l ? l.StyleOf(th) : th.Style;
    public static int RadiusOf(Tile t, Theme th) => t.Look?.Frame?.Radius ?? th.Radius;
    public static float TextScale(Tile t) => (t.Look?.Text?.Size ?? 100) / 100f;

    /// <summary>Kartın içine sığacak en büyük yazı, yüzde olarak. Küçük kartta yazılar üst üste binmesin diye ayar burada durur.</summary>
    public static int MaxText(Tile t, float w, float h, float d = 1)
    {
        if (t.Kind == "plugin")
        {
            var (right, bottom) = CardButtons.Inset(t.Plugin?.Buttons?.Count ?? 0, w / d, h / d);
            (w, h) = (w - right * d, h - bottom * d);
        }
        // İçeriğin sıkışmadan durabildiği en küçük alan, tablet pikseliyle. Deneme taramasından çıktı.
        var (minW, minH) = t.Kind switch
        {
            "clock" when t.Clock?.Style == "analog" => (0f, 0f),
            "clock" => (0, (t.Clock?.City ?? t.Label) is { Length: > 0 } ? 140 : 113),
            "timer" => (115, 118),
            "weather" => (90, 90),
            "media" => (0, 112),
            "graph" => (150, 112),
            "ring" => (125, 100),
            "gauge" => (0, 115),
            "net" => (120, 118),
            "procs" => (150, 0),
            "plugin" => (0, 118),
            _ => (0, 0),
        };
        var room = Math.Min(minW > 0 ? w / d / minW : 1.5f, minH > 0 ? h / d / minH : 1.5f);
        return Math.Clamp((int)(room * 20) * 5, 100, 150);
    }

    public static float TextScale(Tile t, float w, float h, float d = 1) => Math.Min(TextScale(t), MaxText(t, w, h, d) / 100f);
    public static bool Hides(Tile t) => t.Look?.Text?.Hide == true || (t.Look?.Icon?.Place == "only" && HasIcon(t));

    static bool IsButton(Tile t) => t.Kind is null or "button" or "toggle";
    public static bool HasIcon(Tile t) => IsButton(t) && (t.Icon ?? t.On?.Icon ?? (t.Gif?.Fill == "icon" ? t.Gif.Path : null)) is { Length: > 0 };

    /// <summary>Simgenin bir kenarı. Ölçüler tabletin pikseliyle; d ekranın yoğunluğu.</summary>
    public static int IconSize(Tile t, float w, float h, bool hasText, float d = 1)
    {
        if (Hides(t)) hasText = false;
        var size = Math.Min(w * 0.42, h * (hasText ? 0.36 : 0.55));
        if (t.Look is null) return (int)Math.Round(size);
        size *= (t.Look.Icon?.Size ?? 100) / 100.0;
        var place = t.Look.Icon?.Place ?? (t is { W: >= 2, H: 1 } && hasText ? "left" : "top");
        var label = Math.Clamp(Math.Min(h * 0.13, w * 0.12), 10 * d, 17 * d) * TextScale(t);
        var pad = 20 * d;
        var room = !hasText ? Math.Min(w, h) - pad
            : place is "left" or "right" ? Math.Min(w * 0.45, h - pad)
            : Math.Min(w - pad, h - pad - h * 0.08 - label * (h > 90 * d ? 2.4 : 1.3));
        return (int)Math.Round(Math.Max(8, Math.Min(size, room)));
    }
}

public sealed class TextLook
{
    public int? Size { get; set; }
    public string? Weight { get; set; }
    public string? Color { get; set; }
    public string? Align { get; set; }
    public bool? Hide { get; set; }
}

public sealed class BackLook
{
    public string? Type { get; set; }
    public string? Color { get; set; }
    public string? Color2 { get; set; }

    // 180 aşağı, 90 sağa; boşsa çapraz
    public int? Angle { get; set; }
    public string? Image { get; set; }
    public int? Dim { get; set; }
    public int? Fill { get; set; }

    [System.Text.Json.Serialization.JsonIgnore] public Color First => Ui.ParseColor(Color) ?? ColorTranslator.FromHtml("#123524");
    [System.Text.Json.Serialization.JsonIgnore] public Color Second => Ui.ParseColor(Color2) ?? ColorTranslator.FromHtml("#0B1220");
}

public sealed class FrameLook
{
    public string? Style { get; set; }
    public string? Color { get; set; }
    public int? Line { get; set; }
    public int? Radius { get; set; }
}

public sealed class IconLook
{
    public int? Size { get; set; }
    public string? Place { get; set; }
}

// ---- eklenti kartlarının içi ----

/// <summary>Zengin kartın bir satırı: hangi satır, kart üstündeki yeni adı, gizli mi. Listedeki sıra karttaki sıradır.</summary>
public sealed class RichRow
{
    public string Key { get; set; } = "";
    public string? Name { get; set; }
    public bool? Hide { get; set; }
}

/// <summary>Sarı ve kırmızı sınırı. Below: değer sınırın altına inince uyarır.</summary>
public sealed class RichLimit
{
    public double Warn { get; set; }
    public double Bad { get; set; }
    public bool? Below { get; set; }

    public string? State(double v) =>
        Below == true ? v <= Bad ? "bad" : v <= Warn ? "warn" : null : v >= Bad ? "bad" : v >= Warn ? "warn" : null;
}

public sealed class RichGraph
{
    // line, bars; boşsa içi dolu çizgi
    public string? Style { get; set; }

    // 5, 10, 30; boşsa son 60 okuma
    public int? Minutes { get; set; }
    public bool? Mean { get; set; }
    public bool? Peak { get; set; }
}
