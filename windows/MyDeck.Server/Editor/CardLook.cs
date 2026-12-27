using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using MyDeck.Server.Core;

namespace MyDeck.Server.Editor;

// Çizilmekte olan kartın kendi görünümü. Kart bitince Dispose ile eski hale dönülür.
// Yazı boyu, kartın içini daha küçük bir alana çizip büyüterek sağlanır; düzenler sığmayı kendileri ayarlar.
// Tabletteki karşılığı CardLook.kt; biri değişirse öbürü de değişmeli.
sealed class CardLook : IDisposable
{
    public static CardLook? Now { get; private set; }

    /// <summary>Kartın yazı büyütmesi. Yazısını kart boyuna göre seçen düzenler bununla çarpar, yoksa ayarın etkisi kalmaz.</summary>
    public static float S => Now?.Scale ?? 1;

    public required TileLook Look { get; init; }
    /// <summary>Kartın ekrandaki yeri; zemin ve çerçeve buraya çizilir.</summary>
    public required RectangleF Real { get; init; }
    /// <summary>İçeriğin çizildiği alan; yazı büyütülünce Real'den küçüktür.</summary>
    public RectangleF Area { get; private set; }
    public required Theme Theme { get; init; }
    public float Radius { get; private init; }
    public int Alpha { get; private init; }
    public float Scale { get; private init; } = 1;
    public bool NoTitle { get; private init; }
    /// <summary>Başlık gizliyken içerik bu kadar yukarı kayar.</summary>
    public float Shift { get; private init; }
    Image? _picture;
    Graphics _g = null!;
    GraphicsState _state = null!;
    Matrix _before = null!;

    public static CardLook Enter(Graphics g, Tile t, RectangleF r, Theme theme, int alpha, bool wall, Assets? assets, bool picture = false)
    {
        var l = t.Look!;
        var pic = l.Back?.Type == "image" ? assets?.TilePicture(l.Back.Image, (int)Math.Round(r.Width), (int)Math.Round(r.Height), l.Back.Dim ?? TileLook.DefaultDim) : null;
        var th = l.Apply(theme, pic?.Average);
        var radius = (float)th.Radius;
        // Düğme ve kaydırıcıda yalnız yazı büyür, simgenin kendi ayarı var
        var inner = t.IsLive || t.Kind is "media" or "clock" or "timer" or "weather" or "plugin";
        var scale = inner ? TileLook.TextScale(t, r.Width, r.Height) : 1;
        th.Radius = (int)Math.Round(radius / scale);
        var hide = l.Text?.Hide == true;
        var shift = hide && t.Kind == "plugin" && !picture ? 18f : 0;
        var look = new CardLook
        {
            Look = l, Real = r, Theme = th, Radius = radius, Scale = scale, Shift = shift, NoTitle = hide && t.Kind is not ("clock" or "media"),
            Alpha = l.Back?.Fill is { } f ? f * 255 / 100 : l.Back?.Type is not null ? 255
                : wall && th.Style is not null && CardPaint.IsLight(th) ? Math.Max(alpha, 204) : alpha,
            Area = new RectangleF(r.X, r.Y, r.Width / scale, r.Height / scale + shift),
            _picture = pic?.Image, _g = g, _before = g.Transform, _state = g.Save(),
        };
        if (scale != 1 || shift != 0)
        {
            g.TranslateTransform(r.X, r.Y);
            g.ScaleTransform(scale, scale);
            g.TranslateTransform(-r.X, -r.Y - shift);
        }
        return Now = look;
    }

    public void Dispose() { Now = null; _g.Restore(_state); _before.Dispose(); }

    /// <summary>Zemin ve çerçeve büyütülmemiş ölçüyle çizilsin diye kartın dışındaki ölçeğe döner.</summary>
    public GraphicsState Outside(Graphics g) { var st = g.Save(); g.Transform = _before; return st; }

    /// <summary>İçerik alanındaki bir yeri kartın gerçek yerine çevirir (dokunma için).</summary>
    public RectangleF ToReal(RectangleF q) =>
        new(Real.X + (q.X - Real.X) * Scale, Real.Y + (q.Y - Real.Y - Shift) * Scale, q.Width * Scale, q.Height * Scale);

    public bool OwnBack => Look.Back?.Type is not null;

    /// <summary>Kartın kendi zeminini basar; yoksa verilen rengi.</summary>
    public void Paint(Graphics g, GraphicsPath path, Color color, int alpha)
    {
        alpha = Math.Clamp(alpha, 0, 255);
        var b = Look.Back;
        switch (b?.Type)
        {
            case "gradient":
                var (from, to) = Ends(Real, b.Angle ?? 135);
                using (var lg = new LinearGradientBrush(from, to, Color.FromArgb(alpha, b.First), Color.FromArgb(alpha, b.Second)) { WrapMode = WrapMode.TileFlipXY })
                    g.FillPath(lg, path);
                return;
            case "image" when _picture is not null:
                using (var at = new ImageAttributes())
                {
                    at.SetColorMatrix(new ColorMatrix { Matrix33 = alpha / 255f });
                    at.SetWrapMode(WrapMode.TileFlipXY);
                    lock (_picture)
                    {
                        using var tb = new TextureBrush(_picture, new RectangleF(0, 0, _picture.Width, _picture.Height), at);
                        tb.TranslateTransform(Real.X, Real.Y);
                        tb.ScaleTransform(Real.Width / _picture.Width, Real.Height / _picture.Height);
                        g.FillPath(tb, path);
                    }
                }
                return;
            case "image": color = Ui.ParseColor(Theme.Tile) ?? color; break;
            case "solid": color = b.First; break;
        }
        using var sb = new SolidBrush(Color.FromArgb(alpha, color));
        g.FillPath(sb, path);
    }

    static (PointF, PointF) Ends(RectangleF r, int angle)
    {
        var a = angle * Math.PI / 180;
        float x = (float)Math.Sin(a), y = -(float)Math.Cos(a);
        var half = (Math.Abs(x) * r.Width + Math.Abs(y) * r.Height) / 2;
        float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
        return (new PointF(cx - x * half, cy - y * half), new PointF(cx + x * half, cy + y * half));
    }

    /// <summary>Yazı tipini kartın kalınlık ayarına göre verir.</summary>
    public static Font Font(string family, float size, FontStyle style, GraphicsUnit unit)
    {
        switch (Now?.Look.Text?.Weight)
        {
            case "bold": return new Font("Segoe UI", size, FontStyle.Bold, unit);
            case "thin": return new Font(style.HasFlag(FontStyle.Bold) || family == "Segoe UI Semibold" ? "Segoe UI" : "Segoe UI Light", size, FontStyle.Regular, unit);
            default: return new Font(family, size, style, unit);
        }
    }

    public static Font Font(string family, float size, GraphicsUnit unit) => Font(family, size, FontStyle.Regular, unit);
}
