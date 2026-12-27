using System.Drawing.Drawing2D;
using MyDeck.Server.Core;

namespace MyDeck.Server.Editor;

/// <summary>Kartın içinde basılan yer: bir düğme ya da bir satır.</summary>
sealed record CardZone(string Key, RectangleF Area, int? Button, string? Row, bool Ask);

/// <summary>Satırlarına dokunulan kart: hangi kart, satır düğmesinin simgesi, önce sorsun mu.</summary>
sealed record RowTouch(Tile Tile, string Icon, bool Ask);

/// <summary>Basılan düğmelerin o anki hali: soruyor, yapılıyor, oldu, olmadı. Tabletteki karşılığı CardRuns.kt.</summary>
static class CardRuns
{
    sealed class Run { public string State = ""; public long At, Until; public bool Waits; }

    static readonly Dictionary<string, Run> Now = new();
    static readonly Dictionary<string, List<string>> Orders = new();

    public static bool Any { get { Sweep(); return Now.Count > 0; } }

    static void Sweep()
    {
        var now = Environment.TickCount64;
        foreach (var k in Now.Where(r => r.Value.Until < now).Select(r => r.Key).ToList()) Now.Remove(k);
    }

    static void Put(string key, string state, int ms, bool waits = false)
    {
        var now = Environment.TickCount64;
        Now[key] = new Run { State = state, At = now, Until = now + ms, Waits = waits };
    }

    public static string? State(string key) => Now.GetValueOrDefault(key) is { } r && r.Until >= Environment.TickCount64 ? r.State : null;

    /// <summary>Dokunuşu işler; iş şimdi çalışacaksa doğru döner.</summary>
    public static bool Tap(string key, bool ask)
    {
        var s = State(key);
        if (s is not (null or "ask")) return false;
        if (ask && s is null) { Put(key, "ask", 3000); return false; }
        Put(key, "run", 40_000);
        return true;
    }

    /// <param name="row">Bitmiş satır, eklentinin yeni bilgisi gelene kadar üstü çizili bekler.</param>
    public static void Done(string key, bool ok, bool row)
    {
        if (State(key) != "run") return;
        Put(key, ok ? "ok" : "bad", ok ? row ? 6000 : 1300 : 2600, ok && row);
    }

    public static void Fresh(string tile)
    {
        foreach (var (k, r) in Now) if (r.Waits && k.StartsWith(tile + "/")) { r.Until = Math.Max(r.At + 1300, Environment.TickCount64); r.Waits = false; }
    }

    /// <summary>Bir satır çalışırken durumu değişse de yeri değişmesin.</summary>
    public static List<RichItem> Keep(string tile, List<RichItem> list)
    {
        if (!Now.Any(r => r.Key.StartsWith(tile + "/") && State(r.Key) is not null) || Orders.GetValueOrDefault(tile) is not { } was)
        {
            Orders[tile] = list.Select(i => i.Key).ToList();
            return list;
        }
        return list.OrderBy(i => was.IndexOf(i.Key) is var n and >= 0 ? n : int.MaxValue).ToList();
    }
}

/// <summary>Kartın içindeki düğmeler ve dokunulan satırlar.</summary>
static class CardTouch
{
    /// <summary>Sanal deck çizerken basılacak yerleri buraya yazdırır; düzenleyicide boştur.</summary>
    public static Dictionary<string, List<CardZone>>? Zones;
    public static string? Pressed;

    public static string Key(Tile t, int button) => t.Id + "#" + button;
    public static string Key(Tile t, string row) => t.Id + "/" + row;

    public static void Add(Tile t, CardZone z)
    {
        if (Zones is null) return;
        if (!Zones.TryGetValue(t.Id, out var l)) Zones[t.Id] = l = new();
        l.Add(z);
    }

    static readonly StringFormat Tight = new(StringFormat.GenericTypographic) { FormatFlags = StringFormat.GenericTypographic.FormatFlags | StringFormatFlags.NoWrap };

    public static float Wide(Graphics g, string s, float size)
    {
        using var f = new Font("Segoe UI Semibold", size, GraphicsUnit.Pixel);
        return g.MeasureString(s, f, PointF.Empty, Tight).Width;
    }

    /// <summary>Kartın düğmelerini gerçek ölçüsüyle çizer; yazı büyütme düğmelere uygulanmaz.</summary>
    public static void Buttons(Graphics g, Tile t, RectangleF real, Theme th, Color? tint, bool picture, DeckServer srv)
    {
        if (t.Plugin?.Buttons is not { Count: > 0 } list) return;
        var faces = list.Select(b =>
        {
            var (name, icon) = Jobs.Face(b.Action, srv, srv.CurrentProfile);
            return (Name: srv.Vars.Expand(b.Label ?? name) ?? name, Icon: b.Icon ?? icon);
        }).ToList();
        var spots = CardButtons.Place(faces.Select(f => Wide(g, f.Name, 14)).ToList(), real.Width, real.Height);
        var ink = new ButtonPaint(g, th, tint, picture);
        for (var i = 0; i < spots.Count; i++)
        {
            var q = spots[i].Area;
            q.Offset(real.X, real.Y);
            var key = Key(t, i);
            ink.Button(q, faces[i].Name, faces[i].Icon, spots[i].Shape, CardRuns.State(key), Pressed == key);
            Add(t, new CardZone(key, q, i, null, list[i].Ask == true));
        }
    }
}

