using System.ComponentModel;
using System.Drawing.Drawing2D;
using MyDeck.Server.Core;

namespace MyDeck.Server.Editor;

/// <summary>"Yeni eklenti": adını yaz, ne göstereceğini seç, çalışan bir örnek klasör hazırlansın.</summary>
sealed class NewPluginDialog : DarkForm
{
    readonly KindGrid _kinds;
    readonly TextBox _name = Ui.TextBox();
    /// <summary>Oluşturulan eklentinin kimliği.</summary>
    public string? Made { get; private set; }

    public NewPluginDialog(DeckServer server)
    {
        Text = T("New plugin");
        BackColor = Ui.Panel; ForeColor = Ui.Ink; Font = Ui.Body;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(760, 536);

        Controls.Add(new Label { Text = T("New plugin"), Font = Ui.Title, AutoSize = true, Location = new Point(22, 16) });
        Controls.Add(new Label { Text = T("MyDeck prepares a small working plugin. You change its script to show what you want."), ForeColor = Ui.Muted, AutoSize = true, Location = new Point(24, 50) });
        Controls.Add(new Label { Text = T("Name"), ForeColor = Ui.Muted, Font = Ui.Small, AutoSize = true, Location = new Point(24, 84) });
        (_name.Width, _name.Location, _name.PlaceholderText, _name.MaxLength, _name.AccessibleName) = (340, new Point(24, 104), T("e.g. My server"), 40, T("Name"));
        Controls.Add(_name);
        Controls.Add(new Label { Text = T("What should it do?"), ForeColor = Ui.Muted, Font = Ui.Small, AutoSize = true, Location = new Point(24, 150) });
        _kinds = new KindGrid(server.CurrentProfile.Theme) { Location = new Point(24, 172), Size = new Size(712, 290) };
        Controls.Add(_kinds);

        var ok = Ui.Button(T("Create"), primary: true, width: 120);
        var no = Ui.Button(T("Cancel"), width: 100);
        no.DialogResult = DialogResult.Cancel;
        ok.Location = new Point(ClientSize.Width - 24 - ok.Width, 484);
        no.Location = new Point(ok.Left - 8 - no.Width, 484);
        ok.Enabled = false;
        _name.TextChanged += (_, _) => ok.Enabled = _name.Text.Trim().Length > 0;
        ok.Click += (_, _) =>
        {
            try { Made = PluginStarter.Create(server.Plugins, _name.Text, _kinds.Kind); DialogResult = DialogResult.OK; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, T("The plugin couldn't be created: {0}", ex.Message), T("New plugin"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        Controls.Add(ok); Controls.Add(no);
        AcceptButton = ok; CancelButton = no;
        Shown += (_, _) => _name.Focus();
    }
}

/// <summary>Seçilebilecek düzenler, her biri küçük bir kart olarak çizilmiş.</summary>
sealed class KindGrid : Control
{
    static readonly (string Kind, string Name, string Sample)[] Kinds =
    {
        ("number", T("One value"), "{\"value\":\"128 GB\",\"sub\":\"C:\",\"percent\":0.62}"),
        ("values", T("Several values"), "{\"layout\":\"values\",\"items\":[{\"name\":\"C:\",\"percent\":0.72},{\"name\":\"D:\",\"percent\":0.91,\"state\":\"warn\"}]}"),
        ("list", T("A list"), ""),
        ("graph", T("Graph"), ""),
        ("status", T("Status lights"), ""),
        ("image", T("Picture"), ""),
        ("summary", T("Summary"), "{\"layout\":\"summary\",\"state\":\"good\",\"items\":[{\"name\":\"CPU\",\"percent\":0.23},{\"name\":\"RAM\",\"percent\":0.61}]}"),
        ("action", T("Does a job when pressed"), ""),
    };

    readonly Theme _theme;
    readonly PluginValue?[] _values;
    int _sel, _hot = -1;

    [Browsable(false)] public string Kind => Kinds[_sel].Kind;

    public KindGrid(Theme theme)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        (_theme, TabStop, Cursor, AccessibleName) = (theme, true, Cursors.Hand, T("What should it do?"));
        _values = Kinds.Select(k => Sample(k.Kind, k.Sample)).ToArray();
    }

    static PluginValue? Sample(string kind, string json)
    {
        if (kind == "action") return null;
        var past = new PluginHistory();
        if (kind == "graph")
        {
            foreach (var n in new[] { 21, 24, 19, 28, 25, 40, 27, 22, 30, 24, 21 }) PluginHost.Parse($"{{\"layout\":\"graph\",\"number\":{n},\"unit\":\"ms\"}}", "", past, null);
            json = "{\"layout\":\"graph\",\"number\":24,\"unit\":\"ms\"}";
        }
        if (kind == "list") json = System.Text.Json.JsonSerializer.Serialize(new { layout = "list", items = new[] { new { name = T("Pay the bill"), value = "14:20" }, new { name = T("Water the plants"), value = "18:00" } } });
        if (kind == "status") json = System.Text.Json.JsonSerializer.Serialize(new { layout = "status", items = new[] { new { name = "Immich", state = "good", value = T("Running") }, new { name = "Jellyfin", state = "bad", value = T("Closed") } } });
        if (kind != "image") return PluginHost.Parse(json, "", past, null);
        var file = Path.Combine(Path.GetTempPath(), "mydeck-sample.png");
        try
        {
            using (var b = new Bitmap(360, 180))
            {
                using (var g = Graphics.FromImage(b))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var sky = new LinearGradientBrush(new Rectangle(0, 0, 360, 180), Color.FromArgb(62, 84, 128), Color.FromArgb(240, 160, 112), 90f)) g.FillRectangle(sky, 0, 0, 360, 180);
                    using (var sun = new SolidBrush(Color.FromArgb(255, 226, 170))) g.FillEllipse(sun, 236, 62, 46, 46);
                    using (var far = new SolidBrush(Color.FromArgb(58, 66, 92))) g.FillPolygon(far, new Point[] { new(0, 150), new(90, 70), new(170, 140), new(250, 88), new(360, 156), new(360, 180), new(0, 180) });
                    using (var near = new SolidBrush(Color.FromArgb(26, 32, 46))) g.FillPolygon(near, new Point[] { new(0, 180), new(0, 160), new(120, 142), new(260, 164), new(360, 150), new(360, 180) });
                }
                b.Save(file);
            }
            return PluginHost.Parse(System.Text.Json.JsonSerializer.Serialize(new { layout = "image", image = file }), "", past, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException) { return null; }
        finally { try { File.Delete(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    }

    RectangleF Cell(int i) { var w = (Width - 3 * 10 - 2) / 4f; var h = (Height - 10 - 2) / 2f; return new(1 + i % 4 * (w + 10), 1 + i / 4 * (h + 10), w, h); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Ui.Panel);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        for (var i = 0; i < Kinds.Length; i++)
        {
            var r = Cell(i);
            using (var p = Fx.Round(r, 12))
            {
                using (var b = new SolidBrush(i == _hot ? Ui.Field : Ui.Card)) g.FillPath(b, p);
                using (var pen = new Pen(i == _sel ? Ui.Cyan : Ui.Border, i == _sel ? 2 : 1)) g.DrawPath(pen, p);
            }
            // Kart tabletteki gibi 2×1 ölçüsünde çizilip küçültülür
            var area = new RectangleF(r.X + 8, r.Y + 8, r.Width - 16, r.Height - 42);
            var (w, h) = (300f, 300f * area.Height / area.Width);
            var st = g.Save();
            g.TranslateTransform(area.X, area.Y);
            g.ScaleTransform(area.Width / w, area.Width / w);
            WidgetPreview.Sample(g, _values[i], Kinds[i].Kind == "action" ? T("Copy the date") : "", new RectangleF(0, 0, w, h), _theme);
            g.Restore(st);
            TextRenderer.DrawText(g, Kinds[i].Name, i == _sel ? Ui.Strong : Ui.Body, new Rectangle((int)r.X + 6, (int)r.Bottom - 32, (int)r.Width - 12, 28), i == _sel ? Ui.Cyan : Ui.Ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        if (Focused && ShowFocusCues) using (var p = Fx.Round(RectangleF.Inflate(Cell(_sel), -4, -4), 9)) using (var pen = new Pen(Ui.Cyan)) g.DrawPath(pen, p);
    }

    internal void Pick(int i) { if (i < 0 || i >= Kinds.Length || i == _sel) return; _sel = i; Invalidate(); }
    int Hit(Point p) => Enumerable.Range(0, Kinds.Length).Where(i => Cell(i).Contains(p)).DefaultIfEmpty(-1).First();
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); var h = Hit(e.Location); if (h != _hot) { _hot = h; Invalidate(); } }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hot = -1; Invalidate(); }
    protected override void OnMouseClick(MouseEventArgs e) { base.OnMouseClick(e); Focus(); Pick(Hit(e.Location)); }
    protected override bool IsInputKey(Keys k) => k is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(k);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        Pick(_sel + (e.KeyCode switch { Keys.Left => -1, Keys.Right => 1, Keys.Up => -4, Keys.Down => 4, _ => 0 }));
    }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}
