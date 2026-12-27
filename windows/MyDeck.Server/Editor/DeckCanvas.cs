using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using MyDeck.Server.Core;

namespace MyDeck.Server.Editor;

sealed class DeckCanvas : Control
{
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Profile? Profile { get; set; }
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Page? Page { get; set; }
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Size Device { get; set; } = new(1024, 600);

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public DeckServer? Server { get; set; }

    Tile? _selected;
    bool _wallOn;
    int _cardAlpha = 255;
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Tile? Selected
    {
        get => _selected;
        set { _selected = value; Invalidate(); SelectionChanged?.Invoke(); }
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string? PreviewOn { get; set; }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool PlayMode { get; set; }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<Tile, bool>? IsOn { get; set; }

    public event Action<Tile, string>? Pressed;
    /// <summary>Kartın içindeki bir düğmeye ya da satıra basıldı.</summary>
    public event Action<Tile, CardZone>? ZonePressed;

    readonly Dictionary<string, List<CardZone>> _zones = new();
    (Tile Tile, CardZone Zone)? _zoneDown;

    CardZone? ZoneAt(Tile? t, PointF d) => t is { Kind: "plugin" } && _zones.TryGetValue(t.Id, out var l) ? l.LastOrDefault(z => z.Area.Contains(d)) : null;

    public event Action? SelectionChanged;

    public event Action<string>? BeforeChange;
    public event Action? Changed;
    public event Action<Point>? EmptyCellClicked;

    /// <summary>İş listesinde gezinirken seçili kartın yerine çizilen deneme. Kayda girmez.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Tile? Trial { get; set; }

    /// <summary>Kartın eksiği varsa ne olduğunu söyler; o kartın köşesine işaret konur.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<Tile, string?>? Missing { get; set; }

    Point? _hoverCell, _pressCell;
    Tile? _flashTile;
    int _flashLeft;
    System.Windows.Forms.Timer? _flashTimer;
    readonly ToolTip _tip = new() { InitialDelay = 300 };
    string _tipText = "";
    public event Action<Point, Point>? ContextMenuAt;

    enum DragMode { None, Move, Resize }
    DragMode _drag;
    Point _dragStartCell;
    Rectangle _ghost;
    bool _ghostValid;
    Point _mouseCell;

    public DeckCanvas()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        BackColor = Ui.Panel;
    }

    float Gap => Profile?.Theme.Gap ?? 12;

    (float scale, float ox, float oy) View()
    {
        var margin = PlayMode ? 0f : 28f;
        var s = Math.Min((Width - 2 * margin) / Device.Width, (Height - 2 * margin) / Device.Height);
        s = Math.Max(0.1f, s);
        return (s, (Width - Device.Width * s) / 2, (Height - Device.Height * s) / 2);
    }

    GridGeo Geo(Page p) => Grid.Layout(Device.Width, Device.Height, p, Profile?.Theme ?? new Theme());

    RectangleF CellRect(Page p, int x, int y, int w, int h) => Geo(p).Rect(x, y, w, h);

    PointF ToDevice(Point screen)
    {
        var (s, ox, oy) = View();
        return new PointF((screen.X - ox) / s, (screen.Y - oy) / s);
    }

    Point CellAt(Page p, PointF d)
    {
        var g = Geo(p);
        var cx = (int)Math.Floor((d.X - g.Ox + g.Gx / 2) / (g.Cw + g.Gx));
        var cy = (int)Math.Floor((d.Y - g.Oy + g.Gy / 2) / (g.Ch + g.Gy));
        return new Point(Math.Clamp(cx, 0, p.Cols - 1), Math.Clamp(cy, 0, p.Rows - 1));
    }

    Tile? TileAt(Page p, PointF d) =>
        p.Tiles.LastOrDefault(t => CellRect(p, t.X, t.Y, t.W, t.H).Contains(d));

    RectangleF HandleRect(Page p, Tile t)
    {
        var r = CellRect(p, t.X, t.Y, t.W, t.H);
        var (s, _, _) = View();
        var size = 16 / s;
        return new RectangleF(r.Right - size, r.Bottom - size, size, size);
    }

