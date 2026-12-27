using System.ComponentModel;
using System.Drawing.Drawing2D;
using MyDeck.Server.Core;

namespace MyDeck.Server.Editor;

/// <summary>"Bu kart ne yapsın?" listesi: üstte arama, solda bölümler, sağda işler.</summary>
sealed class JobList : Panel
{
    readonly Label _title;
    readonly ModernTextBox _search;
    readonly CatList _cats;
    readonly JobView _view;
    readonly DeckServer _server;
    List<Job> _all = new();
    Func<Job, bool> _allow = _ => true;
    string _cat = "sound";
    string? _current;

    public event Action<Job>? Picked;
    /// <summary>Üstünde durulan iş; boş gelirse deneme biter.</summary>
    public event Action<Job?>? Hovered;
    public event Action? Cancelled;
    public event Action? ConnectDiscord;

    public JobList(DeckServer server, DeckCanvas canvas)
    {
        _server = server;
        Visible = false;
        BackColor = Ui.Panel;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

        _title = new Label { Font = new Font("Segoe UI Semibold", 12f), ForeColor = Ui.Ink, AutoSize = true, Location = new Point(18, 14) };
        var close = ModernButton.Icon(Fx.I.Close, T("Close (Esc)"));
        close.Click += (_, _) => Cancelled?.Invoke();
        _search = (ModernTextBox)Ui.TextBox();
        // Liste açılınca imleç bu kutuda; ipucu yazmaya başlayana kadar yine de görünsün.
        _search.HandleCreated += (_, _) => SendMessage(_search.Handle, 0x1501, 1, T("Search: microphone, clock, spotify…"));
        _search.Location = new Point(18, 50);
        _search.TextChanged += (_, _) => Fill();
        _search.KeyDown += (_, e) =>
        {
            if (e.KeyCode is Keys.Down or Keys.Up) { _view!.Step(e.KeyCode == Keys.Down ? 1 : -1); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Enter) { _view!.PickCurrent(); e.SuppressKeyPress = true; }
        };
        _cats = new CatList();
        _cats.Picked += c => { _cat = c; if (_search.Text.Length > 0) _search.Text = ""; else Fill(); };
        _view = new JobView(canvas);
        _view.Hovered += j => Hovered?.Invoke(j);
        _view.Picked += j => { if (j.Id == "connect") ConnectDiscord?.Invoke(); else Picked?.Invoke(j); };
        Controls.AddRange(new Control[] { _title, close, _search, _cats, _view });

        Layout += (_, _) =>
        {
            close.Location = new Point(Width - close.Width - 12, 10);
            _search.Width = Width - 36;
            _cats.SetBounds(8, 100, 168, Height - 108);
            _view.SetBounds(178, 98, Width - 180, Height - 100);
        };
    }

    public void Open(string title, string cat, string? current, Func<Job, bool> allow)
    {
        _title.Text = title;
        (_cat, _current, _allow) = (cat, current, allow);
        _all = Jobs.All(_server);
        _search.Text = "";
        _view.Forget();
        Fill();
        Visible = true;
        BringToFront();
        _search.Focus();
        if (Programs.ListAsync() is { IsCompleted: false } t)
            t.ContinueWith(_ => { try { BeginInvoke(() => { if (Visible) Fill(keep: true); }); } catch (InvalidOperationException) { } });
    }

    public void Reload() { _all = Jobs.All(_server); Fill(keep: true); }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern IntPtr SendMessage(IntPtr hwnd, int msg, nint w, string text);

    static bool Match(string q, params string[] where) =>
        q.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => where.Any(s =>
            L.Culture.CompareInfo.IndexOf(s, w, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0));

    void Fill(bool keep = false)
    {
        var q = _search.Text.Trim();
        var jobs = _all.Where(_allow).ToList();
        var cats = Jobs.Cats.Where(c => jobs.Any(j => j.Cat == c.Id && !j.OnlySearch) || c.Id == "discord").ToList();
        if (cats.All(c => c.Id != _cat)) _cat = cats[0].Id;
        _cats.Display(cats, q.Length > 0 ? null : _cat);
        var rows = new List<(string? Head, Job? Job)>();
        var programs = _allow(new Job { Id = "run", Cat = "prog", Name = "", Glyph = "", Make = () => new() }) ? Programs.Ready : new List<Job>();
        void Section(string? head, IEnumerable<Job> items)
        {
            var l = items.ToList();
            if (l.Count == 0) return;
            if (head is not null) rows.Add((head, null));
            rows.AddRange(l.Select(j => ((string?)null, (Job?)j)));
        }
        if (q.Length > 0)
        {
            foreach (var c in Jobs.Cats) Section(c.Name, jobs.Where(j => j.Cat == c.Id && Match(q, j.Name, j.Desc, j.Words, c.Name)));
            Section(T("Your programs"), programs.Where(j => Match(q, j.Name)));
        }
        else
        {
            if (_cat == "discord" && ConnectRow() is { } row) rows.Add((null, row));
            Section(null, jobs.Where(j => j.Cat == _cat && !j.OnlySearch));
            if (_cat == "prog") Section(T("Your programs"), programs);
        }
        _view.Display(rows, _current, keep);
    }

