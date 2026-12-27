using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;
using MyDeck.Server.Core;

namespace MyDeck.Server.Editor;

// Kart zeminini ve çerçevesini seçilen stile göre çizer.
// Tabletteki karşılığı CardPainter.kt; biri değişirse öbürü de değişmeli.
static class CardPaint
{
    static bool _wall;
    static Bitmap? _frost;
    static SizeF _view;
    static readonly ConditionalWeakTable<Image, Bitmap> Blurred = new();

    public static bool Styled(Theme th) => CardLook.Now is not null || th.Style is not null || th.Line > 1;

    public static float Lum(Color c) => (0.299f * c.R + 0.587f * c.G + 0.114f * c.B) / 255f;

    public static bool IsLight(Theme th) => Lum(Ui.ParseColor(th.Tile) ?? Deck.Card) > 0.55f;

    static Color Shine(Theme th) => IsLight(th) ? Color.White : Ui.ParseColor(th.Text) ?? Deck.Ink;

    // Sayfa çizilmeden önce çağrılır; kullanılacak saydamlığı döndürür.
    public static int Begin(Theme th, bool wall, Image? still, SizeF view, int alpha, bool frost)
    {
        _wall = wall; _view = view;
        _frost = frost && still is not null ? Blurred.GetValue(still, Blur) : null;
        return wall && th.Style is not null && IsLight(th) ? Math.Max(alpha, 204) : alpha;
    }

    public static void Fill(Graphics g, RectangleF r, Theme th, Color color, int alpha, bool own = false)
    {
        var look = CardLook.Now;
        if (look is null) { Fill(g, r, th, color, alpha, own, th.Radius, null); return; }
        var st = look.Outside(g);
        Fill(g, look.Real, th, color, alpha, own || look.Look.Back is not null, look.Radius, look);
        g.Restore(st);
    }

    static void Fill(Graphics g, RectangleF r, Theme th, Color color, int alpha, bool own, float radius, CardLook? look)
    {
        using var path = Rounded(r, radius);
        void Paint(Graphics g, GraphicsPath path, Color color, int alpha)
        {
            if (look is not null) look.Paint(g, path, color, alpha); else Solid(g, path, color, alpha);
        }
        var light = IsLight(th);
        switch (own && th.Style == "outline" ? null : th.Style)
        {
            case "outline":
                if (_wall) Paint(g, path, color, light ? 158 : 56);
                break;
            case "gloss":
                Paint(g, path, color, alpha);
                if (light)
                {
                    // Beyaz kartta beyaz parlama görünmez; onun yerine alt taraf hafifçe koyulaşır.
                    var sub = Ui.ParseColor(th.SubText) ?? Deck.Muted;
                    var y0 = r.Top + r.Height * 0.3f;
                    using var low = new LinearGradientBrush(new PointF(0, y0 - 1), new PointF(0, r.Bottom + 1), Color.FromArgb(0, sub), Color.FromArgb(61, sub));
                    var keep = g.Save();
                    g.SetClip(new RectangleF(r.Left, y0, r.Width, r.Bottom - y0), CombineMode.Intersect);
                    g.FillPath(low, path);
                    g.Restore(keep);
                    break;
                }
                var shine = Shine(th);
                var h = r.Height * 0.62f;
                using (var lg = new LinearGradientBrush(new PointF(0, r.Top - 1), new PointF(0, r.Top + h), Color.FromArgb(51, shine), Color.FromArgb(0, shine)))
                {
                    var st = g.Save();
                    g.SetClip(new RectangleF(r.Left, r.Top, r.Width, h - 1), CombineMode.Intersect);
                    g.FillPath(lg, path);
                    g.Restore(st);
                }
                break;
            case "shadow":
                Paint(g, path, light ? color : Ui.Mix(color, Color.White, 0.07f), alpha);
                break;
            case "frost":
                var tint = Ui.Mix(look?.OwnBack == true ? Ui.ParseColor(th.Tile) ?? color : color, Shine(th), 0.1f);
                if (_frost is null || look?.Look.Back?.Type is "gradient" or "image") { Paint(g, path, tint, alpha); break; }
                using (var tb = new TextureBrush(_frost, WrapMode.TileFlipXY))
                {
                    tb.ScaleTransform(_view.Width / _frost.Width, _view.Height / _frost.Height);
                    g.FillPath(tb, path);
                }
                Solid(g, path, Color.FromArgb(4, 5, 9), (int)(Math.Clamp(th.WallpaperDim, 0, 80) / 100f * 255));
                var a = alpha / 255f * 0.77f;
                Solid(g, path, tint, (int)((light ? Math.Max(0.76f, a) : a) * 255));
                break;
            default:
                Paint(g, path, color, alpha);
                break;
        }
    }

    // accent: kartın kendi rengi var. on: düğme şu an açık.
    public static void Border(Graphics g, RectangleF r, Theme th, Color color, bool accent, bool on, int alpha)
    {
        var look = CardLook.Now;
        if (look is null) { Border(g, r, th, color, accent, on, alpha, th.Radius); return; }
        var frame = look.Look.Frame;
        if (frame?.Line == 0) return;
        var st = look.Outside(g);
        if (frame?.Line is null && frame?.Color is null) Border(g, look.Real, th, color, accent, on, alpha, look.Radius);
        else
        {
            // Kullanıcının seçtiği renk ve kalınlık olduğu gibi çizilir, stil karışmaz
            var width = (float)(frame.Line ?? Math.Max(1, th.Line ?? (th.Style == "outline" ? 1.5 : 1)));
            if (th.Style == "gloss") Glint(g, look.Real, look.Radius, width);
            using var path = Rounded(RectangleF.Inflate(look.Real, -width / 2, -width / 2), Math.Max(0, look.Radius - width / 2));
            using var pen = new Pen(Ui.ParseColor(frame.Color) ?? color, width);
            g.DrawPath(pen, path);
        }
        g.Restore(st);
    }

