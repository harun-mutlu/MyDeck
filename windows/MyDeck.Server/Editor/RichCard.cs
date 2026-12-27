using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;
using MyDeck.Server.Core;

namespace MyDeck.Server.Editor;

// Eklentilerin zengin kartları: özet, birkaç değer, halkalar, liste, geçmiş grafiği, resim, durum ışığı.
// Tabletteki karşılığı RichCard.kt; biri değişirse öbürü de değişmeli.
static class RichCard
{
    static readonly ConditionalWeakTable<byte[], Image> Pictures = new();

    /// <summary>Kartın çerçevesine vurulacak renk; olağan durumda yok.</summary>
    public static Color? Tint(PluginRich d, Theme th, Color? own) =>
        own ?? (d.Layout is "status" ? Worst(d.Items) : d.State) switch { "bad" => StateColor("bad", th), "warn" => StateColor("warn", th), _ => null };

    static string? Worst(IEnumerable<RichItem> items) =>
        items.Select(i => i.State ?? "wait").OrderBy(Rank).FirstOrDefault();

    static int Rank(string? s) => s switch { "bad" => 0, "warn" => 1, "good" => 3, _ => 2 };

    internal static Color StateColor(string state, Theme th)
    {
        var light = CardPaint.IsLight(th);
        return ColorTranslator.FromHtml(state switch
        {
            "good" => light ? "#2F7D4A" : "#4ADE80",
            "warn" => light ? "#9A6200" : "#FFC36B",
            "bad" => light ? "#C02A40" : "#FF5C74",
            _ => light ? "#7A6E60" : "#8A93A3",
        });
    }

    /// <summary>Eskimiş bilginin rengi: canlılığı gider, zemine biraz yaklaşır. Yeşil kalıp "her şey yolunda" sanılmasın.</summary>
    internal static Color Faded(Color c, Theme th)
    {
        var l = (int)(0.299f * c.R + 0.587f * c.G + 0.114f * c.B);
        return Ui.Mix(Ui.Mix(c, Color.FromArgb(l, l, l), 0.88f), Ui.ParseColor(th.Tile) ?? Deck.Card, 0.16f);
    }

    /// <summary>Bilgisi olmayan kartın içi: beklerken soluk kalıp, olmayınca sebebi.</summary>
    public static void DrawMood(Graphics g, PluginMood m, string title, RectangleF r, Theme th, RectangleF inner)
    {
        var st = g.Save();
        g.TranslateTransform(r.Left + 1, r.Top + 1);
        try { var p = new Painter(g, inner.Width - 2, inner.Height - 2, th, null, title); if (m.Kind == "wait") p.Waiting(m.Shape); else p.Failed(m); }
        finally { g.Restore(st); }
    }

    /// <summary>Düz sayı kartının sağ üstündeki yaş rozeti.</summary>
    public static float DrawAge(Graphics g, PluginMood m, RectangleF r, Theme th)
    {
        var st = g.Save();
        g.TranslateTransform(r.Left, r.Top);
        try { return new Painter(g, r.Width, r.Height, th, null, "").Age(m); }
        finally { g.Restore(st); }
    }

    /// <param name="inner">Düğmelerden kalan alan; düğme yoksa kartın tamamı.</param>
    public static void Draw(Graphics g, PluginRich d, string? view, string title, Color? own, RectangleF r, Theme th, RectangleF inner, RowTouch? rows, Color? tint, PluginMood? old = null)
    {
        var st = g.Save();
        g.TranslateTransform(r.Left + 1, r.Top + 1);
        try { new Painter(g, inner.Width - 2, inner.Height - 2, th, own, title, old) { fw = r.Width - 2, fh = r.Height - 2, rows = rows, at = r.Location + new SizeF(1, 1), tint = tint }.Draw(d, d.View(view)); }
        finally { g.Restore(st); }
    }

    sealed class Painter
    {
        readonly Graphics g;
        readonly float w, h, p;
        readonly Theme th;
        readonly Color ink, sub, soft, tile, acc;
        readonly bool light;
        readonly string title;
        // Doluysa bilgi eskimiştir: renkler solar, sağ üstte yaşı yazar
        readonly PluginMood? old;
        // Kartın tamamı; düğme varsa içerik bundan küçüktür
        public float fw { get; init; }
        public float fh { get; init; }
        public RowTouch? rows { get; init; }
        public PointF at { get; init; }
        public Color? tint { get; init; }

        public Painter(Graphics g, float w, float h, Theme th, Color? own, string title, PluginMood? old = null)
        {
            this.g = g; this.w = w; this.h = h; this.th = th; this.title = title; this.old = old;
            p = w < 200 ? 14 : 18;
            ink = Ui.ParseColor(th.Text) ?? Deck.Ink;
            sub = Ui.ParseColor(th.SubText) ?? Deck.Muted;
            // Duvar kâğıdının üstünde okunsun diye küçük yazılar temanın soluk renginden biraz daha açık
            soft = Ui.Mix(sub, ink, 0.4f);
            tile = Ui.ParseColor(th.Tile) ?? Deck.Card;
            acc = own ?? Ui.ParseColor(th.Accent) ?? Deck.Accent;
            light = CardPaint.IsLight(th);
            if (old is not null) (ink, sub, soft, acc) = (Faded(ink, th), Faded(sub, th), Faded(soft, th), Faded(acc, th));
        }

        Color StateColor(string state, Theme th) => old is null ? RichCard.StateColor(state, th) : Faded(RichCard.StateColor(state, th), th);

        public void Draw(PluginRich d, string view)
        {
            if (view is not ("cover" or "whole" or "graph" or "summary") && d.Items.Count == 0) { Nothing(d); return; }
            if (rows is not null) { if (view == "list") TouchList(d.Items); else TouchStatus(d.Items); return; }
            switch (view)
            {
                case "summary": Summary(d); break;
                case "values": Values(d.Items); break;
                case "rings": Rings(d.Items); break;
                case "list": ListRows(d.Items); break;
                case "graph": Graph(d); break;
                case "cover" or "whole": Picture(d, view == "whole"); break;
                case "status": Status(d.Items); break;
            }
        }

        // ---- yazı ----

        static (string Family, FontStyle Style) Face(int weight) => weight switch
        {
            700 => ("Segoe UI", FontStyle.Bold),
            600 => ("Segoe UI Semibold", FontStyle.Regular),
            _ => ("Segoe UI", FontStyle.Regular),
        };