/// <summary>Kart içindeki düğmelerin boyası. Tabletteki karşılığı ButtonPaint, CardButtons.kt içinde.</summary>
sealed class ButtonPaint
{
    readonly Graphics g;
    readonly Color fill, line, ink, soft, vivid, good, bad;
    readonly float radius;
    static readonly Color Warm = ColorTranslator.FromHtml("#FFC36B"), WarmInk = ColorTranslator.FromHtml("#241703"), Dark = ColorTranslator.FromHtml("#0A0B0E");

    public ButtonPaint(Graphics g, Theme th, Color? tint, bool picture)
    {
        this.g = g;
        radius = th.Radius < 8 ? 6 : 12;
        if (picture)
        {
            (fill, line, ink, soft, vivid) = (Color.FromArgb(158, 10, 12, 16), Color.FromArgb(71, Color.White), Color.White, ColorTranslator.FromHtml("#D5D9E0"), Color.White);
            (good, bad) = (ColorTranslator.FromHtml("#4ADE80"), ColorTranslator.FromHtml("#FF8A9B"));
            return;
        }
        var light = CardPaint.IsLight(th);
        ink = Ui.ParseColor(th.Text) ?? Deck.Ink;
        soft = Ui.Mix(Ui.ParseColor(th.SubText) ?? Deck.Muted, ink, 0.4f);
        fill = Color.FromArgb(235, Ui.Mix(Ui.ParseColor(th.Tile) ?? Deck.Card, ink, light ? 0.07f : 0.13f));
        line = Color.FromArgb(light ? 56 : 51, ink);
        vivid = tint ?? Ui.ParseColor(th.Accent) ?? Deck.Accent;
        good = RichCard.StateColor("good", th);
        bad = light ? RichCard.StateColor("bad", th) : Ui.Mix(RichCard.StateColor("bad", th), Color.White, 0.35f);
    }

    static string Say(string state) => state switch { "ask" => T("Are you sure?"), "run" => T("Working"), "ok" => T("It worked"), _ => T("Didn't work") };

    static Font Face(float size) => new("Segoe UI Semibold", size, GraphicsUnit.Pixel);

    static readonly StringFormat Middle = new(StringFormat.GenericTypographic)
    { LineAlignment = StringAlignment.Center, FormatFlags = StringFormat.GenericTypographic.FormatFlags | StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces, Trimming = StringTrimming.None };

    float Wide(string s, Font f) => g.MeasureString(s, f, PointF.Empty, Middle).Width;

    void Put(string s, float x, float cy, Font f, Color c)
    {
        using var b = new SolidBrush(c);
        g.DrawString(s, f, b, new PointF(x, cy), Middle);
    }

    string Cut(string s, Font f, float max)
    {
        if (Wide(s, f) <= max) return s;
        while (s.Length > 1 && Wide(s + "…", f) > max) s = s[..^1].TrimEnd();
        return s + "…";
    }

    /// <summary>Adı en çok üç satıra böler; sığmayan kelime ortasından ayrılır.</summary>
    List<string> Wrap(string s, Font f, float max)
    {
        var lines = new List<string>();
        var now = "";
        foreach (var word in s.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var w = word;
            if (now.Length > 0 && Wide(now + " " + w, f) <= max) { now += " " + w; continue; }
            if (now.Length > 0) { lines.Add(now); now = ""; }
            while (Wide(w, f) > max && w.Length > 1)
            {
                var n = w.Length - 1;
                while (n > 1 && Wide(w[..n], f) > max) n--;
                lines.Add(w[..n]);
                w = w[n..];
            }
            now = w;
        }
        if (now.Length > 0) lines.Add(now);
        if (lines.Count > 3) { lines[2] = Cut(lines[2] + " " + lines[3], f, max); lines.RemoveRange(3, lines.Count - 3); }
        return lines;
    }

    public void Button(RectangleF q, string name, string icon, ButtonShape shape, string? state, bool pressed) => Draw(q, name, icon, shape, state, pressed, row: false);

    /// <summary>Satır sonundaki düğme: çalışmıyorken yalnız simge.</summary>
    public void RowButton(RectangleF q, string icon, string? state, bool pressed) => Draw(q, "", icon, ButtonShape.Icon, state, pressed, row: true);