    static void Border(Graphics g, RectangleF r, Theme th, Color color, bool accent, bool on, int alpha, float radius)
    {
        var line = (float)(th.Line ?? 1);
        var thick = line > 1.5f;
        var width = line;
        var a = alpha < 255 ? Math.Min(255, 90 + (int)(alpha * 0.6f)) : 255;
        switch (th.Style)
        {
            case "flat" or "shadow":
                if (!on && !thick) return;
                break;
            case "outline":
                width = line + 0.5f;
                if (!accent && !thick) color = Ui.Mix(color, Ui.ParseColor(th.SubText) ?? Deck.Muted, 0.45f);
                a = 255;
                break;
            case "gloss":
                if (!accent && !thick) color = Ui.Mix(color, Shine(th), 0.24f);
                break;
            case "frost":
                if (!accent && !thick) { color = Shine(th); a = 76; }
                break;
        }
        if (on || thick) a = 255;
        if (th.Style == "gloss") Glint(g, r, radius, width);
        using var path = Rounded(RectangleF.Inflate(r, -width / 2, -width / 2), Math.Max(0, radius - width / 2));
        using var pen = new Pen(Color.FromArgb(a, color), width);
        g.DrawPath(pen, path);
    }

    static void Glint(Graphics g, RectangleF r, float radius, float width)
    {
        var i = width + 0.5f;
        var h = Math.Min(r.Height * 0.3f, 22);
        using var inner = Rounded(RectangleF.Inflate(r, -i, -i), Math.Max(0, radius - i));
        using var lg = new LinearGradientBrush(new PointF(0, r.Top - 1), new PointF(0, r.Top + h), Color.FromArgb(66, Color.White), Color.FromArgb(0, Color.White));
        using var hp = new Pen(lg, 1);
        var st = g.Save();
        g.SetClip(new RectangleF(r.Left, r.Top, r.Width, h - 1), CombineMode.Intersect);
        g.DrawPath(hp, inner);
        g.Restore(st);
    }

    // Kartların altına gölge. Kartların içi kapalı tutulur ki saydam kart kararmasın.
    public static void Shadows(Graphics g, IEnumerable<(RectangleF Area, int Radius)> rects, Theme th)
    {
        const int Steps = 10;
        var list = rects.ToList();
        var each = (IsLight(th) ? 66 : 190) / (float)Steps;
        var st = g.Save();
        foreach (var (r, rad) in list)
            using (var p = Rounded(r, rad)) g.SetClip(p, CombineMode.Exclude);
        using var b = new SolidBrush(Color.FromArgb(Math.Max(1, (int)each), Color.Black));
        foreach (var (r, rad) in list)
            for (var i = 0; i < Steps; i++)
            {
                var grow = 10 - i * 2f;
                var s = RectangleF.Inflate(r, grow, grow);
                s.Offset(0, 4);
                using var p = Rounded(s, Math.Max(1, rad + grow));
                g.FillPath(b, p);
            }
        g.Restore(st);
    }

    static void Solid(Graphics g, GraphicsPath path, Color color, int alpha)
    {
        using var b = new SolidBrush(Color.FromArgb(Math.Clamp(alpha, 0, 255), color));
        g.FillPath(b, path);
    }

    static Bitmap Blur(Image src)
    {
        const int W = 160;
        var h = Math.Max(1, W * src.Height / src.Width);
        using var small = new Bitmap(W, h);
        using (var g = Graphics.FromImage(small))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(src, new Rectangle(0, 0, W, h));
        }
        var px = new Color[W * h];
        for (var y = 0; y < h; y++) for (var x = 0; x < W; x++) px[y * W + x] = small.GetPixel(x, y);
        for (var n = 0; n < 3; n++) { px = Box(px, W, h, 1, 0); px = Box(px, W, h, 0, 1); }
        var bmp = new Bitmap(W, h);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < W; x++)
            {
                var c = px[y * W + x];
                var l = Lum(c) * 255;
                int S(int v) => Math.Clamp((int)(l + (v - l) * 1.35f), 0, 255);
                bmp.SetPixel(x, y, Color.FromArgb(S(c.R), S(c.G), S(c.B)));
            }
        return bmp;
    }

    static Color[] Box(Color[] px, int w, int h, int dx, int dy)
    {
        var o = new Color[px.Length];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                int r = 0, g = 0, b = 0;
                for (var k = -3; k <= 3; k++)
                {
                    var c = px[Math.Clamp(y + dy * k, 0, h - 1) * w + Math.Clamp(x + dx * k, 0, w - 1)];
                    r += c.R; g += c.G; b += c.B;
                }
                o[y * w + x] = Color.FromArgb(r / 7, g / 7, b / 7);
            }
        return o;
    }

    static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0.5f) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
