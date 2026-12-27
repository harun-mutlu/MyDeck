using System.ComponentModel;
using System.Drawing.Drawing2D;
using MyDeck.Server.Core;

namespace MyDeck.Server.Editor;

/// <summary>Panelin tepesindeki büyük kart. Aç / kapa kartlarında iki hal yan yana durur.</summary>
sealed class TileStage : Control
{
    readonly DeckCanvas _canvas;
    readonly ToolTip _tip = new() { InitialDelay = 300 };
    Tile? _tile;
    string[]? _states;
    bool _on;
    readonly RectangleF[] _tiles = new RectangleF[2], _caps = new RectangleF[2];
    (RectangleF Icon, RectangleF Text) _hot;
    string _over = "";

    public event Action<bool>? StatePicked;
    public event Action? IconClicked, TextClicked;

    public TileStage(DeckCanvas canvas)
    {
        _canvas = canvas;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Dock = DockStyle.Top;
        Height = 216;
        BackColor = Ui.Bg;
        AccessibleName = T("Tile preview");
    }

    /// <summary>states boşsa kartın tek hali çizilir.</summary>
    public void Display(Tile? tile, string[]? states, bool on)
    {
        _tile = tile; _states = states; _on = on && states is not null;
        TabStop = states is not null;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        _canvas.PaintBackdrop(g, ClientRectangle);
        using (var line = new Pen(Ui.Border)) g.DrawLine(line, 0, Height - 1, Width, Height - 1);
        if (_tile is not { } t) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var size = _canvas.TileSize(t);
        var two = _states is not null;
        var n = two ? 2 : 1;
        var maxW = two ? (Width - 52) / 2f : Width - 60;
        var k = Math.Min(Math.Min(maxW / size.Width, (two ? 140 : 176) / size.Height), 1.15f);
        var (w, h) = (size.Width * k, size.Height * k);
        var x = (Width - n * w - (n - 1) * 18) / 2;
        var y = (Height - h - (two ? 33 : 0)) / 2;
        for (var i = 0; i < n; i++)
        {
            var r = _tiles[i] = new RectangleF(x + i * (w + 18), y, w, h);
            var spots = _canvas.PaintTile(g, t, r, i == 1);
            var active = !two || (i == 1) == _on;
            if (active) _hot = spots;
            if (!two) continue;
            if (active)
            {
                using var ring = Fx.Round(RectangleF.Inflate(r, 3, 3), (_canvas.Profile is { } pr ? TileLook.RadiusOf(t, pr.Theme) : 16) * k + 3);
                using var pen = new Pen(Ui.Cyan, 2.5f);
                g.DrawPath(pen, ring);
            }
            var tw = Math.Min(TextRenderer.MeasureText(_states![i], Ui.Small).Width + 18, w + 16);
            var c = _caps[i] = new RectangleF(r.X + (w - tw) / 2, r.Bottom + 10, tw, 24);
            using (var p = Fx.Round(c, 8))
            using (var b = new SolidBrush(Color.FromArgb(217, Ui.Bg)))
            using (var pen = new Pen(active ? Ui.Cyan : Ui.Border))
            {
                g.FillPath(b, p);
                g.DrawPath(pen, p);
            }
            TextRenderer.DrawText(g, _states[i], Ui.Small, Rectangle.Round(c), active ? Ui.Cyan : Ui.Ink2,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        var spot = _over == "icon" ? _hot.Icon : _over == "text" ? _hot.Text : default;
        if (!spot.IsEmpty)
        {
            using var p = Fx.Round(RectangleF.Inflate(spot, 5, 4), 8);
            using var pen = new Pen(Ui.Cyan, 1.6f) { DashStyle = DashStyle.Dash };
            g.DrawPath(pen, p);
        }
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -4, -4));
    }

    string Hit(Point p) => RectangleF.Inflate(_hot.Icon, 5, 4).Contains(p) ? "icon" : RectangleF.Inflate(_hot.Text, 5, 4).Contains(p) ? "text" : OtherState(p) is not null ? "state" : "";

    bool? OtherState(Point p)
    {
        if (_states is null) return null;
        var i = _on ? 0 : 1;
        return _tiles[i].Contains(p) || _caps[i].Contains(p) ? i == 1 : null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var h = Hit(e.Location);
        if (h == _over) return;
        _over = h;
        Cursor = h.Length > 0 ? Cursors.Hand : Cursors.Default;
        _tip.SetToolTip(this, h switch { "icon" => T("Change the icon"), "text" => T("Change the text"), "state" => T("Edit this state"), _ => "" });
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _over = ""; Invalidate(); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left) return;
        if (OtherState(e.Location) is { } s) { StatePicked?.Invoke(s); return; }
        switch (Hit(e.Location)) { case "icon": IconClicked?.Invoke(); break; case "text": TextClicked?.Invoke(); break; }
    }

    protected override bool IsInputKey(Keys k) => k is Keys.Left or Keys.Right || base.IsInputKey(k);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_states is not null && e.KeyCode is Keys.Left or Keys.Right) StatePicked?.Invoke(e.KeyCode == Keys.Right);
    }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void Dispose(bool d) { if (d) _tip.Dispose(); base.Dispose(d); }
}