    Job? ConnectRow()
    {
        var s = _server.Discord.State;
        if (s is DiscordState.Connected or DiscordState.Keys or DiscordState.DiscordClosed) return null;
        return new Job { Id = "connect", Cat = "discord", Name = T("Connect to Discord"), Glyph = "E703", Desc = T("Needed once, so the tiles can show your microphone and channel") };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Ui.Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var body = Fx.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 14)) using (var fill = new SolidBrush(BackColor)) g.FillPath(fill, body);
        using var line = new Pen(Ui.Border);
        g.DrawLine(line, 0, 97, Width, 97);
        g.DrawLine(line, 177, 97, 177, Height);
        using var p = Fx.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 14);
        using var edge = new Pen(Ui.Mix(Ui.Border, Ui.Ink, 0.15f), 1.6f);
        g.DrawPath(edge, p);
    }

    sealed class CatList : Control
    {
        List<(string Id, string Name, string Glyph)> _items = new();
        string? _sel;
        int _hover = -1;
        public event Action<string>? Picked;

        public CatList()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Ui.Panel; Cursor = Cursors.Hand; TabStop = true;
            AccessibleName = T("Sections");
        }

        public void Display(List<(string, string, string)> items, string? sel) { _items = items; _sel = sel; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            for (var i = 0; i < _items.Count; i++)
            {
                var r = new Rectangle(0, i * 38, Width - 4, 36);
                var on = _items[i].Id == _sel;
                if (on || i == _hover)
                {
                    using var p = Fx.Round(r, 8);
                    using var b = new SolidBrush(on ? Ui.Field : Ui.Card);
                    g.FillPath(b, p);
                }
                if (on && Focused && ShowFocusCues) using (var p = Fx.Round(RectangleF.Inflate(r, -1, -1), 8)) using (var pen = new Pen(Ui.Cyan)) g.DrawPath(pen, p);
                Fx.Glyph(g, char.ConvertFromUtf32(Convert.ToInt32(_items[i].Glyph, 16)), 15, on ? Ui.Cyan : Ui.Muted, new RectangleF(8, r.Y, 20, r.Height));
                TextRenderer.DrawText(g, _items[i].Name, Ui.Body, new Rectangle(36, r.Y, Width - 42, r.Height), on ? Ui.Ink : Ui.Ink2,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); var h = e.Y / 38 < _items.Count ? e.Y / 38 : -1; if (h != _hover) { _hover = h; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = -1; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Y >= 0 && e.Y / 38 < _items.Count) Picked?.Invoke(_items[e.Y / 38].Id); }
        protected override bool IsInputKey(Keys k) => k is Keys.Up or Keys.Down || base.IsInputKey(k);
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode is not (Keys.Up or Keys.Down) || _items.Count == 0) return;
            var i = Math.Clamp(_items.FindIndex(x => x.Id == _sel) + (e.KeyCode == Keys.Down ? 1 : -1), 0, _items.Count - 1);
            Picked?.Invoke(_items[i].Id);
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    }
}

/// <summary>İşlerin listesi. Bilgi gösteren kartlar küçük resimleriyle ikişer ikişer durur.</summary>
sealed class JobView : Control
{
    const int RowH = 52, HeadH = 32, ThumbH = 132, Pad = 10;
    readonly DeckCanvas _canvas;
    readonly Dictionary<string, Image?> _icons = new();
    readonly HashSet<string> _asked = new();
    readonly Dictionary<string, Bitmap> _thumbs = new();
    List<(string? Head, Job? Job)> _rows = new();
    readonly List<Rectangle> _at = new();
    string? _current;
    int _height, _scroll, _sel = -1, _dragFrom = -1, _dragScroll;

    public event Action<Job>? Picked;
    public event Action<Job?>? Hovered;

    public JobView(DeckCanvas canvas)
    {
        _canvas = canvas;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Ui.Panel; TabStop = true;
        AccessibleName = T("Jobs");
    }