    public bool Fits(Page p, Rectangle r, Tile? ignore)
    {
        if (r.X < 0 || r.Y < 0 || r.Right > p.Cols || r.Bottom > p.Rows || r.Width < 1 || r.Height < 1) return false;
        foreach (var t in p.Tiles)
        {
            if (ReferenceEquals(t, ignore)) continue;
            if (r.IntersectsWith(new Rectangle(t.X, t.Y, t.W, t.H))) return false;
        }
        return true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        if (Profile is null || Page is null) return;
        var th = Profile.Theme;
        var (s, ox, oy) = View();

        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.TranslateTransform(ox, oy);
        g.ScaleTransform(s, s);

        var bg = Ui.ParseColor(th.Background) ?? Deck.Bg;
        var poster = Prepare();
        if (!PlayMode)
            using (var frame = Rounded(new RectangleF(-14, -14, Device.Width + 28, Device.Height + 28), 26))
            using (var fb = new SolidBrush(ColorTranslator.FromHtml("#1A1F2B")))
                g.FillPath(fb, frame);
        using (var screen = new SolidBrush(bg)) g.FillRectangle(screen, 0, 0, Device.Width, Device.Height);

        if (_wallOn)
        {
            if (poster is not null) g.DrawImage(poster, 0, 0, Device.Width, Device.Height);
            using var dim = new SolidBrush(Color.FromArgb((int)(Math.Clamp(th.WallpaperDim, 0, 80) / 100f * 255), 4, 5, 9));
            g.FillRectangle(dim, 0, 0, Device.Width, Device.Height);
        }

        if (!PlayMode)
        using (var dash = new Pen(Ui.Mix(bg, Deck.Muted, 0.22f), 1 / s) { DashStyle = DashStyle.Dash })
            for (var x = 0; x < Page.Cols; x++)
                for (var y = 0; y < Page.Rows; y++)
                {
                    if (Page.Tiles.Any(t => x >= t.X && x < t.X + t.W && y >= t.Y && y < t.Y + t.H)) continue;
                    var cr = CellRect(Page, x, y, 1, 1);
                    using var path = Rounded(cr, th.Radius);
                    if (_hoverCell == new Point(x, y))
                    {
                        using var hot = new SolidBrush(Color.FromArgb(150, Ui.Bg));
                        using var edge = new Pen(Ui.Cyan, 1.5f / s);
                        g.FillPath(hot, path);
                        g.DrawPath(edge, path);
                        Fx.Glyph(g, Fx.I.Add, Math.Min(cr.Width, cr.Height) * 0.2f, Ui.Cyan, cr);
                    }
                    else g.DrawPath(dash, path);
                }

        var shown = Page.Tiles.Select(t => t == _selected && Trial is { } trial ? trial : t).ToList();
        var cast = shown.Where(t => TileLook.StyleOf(t, th) == "shadow").Select(t => (CellRect(Page, t.X, t.Y, t.W, t.H), TileLook.RadiusOf(t, th))).ToList();
        if (cast.Count > 0) CardPaint.Shadows(g, cast, th);
        foreach (var t in shown) DrawTile(g, t, th, s);

        if (!PlayMode && Missing is not null)
            foreach (var t in Page.Tiles)
            {
                if ((t == _selected && Trial is not null) || Missing(t) is null) continue;
                var b = Badge(Page, t);
                using var back = new SolidBrush(Color.FromArgb(215, Ui.Bg));
                g.FillEllipse(back, b);
                Fx.Glyph(g, "\uE7BA", b.Width * 0.6f, Ui.Warn, b);
            }
        if (_flashTile is { } ft && _flashLeft > 0 && Page.Tiles.Contains(ft))
        {
            using var path = Rounded(CellRect(Page, ft.X, ft.Y, ft.W, ft.H), TileLook.RadiusOf(ft, th));
            using var white = new SolidBrush(Color.FromArgb(_flashLeft * 14, Color.White));
            g.FillPath(white, path);
        }

        if (PlayMode)
        {
            if (_pressTile is not null && Page.Tiles.Contains(_pressTile))
            {
                var pr = CellRect(Page, _pressTile.X, _pressTile.Y, _pressTile.W, _pressTile.H);
                using var path = Rounded(pr, TileLook.RadiusOf(_pressTile, th));
                var c = Ui.ParseColor(_pressTile.Color) ?? Ui.ParseColor(th.Press) ?? Deck.Accent;
                using var fill = new SolidBrush(Color.FromArgb(70, c));
                using var pen = new Pen(c, 2 / s);
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }
            return;
        }

        if (_drag != DragMode.None && _selected is not null)
        {
            var r = CellRect(Page, _ghost.X, _ghost.Y, _ghost.Width, _ghost.Height);
            using var path = Rounded(r, th.Radius);
            var c = _ghostValid ? Ui.Cyan : Ui.Accent;
            using var fill = new SolidBrush(Color.FromArgb(40, c));
            using var pen = new Pen(c, 2 / s) { DashStyle = DashStyle.Dash };
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
        }

        if (_selected is not null && Page.Tiles.Contains(_selected))
        {
            var r = CellRect(Page, _selected.X, _selected.Y, _selected.W, _selected.H);
            r.Inflate(3, 3);
            using var path = Rounded(r, TileLook.RadiusOf(_selected, th) + 3);
            using var pen = new Pen(Ui.Cyan, 2.5f / s);
            g.DrawPath(pen, path);
            var h = HandleRect(Page, _selected);
            using var hb = new SolidBrush(Ui.Cyan);
            g.FillEllipse(hb, h.X + h.Width * 0.15f, h.Y + h.Height * 0.15f, h.Width * 0.7f, h.Height * 0.7f);
        }
    }

    /// <summary>Duvar kağıdına göre kartların saydamlığını ayarlar, duvar kağıdının resmini verir.</summary>
    Image? Prepare()
    {
        var th = Profile!.Theme;
        var wall = Page!.Wallpaper ?? th.Wallpaper;
        _wallOn = !string.IsNullOrWhiteSpace(wall);
        var poster = _wallOn ? Server?.Assets.Poster(wall, Device.Width, Device.Height) : null;
        var alpha = _wallOn ? Math.Clamp((int)((1 - Math.Clamp(th.CardGlass, 0, 80) / 100f) * 255), 40, 255) : 255;
        _cardAlpha = CardPaint.Begin(th, _wallOn, _wallOn && !Assets.IsVideo(wall!) ? poster : null, Device, alpha,
            th.Style == "frost" || Page.Tiles.Any(t => t.Look?.Frame?.Style == "frost") || Trial?.Look?.Frame?.Style == "frost");
        LivePreview.CardAlpha = MediaPreview.CardAlpha = WidgetPreview.CardAlpha = _cardAlpha;
        return poster;
    }