        static Font MakeFont(float size, int weight) { var (f, s) = Face(weight); return CardLook.Font(f, size, s, GraphicsUnit.Pixel); }

        float Wide(string s, float size, int weight = 400)
        {
            using var font = MakeFont(size, weight);
            return Wide(s, font);
        }

        float Wide(string s, Font font) => g.MeasureString(s, font, PointF.Empty, Format).Width;

        static readonly StringFormat Format = new(StringFormat.GenericTypographic) { FormatFlags = StringFormat.GenericTypographic.FormatFlags | StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap };

        /// <summary>Yazıyı taban çizgisine koyar, sığmıyorsa kısaltır; kapladığı eni döndürür.</summary>
        float Put(string s, float x, float y, float size, Color color, int weight = 400, StringAlignment align = StringAlignment.Near, float max = -1)
        {
            using var font = MakeFont(size, weight);
            if (max < 0) max = w;
            if (Wide(s, font) > max)
            {
                while (s.Length > 1 && Wide(s + "…", font) > max) s = s[..^1].TrimEnd();
                s += "…";
            }
            var e = Wide(s, font);
            var left = align switch { StringAlignment.Center => x - e / 2, StringAlignment.Far => x - e, _ => x };
            var ascent = size * font.FontFamily.GetCellAscent(font.Style) / font.FontFamily.GetEmHeight(font.Style);
            using var b = new SolidBrush(color);
            g.DrawString(s, font, b, left, y - ascent, Format);
            return e;
        }

        float Fit(string s, float size, int weight, float max, float min = 12)
        {
            while (size > min && Wide(s, size, weight) > max) size *= 0.94f;
            return Math.Max(size, min);
        }

        // ---- parçalar ----

        Color? Of(string? state) => state is null or "good" or "wait" ? null : StateColor(state, th);
        Color Bright(Color c) => light ? c : Ui.Mix(c, Color.White, 0.35f);
        static Color A(Color c, float a) => Color.FromArgb((int)(Math.Clamp(a, 0, 1) * 255), c);

        void Pill(float x, float y, float W, float H, float r, Color c)
        {
            using var path = Round(x, y, W, H, r);
            using var b = new SolidBrush(c);
            g.FillPath(b, path);
        }

