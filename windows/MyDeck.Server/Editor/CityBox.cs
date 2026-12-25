using System.Net.Http;
using MyDeck.Server.Core;

namespace MyDeck.Server.Editor;

/// <summary>Yazdıkça şehir öneren kutu. Şehir bütün hava durumu kartları için ortaktır.</summary>
sealed class CityBox : FlowLayoutPanel
{
    readonly DeckServer _server;
    readonly ModernTextBox _box;
    readonly Label _status;
    readonly System.Windows.Forms.Timer _wait = new() { Interval = 250 };
    readonly SuggestList _list = new();
    CancellationTokenSource? _search;
    bool _filling;

    public event Action? Picked;

    public CityBox(DeckServer server, int width)
    {
        _server = server;
        FlowDirection = FlowDirection.TopDown;
        WrapContents = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Margin = new Padding(0);
        BackColor = Color.Transparent;

        _box = new ModernTextBox { Width = width, PlaceholderText = T("Start typing a city…") };
        _status = new Label { ForeColor = Ui.Muted, Font = Ui.Small, AutoSize = true, MaximumSize = new Size(width, 0), Margin = new Padding(0, 4, 0, 4) };
        Controls.Add(_box);
        Controls.Add(_status);
        ShowSaved();

        _box.TextChanged += (_, _) => { if (!_filling) Typed(); };
        _box.GotFocus += (_, _) => BeginInvoke(_box.SelectAll);
        _box.LostFocus += (_, _) => { Stop(); ShowSaved(); };
        // Enter ve Esc öneri açıkken pencereyi kapatmasın.
        _box.PreviewKeyDown += (_, e) => { if (Busy && e.KeyCode is Keys.Enter or Keys.Escape or Keys.Up or Keys.Down) e.IsInputKey = true; };
        _box.KeyDown += OnKey;
        _wait.Tick += async (_, _) => { _wait.Stop(); await Search(); };
        _list.Chosen += Pick;
    }

    bool Busy => _list.Visible || _wait.Enabled || _search is not null;

    /// <summary>Kutuda her zaman kayıtlı şehir yazar; yarım kalan yazı burada silinir.</summary>
    public void ShowSaved()
    {
        var s = AppSettings.Current;
        Fill(s.WeatherLat is null ? "" : s.WeatherCity ?? "");
        Say(s.WeatherLat is null ? T("Not set. Weather tiles stay empty until you pick a city.") : T("Data from Open-Meteo."), Ui.Muted);
    }

    void Fill(string text) { _filling = true; _box.Text = text; _filling = false; }
    void Say(string text, Color color) { _status.ForeColor = color; _status.Text = text; }

    void Stop()
    {
        _wait.Stop();
        _search?.Cancel();
        _search = null;
        _list.Hide();
    }

    void Typed()
    {
        Stop();
        if (_box.Text.Trim().Length < CitySearch.MinLength) { Say(T("Type at least {0} letters.", CitySearch.MinLength), Ui.Muted); return; }
        Say(T("Searching…"), Ui.Muted);
        _wait.Start();
    }

    async Task Search()
    {
        var mine = _search = new CancellationTokenSource();
        try
        {
            var places = await CitySearch.FindAsync(_box.Text.Trim(), mine.Token);
            if (_search != mine || IsDisposed) return;
            if (places.Count == 0) { Say(T("No city found with that name."), Ui.Muted); return; }
            Say(T("Pick one from the list."), Ui.Muted);
            _list.Open(_box.Parent!, places);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            if (_search == mine && !IsDisposed) Say(T("Couldn't search. Is the PC online?"), Ui.Bad);
        }
        finally { if (_search == mine) _search = null; }
    }

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (!Busy) return;
        switch (e.KeyCode)
        {
            case Keys.Down: _list.Step(1); break;
            case Keys.Up: _list.Step(-1); break;
            case Keys.Enter: _list.Choose(); break;
            case Keys.Escape: Stop(); ShowSaved(); break;
            default: return;
        }
        e.Handled = e.SuppressKeyPress = true;
    }

    void Pick(Place p)
    {
        Stop();
        var s = AppSettings.Current;
        s.WeatherCity = p.Name;
        s.WeatherLat = p.Lat;
        s.WeatherLon = p.Lon;
        AppSettings.Save();
        Fill(p.Name);
        Say(T("Saved: {0}. Data from Open-Meteo.", p.Detail.Length > 0 ? $"{p.Name}, {p.Detail}" : p.Name), Ui.Good);
        _server.Weather.Refresh();
        Picked?.Invoke();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { Stop(); _wait.Dispose(); _list.Dispose(); }
        base.Dispose(disposing);
    }
}