    /// <summary>Tek bir kartı başka bir yüzeye, verilen alana sığdırarak çizer. Simgenin ve yazının yerini geri verir.</summary>
    public (RectangleF Icon, RectangleF Text) PaintTile(Graphics g, Tile t, RectangleF into, bool on, Page? page = null)
    {
        if (Profile is null || Page is null) return default;
        Prepare();
        var r = CellRect(page ?? Page, t.X, t.Y, t.W, t.H);
        var k = Math.Min(into.Width / r.Width, into.Height / r.Height);
        var x = into.X + (into.Width - r.Width * k) / 2;
        var y = into.Y + (into.Height - r.Height * k) / 2;
        var st = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.TranslateTransform(x, y);
        g.ScaleTransform(k, k);
        g.TranslateTransform(-r.X, -r.Y);
        if (TileLook.StyleOf(t, Profile.Theme) == "shadow") CardPaint.Shadows(g, new[] { (r, TileLook.RadiusOf(t, Profile.Theme)) }, Profile.Theme);
        _iconAt = _textAt = default;
        DrawTile(g, t, Profile.Theme, k, r, on);
        g.Restore(st);
        RectangleF Map(RectangleF q) => q.IsEmpty ? q : new(x + (q.X - r.X) * k, y + (q.Y - r.Y) * k, q.Width * k, q.Height * k);
        return (Map(_iconAt), Map(_textAt));
    }

    /// <summary>Kartın bu sayfadaki ölçüsü (tablet pikseli).</summary>
    public SizeF TileSize(Tile t, Page? page = null) => (page ?? Page) is { } p ? CellRect(p, t.X, t.Y, t.W, t.H).Size : new SizeF(1, 1);

    /// <summary>Duvar kağıdını karartıp verilen alana yayar; büyük kart görüntüsünün arkası için.</summary>
    public void PaintBackdrop(Graphics g, Rectangle r, float zoom = 1.7f)
    {
        var bg = Ui.ParseColor(Profile?.Theme.Background) ?? Deck.Bg;
        using (var b = new SolidBrush(bg)) g.FillRectangle(b, r);
        if (Profile is null || Page is null || Prepare() is not { } poster) return;
        var w = r.Width * zoom; var h = w * poster.Height / poster.Width;
        if (h < r.Height) { h = r.Height; w = h * poster.Width / poster.Height; }
        var clip = g.Clip;
        g.SetClip(r, CombineMode.Intersect);
        g.DrawImage(poster, r.X + (r.Width - w) / 2, r.Y + (r.Height - h) * 0.42f, w, h);
        using (var dim = new SolidBrush(Color.FromArgb(184, bg))) g.FillRectangle(dim, r);
        g.Clip = clip;
    }

    /// <summary>Denenen kartı kısa bir an parlatır.</summary>
    public void Flash(Tile t)
    {
        _flashTile = t; _flashLeft = 8;
        if (_flashTimer is null)
        {
            _flashTimer = new() { Interval = 35 };
            _flashTimer.Tick += (_, _) => { if (--_flashLeft <= 0) _flashTimer.Stop(); Invalidate(); };
        }
        _flashTimer.Start();
        Invalidate();
    }

    RectangleF Badge(Page p, Tile t)
    {
        var r = CellRect(p, t.X, t.Y, t.W, t.H);
        return new RectangleF(r.Right - 33, r.Top + 9, 24, 24);
    }

    Point? EmptyCellAt(PointF d)
    {
        if (Page is not { } p) return null;
        var c = CellAt(p, d);
        return CellRect(p, c.X, c.Y, 1, 1).Contains(d) && Fits(p, new Rectangle(c.X, c.Y, 1, 1), null) ? c : null;
    }

    void Tip(string text)
    {
        if (text == _tipText) return;
        _tipText = text;
        _tip.SetToolTip(this, text);
    }

    RectangleF _iconAt, _textAt;

    void DrawTile(Graphics g, Tile t, Theme th, float s, RectangleF? at = null, bool? show = null)
    {
        var r = at ?? CellRect(Page!, t.X, t.Y, t.W, t.H);
        if (t.Look is null) { DrawCard(g, t, th, s, r, show); return; }
        var was = _cardAlpha;
        using var look = CardLook.Enter(g, t, r, th, _cardAlpha, _wallOn, Server?.Assets,
            t.Kind == "plugin" && t.Plugin is not null && (Server?.Plugins.Mood(t) is { } m ? m.Kind == "old" : Server?.Plugins.Value(t.Plugin)?.Rich?.Layout == "image"));
        LivePreview.CardAlpha = MediaPreview.CardAlpha = WidgetPreview.CardAlpha = _cardAlpha = look.Alpha;
        try { DrawCard(g, t, look.Theme, s, look.Area, show); }
        finally { LivePreview.CardAlpha = MediaPreview.CardAlpha = WidgetPreview.CardAlpha = _cardAlpha = was; }
        if (t.Kind == "media" && look.Scale != 1) MediaPreview.Move(t.Id, look.ToReal);
    }

