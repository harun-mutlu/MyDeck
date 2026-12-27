using System.Drawing;

namespace MyDeck.Server.Core;

/// <summary>Bilgi kartının içindeki düğme. Ad ve simge boşsa işin kendi adı ve simgesi kullanılır.</summary>
public sealed class CardButton
{
    public TileAction? Action { get; set; }
    public string? Label { get; set; }
    public string? Icon { get; set; }
    // Çalıştırmadan önce "Emin misin?" desin mi
    public bool? Ask { get; set; }
}

/// <summary>Düğmenin çizimi: simge ve ad yan yana, yalnız ad, yalnız simge, simgenin altında ad.</summary>
public enum ButtonShape { Full, Text, Icon, Tall }

public readonly record struct ButtonSpot(RectangleF Area, ButtonShape Shape);

// Düğmelerin karttaki yeri. Yüksek kartta altta şerit, alçak kartta sağda; en küçük kartta yer yok.
// Tabletteki karşılığı CardButtons.kt; biri değişirse öbürü de değişmeli. Ölçüler tabletin pikseliyle.
public static class CardButtons
{
    public const int Most = 4;
    /// <summary>Tablette parmağın rahat bulduğu en küçük ölçü.</summary>
    public const float Touch = 44;
    const float Gap = 8, Edge = 12, Narrow = 52, Broad = 80;

    static bool Side(float h) => h < 200;
    static float Pad(float w) => w < 200 ? 12 : 14;
    // Çok alçak kartta iki düğme üst üste sığmaz
    static int Stack(float h) => (h - 2 * Edge - Gap) / 2 >= 40 ? 2 : 1;

    /// <summary>Bu boydaki kartta düğmelerin kaçı görünür.</summary>
    public static int Fits(int count, float w, float h)
    {
        count = Math.Min(count, Most);
        if (count <= 0) return 0;
        if (Side(h)) return w < 230 || h < Touch + 2 * Edge ? 0 : Math.Min(count, (w < 430 ? 1 : 2) * Stack(h));
        return Math.Min(count, Math.Max(0, (int)((w - 2 * Pad(w) + Gap) / (Touch + Gap))));
    }

    public static bool IsTall(int count, float w, float h) => Side(h) && Fits(count, w, h) == 1;

    /// <summary>Düğmelerin sağdan ve alttan kapladığı yer; kartın içi kalan alana çizilir.</summary>
    public static (float Right, float Bottom) Inset(int count, float w, float h)
    {
        var n = Fits(count, w, h);
        if (n == 0) return (0, 0);
        if (!Side(h)) return (0, Touch + Pad(w));
        if (n == 1) return (Edge + Broad, 0);
        var cols = (n + Stack(h) - 1) / Stack(h);
        return (Edge + cols * Narrow + (cols - 1) * Gap, 0);
    }

    /// <param name="wide">Düğme adlarının ölçülen enleri.</param>
    public static List<ButtonSpot> Place(IReadOnlyList<float> wide, float w, float h)
    {
        var n = Fits(wide.Count, w, h);
        var made = new List<ButtonSpot>();
        if (n == 0) return made;
        if (Side(h))
        {
            if (n == 1) { made.Add(new(new RectangleF(w - Edge - Broad, Edge, Broad, h - 2 * Edge), ButtonShape.Tall)); return made; }
            var rows = Stack(h);
            var (left, tall) = (w - Inset(n, w, h).Right, (h - 2 * Edge - (rows - 1) * Gap) / rows);
            for (var i = 0; i < n; i++)
                made.Add(new(new RectangleF(left + i / rows * (Narrow + Gap), Edge + i % rows * (tall + Gap), Narrow, tall), ButtonShape.Icon));
            return made;
        }
        var p = Pad(w);
        var room = w - 2 * p - Gap * (n - 1);
        var text = wide.Take(n).Sum();
        var (more, shape) = text + 46 * n <= room ? (46f, ButtonShape.Full) : text + 22 * n <= room ? (22f, ButtonShape.Text) : (0f, ButtonShape.Icon);
        var x = p;
        for (var i = 0; i < n; i++)
        {
            var e = more > 0 ? wide[i] + more + (room - text - more * n) / n : room / n;
            made.Add(new(new RectangleF(x, h - p - Touch, e, Touch), shape));
            x += e + Gap;
        }
        return made;
    }

    /// <summary>Satırlar parmakla basılacak kadar yer bulabiliyor mu.</summary>
    public static bool RowsFit(float w, float h) => w >= 230 || h >= 170;
}