    public void Forget()
    {
        foreach (var b in _thumbs.Values) b.Dispose();
        _thumbs.Clear();
    }

    public void Display(List<(string?, Job?)> rows, string? current, bool keep)
    {
        _rows = rows; _current = current;
        if (!keep) { _scroll = 0; _sel = -1; Hovered?.Invoke(null); }
        else if (_sel >= rows.Count) _sel = -1;
        Arrange();
    }

    static bool Gallery(Job j) => j.Cat == "info";

    void Arrange()
    {
        _at.Clear();
        var y = 6; var col = 0;
        var w = Width - 2 * Pad - 6;
        var half = (w - 8) / 2;
        foreach (var (_, job) in _rows)
        {
            if (job is not null && Gallery(job))
            {
                _at.Add(new Rectangle(Pad + col * (half + 8), y + 4, half, ThumbH));
                if (col == 1) { y += ThumbH + 8; col = 0; } else col = 1;
                continue;
            }
            if (col == 1) { y += ThumbH + 8; col = 0; }
            var h = job is null ? HeadH : RowH;
            _at.Add(new Rectangle(Pad, y, w, h));
            y += h;
        }
        if (col == 1) y += ThumbH + 8;
        _height = y + 12;
        _scroll = Math.Clamp(_scroll, 0, MaxScroll);
        Invalidate();
    }