    void DrawCard(Graphics g, Tile t, Theme th, float s, RectangleF r, bool? show)
    {
        if (t.IsLive) { LivePreview.Draw(g, t, r, th, Server); return; }
        if (t.Kind == "media") { MediaPreview.Draw(g, t, r, th, Server); return; }
        if (t.Kind == "plugin" && PlayMode)
        {
            _zones.Remove(t.Id);
            (CardTouch.Zones, CardTouch.Pressed) = (_zones, _zoneDown?.Zone.Key);
            try { WidgetPreview.Draw(g, t, r, th, Server); }
            finally { (CardTouch.Zones, CardTouch.Pressed) = (null, null); }
            return;
        }
        if (t.Kind is "clock" or "timer" or "weather" or "plugin") { WidgetPreview.Draw(g, t, r, th, Server); return; }
        var isOn = t.Kind == "toggle" && (show ?? PreviewOn == t.Id || (PlayMode && IsOn?.Invoke(t) == true));
        var on = isOn ? t.On ?? new TileVariant() : null;
        var label = on?.Label ?? t.Label;
        var subText = on?.Sub ?? t.Sub;
        if (TileLook.Hides(t)) label = subText = null;
        if (PlayMode && Server is not null) { label = Server.Vars.Expand(label); subText = Server.Vars.Expand(subText); }
        var iconRef = on?.Icon ?? t.Icon;
        var colorHex = on?.Color ?? t.Color;
        var accent = Ui.ParseColor(colorHex);
        var tile = Ui.ParseColor(th.Tile) ?? Deck.Card;
        var fill = Ui.ParseColor(t.Background) ?? (accent is { } a ? Ui.Mix(tile, a, 0.14f) : tile);
        var border = accent is { } b ? Ui.Mix(Ui.ParseColor(th.TileBorder) ?? Deck.Border, b, 0.75f) : Ui.ParseColor(th.TileBorder) ?? Deck.Border;
        var gif = t.Gif?.Path is { } gifPath && t.Kind is null or "button" or "toggle" ? gifPath : null;
        var gifBg = gif is not null && t.Gif!.Fill != "icon";
        using (var path = Rounded(r, th.Radius))
        using (var fb = new SolidBrush(Color.FromArgb(_cardAlpha, fill)))
        using (var pen = new Pen(Color.FromArgb(_cardAlpha < 255 ? Math.Min(255, 90 + (int)(_cardAlpha * 0.6f)) : 255, border), 1))
        {
            var styled = CardPaint.Styled(th);
            if (styled) CardPaint.Fill(g, r, th, fill, _cardAlpha, own: t.Background is not null);
            else g.FillPath(fb, path);
            if (gifBg && GifFrame(gif!, (int)r.Width, (int)r.Height, true) is { } frame)
            {
                var st = g.Save();
                g.SetClip(path, CombineMode.Intersect);
                g.DrawImage(frame, r);
                g.Restore(st);
            }
            if (styled)
            {
                var press = isOn && accent is null ? Ui.ParseColor(th.Press) : null;
                CardPaint.Border(g, r, th, press is { } pc ? Ui.Mix(border, pc, 0.75f) : border, accent is not null || press is not null, isOn, _cardAlpha);
            }
            else g.DrawPath(pen, path);
        }

        var hasText = !string.IsNullOrWhiteSpace(label);
        var iconPx = TileLook.IconSize(t, r.Width, r.Height, hasText);
        var textColor = Ui.ParseColor(th.Text) ?? Deck.Ink;
        var iconColor = on?.Color ?? t.IconColor ?? t.Color ?? th.Text;

        var png = IconRenderer.Render(iconRef, Math.Max(8, (int)(iconPx * s)), iconColor);
        Image? icon = png is null ? null : Image.FromStream(new MemoryStream(png));
        if (gif is not null && !gifBg && GifFrame(gif, Math.Max(8, iconPx), Math.Max(8, iconPx), false) is { } gi)
        {
            icon?.Dispose();
            icon = new Bitmap(gi);
        }

        var labelSize = Math.Clamp(Math.Min(r.Height * 0.13f, r.Width * 0.12f), 10f, 17f) * TileLook.TextScale(t);
        using var labelFont = CardLook.Font("Segoe UI Semibold", labelSize, GraphicsUnit.Pixel);
        using var subFont = CardLook.Font("Segoe UI", labelSize * 0.8f, GraphicsUnit.Pixel);
        using var textBrush = new SolidBrush(textColor);
        var muted0 = Ui.ParseColor(th.SubText) ?? Deck.Muted;
        using var subBrush = new SolidBrush(accent is { } ac ? Ui.Mix(muted0, ac, 0.45f) : muted0);
        var fmt = new StringFormat { Alignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };

        if (t.Kind == "slider")
        {
            var vertical = r.Height > r.Width * 1.1f;
            var pad = Math.Clamp(Math.Min(r.Width, r.Height) * 0.12f, 8, 18);
            RectangleF track;
            float labelY, valueY;
            if (vertical)
            {
                var tw = Math.Min(r.Width * 0.42f, 64);
                var topH = Math.Max(labelSize * 1.7f, 46);
                track = new RectangleF(r.Left + (r.Width - tw) / 2, r.Top + pad + topH, tw, r.Height - 2 * pad - topH - (string.IsNullOrWhiteSpace(label) ? 0 : labelSize * 1.7f));
                labelY = r.Bottom - pad - labelSize * 1.2f; valueY = r.Top + pad;
            }
            else
            {
                var th2 = Math.Min(r.Height * 0.34f, 44);
                track = new RectangleF(r.Left + pad, r.Bottom - pad - th2, r.Width - 2 * pad, th2);
                labelY = r.Top + pad; valueY = r.Top + pad;
            }
            var rad = Math.Min(Math.Min(track.Width, track.Height) / 2, 12);

            double? level = null; var muted = false;
            if (t.Target != "tablet" && Server is not null) (level, muted) = Server.SliderState(t);
            if (_slideTile == t && _slideValue is { } sv) { level = sv; muted = false; }
            var ratio = (float)Math.Clamp(level ?? 0, 0, 1);
            var red = Deck.Accent;
            using (var tp = Rounded(track, rad)) using (var tb = new SolidBrush(CardPaint.Styled(th) ? Color.FromArgb(36, textColor) : Ui.Mix(tile, bg(th), 0.55f))) g.FillPath(tb, tp);
            var fillR = vertical
                ? new RectangleF(track.Left, track.Bottom - track.Height * ratio, track.Width, track.Height * ratio)
                : new RectangleF(track.Left, track.Top, track.Width * ratio, track.Height);
            var fillColor = accent ?? Deck.Cyan;
            if (muted) fillColor = Ui.Mix(fillColor, Ui.ParseColor(th.SubText) ?? Deck.Muted, 0.7f);
            if (ratio > 0.001f) using (var fp = Rounded(fillR, Math.Min(rad, Math.Min(fillR.Width, fillR.Height) / 2))) using (var fb2 = new SolidBrush(fillColor)) g.FillPath(fb2, fp);
            _sliderTracks[t.Id] = (track, vertical);
            var nf = new StringFormat(fmt) { Alignment = vertical ? StringAlignment.Center : StringAlignment.Far };

            var isz = Math.Max(labelSize * 1.2f, 18);
            var btnR = isz * 0.95f;
            var valueText = level is { } lv ? ((int)(lv * 100)).ToString() : "—";
            var vw = g.MeasureString(valueText, labelFont).Width;
            if (vertical) valueY = r.Top + pad + Math.Max(labelSize, 22) - labelSize;
            var vr = new RectangleF(r.Left + pad + (vertical ? btnR + 4 : 0), valueY, r.Width - 2 * pad, labelSize * 1.4f);
            using (var valueBrush = new SolidBrush(level is not null && !muted ? textColor : Ui.ParseColor(th.SubText) ?? Deck.Muted))
                g.DrawString(valueText, labelFont, valueBrush, vr, nf);
            var cxB = vertical ? r.Left + r.Width / 2 + btnR + 4 - vw / 2 - 8 - btnR : r.Right - pad - vw - 8 - btnR;
            var cyB = valueY + labelSize * 0.7f;
            if (t.Target != "tablet")
            {
                using (var bb = new SolidBrush(muted ? Ui.Mix(tile, red, 0.3f) : Ui.Mix(tile, Ui.ParseColor(th.Text) ?? Deck.Ink, 0.1f))) g.FillEllipse(bb, cxB - btnR, cyB - btnR, btnR * 2, btnR * 2);
                using (var bp = new Pen(muted ? red : Ui.Mix(Ui.ParseColor(th.TileBorder) ?? Deck.Border, Ui.ParseColor(th.Text) ?? Deck.Ink, 0.15f), 1)) g.DrawEllipse(bp, cxB - btnR, cyB - btnR, btnR * 2, btnR * 2);
                _muteButtons[t.Id] = new RectangleF(cxB - btnR, cyB - btnR, btnR * 2, btnR * 2);
            }
            var gs = isz * 0.72f;
            var glyph = t.Target == "tablet" ? "glyph:E706" : t.Target == "mic" ? (muted ? "glyph:EC54" : "glyph:E720") : (muted ? "glyph:E74F" : "glyph:E767");
            var spk = IconRenderer.Render(glyph, Math.Max(8, (int)(gs * s)), t.Target == "tablet" ? th.SubText : muted ? Ui.Hex(red) : th.Text);
            if (spk is not null) using (var im = Image.FromStream(new MemoryStream(spk))) g.DrawImage(im, cxB - gs / 2, cyB - gs / 2, gs, gs);
            if (label is not null)
            {
                var lf = new StringFormat(fmt) { Alignment = vertical ? StringAlignment.Center : StringAlignment.Near };
                _textAt = new RectangleF(r.Left + pad, labelY, r.Width - 2 * pad - (vertical ? 0 : 40), labelSize * 1.4f);
                g.DrawString(label, labelFont, textBrush, new RectangleF(r.Left + pad, labelY, r.Width - 2 * pad - (vertical ? 0 : 40), labelSize * 1.4f), lf);
            }
            icon?.Dispose();
            return;
        }

        var place = t.Look?.Icon?.Place;
        var align = t.Look?.Text?.Align;
        if ((place ?? align) is not null && hasText)
        {
            Placed(g, t, r, icon, iconPx, label!, r.Height > 90 ? subText : null, place, align, labelSize, labelFont, subFont, textBrush, subBrush, fmt);
            icon?.Dispose();
            PageMark(g, t, r, fill);
            return;
        }

        var horizontal = t.W >= 2 && t.H == 1 && icon is not null && hasText;
        if (horizontal)
        {
            var ix = r.Left + r.Height * 0.22f;
            _iconAt = new RectangleF(ix, r.Top + (r.Height - iconPx) / 2, iconPx, iconPx);
            g.DrawImage(icon!, _iconAt);
            var tx = ix + iconPx + r.Height * 0.18f;
            var lines = subText is null ? 1 : 2;
            var lineH = labelSize * 1.25f;
            var ty = r.Top + r.Height / 2 - lines * lineH / 2;
            fmt.Alignment = StringAlignment.Near;
            _textAt = new RectangleF(tx, ty, r.Right - tx - 8, lines * lineH);
            g.DrawString(label, labelFont, textBrush, new RectangleF(tx, ty, r.Right - tx - 8, lineH), fmt);
            if (subText is not null) g.DrawString(subText, subFont, subBrush, new RectangleF(tx, ty + lineH, r.Right - tx - 8, lineH), fmt);
        }
        else
        {
            var labelH = hasText ? labelSize * 1.3f : 0;
            var subH = subText is not null && r.Height > 90 ? labelSize * 1.1f : 0;
            var gap = icon is not null && hasText ? r.Height * 0.08f : 0;
            var total = (icon is null ? 0 : iconPx) + gap + labelH + subH;
            var y = r.Top + (r.Height - total) / 2;
            if (icon is not null)
            {
                _iconAt = new RectangleF(r.Left + (r.Width - iconPx) / 2, y, iconPx, iconPx);
                g.DrawImage(icon, _iconAt);
                y += iconPx + gap;
            }
            if (hasText) _textAt = new RectangleF(r.Left + 6, y, r.Width - 12, labelH + subH);
            if (hasText) g.DrawString(label, labelFont, textBrush, new RectangleF(r.Left + 6, y, r.Width - 12, labelH), fmt);
            if (subH > 0) g.DrawString(subText, subFont, subBrush, new RectangleF(r.Left + 6, y + labelH, r.Width - 12, subH), fmt);
        }
        icon?.Dispose();
        PageMark(g, t, r, fill);
    }