/// <summary>Kutunun altında açılan öneri listesi. Odağı almaz, yazmaya devam edilir.</summary>
sealed class SuggestList : Form
{
    List<Place> _places = new();
    int _index;
    readonly List<Control> _follows = new();

    public event Action<Place>? Chosen;

    public SuggestList()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Ui.Card;
        DoubleBuffered = true;
        Cursor = Cursors.Hand;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x00000080; p.ClassStyle |= 0x00020000; return p; }
    }

    protected override void WndProc(ref Message m)
    {
        // WM_MOUSEACTIVATE: tıklanınca da odak yazı kutusunda kalsın
        if (m.Msg == 0x21) { m.Result = 3; return; }
        base.WndProc(ref m);
    }

    int Row => Font.Height * 2 + 14;

    public void Open(Control under, List<Place> places)
    {
        _places = places;
        _index = 0;
        Font = Ui.Body;
        Bounds = PlaceUnder(under.RectangleToScreen(under.ClientRectangle), Screen.FromControl(under).WorkingArea);
        if (!Visible)
        {
            // Kutu kaydırılır ya da pencere taşınırsa liste havada kalmasın.
            for (var c = under; c is not null; c = c.Parent) { c.LocationChanged += Close; _follows.Add(c); }
            var over = under.FindForm();
            if (over is not null) over.Deactivate += Close;
            Show(over);
        }
        Invalidate();
    }

    Rectangle PlaceUnder(Rectangle box, Rectangle screen)
    {
        var h = _places.Count * Row + 8;
        var y = box.Bottom + 4;
        if (y + h > screen.Bottom) y = box.Top - 4 - h;
        return new Rectangle(box.Left, y, box.Width, h);
    }

    void Close(object? sender, EventArgs e) => Hide();

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) return;
        foreach (var c in _follows) { c.LocationChanged -= Close; if (c is Form f) f.Deactivate -= Close; }
        _follows.Clear();
    }

    public void Step(int by)
    {
        if (_places.Count == 0) return;
        _index = (_index + by + _places.Count) % _places.Count;
        Invalidate();
    }

    public void Choose() { if (Visible && _index < _places.Count) Chosen?.Invoke(_places[_index]); }

    int At(int y) => Math.Clamp((y - 4) / Row, 0, _places.Count - 1);

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); var i = At(e.Y); if (i != _index) { _index = i; Invalidate(); } }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (e.Button == MouseButtons.Left) { _index = At(e.Y); Choose(); } }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Ui.Card);
        for (var i = 0; i < _places.Count; i++)
        {
            var r = new Rectangle(4, 4 + i * Row, Width - 8, Row);
            if (i == _index)
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using var path = Fx.Round(r, 7);
                using var b = new SolidBrush(Ui.Mix(Ui.Card, Ui.Ink, 0.1f));
                g.FillPath(b, path);
            }
            const TextFormatFlags F = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            var x = r.Left + 10;
            var p = _places[i];
            var h = Ui.Body.Height + (p.Detail.Length > 0 ? Ui.Small.Height + 1 : 0);
            var y = r.Top + (r.Height - h) / 2;
            TextRenderer.DrawText(g, p.Name, Ui.Body, new Rectangle(x, y, r.Width - 20, Ui.Body.Height), Ui.Ink, F);
            if (p.Detail.Length > 0)
                TextRenderer.DrawText(g, p.Detail, Ui.Small, new Rectangle(x, y + Ui.Body.Height + 1, r.Width - 20, Ui.Small.Height), Ui.Muted, F);
        }
        using var pen = new Pen(Ui.Border);
        g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }
}