        static GraphicsPath Round(float x, float y, float W, float H, float r)
        {
            var path = new GraphicsPath();
            var d = Math.Min(r * 2, Math.Min(W, H));
            if (d <= 0.5f) { path.AddRectangle(new RectangleF(x, y, W, H)); return path; }
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + W - d, y, d, d, 270, 90);
            path.AddArc(x + W - d, y + H - d, d, d, 0, 90);
            path.AddArc(x, y + H - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        void Dot(float x, float y, float r, Color c) { using var b = new SolidBrush(c); g.FillEllipse(b, x - r, y - r, 2 * r, 2 * r); }

        // Renk tek başına kalmasın diye büyük ışıkların içinde işareti de var
        void Light(float x, float y, float r, string? state)
        {
            var c = StateColor(state ?? "wait", th);
            Dot(x, y, r * 1.5f, A(c, 0.18f));
            Dot(x, y, r, c);
            if (r < 6) return;
            using var pen = new Pen(light ? Color.White : Color.FromArgb(10, 11, 14), Math.Max(1.6f, r * 0.2f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            var q = r * 0.42f;
            switch (state)
            {
                case "good":
                    g.DrawLines(pen, new[] { new PointF(x - q, y + q * 0.1f), new PointF(x - q * 0.25f, y + q * 0.8f), new PointF(x + q * 1.05f, y - q * 0.7f) });
                    break;
                case "bad":
                    g.DrawLine(pen, x - q * 0.8f, y - q * 0.8f, x + q * 0.8f, y + q * 0.8f);
                    g.DrawLine(pen, x + q * 0.8f, y - q * 0.8f, x - q * 0.8f, y + q * 0.8f);
                    break;
                case "warn":
                    g.DrawLine(pen, x, y - q * 1.1f, x, y + q * 0.25f);
                    Dot(x, y + q * 1.1f, pen.Width / 2, pen.Color);
                    break;
                default:
                    g.DrawLine(pen, x - q * 0.8f, y, x + q * 0.8f, y);
                    break;
            }
        }

        void Bar(float x, float y, float W, double part, Color c)
        {
            Pill(x, y, W, 5, 2.5f, A(sub, 0.22f));
            if (part > 0) Pill(x, y, Math.Max(5, W * (float)part), 5, 2.5f, c);
        }

        float Badge(string s, float right, float y, Color c, float max)
        {
            var e = Math.Min(max, Wide(s, 12, 600) + 16);
            Pill(right - e, y - 10, e, 20, 10, A(Ui.Mix(tile, c, light ? 0.14f : 0.3f), 0.94f));
            Put(s, right - e / 2, y + 4.3f, 12, Bright(c), 600, StringAlignment.Center, e - 12);
            return e;
        }

        void Ring(float x, float y, float D, RichItem v)
        {
            var l = Math.Max(4, D * 0.095f);
            var box = new RectangleF(x - D / 2 + l / 2, y - D / 2 + l / 2, D - l, D - l);
            using (var back = new Pen(A(sub, 0.22f), l)) g.DrawEllipse(back, box);
            if (v.Percent > 0)
                using (var pen = new Pen(Of(v.State) ?? acc, l) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawArc(pen, box, -90, 360 * (float)v.Percent.Value);
            var s = v.Text;
            var z = Fit(s, D * 0.29f, 600, D - l * 3);
            Put(s, x, y + z * 0.35f, z, ink, 600, StringAlignment.Center, D - l * 2);
        }

        void Header(string? light = null, string right = "", Color? rightColor = null)
        {
            if (old is not null) { (light, right, rightColor) = (null, "", null); }
            else if (CardLook.Now?.NoTitle == true) return;
            var x = p;
            if (light is not null) { Light(p + 5, p + 6, 5, light); x += 18; }
            var e = old is not null ? Age(old) + 8 : right.Length > 0 ? Put(right, w - p, p + 10, 12, rightColor ?? soft, 600, StringAlignment.Far, (w - 2 * p) * 0.5f) + 10 : 0;
            Put(title.ToUpper(L.Culture), x, p + 10, 11, soft, 700, max: w - p - x - e);
        }

        /// <summary>"3 dk önce" rozeti; kapladığı eni döndürür.</summary>
        public float Age(PluginMood m)
        {
            var warn = RichCard.StateColor("warn", th);
            var s = w < 230 ? m.AgeShort : m.Age;
            var e = Wide(s, 12, 600) + 34;
            float x = w - p - e, y = p + 5;
            Pill(x, y - 10, e, 20, 10, A(Ui.Mix(tile, warn, light ? 0.14f : 0.28f), 0.96f));
            var c = Bright(warn);
            Clock(x + 14, y, 5.2f, c);
            Put(s, x + 25, y + 4.3f, 12, c, 600);
            return e;
        }

        void Clock(float x, float y, float r, Color c)
        {
            using var pen = new Pen(c, 1.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawEllipse(pen, x - r, y - r, 2 * r, 2 * r);
            g.DrawLines(pen, new[] { new PointF(x, y - r * 0.55f), new PointF(x, y + 0.3f), new PointF(x + r * 0.5f, y + r * 0.35f) });
        }

        // ---- bilgi yokken ----

        // Gelecek bilginin biçiminde soluk kalıp. Bilerek hareketsiz: eski tabletleri boşuna yormasın.
        public void Waiting(string? shape)
        {
            Header(right: w >= 230 ? T("Waiting for information") : "");
            float ust = p + 26, H = h - ust - p, W = w - 2 * p;
            Color a = A(soft, 0.36f), b = A(soft, 0.22f);
            void Lines(int n, bool bars, bool lights)
            {
                for (var i = 0; i < n; i++)
                {
                    float y = ust + H / n * (i + 0.5f), x = p;
                    if (lights) { Dot(p + 10, y, 9, a); x += 32; }
                    Pill(x, y - 5, (w - p - x) * (i % 4) switch { 0 => 0.42f, 1 => 0.56f, 2 => 0.36f, _ => 0.5f }, 10, 5, a);
                    if (w >= 230) Pill(w - p - W * 0.14f, y - 5, W * 0.14f, 10, 5, b);
                    if (bars) Pill(p, y + 11, W, 4, 2, b);
                }
            }
            switch (shape)
            {
                case "graph":
                    Pill(p, ust, W * 0.3f, Math.Min(26, H * 0.3f), 8, a);
                    using (var pen = new Pen(a, 2) { DashPattern = new[] { 3f, 3.5f } }) g.DrawLine(pen, p, h - p - H * 0.2f, w - p, h - p - H * 0.2f);
                    break;
                case "image":
                    var s = Math.Min(H * 0.7f, 52);
                    float cx = w / 2, cy = ust + H / 2, e = s * 0.6f;
                    using (var pen = new Pen(a, 2.4f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        using var frame = Round(cx - e, cy - s / 2, 2 * e, s, 6);
                        g.DrawPath(pen, frame);
                        g.DrawLines(pen, new[] { new PointF(cx - e * 0.7f, cy + s * 0.28f), new PointF(cx - e * 0.2f, cy - s * 0.08f), new PointF(cx + e * 0.15f, cy + s * 0.16f), new PointF(cx + e * 0.4f, cy), new PointF(cx + e * 0.7f, cy + s * 0.28f) });
                    }
                    Dot(cx + e * 0.45f, cy - s * 0.22f, s * 0.07f, a);
                    break;
                case "summary" when w >= 230 && h >= 200:
                    var D = Math.Min(74, Math.Min(W / 3 - 14, H * 0.5f));
                    for (var i = 0; i < 3; i++)
                    {
                        var x = p + W / 3 * (i + 0.5f);
                        using (var pen = new Pen(a, 7)) g.DrawEllipse(pen, x - D / 2 + 4, ust + 4, D - 8, D - 8);
                        Pill(x - 20, ust + D + 10, 40, 8, 4, b);
                    }
                    if (H - D > 60) { Pill(p, ust + D + 38, W * 0.6f, 9, 4.5f, a); Pill(p, ust + D + 56, W * 0.4f, 9, 4.5f, b); }
                    break;
                case "summary" or "values" or "list" or "status":
                    Lines(Math.Clamp((int)(H / (shape == "values" ? 28 : 24)), 1, shape == "summary" ? 3 : 4), shape == "values" && H >= 110, shape == "status");
                    break;
                default:
                    var t = Math.Clamp(H * 0.32f, 10, 34);
                    Pill(p, ust + H / 2 - t, W * 0.46f, t, Math.Min(8, t / 2), a);
                    Pill(p, ust + H / 2 + 10, W * 0.66f, 8, 4, b);
                    break;
            }
        }

        // Ne olduğu ve ne yapılacağı. Renk tek başına kalmaz: simgesi ve yazısı da var.
        public void Failed(PluginMood m)
        {
            Header();
            var tone = RichCard.StateColor(m.Tone, th);
            void Sign(float x, float y, float r)
            {
                Dot(x, y, r, A(Ui.Mix(tile, tone, light ? 0.14f : 0.26f), 0.95f));
                var el = g.Transform.Elements;
                var k = MathF.Sqrt(el[0] * el[0] + el[1] * el[1]);
                if (IconRenderer.Render("glyph:" + m.Icon, Math.Max(8, (int)Math.Round(r * k)), Ui.Hex(Bright(tone))) is not { } png) return;
                using var img = Image.FromStream(new MemoryStream(png));
                g.DrawImage(img, x - r / 2, y - r / 2, r, r);
            }
            float ust = p + 14, H = h - ust - p;
            if (w >= 230 && h < 200)
            {
                float r = Math.Min(26, H * 0.36f), x = p + 2 * r + 14, room = w - p - x, z = Wide(m.Title, 17, 600) > room ? 15 : 17;
                var hint = m.HintShort is { } brief && Wide(m.Hint, 12.5f) > room ? brief : m.Hint;
                var lines = Split(m.Title, z, room);
                // Çok alçak kartta ipucu sığmaz, sebep kalır
                var both = lines.Count * z * 1.25f + 18 <= H + 14;
                var y = ust + H / 2 + 4;
                var top = y - (lines.Count * z * 1.25f + (both ? 18 : 0)) / 2 + z * 0.85f;
                Sign(p + r, y, r);
                for (var i = 0; i < lines.Count; i++) Put(lines[i], x, top + i * z * 1.25f, z, ink, 600, max: room);
                if (both) Put(hint, x, top + (lines.Count - 1) * z * 1.25f + 20, 12.5f, soft, max: room);
                return;
            }
            {
                bool narrow = w < 230, low = h < 200;
                float z = narrow ? 14 : 19, room = w - 2 * p;
                // Yüksek kartta yer var, uzun sebep yarım kalmasın
                var lines = Split(m.Title, z, room, most: low ? 2 : 4);
                var under = low ? new() : Split(m.Hint, 13, room, 400);
                float r = low ? Math.Clamp((H - lines.Count * z * 1.25f - 10) / 2, 9, 17) : narrow ? 26 : 34;
                float gap = low ? 6 : 14, T = 2 * r + gap + lines.Count * z * 1.25f + (low ? 0 : under.Count * 17 + 4);
                var y0 = ust + Math.Max(low ? 4 : 6, (H - T) / 2 + 4);
                Sign(w / 2, y0 + r, r);
                var y1 = y0 + 2 * r + gap + z * 0.9f;
                for (var i = 0; i < lines.Count; i++) Put(lines[i], w / 2, y1 + i * z * 1.25f, z, ink, 600, StringAlignment.Center, room);
                for (var i = 0; i < under.Count; i++) Put(under[i], w / 2, y1 + (lines.Count - 1) * z * 1.25f + 22 + i * 17, 13, soft, align: StringAlignment.Center, max: room);
            }
        }

        /// <summary>Yazıyı satırlara böler; sığmayanı son satırda kısalır.</summary>
        List<string> Split(string s, float size, float room, int weight = 600, int most = 2)
        {
            var words = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var n = 1;
            while (n < words.Length && Wide(string.Join(' ', words[..(n + 1)]), size, weight) <= room) n++;
            var lines = new List<string> { string.Join(' ', words.Take(n)) };
            if (n < words.Length) lines.AddRange(most == 2 ? new() { string.Join(' ', words[n..]) } : Split(string.Join(' ', words[n..]), size, room, weight, most - 1));
            return lines;
        }

        static string More(int all, int shown) => all > shown ? $"+{all - shown}" : "";

        void Rows(IReadOnlyList<RichItem> v, float x, float y, float W, float H, float cap = 48)
        {
            var n = Math.Min(v.Count, Math.Max(1, (int)(H / 22)));
            var s = Math.Min(cap, H / n);
            var bar = s >= 32;
            var z = Math.Min(17, Math.Max(13, s * (bar ? 0.38f : 0.58f)));
            for (var i = 0; i < n; i++)
            {
                var o = bar && v[i].Percent is not null;
                var yy = y + s * i + (o ? s * 0.42f : s / 2) + z * 0.36f;
                var e = Put(v[i].Text, x + W, yy, Fit(v[i].Text, z, 600, W * 0.62f), Of(v[i].State) ?? ink, 600, StringAlignment.Far, W * 0.62f);
                Put(v[i].Name, x, yy, Math.Max(12, z * 0.82f), soft, max: W - e - 8);
                if (o) Bar(x, yy + 7, W, v[i].Percent!.Value, Of(v[i].State) ?? acc);
            }
        }

        void Line(float x, float y, float W, float H, PluginRich d, Color c, bool peak)
        {
            var v = d.Points ?? Array.Empty<double?>();
            peak = d.Peak ?? peak;
            if (d.GraphStyle == "bars") { Bars(x, y, W, H, v, d.Mean, c, peak); return; }
            var bad = StateColor("bad", th);
            var known = v.Where(a => a is not null).Select(a => a!.Value).ToList();
            float top = peak ? 17 : 5, all = W - 9;
            // Tek nokta varken sağda, "şimdi"nin yerinde durur
            float step = all / Math.Max(1, v.Count - 1), left = v.Count == 1 ? x + all : x;
            float X(double i) => left + (float)i * step;
            var clip = g.Save();
            using (var round = Round(-1, -1, fw + 2, fh + 2, th.Radius)) g.SetClip(round, CombineMode.Intersect);
            for (var i = 0; i < v.Count; i++)
                if (v[i] is null) { using var b = new SolidBrush(A(bad, 0.24f)); g.FillRectangle(b, X(i - 0.5), y + top, step + 0.5f, H - top); }
            if (known.Count == 0) { g.Restore(clip); return; }
            double min = known.Min(), max = known.Max(), low = min >= 0 ? min * 0.7 : min - (max - min) * 0.1, range = max - low > 0 ? max - low : 1;
            float Y(double a) => y + H - 6 - (float)((a - low) / range) * (H - 6 - top);
            var part = new List<PointF>();
            void Flush()
            {
                if (part.Count > 1)
                {
                    if (d.GraphStyle is null) using (var under = new GraphicsPath())
                    {
                        under.AddLines(part.ToArray());
                        under.AddLine(part[^1], new PointF(part[^1].X, y + H));
                        under.AddLine(new PointF(part[^1].X, y + H), new PointF(part[0].X, y + H));
                        under.CloseFigure();
                        using var b = new LinearGradientBrush(new PointF(0, y - 1), new PointF(0, y + H + 1), A(c, 0.38f), A(c, 0.02f));
                        g.FillPath(b, under);
                    }
                    using var pen = new Pen(c, 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                    g.DrawLines(pen, part.ToArray());
                }
                else if (part.Count == 1) Dot(part[0].X, part[0].Y, 1.6f, c);
                part.Clear();
            }
            for (var i = 0; i < v.Count; i++) if (v[i] is { } a) part.Add(new PointF(X(i), Y(a))); else Flush();
            Flush();
            if (d.Mean is { } mean) MeanLine(x, Y(mean), W);
            if (v[^1] is { } last) { Dot(X(v.Count - 1), Y(last), 7, A(c, 0.28f)); Dot(X(v.Count - 1), Y(last), 3.6f, c); }
            g.Restore(clip);
            if (!peak || known.Count < 3) return;
            var at = 0; while (v[at] != max) at++;
            var s = PluginRich.Format(max);
            var half = Wide(s, 12, 600) / 2 + 3;
            Put(s, Math.Min(x + W - half, Math.Max(x + half, X(at))), Y(max) - 6, 12, soft, 600, StringAlignment.Center);
        }

        void MeanLine(float x, float y, float W)
        {
            using var pen = new Pen(A(ink, 0.55f), 1.2f) { DashPattern = new[] { 4f, 4f } };
            g.DrawLine(pen, x + 4, y, x + W - 4, y);
        }

        // Çubuklar dar karta sığmazsa komşu okumalar birleşir; birleşenlerin en yükseği kalır
        void Bars(float x, float y, float W, float H, IReadOnlyList<double?> v, double? mean, Color c, bool peak)
        {
            var known = v.Where(a => a is not null).Select(a => a!.Value).ToList();
            if (known.Count == 0) return;
            float top = peak ? 19 : 5, all = W - 10;
            var each = Math.Max(1, (int)Math.Ceiling(v.Count / Math.Max(1, Math.Floor(all / 7))));
            var bars = new List<double?>();
            for (var end = v.Count; end > 0; end -= each) bars.Insert(0, v.Skip(Math.Max(0, end - each)).Take(end - Math.Max(0, end - each)).Max());
            bars[^1] = v[^1];
            double max = known.Max(), min = known.Min(), low = min >= 0 ? 0 : min - (max - min) * 0.1, range = max - low > 0 ? max - low : 1;
            float Tall(double a) => Math.Max(3, (float)((a - low) / range) * (H - top - 3));
            // Az okuma varken çubuklar sağda, "şimdi"nin yerinde toplanır
            var b = Math.Min(all / bars.Count, 16);
            float X(int i) => x + 5 + all - (bars.Count - i) * b;
            var clip = g.Save();
            using (var round = Round(-1, -1, fw + 2, fh + 2, th.Radius)) g.SetClip(round, CombineMode.Intersect);
            for (var i = 0; i < bars.Count; i++)
                if (bars[i] is { } a) Pill(X(i), y + H - Tall(a), b - 2, Tall(a) + 4, 2, A(c, i == bars.Count - 1 ? 1 : 0.62f));
                else { using var gone = new SolidBrush(A(StateColor("bad", th), 0.24f)); g.FillRectangle(gone, X(i), y + top, b - 2, H - top); }
            if (mean is { } m) MeanLine(x, y + H - Tall(m), W);
            g.Restore(clip);
            if (!peak || known.Count < 3 || bars.IndexOf(max) is not (>= 0 and var at)) return;
            var s = PluginRich.Format(max);
            var half = Wide(s, 12, 600) / 2 + 3;
            Put(s, Math.Min(x + W - half, Math.Max(x + half, X(at) + b / 2)), y + H - Tall(max) - 4, 12, soft, 600, StringAlignment.Center);
        }

        void Nothing(PluginRich d)
        {
            Header();
            var r = Math.Min(16, h * 0.12f);
            Light(w / 2, h / 2 - 2, r, "good");
            Put(d.Empty ?? T("Nothing here"), w / 2, h / 2 + r * 1.5f + 20, 13.5f, soft, align: StringAlignment.Center, max: w - 2 * p);
        }

        // ---- düzenler ----

        // Durum, en önemli değerler ve gidiş tek kartta. Kart küçülünce önce grafik ve ayrıntılar gider.
        void Summary(PluginRich d)
        {
            var rings = d.Items.Where(v => v.Percent is not null).ToList();
            var texts = d.Items.Where(v => v.Percent is null).ToList();
            var ust = p + 24;
            Header(d.State ?? "good", w >= 230 ? d.Status ?? "" : "", Of(d.State) is { } sc ? Bright(sc) : null);
            var line = d.Points is { Count: > 1 };
            var number = d.Points?.LastOrDefault(v => v is not null) is { } n0 ? $"{PluginRich.Format(n0)} {d.Unit}".Trim() : "—";
            void Caption(float x, float y, float W)
            {
                var e = Put(number, x + W, y, 13, ink, 600, StringAlignment.Far, W * 0.6f);
                Put(d.NumberName ?? "", x, y, 12.5f, soft, max: W - e - 8);
            }
            if (w < 230)
            {
                var tall = line && h >= 200;
                var rows = tall || rings.Count == 0 ? rings.Concat(texts).ToList() : rings;
                if (rows.Count > 0) Rows(rows, p, ust, w - 2 * p, h - ust - p + 6 - (tall ? 74 : 0), 46);
                if (tall) { Caption(p, h - 62, w - 2 * p); Line(1, h - 54, w - 2, 54, d, acc, false); }
                return;
            }
            bool wide = w >= 430, low = h < 200, graph = line && (wide || !low), side = wide && (low ? graph : texts.Count > 0 && rings.Count > 0);
            var W0 = side ? (w - 2 * p) * 0.56f : w - 2 * p;
            void Texts(float x, float y, float W, float H, int cols)
            {
                var lines = Math.Max(1, (int)(H / 40));
                var m = Math.Min(texts.Count, cols * lines);
                if (m == 0) return;
                var used = (m + cols - 1) / cols;
                for (var i = 0; i < m; i++)
                {
                    float X = x + W / cols * (i % cols), q = y + i / cols * Math.Min(52, H / used) + 17;
                    var s = texts[i].Text;
                    Put(s, X, q, Fit(s, 17, 600, W / cols - 10, 13), Of(texts[i].State) ?? ink, 600, max: W / cols - 8);
                    Put(texts[i].Name, X, q + 16, 12, soft, max: W / cols - 8);
                }
            }
            var D = -26f;
            if (rings.Count > 0)
            {
                var room = low ? h - ust - p - 13 : wide ? Math.Min(104, h * 0.32f) : Math.Min(74, h * 0.27f);
                var n = Math.Min(rings.Count, Math.Max(1, (int)(W0 / 74)));
                var step = W0 / n;
                D = Math.Min(room, Math.Min(step - 14, 120));
                for (var i = 0; i < n; i++)
                {
                    var x = p + step * (i + 0.5f);
                    Ring(x, ust + D / 2, D, rings[i]);
                    Put(rings[i].Name, x, ust + D + 16, 12.5f, soft, align: StringAlignment.Center, max: step - 6);
                }
            }
            else if (low) Texts(p, ust, W0, h - ust - p + 6, Math.Max(1, (int)(W0 / 92)));
            if (low)
            {
                if (!graph) return;
                float x = p + W0 + 16, b = w - x;
                Caption(x, ust + 8, b - p);
                Line(x, ust + 16, b - 1, h - ust - 17, d, acc, false);
                return;
            }
            if (side) Texts(p + W0 + 20, ust + 4, w - 2 * p - W0 - 20, D + 18, 2);
            var y0 = ust + D + 30;
            if (!side && texts.Count > 0)
            {
                Texts(p, y0, w - 2 * p, graph ? 40 : h - y0 - p, Math.Min(texts.Count, Math.Max(1, (int)((w - 2 * p) / 92))));
                y0 += 48;
            }
            if (graph && h - y0 > 44) { Caption(p, y0 + 14, w - 2 * p); Line(1, y0 + 20, w - 2, h - y0 - 21, d, acc, false); }
        }

        void Values(IReadOnlyList<RichItem> v)
        {
            float ust = p + 22, H = h - ust - p + 6;
            (int Cols, float W, float S, float Z)? best = null;
            for (var s = 1; s <= Math.Min(6, v.Count); s++)
            {
                float W = (w - 2 * p + 14) / s, S = H / ((v.Count + s - 1) / s);
                if (W < 84 || S < 56) continue;
                var zz = Math.Min(S * 0.4f, Math.Min(W * 0.26f, 40));
                if (best is null || zz > best.Value.Z * 1.03f) best = (s, W, S, zz);
            }
            if (best is null || w < 230)
            {
                var n = Math.Min(v.Count, Math.Max(1, (int)(H / 22)));
                if (w >= 310 && v.Count > n)
                {
                    var a = (Math.Min(v.Count, n * 2) + 1) / 2;
                    var W = (w - 2 * p - 24) / 2;
                    Header(right: More(v.Count, 2 * n));
                    Rows(v.Take(a).ToList(), p, ust, W, H);
                    Rows(v.Skip(a).Take(a).ToList(), p + W + 24, ust, W, H);
                }
                else { Header(right: More(v.Count, n)); Rows(v, p, ust, w - 2 * p, H); }
                return;
            }
            Header();
            var en = best.Value;
            var z = v.Min(i => Fit(i.Text, en.Z, 600, en.W - 16, 15));
            var block = z * 0.75f + 29;
            for (var i = 0; i < v.Count; i++)
            {
                float x = p + en.W * (i % en.Cols), y = ust + en.S * (i / en.Cols) + (en.S - block) / 2 + z * 0.75f;
                Put(v[i].Text, x, y, z, Of(v[i].State) ?? ink, 600, max: en.W - 14);
                Put(v[i].Name, x, y + 17, 12.5f, soft, max: en.W - 14);
                if (v[i].Percent is { } o) Bar(x, y + 24, en.W - 14, o, Of(v[i].State) ?? acc);
            }
        }

        // Yalnız oranı olan değerler halka olur; halka sığmazsa çubuklu görünüme düşer
        void Rings(IReadOnlyList<RichItem> all)
        {
            var v = all.Where(i => i.Percent is not null).ToList();
            float ust = p + 22, H = h - ust - p + 8;
            (int Cols, int Lines, float D)? best = null;
            for (var s = 1; s <= v.Count; s++)
            {
                var r = (v.Count + s - 1) / s;
                var D = Math.Min((w - 2 * p) / s - 12, Math.Min(H / r - 22, 130));
                if (D >= 46 && (best is null || D > best.Value.D)) best = (s, r, D);
            }
            if (best is not { } en) { Values(all); return; }
            Header();
            float W = (w - 2 * p) / en.Cols, S = H / en.Lines;
            for (var i = 0; i < v.Count; i++)
            {
                var line = i / en.Cols;
                var here = line == en.Lines - 1 ? v.Count - line * en.Cols : en.Cols;
                float x = p + W * (i % en.Cols + 0.5f) + (en.Cols - here) * W / 2, y = ust + S * line + (S - en.D - 18) / 2 + en.D / 2;
                Ring(x, y, en.D, v[i]);
                Put(v[i].Name, x, y + en.D / 2 + 15, 12.5f, soft, align: StringAlignment.Center, max: W - 4);
            }
        }

        void ListRows(IReadOnlyList<RichItem> v)
        {
            float ust = p + 22, H = h - ust - p + 8;
            var two = w < 230 && H >= 170 && v.Any(i => i.Text.Length > 0);
            var n = Math.Min(v.Count, Math.Max(1, (int)(H / (two ? 44 : 24) + 0.02f)));
            var s = Math.Min(two ? 56 : 50, H / n);
            var z = Math.Min(17, Math.Max(13, s * (two ? 0.31f : 0.42f)));
            var marks = v.Any(i => Of(i.State) is not null);
            Header(right: v.Count > n ? More(v.Count, n) : v.Count.ToString());
            for (var i = 0; i < n; i++)
            {
                var y = ust + s * i + s / 2;
                var c = Of(v[i].State);
                if (i > 0 && s >= 30) { using var b = new SolidBrush(A(sub, 0.2f)); g.FillRectangle(b, p, ust + s * i, w - 2 * p, 1); }
                var x = p;
                if (marks) { if (c is { } mark) Pill(p, y - s * 0.27f, 3, s * 0.54f, 1.5f, mark); x += 12; }
                var t = v[i].Text;
                if (two)
                {
                    Put(v[i].Name, x, t.Length > 0 ? y - 1 : y + z * 0.36f, z, ink, 600, max: w - p - x);
                    if (t.Length > 0) Put(t, x, y + 15, 12.5f, c is { } cc ? Bright(cc) : soft, max: w - p - x);
                    continue;
                }
                var e = t.Length == 0 || w < 230 ? 0 : (c is { } pc ? Badge(t, w - p, y, pc, w * 0.4f) : Put(t, w - p - 8, y + 4.4f, 12.5f, soft, align: StringAlignment.Far, max: w * 0.4f) + 8) + 10;
                Put(v[i].Name, x, y + z * 0.36f, z, ink, c is null ? 400 : 600, max: w - p - x - e);
            }
        }

        void Graph(PluginRich d)
        {
            var v = d.Points ?? Array.Empty<double?>();
            var known = v.Where(a => a is not null).Select(a => a!.Value).ToList();
            var c = Of(d.State) ?? acc;
            var wide = w >= 230;
            Header(right: wide ? d.Span ?? "" : "");
            var now = known.Count > 0 ? PluginRich.Format(known[^1]) : "—";
            var gone = v.Count > 0 && v[^1] is null;
            var z = Fit($"{now} {d.Unit}", Math.Min(h * 0.22f, wide ? 52 : 32), 600, wide ? w * 0.5f : w - 2 * p, 18);
            var y = p + 22 + z * 0.78f;
            var e = Put(now, p, y, z, gone ? soft : ink, 600, max: w - 2 * p);
            if (d.Unit is not null) Put(d.Unit, p + e + 5, y, Math.Max(12, z * 0.42f), soft, max: Math.Max(10, w - 2 * p - e - 5));
            if (wide)
            {
                if (known.Count < v.Count) Badge(gone ? T("no data") : T("gaps"), w - p, y - 5, StateColor("bad", th), w * 0.3f);
                else if (known.Count > 1) Put(T("average {0}", PluginRich.Format(known.Average())), w - p, y, 12.5f, soft, align: StringAlignment.Far, max: w / 2 - p);
            }
            if (v.Count > 0) Line(1, y + (wide ? 4 : 8), w - 2, h - y - (wide ? 5 : 9), d, c, wide);
        }

        // Eskimiş resim: rengin %12'si kalır, %28 kararır. Tablette de aynı sayılar.
        static readonly System.Drawing.Imaging.ColorMatrix Gray = new(new[]
        {
            new[] { 0.276f, 0.189f, 0.189f, 0, 0 }, new[] { 0.372f, 0.459f, 0.372f, 0, 0 }, new[] { 0.072f, 0.072f, 0.159f, 0, 0 }, new[] { 0f, 0, 0, 1, 0 }, new[] { 0f, 0, 0, 0, 1 },
        });

        void Picture(PluginRich d, bool whole)
        {
            using var card = Round(0, 0, fw, fh, th.Radius);
            var beside = fw > w || fh > h;
            if (d.Image is not null)
            {
                Image pic;
                lock (Pictures) pic = Pictures.GetValue(d.Image, b => Image.FromStream(new MemoryStream(b)));
                using var full = new Bitmap(Math.Max(1, (int)fw), Math.Max(1, (int)fh));
                using (var c = Graphics.FromImage(full))
                {
                    c.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    using var gray = new System.Drawing.Imaging.ImageAttributes();
                    if (old is not null) gray.SetColorMatrix(Gray);
                    void Fill(float k)
                    {
                        float W = pic.Width * k, H = pic.Height * k, x = (fw - W) / 2, y = (fh - H) / 2;
                        if (old is null) c.DrawImage(pic, x, y, W, H);
                        else c.DrawImage(pic, new[] { new PointF(x, y), new PointF(x + W, y), new PointF(x, y + H) }, new RectangleF(0, 0, pic.Width, pic.Height), GraphicsUnit.Pixel, gray);
                    }
                    float cover = Math.Max(fw / pic.Width, fh / pic.Height), fit = Math.Min(fw / pic.Width, fh / pic.Height);
                    Fill(cover);
                    // Sığdırınca kenarda kalan boşluk, resmin kararmış haliyle dolar
                    if (whole) { using var dim = new SolidBrush(Color.FromArgb(168, Color.Black)); c.FillRectangle(dim, 0, 0, fw, fh); Fill(fit); }
                    var from = h - (beside ? 70 : 60);
                    using var shade = new LinearGradientBrush(new PointF(0, from - 1), new PointF(0, fh + 1), Color.Transparent, Color.FromArgb(beside ? 217 : 204, Color.Black));
                    c.FillRectangle(shade, 0, from, fw, fh - from + 1);
                }
                using var b = new TextureBrush(full, WrapMode.TileFlipXY);
                g.FillPath(b, card);
            }
            if (d.Image is null) { Header(); Put(d.Empty ?? T("No picture yet"), w / 2, h / 2 + 5, 13.5f, soft, align: StringAlignment.Center, max: w - 2 * p); return; }
            Put(title, p, fh > h ? h - 12 : h - p + 4, w < 200 ? 14 : 16, Color.White, 600, max: beside ? w - p - 8 : w - 2 * p);
            if ((old is null ? d.Note : w < 230 ? old.AgeShort : old.Age) is not { } note) return;
            var lamp = ColorTranslator.FromHtml(old is null ? "#4ADE80" : "#FFC36B");
            var e = Math.Min(w - 20, Wide(note, 12, 600) + 30);
            if (beside)
            {
                Pill(10, 10, e, 24, 12, Color.FromArgb(158, Color.Black));
                Dot(23, 22, 3.5f, lamp);
                Put(note, 33, 26.3f, 12, Color.White, 600, max: e - 30);
                return;
            }
            Pill(w - 10 - e, 10, e, 24, 12, Color.FromArgb(158, Color.Black));
            Dot(w - 10 - e + 13, 22, 3.5f, lamp);
            Put(note, w - 20, 26.3f, 12, Color.White, 600, StringAlignment.Far, e - 30);
        }

        // ---- dokunulan satırlar: hepsi parmakla basılacak yükseklikte

        void Zone(string row, RectangleF q)
        {
            q.Offset(at);
            CardTouch.Add(rows!.Tile, new CardZone(CardTouch.Key(rows.Tile, row), CardLook.Now?.ToReal(q) ?? q, null, row, rows.Ask));
        }

        ButtonPaint Ink() => new(g, th, tint ?? acc, false);

        void TouchList(IReadOnlyList<RichItem> v)
        {
            float ust = p + 18, H = h - ust - 8;
            var n = Math.Min(v.Count, Math.Max(1, (int)(H / CardButtons.Touch + 0.05f)));
            var s = Math.Min(52, H / n);
            var ink2 = Ink();
            Header(right: v.Count > n ? More(v.Count, n) : v.Count.ToString());
            for (var i = 0; i < n; i++)
            {
                var key = CardTouch.Key(rows!.Tile, v[i].Key);
                var state = CardRuns.State(key);
                var done = state == "ok";
                float y = ust + s * i + s / 2, x = p + 37;
                if (i > 0) { using var b = new SolidBrush(A(sub, 0.2f)); g.FillRectangle(b, x, ust + s * i, w - p - x, 1); }
                var c = done ? null : Of(v[i].State);
                var t = v[i].Text;
                var e = t.Length == 0 || w < 230 ? 0 : (c is { } pc ? Badge(t, w - p, y, pc, w * 0.4f) : Put(t, w - p - 8, y + 4.4f, 12.5f, soft, align: StringAlignment.Far, max: w * 0.4f) + 8) + 10;
                var m = w - p - x - e;
                var u = Put(v[i].Name, x, y + 5.5f, 15, done ? soft : ink, c is null ? 400 : 600, max: m);
                if (done) { using var b = new SolidBrush(soft); g.FillRectangle(b, x, y, u, 1.5f); }
                ink2.Check(p + 11, y, state, CardTouch.Pressed == key);
                Zone(v[i].Key, new RectangleF(p - 2, y - s / 2, w - 2 * p + 4, s));
            }
        }

        void TouchStatus(IReadOnlyList<RichItem> v)
        {
            var q0 = w < 200 ? 12f : 18f;
            var list = CardRuns.Keep(rows!.Tile.Id, v.OrderBy(i => Rank(i.State)).ToList());
            var bad = v.Count(i => i.State is "bad" or "warn");
            var worst = v.Select(i => i.State ?? "wait").OrderBy(Rank).First();
            var brief = bad == 1 ? T("1 problem") : bad > 1 ? T("{0} problems", bad) : worst == "good" ? T("All good") : T("Checking");
            float ust = p + 18, H = h - ust - 8;
            var n = Math.Min(list.Count, Math.Max(1, (int)(H / CardButtons.Touch + 0.05f)));
            var s = Math.Min(56, H / n);
            var more = More(list.Count, n);
            Header(right: w < 230 ? more : more.Length > 0 ? $"{brief}, {more}" : brief, rightColor: bad > 0 && w >= 230 ? Bright(StateColor(worst, th)) : null);
            var ink2 = Ink();
            for (var i = 0; i < n; i++)
            {
                var it = list[i];
                var key = CardTouch.Key(rows.Tile, it.Key);
                var state = CardRuns.State(key);
                if (state == "run") it = it with { State = "wait", Value = T("Working") };
                var asking = state == "ask";
                float y = ust + s * i + s / 2, r = w < 230 ? 5 : 10, x = q0 + (w < 230 ? 26 : 38), q = asking ? 88 : 44, end = w - q0 - q - 6;
                var c = Of(it.State);
                Light(q0 + (w < 230 ? 9 : 15), y, r, it.State);
                var t = it.Value ?? "";
                var e = w < 230 || asking || t.Length == 0 ? 0 : (c is { } pc ? Badge(t, end, y, pc, w * 0.3f) : Put(t, end - 8, y + 4.4f, 12.5f, soft, align: StringAlignment.Far, max: w * 0.3f) + 8) + 8;
                if (w >= 230 || !asking) Put(it.Name, x, y + 5.5f, w < 230 ? 13 : 15, ink, c is null ? 400 : 600, max: end - x - e);
                var tall = Math.Min(s, 48);
                var spot = new RectangleF(w - q0 - q + 4, y - tall / 2 + 2, q, tall - 4);
                ink2.RowButton(spot, rows.Icon, state, CardTouch.Pressed == key);
                Zone(it.Key, new RectangleF(spot.X - 4, y - s / 2, q + 4, s));
            }
        }

        // Sorunlular hep önde ve rozetli, sağlamlar sessiz
        void Status(IReadOnlyList<RichItem> v)
        {
            var list = v.OrderBy(i => Rank(i.State)).ToList();
            var bad = v.Where(i => i.State is "bad" or "warn").OrderBy(i => Rank(i.State)).ToList();
            var worst = list[0].State ?? "wait";
            var brief = bad.Count == 1 ? T("1 problem") : bad.Count > 1 ? T("{0} problems", bad.Count) : worst == "good" ? T("All good") : T("Checking");
            if (v.Count == 1 || (w < 230 && h < 200))
            {
                var one = v.Count == 1;
                var a = one ? v[0].Value ?? brief : brief;
                var b = one ? "" : string.Join(", ", (bad.Count > 0 ? bad : list).Select(i => i.Name));
                if (one && !v[0].Name.Equals(title, StringComparison.CurrentCultureIgnoreCase)) b = v[0].Name;
                Header();
                if (w > h * 1.5f)
                {
                    float r = Math.Min(h * 0.17f, 40), x = p + r * 3 + 16, y = h / 2 + 10, z = Fit(a, 28, 600, w - p - x, 14);
                    Light(p + r * 1.5f, y, r, worst);
                    Put(a, x, y + z * 0.35f - (b.Length > 0 ? 8 : 0), z, ink, 600, max: w - p - x);
                    if (b.Length > 0) Put(b, x, y + z * 0.35f + 12, 13, soft, max: w - p - x);
                }
                else
                {
                    float r = Math.Min(h * 0.13f, Math.Min(w * 0.15f, 42)), z = Fit(a, h > 200 ? 22 : 17, 600, w - 2 * p, 13), y = b.Length > 0 ? h / 2 - 4 : h / 2 + 1;
                    Light(w / 2, y, r, worst);
                    var yy = h > 200 ? y + r * 1.5f + 34 : h - p - (b.Length > 0 ? 13 : 0);
                    Put(a, w / 2, yy, z, ink, 600, StringAlignment.Center, w - 2 * p);
                    if (b.Length > 0) Put(b, w / 2, yy + 17, 12, soft, align: StringAlignment.Center, max: w - 2 * p);
                }
                return;
            }
            float ust = p + 24, H = h - ust - p + 8;
            var cols = w >= 430 && v.Count * 32 > H ? 2 : 1;
            var W = (w - 2 * p - (cols - 1) * 28) / cols;
            var lines = (v.Count + cols - 1) / cols;
            var s = H / lines;
            if (s < 25) { lines = Math.Max(1, (int)(H / 25)); s = H / lines; }
            s = Math.Min(s, 54);
            var n = Math.Min(v.Count, lines * cols);
            var more = More(v.Count, n);
            Header(right: w < 230 ? more : more.Length > 0 ? $"{brief}, {more}" : brief, rightColor: bad.Count > 0 && w >= 230 ? Bright(StateColor(worst, th)) : null);
            for (var i = 0; i < n; i++)
            {
                var it = list[i];
                float x = p + (W + 28) * (i / lines), y = ust + s * (i % lines) + s / 2, r = Math.Min(11, s * 0.25f), z = Math.Min(17, Math.Max(13, s * 0.4f));
                var c = Of(it.State);
                Light(x + r * 1.5f, y, r, it.State);
                var t = it.Value ?? "";
                var e = w < 230 || t.Length == 0 ? 0 : c is { } pc ? Badge(t, x + W, y, pc, W * 0.42f) + 10 : Put(t, x + W - 8, y + 4.4f, 12.5f, soft, align: StringAlignment.Far, max: W * 0.42f) + 18;
                Put(it.Name, x + r * 3 + 9, y + z * 0.36f, z, ink, c is null ? 400 : 600, max: W - r * 3 - 9 - e);
            }
        }
    }
}