    int MaxScroll => Math.Max(0, _height - Height);
    protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(); }

    Image? IconOf(Job j)
    {
        if (j.Icon is not { } path || path.StartsWith("glyph:")) return null;
        if (_icons.TryGetValue(path, out var img)) return img;
        if (_asked.Add(path))
            Task.Run(() => IconRenderer.Render(path, 24, "#FFFFFF")).ContinueWith(t =>
            {
                try
                {
                    BeginInvoke(() =>
                    {
                        _icons[path] = t.IsCompletedSuccessfully && t.Result is { } png ? Image.FromStream(new MemoryStream(png)) : null;
                        Invalidate();
                    });
                }
                catch (InvalidOperationException) { _asked.Remove(path); }
            });
        return null;
    }

    /// <summary>İşin örnek kartı. Boyutu, sayfaya konunca alacağı boyutla aynıdır.</summary>
    Bitmap Thumb(Job j, Size size)
    {
        var key = $"{j.Id}|{size.Width}";
        if (_thumbs.TryGetValue(key, out var bmp)) return bmp;
        bmp = new Bitmap(size.Width, size.Height);
        using var g = Graphics.FromImage(bmp);
        _canvas.PaintBackdrop(g, new Rectangle(Point.Empty, size), 2.2f);
        var (tw, th) = j.Sizes.FirstOrDefault(s => s.W <= 3, (W: 1, H: 1));
        var t = new Tile { Id = "ornek-" + j.Id, Kind = j.Kind, W = tw, H = th, Label = j.Label };
        j.Setup?.Invoke(t);
        var page = new Page { Id = "ornek", Name = "", Cols = 5, Rows = 3, Shape = "square" };
        _canvas.PaintTile(g, t, new RectangleF(8, 6, size.Width - 16, size.Height - 12), false, page);
        return _thumbs[key] = bmp;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        const TextFormatFlags F = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        if (_rows.Count == 0)
        {
            TextRenderer.DrawText(g, T("Nothing found. Try a shorter word or pick a section on the left."), Ui.Body, new Rectangle(18, 18, Width - 36, 60), Ui.Muted,
                TextFormatFlags.WordBreak | TextFormatFlags.Left);
            return;
        }
        for (var i = 0; i < _rows.Count; i++)
        {
            var r = _at[i]; r.Y -= _scroll;
            if (r.Bottom < 0 || r.Top > Height) continue;
            var (head, job) = _rows[i];
            if (job is null) { TextRenderer.DrawText(g, head, Ui.Small, new Rectangle(r.X + 6, r.Y + 8, r.Width, r.Height - 8), Ui.Muted, F); continue; }
            var gallery = Gallery(job);
            var current = !job.Program && job.Id == _current;
            using (var p = Fx.Round(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - (gallery ? 1 : 3)), 10))
            {
                if (gallery || i == _sel) using (var b = new SolidBrush(Ui.Card)) g.FillPath(b, p);
                if (current || gallery || i == _sel) using (var pen = new Pen(current || (gallery && i == _sel) ? Ui.Cyan : Ui.Border, current ? 1.5f : 1)) g.DrawPath(pen, p);
            }
            if (gallery)
            {
                g.DrawImageUnscaled(Thumb(job, new Size(r.Width - 14, 90)), r.X + 7, r.Y + 7);
                TextRenderer.DrawText(g, job.Name, Ui.Strong, new Rectangle(r.X + 9, r.Y + 99, r.Width - 16, 28), Ui.Ink, F);
                continue;
            }
            var ib = new RectangleF(r.X + 8, r.Y + 7, 36, 36);
            using (var p = Fx.Round(ib, 9)) using (var b = new SolidBrush(Ui.Field)) g.FillPath(b, p);
            if (IconOf(job) is { } img) g.DrawImage(img, ib.X + 6, ib.Y + 6, 24, 24);
            else Fx.Glyph(g, char.ConvertFromUtf32(Convert.ToInt32(job.Glyph, 16)), 17, Ui.Ink, ib);
            var x = r.X + 56; var room = r.Right - x - 8;
            if (job.Desc.Length == 0) TextRenderer.DrawText(g, job.Name, Ui.Strong, new Rectangle(x, r.Y, room, r.Height - 2), Ui.Ink, F);
            else
            {
                TextRenderer.DrawText(g, job.Name, Ui.Strong, new Rectangle(x, r.Y + 6, room, 20), Ui.Ink, F);
                TextRenderer.DrawText(g, job.Desc, Ui.Small, new Rectangle(x, r.Y + 25, room, 18), Ui.Muted, F);
            }
        }
        if (MaxScroll > 0)
        {
            using var p = Fx.Round(Bar(), 2.5f);
            using var b = new SolidBrush(Ui.Mix(Ui.Border, Ui.Ink, _dragFrom >= 0 ? 0.35f : 0.15f));
            g.FillPath(b, p);
        }
    }

    RectangleF Bar()
    {
        var h = Math.Max(30f, Height * (float)Height / _height);
        return new RectangleF(Width - 7, 2 + (Height - h - 4) * _scroll / Math.Max(1, MaxScroll), 5, h);
    }

    void ScrollTo(int y) { var v = Math.Clamp(y, 0, MaxScroll); if (v != _scroll) { _scroll = v; Invalidate(); } }

    int Hit(Point p) { for (var i = 0; i < _rows.Count; i++) { var r = _at[i]; r.Y -= _scroll; if (_rows[i].Job is not null && r.Contains(p)) return i; } return -1; }

    void Select(int i)
    {
        if (i == _sel) return;
        _sel = i;
        Invalidate();
        Hovered?.Invoke(i < 0 ? null : _rows[i].Job);
    }

    public void Step(int step)
    {
        if (_rows.All(r => r.Job is null)) return;
        var i = _sel;
        do i += step; while (i >= 0 && i < _rows.Count && _rows[i].Job is null);
        if (i < 0 || i >= _rows.Count) return;
        Select(i);
        var r = _at[i];
        if (r.Top < _scroll) ScrollTo(r.Top - 34); else if (r.Bottom > _scroll + Height) ScrollTo(r.Bottom - Height + 8);
    }

    public void PickCurrent()
    {
        var i = _sel >= 0 ? _sel : _rows.FindIndex(r => r.Job is not null);
        if (i >= 0) Picked?.Invoke(_rows[i].Job!);
    }

    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); ScrollTo(_scroll - e.Delta * RowH / 60); Select(Hit(e.Location)); }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragFrom >= 0) { ScrollTo(_dragScroll + (int)((e.Y - _dragFrom) * MaxScroll / Math.Max(1, Height - Bar().Height - 4))); return; }
        var i = Hit(e.Location);
        Cursor = i >= 0 ? Cursors.Hand : Cursors.Default;
        Select(i);
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Select(-1); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || MaxScroll == 0 || e.X < Width - 12) return;
        if (!Bar().Contains(Width - 5, e.Y)) ScrollTo((int)((e.Y - Bar().Height / 2) / Math.Max(1, Height - Bar().Height) * MaxScroll));
        _dragFrom = e.Y; _dragScroll = _scroll; Capture = true;
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_dragFrom >= 0) { _dragFrom = -1; Capture = false; Invalidate(); return; }
        if (e.Button == MouseButtons.Left && Hit(e.Location) is var i and >= 0) Picked?.Invoke(_rows[i].Job!);
    }
    protected override bool IsInputKey(Keys k) => k is Keys.Up or Keys.Down or Keys.Enter || base.IsInputKey(k);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Up or Keys.Down) Step(e.KeyCode == Keys.Down ? 1 : -1);
        else if (e.KeyCode == Keys.Enter) PickCurrent();
    }

    protected override void Dispose(bool d)
    {
        if (d) { Forget(); foreach (var i in _icons.Values) i?.Dispose(); }
        base.Dispose(d);
    }
}