    // Simgenin yeri ya da yazının hizası seçilmiş düğme. Tabletteki karşılığı DeckView.kt içinde aynı adla.
    void Placed(Graphics g, Tile t, RectangleF r, Image? icon, int iconPx, string label, string? sub, string? place, string? align,
        float labelSize, Font labelFont, Font subFont, Brush textBrush, Brush subBrush, StringFormat fmt)
    {
        var row = t.W >= 2 && t.H == 1;
        place = icon is null ? "top" : place ?? (row ? "left" : "top");
        if (place is "left" or "right")
        {
            var pad = row ? r.Height * 0.22f : 12;
            var gap = row ? r.Height * 0.18f : 8;
            float ix = place == "left" ? r.Left + pad : r.Right - pad - iconPx, x = place == "left" ? ix + iconPx + gap : r.Left + pad;
            var w = (place == "left" ? r.Right - Math.Min(pad, 12) : ix - gap) - x;
            var lineH = labelSize * 1.25f;
            var h = lineH * (sub is null ? 1 : 2);
            var y = r.Top + (r.Height - h) / 2;
            _iconAt = new RectangleF(ix, r.Top + (r.Height - iconPx) / 2, iconPx, iconPx);
            _textAt = new RectangleF(x, y, w, h);
            fmt.Alignment = align switch { "center" => StringAlignment.Center, "right" => StringAlignment.Far, _ => StringAlignment.Near };
            g.DrawImage(icon!, _iconAt);
            g.DrawString(label, labelFont, textBrush, new RectangleF(x, y, w, lineH), fmt);
            if (sub is not null) g.DrawString(sub, subFont, subBrush, new RectangleF(x, y + lineH, w, lineH), fmt);
            return;
        }
        float labelH = labelSize * 1.3f, subH = sub is null ? 0 : labelSize * 1.1f, space = icon is null ? 0 : r.Height * 0.08f, side = align is "left" or "right" ? 12 : 6;
        var iconH = icon is null ? 0 : iconPx;
        var top = r.Top + (r.Height - iconH - space - labelH - subH) / 2;
        float textY = place == "bottom" ? top : top + iconH + space, iconY = place == "bottom" ? top + labelH + subH + space : top;
        fmt.Alignment = align switch { "left" => StringAlignment.Near, "right" => StringAlignment.Far, _ => StringAlignment.Center };
        if (icon is not null)
        {
            var ix = align switch { "left" => r.Left + side, "right" => r.Right - side - iconPx, _ => r.Left + (r.Width - iconPx) / 2 };
            _iconAt = new RectangleF(ix, iconY, iconPx, iconPx);
            g.DrawImage(icon, _iconAt);
        }
        _textAt = new RectangleF(r.Left + side, textY, r.Width - 2 * side, labelH + subH);
        g.DrawString(label, labelFont, textBrush, new RectangleF(r.Left + side, textY, r.Width - 2 * side, labelH), fmt);
        if (sub is not null) g.DrawString(sub, subFont, subBrush, new RectangleF(r.Left + side, textY + labelH, r.Width - 2 * side, subH), fmt);
    }