    void Draw(RectangleF q, string name, string icon, ButtonShape shape, string? state, bool pressed, bool row)
    {
        var text = state is null ? name : Say(state);
        using var f = Face(14);
        var tight = row || shape == ButtonShape.Icon || state is not null && shape != ButtonShape.Tall && Wide(text, f) + 46 > q.Width;
        if (pressed) q.Inflate(-q.Width * 0.025f, -q.Height * 0.025f);
        var asking = state == "ask";
        var color = state switch { "ask" => WarmInk, "ok" => good, "bad" => bad, "run" => soft, _ => ink };
        if (!row || state is not null)
            using (var path = Fx.Round(new RectangleF(q.X + 0.5f, q.Y + 0.5f, q.Width - 1, q.Height - 1), radius))
            {
                using (var b = new SolidBrush(asking ? Warm : fill)) g.FillPath(b, path);
                using var pen = new Pen(asking ? Warm : state is "ok" or "bad" ? color : pressed ? vivid : line, 1);
                g.DrawPath(pen, path);
            }
        float cx = q.X + q.Width / 2, cy = q.Y + q.Height / 2;
        void Sign(float x, float y, float size) { if (state is null) Icon(icon, x, y, size, color); else Mark(state, x, y, size, color); }
        if (shape == ButtonShape.Tall)
        {
            using var small = Face(12);
            var lines = Wrap(text, small, q.Width - 12);
            var top = cy - (21 + 7 + lines.Count * 15) / 2f;
            Sign(cx, top + 10.5f, 21);
            for (var i = 0; i < lines.Count; i++) Put(lines[i], cx - Wide(lines[i], small) / 2, top + 28 + 15 * i + 7.5f, small, color);
            return;
        }
        if (tight)
        {
            if (!asking) { Sign(cx, cy, 18); return; }
            var ask = row ? Say("ask") : T("Sure?");
            var z = 12f;
            while (z > 9) { using var t0 = Face(z); if (Wide(ask, t0) <= q.Width - 4) break; z -= 0.5f; }
            using var s = Face(z);
            Put(ask, cx - Wide(ask, s) / 2, cy, s, color);
            return;
        }
        var sign = state is not null || shape == ButtonShape.Full ? 26 : 0;
        text = Cut(text, f, q.Width - 12 - sign);
        var left = cx - (sign + Wide(text, f)) / 2;
        if (sign > 0) Sign(left + 9, cy, 18);
        Put(text, left + sign, cy, f, color);
    }

    /// <summary>Listede satırın başındaki yuvarlak işaret kutusu.</summary>
    public void Check(float x, float y, string? state, bool pressed)
    {
        if (state == "run") { Mark("run", x, y, 18, soft); return; }
        var r = new RectangleF(x - 11, y - 11, 22, 22);
        using (var b = new SolidBrush(state == "ok" ? good : fill)) g.FillEllipse(b, r);
        using (var pen = new Pen(state switch { "ok" => good, "bad" => bad, _ => pressed ? vivid : soft }, 2)) g.DrawEllipse(pen, r);
        if (state is "ok" or "bad") Mark(state, x, y, 13, state == "ok" ? Dark : bad);
    }

    void Icon(string icon, float x, float y, float size, Color c)
    {
        var m = g.Transform.Elements;
        var k = MathF.Sqrt(m[0] * m[0] + m[1] * m[1]);
        if (IconRenderer.Render(icon, Math.Max(8, (int)Math.Round(size * k)), Ui.Hex(c)) is not { } png) return;
        using var img = Image.FromStream(new MemoryStream(png));
        g.DrawImage(img, x - size / 2, y - size / 2, size, size);
    }

    void Mark(string state, float x, float y, float size, Color c)
    {
        using var pen = new Pen(c, size * 0.13f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        var q = size * 0.36f;
        switch (state)
        {
            case "ok": g.DrawLines(pen, new[] { new PointF(x - q, y + q * 0.1f), new PointF(x - q * 0.25f, y + q * 0.8f), new PointF(x + q, y - q * 0.7f) }); break;
            case "bad":
                g.DrawLine(pen, x - q * 0.8f, y - q * 0.8f, x + q * 0.8f, y + q * 0.8f);
                g.DrawLine(pen, x + q * 0.8f, y - q * 0.8f, x - q * 0.8f, y + q * 0.8f);
                break;
            case "ask":
                pen.Width = size * 0.09f;
                g.DrawEllipse(pen, x - size * 0.45f, y - size * 0.45f, size * 0.9f, size * 0.9f);
                using (var f = Face(size * 0.72f)) Put("?", x - Wide("?", f) / 2, y, f, c);
                break;
            default:
                var r = size / 2 - 1.5f;
                using (var back = new Pen(line, 2.5f)) g.DrawEllipse(back, x - r, y - r, 2 * r, 2 * r);
                using (var on = new Pen(vivid, 2.5f)) g.DrawArc(on, x - r, y - r, 2 * r, 2 * r, Environment.TickCount64 % 800 * 0.45f - 90, 90);
                break;
        }
    }
}