/// <summary>"Dokun: Tuşlara bas, Ctrl + S, Değiştir" satırı. Half ise yalnız artı işaretli küçük düğme.</summary>
sealed class SlotRow : Control
{
    string _when = "", _title = "", _detail = "", _link = "", _glyph = Fx.I.Add;
    Image? _icon;
    bool _warn, _line, _hover;

    [DefaultValue(false)] public bool Half { get; init; }

    public SlotRow()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Height = 48;
        Margin = Padding.Empty;
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.PushButton;
    }

    public void Fill(string when, string? title, string detail, bool warn, string link, string? glyph, Image? icon, bool line)
    {
        _when = when; _title = title ?? ""; _detail = detail; _warn = warn; _link = link;
        _glyph = glyph is null ? Fx.I.Add : char.ConvertFromUtf32(Convert.ToInt32(glyph, 16));
        if (!ReferenceEquals(_icon, icon)) _icon?.Dispose();
        _icon = icon; _line = line;
        AccessibleName = $"{when}: {title} {detail}";
        Invalidate();
    }

    public string TitleText => _title;
    public string DetailText => _detail;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent is { BackColor.A: 255 } p ? p.BackColor : Ui.Card);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (_hover || (Focused && ShowFocusCues))
        {
            using var hp = Fx.Round(new RectangleF(2, 2, Width - 4, Height - 4), 9);
            if (_hover) using (var b = new SolidBrush(Ui.Field)) g.FillPath(b, hp);
            if (Focused && ShowFocusCues) using (var pen = new Pen(Ui.Cyan, 1.5f)) g.DrawPath(pen, hp);
        }
        if (_line) using (var pen = new Pen(Ui.Border)) g.DrawLine(pen, 0, 0, Width, 0);
        const TextFormatFlags F = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        if (Half)
        {
            var w = TextRenderer.MeasureText(_when, Ui.Small).Width;
            var x0 = Math.Max(6, (Width - w - 22) / 2);
            Fx.Glyph(g, Fx.I.Add, 12, _hover ? Ui.Ink : Ui.Muted, new RectangleF(x0, 0, 16, Height));
            TextRenderer.DrawText(g, _when, Ui.Small, new Rectangle(x0 + 22, 0, Width - x0 - 24, Height), _hover ? Ui.Ink : Ui.Muted, F);
            return;
        }
        TextRenderer.DrawText(g, _when, Ui.Small, new Rectangle(12, 0, 72, Height), Ui.Muted, F);
        var x = 86;
        if (_icon is not null) g.DrawImage(_icon, x, (Height - 20) / 2, 20, 20);
        else Fx.Glyph(g, _glyph, 17, _title.Length == 0 ? Ui.Muted : Ui.Ink, new RectangleF(x - 2, 0, 24, Height));
        x += 30;
        var lw = _link.Length == 0 ? 0 : TextRenderer.MeasureText(_link, Ui.Small).Width;
        var room = Width - x - lw - 14;
        if (_detail.Length == 0) TextRenderer.DrawText(g, _title, Ui.Strong, new Rectangle(x, 0, room, Height), Ui.Ink, F);
        else
        {
            TextRenderer.DrawText(g, _title, Ui.Strong, new Rectangle(x, 6, room, 19), Ui.Ink, F);
            TextRenderer.DrawText(g, _detail, Ui.Small, new Rectangle(x, 24, room, 18), _warn ? Ui.Warn : Ui.Muted, F);
        }
        if (lw > 0) TextRenderer.DrawText(g, _link, Ui.Small, new Rectangle(Width - lw - 10, 0, lw + 4, Height), Ui.Cyan, F);
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Enter or Keys.Space) { e.SuppressKeyPress = true; OnClick(EventArgs.Empty); }
    }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void Dispose(bool d) { if (d) _icon?.Dispose(); base.Dispose(d); }
}

/// <summary>Tek sıra renk: temanın rengi, sekiz hazır renk ve istediğin renk.</summary>
sealed class ColorRow : Control
{
    static readonly string[] Ready = { "#4ADE80", "#3CC8F0", "#8B98FF", "#B06BFF", "#FF3D5A", "#FF8A3D", "#FFC36B", "#E6F4EA" };
    readonly List<string> _colors = new(Ready);
    readonly ToolTip _tip = new() { InitialDelay = 300 };
    string? _value;
    Theme _theme = new();
    int _hover = -1;