    static void PageMark(Graphics g, Tile t, RectangleF r, Color fill)
    {
        if (t.Action?.Type is "page" or "folder")
        {
            using var mark = new SolidBrush(Ui.Mix(fill, Deck.Cyan, 0.8f));
            g.FillEllipse(mark, r.Right - 14, r.Top + 8, 6, 6);
        }
    }

    Bitmap? GifFrame(string path, int w, int h, bool cover)
    {
        if (Server?.Assets.PreviewGif(path, w, h, cover) is not { } g || g.Frames.Count == 0) return null;
        var total = g.Delays.Sum();
        if (total <= 0) return g.Frames[0];
        var e = (int)(Environment.TickCount64 % total);
        for (var i = 0; i < g.Frames.Count; i++) { if (e < g.Delays[i]) return g.Frames[i]; e -= g.Delays[i]; }
        return g.Frames[0];
    }

    static Color bg(Theme th) => Ui.ParseColor(th.Background) ?? Deck.Bg;

    static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var p = new GraphicsPath();
        if (d <= 0.5f) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (PlayMode) { PlayDown(e); return; }
        Focus();
        if (Page is null) return;
        var d = ToDevice(e.Location);
        _mouseCell = CellAt(Page, d);

        if (e.Button == MouseButtons.Right)
        {
            var hit = TileAt(Page, d);
            if (hit is not null) Selected = hit;
            ContextMenuAt?.Invoke(e.Location, _mouseCell);
            return;
        }
        if (e.Button != MouseButtons.Left) return;

        if (_selected is not null && Page.Tiles.Contains(_selected) && HandleRect(Page, _selected).Contains(d))
        {
            _drag = DragMode.Resize;
            _ghost = new Rectangle(_selected.X, _selected.Y, _selected.W, _selected.H);
            _ghostValid = true;
            return;
        }
        var t = TileAt(Page, d);
        _pressCell = t is null ? EmptyCellAt(d) : null;
        Selected = t;
        if (t is not null)
        {
            _drag = DragMode.Move;
            _dragStartCell = _mouseCell;
            _ghost = new Rectangle(t.X, t.Y, t.W, t.H);
            _ghostValid = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (PlayMode) { PlayMove(e); return; }
        if (Page is null) return;
        var d = ToDevice(e.Location);
        if (_drag == DragMode.None)
        {
            var overHandle = _selected is not null && Page.Tiles.Contains(_selected) && HandleRect(Page, _selected).Contains(d);
            var over = TileAt(Page, d);
            var cellAt = over is null ? EmptyCellAt(d) : null;
            if (cellAt != _hoverCell) { _hoverCell = cellAt; Invalidate(); }
            Cursor = overHandle ? Cursors.SizeNWSE : over is not null ? Cursors.SizeAll : cellAt is not null ? Cursors.Hand : Cursors.Default;
            Tip(over is not null && Badge(Page, over).Contains(d) ? Missing?.Invoke(over) ?? "" : "");
            return;
        }
        var cell = CellAt(Page, d);
        var t = _selected!;
        _ghost = _drag == DragMode.Move
            ? new Rectangle(t.X + cell.X - _dragStartCell.X, t.Y + cell.Y - _dragStartCell.Y, t.W, t.H)
            : new Rectangle(t.X, t.Y, Math.Max(1, cell.X - t.X + 1), Math.Max(1, cell.Y - t.Y + 1));
        _ghostValid = Fits(Page, _ghost, t);
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (PlayMode) { PlayUp(e); return; }
        if (e.Button == MouseButtons.Left && _pressCell is { } pc && Page is not null)
        {
            _pressCell = null;
            _drag = DragMode.None;
            if (EmptyCellAt(ToDevice(e.Location)) == pc) EmptyCellClicked?.Invoke(pc);
            return;
        }
        if (_drag == DragMode.None || Page is null || _selected is null) { _drag = DragMode.None; return; }
        var t = _selected;
        var changed = _ghost != new Rectangle(t.X, t.Y, t.W, t.H);
        if (_ghostValid && changed)
        {
            BeforeChange?.Invoke(_drag == DragMode.Move ? T("Move") : T("Resize"));
            t.X = _ghost.X; t.Y = _ghost.Y; t.W = _ghost.Width; t.H = _ghost.Height;
            _drag = DragMode.None;
            Changed?.Invoke();
        }
        _drag = DragMode.None;
        Invalidate();
        SelectionChanged?.Invoke();
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(keyData);

    Tile? _pressTile, _tapTile;
    bool _held;
    System.Windows.Forms.Timer? _holdTimer, _tapTimer;

    static bool Pressable(Tile t) => !t.IsLive && t.Kind is null or "button" or "toggle";

    public event Action<Tile, double>? Slid;
    public event Action<Tile, string, double>? MediaCommand;
    public event Action<Tile>? TimerFinished;

    Tile? _mediaTile, _timerTile;
    MediaPreview.Hit? _mediaHit;

    MediaPreview.Hit? MediaHitAt(Tile t, PointF d) =>
        MediaPreview.Hits.TryGetValue(t.Id, out var hits) ? hits.LastOrDefault(h => h.Area.Contains(d)) : null;

    public bool TickTimers() => Page is not null && WidgetPreview.TickTimers(Page.Tiles.Where(t => t.Kind == "timer"), t => TimerFinished?.Invoke(t));

    public event Action<Tile>? SlideMuteClicked;

    readonly Dictionary<string, (RectangleF Track, bool Vertical)> _sliderTracks = new();
    readonly Dictionary<string, RectangleF> _muteButtons = new();
    Tile? _slideTile;
    double? _slideValue;
    long _slideSentAt;

    double SlideValueAt(Tile t, PointF d)
    {
        if (!_sliderTracks.TryGetValue(t.Id, out var tr)) return 0;
        var v = tr.Vertical ? (tr.Track.Bottom - d.Y) / Math.Max(1, tr.Track.Height) : (d.X - tr.Track.Left) / Math.Max(1, tr.Track.Width);
        return Math.Round(Math.Clamp(v, 0, 1), 2);
    }

    void SlideTo(Tile t, PointF d, bool final)
    {
        _slideValue = DeckServer.SnapSlider(SlideValueAt(t, d));
        Invalidate();
        var now = Environment.TickCount64;
        if (final || now - _slideSentAt > 40) { _slideSentAt = now; Slid?.Invoke(t, _slideValue.Value); }
    }

    void PlayDown(MouseEventArgs e)
    {
        if (Page is null) return;
        var d0 = ToDevice(e.Location);
        var t = TileAt(Page, d0);
        if (t is { Kind: "slider" } && t.Target != "tablet" && e.Button == MouseButtons.Left)
        {
            if (_muteButtons.TryGetValue(t.Id, out var mb) && RectangleF.Inflate(mb, 4, 4).Contains(d0)) { SlideMuteClicked?.Invoke(t); Invalidate(); return; }
            _slideTile = t;
            Capture = true;
            SlideTo(t, d0, final: false);
            return;
        }
        if (t is { Kind: "media" } && e.Button == MouseButtons.Left)
        {
            if (MediaHitAt(t, d0) is { } hit) { _mediaTile = t; _mediaHit = hit; Capture = true; }
            return;
        }
        if (t is { Kind: "timer" } && e.Button == MouseButtons.Left) { _timerTile = t; Capture = true; return; }
        if (e.Button == MouseButtons.Left && ZoneAt(t, d0) is { } zone) { _zoneDown = (t!, zone); Capture = true; Invalidate(); return; }
        if (t is null || !Pressable(t)) return;
        if (e.Button == MouseButtons.Right)
        {
            if (t.Hold is not null) Pressed?.Invoke(t, "hold");
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        _pressTile = t;
        _held = false;
        Capture = true;
        if (t.Hold is not null)
        {
            _holdTimer ??= new System.Windows.Forms.Timer { Interval = 450 };
            _holdTimer.Tick -= OnHoldTick;
            _holdTimer.Tick += OnHoldTick;
            _holdTimer.Stop(); _holdTimer.Start();
        }
        Invalidate();
    }

    void OnHoldTick(object? sender, EventArgs e)
    {
        _holdTimer!.Stop();
        if (_pressTile is not { } t) return;
        _held = true;
        _pressTile = null;
        Invalidate();
        Pressed?.Invoke(t, "hold");
    }

    void PlayMove(MouseEventArgs e)
    {
        if (Page is null) return;
        if (_slideTile is { } st) { SlideTo(st, ToDevice(e.Location), final: false); return; }
        var t = TileAt(Page, ToDevice(e.Location));
        var d = ToDevice(e.Location);
        var hand = t is not null && (Pressable(t) || t.Kind is "timer" || t.Kind == "slider" && t.Target != "tablet" || t.Kind == "media" && MediaHitAt(t, d) is not null || ZoneAt(t, d) is not null);
        Cursor = hand ? Cursors.Hand : Cursors.Default;
        if (_pressTile is not null && t != _pressTile) { _holdTimer?.Stop(); _pressTile = null; Invalidate(); }
    }

    void PlayUp(MouseEventArgs e)
    {
        if (_slideTile is { } st)
        {
            SlideTo(st, ToDevice(e.Location), final: true);
            Capture = false;

            var tile = st;
            _ = Task.Delay(600).ContinueWith(_ => { if (_slideTile == tile) { _slideTile = null; _slideValue = null; } try { BeginInvoke(Invalidate); } catch { } });
            return;
        }
        if (_mediaTile is { } mt && _mediaHit is { } mh)
        {
            _mediaTile = null; _mediaHit = null; Capture = false;
            var up = ToDevice(e.Location);
            if (!RectangleF.Inflate(mh.Area, 6, 6).Contains(up)) return;
            var v = 0.0;
            if (mh.Cmd == "seek" && mh.X1 > mh.X0)
            {
                var dur = Server?.Media.Get(mt.Media?.App?.Trim() ?? "")?.Dur ?? 0;
                v = Math.Clamp((up.X - mh.X0) / (mh.X1 - mh.X0), 0, 1) * dur;
            }
            MediaCommand?.Invoke(mt, mh.Cmd, v);
            return;
        }
        if (_zoneDown is { } down)
        {
            _zoneDown = null; Capture = false;
            Invalidate();
            if (RectangleF.Inflate(down.Zone.Area, 6, 6).Contains(ToDevice(e.Location))) ZonePressed?.Invoke(down.Tile, down.Zone);
            return;
        }
        if (_timerTile is { } tt)
        {
            _timerTile = null; Capture = false;
            if (Page is null || TileAt(Page, ToDevice(e.Location)) != tt) return;
            WidgetPreview.TimerAction(tt, WidgetPreview.TimerHit(tt, CellRect(Page, tt.X, tt.Y, tt.W, tt.H), ToDevice(e.Location)));
            Invalidate();
            return;
        }
        _holdTimer?.Stop();
        Capture = false;
        var t = _pressTile;
        _pressTile = null;
        Invalidate();
        if (t is null || _held || Page is null || TileAt(Page, ToDevice(e.Location)) != t) return;
        if (t.Double is null) { Pressed?.Invoke(t, "tap"); return; }
        if (_tapTile == t)
        {
            _tapTimer?.Stop();
            _tapTile = null;
            Pressed?.Invoke(t, "double");
            return;
        }
        if (_tapTile is { } other) { _tapTimer?.Stop(); _tapTile = null; Pressed?.Invoke(other, "tap"); }
        _tapTile = t;
        _tapTimer ??= new System.Windows.Forms.Timer { Interval = 280 };
        _tapTimer.Tick -= OnTapTick;
        _tapTimer.Tick += OnTapTick;
        _tapTimer.Stop(); _tapTimer.Start();
    }

    void OnTapTick(object? sender, EventArgs e)
    {
        _tapTimer!.Stop();
        if (_tapTile is not { } t) return;
        _tapTile = null;
        Pressed?.Invoke(t, "tap");
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverCell is not null) { _hoverCell = null; Invalidate(); }
        if (PlayMode && _pressTile is not null && !Capture) { _holdTimer?.Stop(); _pressTile = null; Invalidate(); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _holdTimer?.Dispose(); _tapTimer?.Dispose(); _flashTimer?.Dispose(); _tip.Dispose(); }
        base.Dispose(disposing);
    }
}