    /// <summary>Boş gelirse temanın rengi seçilmiştir.</summary>
    public event Action<string?>? Picked;
    public event Action? Other;

    /// <summary>Boş bırakılamayan renklerde baştaki "temanın rengi" karesi gösterilmez.</summary>
    [DefaultValue(false)] public bool NoEmpty { get; init; }
    [DefaultValue(null)] public string? EmptyTip { get; init; }
    internal string? Value => _value;

    public ColorRow()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Height = 36;
        Margin = Padding.Empty;
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleName = T("Color");
    }

    public void Display(string? value, Theme theme)
    {
        _value = value; _theme = theme;
        _colors.Clear();
        _colors.AddRange(Ready);
        if (value is not null && !Ready.Contains(value, StringComparer.OrdinalIgnoreCase)) { _colors.Insert(0, value); _colors.RemoveAt(8); }
        Invalidate();
    }

    RectangleF Cell(int i)
    {
        var s = Math.Min(28f, (Width - 6 - 9 * 5) / 10f);
        var gap = Math.Min(7f, (Width - 6 - 10 * s) / 9);
        if (NoEmpty) i--;
        return new RectangleF(3 + i * (s + gap), (Height - s) / 2, s, s);
    }

    int Current => _value is null ? 0 : 1 + _colors.FindIndex(c => c.Equals(_value, StringComparison.OrdinalIgnoreCase));

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Fx.ClearToParent(this, g);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        for (var i = 0; i < 10; i++)
        {
            if (i == 0 && NoEmpty) continue;
            var r = Cell(i);
            using var path = Fx.Round(r, 8);
            if (i == 0)
            {
                using var b = new SolidBrush(Ui.ParseColor(_theme.Tile) ?? Deck.Card);
                g.FillPath(b, path);
                using var slash = new Pen(Ui.ParseColor(_theme.SubText) ?? Deck.Muted, 2.4f);
                g.DrawLine(slash, r.X + 7, r.Bottom - 7, r.Right - 7, r.Y + 7);
            }
            else if (i == 9)
            {
                using var brush = new PathGradientBrush(path)
                {
                    CenterColor = Color.White,
                    SurroundColors = path.PathPoints.Select((_, n) => Rainbow(n / (float)path.PointCount)).ToArray(),
                };
                g.FillPath(brush, path);
            }
            else using (var b = new SolidBrush(Ui.ParseColor(_colors[i - 1]) ?? Ui.Card)) g.FillPath(b, path);
            using (var edge = new Pen(Color.FromArgb(i == _hover ? 120 : 46, Color.White))) g.DrawPath(edge, path);
            if (i != Current) continue;
            using var ring = Fx.Round(RectangleF.Inflate(r, 2.5f, 2.5f), 10);
            using var pen = new Pen(Ui.Ink, 1.8f);
            g.DrawPath(pen, ring);
        }
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
    }

    static Color Rainbow(float t)
    {
        var h = t * 6;
        var x = (int)(255 * (1 - Math.Abs(h % 2 - 1)));
        return (int)h switch { 0 => Color.FromArgb(255, x, 60), 1 => Color.FromArgb(x, 255, 60), 2 => Color.FromArgb(60, 255, x), 3 => Color.FromArgb(60, x, 255), 4 => Color.FromArgb(x, 60, 255), _ => Color.FromArgb(255, 60, x) };
    }

    int Hit(Point p) { for (var i = NoEmpty ? 1 : 0; i < 10; i++) if (RectangleF.Inflate(Cell(i), 2, 4).Contains(p)) return i; return -1; }

    void Pick(int i) { if (i == 0) Picked?.Invoke(null); else if (i == 9) Other?.Invoke(); else if (i > 0) Picked?.Invoke(_colors[i - 1]); }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var h = Hit(e.Location);
        if (h == _hover) return;
        _hover = h;
        _tip.SetToolTip(this, h switch { < 0 => "", 0 => EmptyTip ?? T("The theme's color"), 9 => T("Another color"), _ => _colors[h - 1] });
        Invalidate();
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = -1; Invalidate(); }
    protected override void OnMouseClick(MouseEventArgs e) { base.OnMouseClick(e); Focus(); Pick(Hit(e.Location)); }
    protected override bool IsInputKey(Keys k) => k is Keys.Left or Keys.Right || base.IsInputKey(k);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Left or Keys.Right) Pick(Math.Clamp(Current + (e.KeyCode == Keys.Right ? 1 : -1), NoEmpty ? 1 : 0, 8));
        else if (e.KeyCode == Keys.Enter) Other?.Invoke();
    }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void Dispose(bool d) { if (d) _tip.Dispose(); base.Dispose(d); }
}
