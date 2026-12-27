using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Globalization;
using MyDeck.Server.Core;

namespace MyDeck.Server.Editor;

// Sağ paneldeki açılır görünüm bölümleri: yazı, zemin, çerçeve, simge ve eklenti kartlarının içi.
sealed partial class EditorForm
{
    readonly FlowLayoutPanel _lookRows = Ui.Stack();
    /// <summary>Açık duran bölüm; aynı anda yalnız biri açık.</summary>
    string? _lookOpen;
    string _lookShape = "";
    readonly List<LookPart> _lookParts = new();
    Tile? _lookClip;

    sealed record LookPart(string Key, FoldHead Head, LinkText? Reset, Func<Tile, string> Summary);

    static readonly (string? Key, string Name)[] Weights = { ("thin", T("Thin")), (null, T("Normal")), ("bold", T("Bold")) };
    static readonly (string? Key, string Name)[] Aligns = { (null, T("Automatic")), ("left", T("Left")), ("center", T("Center")), ("right", T("Right")) };
    static readonly (string? Key, string Name)[] BackTypes = { (null, T("Like the theme")), ("solid", T("One color")), ("gradient", T("Two colors")), ("image", T("Picture")) };
    static readonly (int? Key, string Name)[] Angles = { (180, T("Down")), (90, T("To the right")), (null, T("Diagonal")) };
    static readonly (string? Key, string Name)[] FrameStyles =
    {
        (null, T("Like the theme")), ("classic", T("Classic")), ("flat", T("Flat")), ("outline", T("Outlined")), ("gloss", T("Glossy glass")), ("frost", T("Frosted glass")), ("shadow", T("Shadow")),
    };
    static readonly (string? Key, string Name)[] Places =
    {
        (null, T("Automatic")), ("top", T("On top")), ("bottom", T("At the bottom")), ("left", T("On the left")), ("right", T("On the right")), ("only", T("Only the icon")),
    };
    static readonly (string? Key, string Name)[] GraphStyles = { (null, T("Filled")), ("line", T("Line")), ("bars", T("Bars")) };
    static readonly (int? Key, string Name)[] Spans = { (null, T("Automatic")), (5, T("{0} min", 5)), (10, T("{0} min", 10)), (30, T("{0} min", 30)) };

    static bool Press(Tile t) => t.Kind is null or "button" or "toggle";
    static bool HasTitle(Tile t) => t.Kind is not ("clock" or "media");
    static bool CanAlign(Tile t) => Press(t) || t.Kind == "clock" && (t.Clock?.Style ?? "digital") == "digital";

    PluginRich? RichOf(Tile t) => t.Kind == "plugin" && t.Plugin is { } s ? _server.Plugins.Value(s)?.Rich : null;

    // Bölümlerin hangi satırlardan oluştuğu; eklentinin bilgisi sonradan gelirse ya da değişirse yeniden kurulur
    string LookShape(Tile t) => RichOf(t) is not { } r ? t.Id + "|" + t.Kind : t.Id + "|" + r.Layout + "|" + r.View(t.Plugin!.View) + "|" + (r.Points is not null) + "|" + string.Join("|", r.Items.Select(i => i.Key + (i.Percent is null ? "" : "%")));

    void LateLook(Tile t)
    {
        if (MoodLine(t) != _moodShown) RefreshRows(t);
        if (KeepLive(t)) FitBody();
        if (!_lookRows.ContainsFocus && LookShape(t) != _lookShape) FillLookRows(t);
    }

    void LookEdit(string key, Action<Tile> change, bool rebuild = false)
    {
        if (_loading || _canvas.Selected is not { } sel) return;
        Edit("look." + key, t => { change(t); t.Look = TileLook.Clean(t.Look); t.Plugin?.Clean(); });
        if (rebuild) FillLookRows(sel); else Summaries(sel);
    }

    void Summaries(Tile t)
    {
        foreach (var p in _lookParts)
        {
            var s = p.Summary(t);
            p.Head.Fill(s.Length > 0 ? s : p.Key == "buttons" ? T("No buttons") : p.Key == "keep" ? T("The last information stays for {0} min", PluginSpec.KeepNormally) : PartOfPlugin(p.Key) ? T("As the plugin gives it") : T("Like the theme"), s.Length > 0, p.Key == _lookOpen);
            if (p.Reset is not null) Show(p.Reset, s.Length > 0);
        }
    }

    static bool PartOfPlugin(string key) => key is "rows" or "limits" or "graph" or "buttons" or "keep";

    void FillLookRows(Tile t)
    {
        var was = _loading;
        _loading = true;
        _lookRows.SuspendLayout();
        foreach (var p in _lookParts) if (p.Reset is not null) Off.Remove(p.Reset);
        _lookParts.Clear();
        Clear(_lookRows);
        _lookShape = LookShape(t);

        if (t.Kind == "plugin" && t.Plugin is not null)
            Part("buttons", T("Buttons"), "E815", ButtonsSummary, b => BuildButtons(b, t), x => { _btnOpen = -1; (x.Plugin!.Buttons, x.Plugin.RowTap, x.Plugin.RowAsk) = (null, null, null); });
        if (RichOf(t) is { } r)
        {
            var view = r.View(t.Plugin!.View);
            if (r.Items.Count > 0) Part("rows", T("What should be shown?"), "E8FD", RowsSummary, b => BuildRows(b, t, r), x => x.Plugin!.Rows = null);
            var limits = r.Layout == "graph" ? new() { (PluginRich.NumberKey, t.Label is { Length: > 0 } l ? l : T("Value")) } : r.Items.Where(i => i.Percent is not null).Select(i => (i.Key, t.Plugin.Rows?.FirstOrDefault(x => x.Key == i.Key)?.Name ?? i.Name)).DistinctBy(i => i.Item1).ToList();
            if (limits.Count > 0) Part("limits", T("When should it warn?"), "E7BA", LimitsSummary, b => BuildLimits(b, t, limits, r.Layout == "graph"), x => x.Plugin!.Limits = null);
            if (r.Layout == "graph" && view != "number" || r.Layout == "summary" && r.Points is not null)
                Part("graph", T("Graph"), "E9D2", GraphSummary, b => BuildGraph(b, t, r.Layout == "graph"), x => x.Plugin!.Graph = null);
        }
        if (t.Kind == "plugin" && t.Plugin is not null && _server.Plugins.Find(t.Plugin.Plugin)?.BuiltIn != true)
            Part("keep", T("If information stops coming"), "E81C", KeepSummary, b => BuildKeep(b, t), x => x.Plugin!.Keep = null);
        Part("text", T("Text"), "E8D2", TextSummary, b => BuildText(b, t), x => { if (x.Look is { } l) l.Text = null; });
        Part("back", T("Background"), "E771", BackSummary, b => BuildBack(b, t), x => { x.Background = null; if (x.Look is { } l) l.Back = null; });
        Part("frame", T("Frame and corners"), "E7FB", FrameSummary, b => BuildFrame(b, t), x => { if (x.Look is { } l) l.Frame = null; });
        if (TileLook.HasIcon(t)) Part("icon", T("Icon"), "E76E", IconSummary, b => BuildIcon(b, t), x => { x.IconColor = null; if (x.Look is { } l) l.Icon = null; });

        var copy = new ModernButton { Text = T("Copy look"), Glyph = Fx.I.Copy, Height = 34, Tag = "flex", Margin = new Padding(0, 0, 6, 0) };
        copy.Click += (_, _) => { if (_canvas.Selected is { } s) { _lookClip = LookOf(s); FillLookRows(s); FitBody(); SetStatus(T("Look copied. You can paste it onto another tile."), Ui.Muted); } };
        var paste = new ModernButton { Text = T("Paste look"), Glyph = Fx.I.Paste, Height = 34, Tag = "flex", Enabled = _lookClip is not null, Margin = Padding.Empty };
        paste.Click += (_, _) => { if (_lookClip is { } c) { Edit("look.paste", x => GiveLook(x, c), refresh: true); SetStatus(T("Look pasted."), Ui.Muted); } };
        var two = Ui.Row();
        two.Margin = new Padding(0, 8, 0, 6);
        two.Controls.AddRange(new Control[] { copy, paste });
        var all = new ModernButton { Text = T("Use this look on every tile of the page"), Height = 34, Margin = Padding.Empty };
        all.Click += (_, _) =>
        {
            if (_page is null || _canvas.Selected is not { } s) return;
            var look = LookOf(s);
            Edit("look.all", _ => { foreach (var x in _page.Tiles) if (x.Id != s.Id) GiveLook(x, look); }, refresh: true);
            SetStatus(T("Used on every tile of the page. You can undo it."), Ui.Muted);
        };
        _lookRows.Controls.Add(two);
        _lookRows.Controls.Add(all);
        Summaries(t);
        Fit(_lookRows, _side.Width - 36);
        _lookRows.ResumeLayout(true);
        _loading = was;
    }

    void Part(string key, string title, string glyph, Func<Tile, string> summary, Action<FlowLayoutPanel> build, Action<Tile> reset)
    {
        var head = new FoldHead(title, char.ConvertFromUtf32(Convert.ToInt32(glyph, 16)));
        head.Click += (_, _) =>
        {
            _lookOpen = _lookOpen == key ? null : key;
            if (_canvas.Selected is not { } t) return;
            FillLookRows(t);
            if (_lookParts.FirstOrDefault(p => p.Key == key) is { } p) { p.Head.Focus(); if (_lookOpen == key) _inspector.Reveal(p.Head.Parent is { } o ? BodyAfter(o, p.Head) : p.Head); _inspector.Reveal(p.Head); }
        };
        _lookRows.Controls.Add(head);
        LinkText? back = null;
        if (_lookOpen == key)
        {
            var body = Ui.Stack();
            body.Padding = new Padding(12, 2, 12, 10);
            build(body);
            back = new LinkText(PartOfPlugin(key) ? T("Back to how it was") : T("Make it like the theme")) { Margin = new Padding(0, 8, 0, 0) };
            back.Click += (_, _) => LookEdit(key + ".reset", reset, rebuild: true);
            body.Controls.Add(back);
            _lookRows.Controls.Add(body);
        }
        _lookParts.Add(new LookPart(key, head, back, summary));
    }

    static Control BodyAfter(Control parent, Control head)
    {
        var i = parent.Controls.GetChildIndex(head) + 1;
        return i < parent.Controls.Count ? parent.Controls[i] : head;
    }

    // ---- Kopyala, yapıştır

    Tile LookOf(Tile t)
    {
        var c = Clone(t);
        if (c.Background is not null) { BackOf(c); c.Look = TileLook.Clean(c.Look); }
        return c;
    }

    void GiveLook(Tile t, Tile from)
    {
        t.Look = Clone(from).Look;
        t.Background = null;
        // Simgesi olmayan karta simge ayarı, başlığı olmayan karta başlık ayarı geçmez. Kartın kendi rengi de yerinde kalır.
        if (TileLook.HasIcon(t)) { if (TileLook.HasIcon(from)) t.IconColor = from.IconColor; }
        else if (t.Look is { } l) l.Icon = null;
        if (!HasTitle(t) && t.Look?.Text is { } x) x.Hide = null;
        t.Look = TileLook.Clean(t.Look);
    }

    // ---- Ayar parçaları

    static TextLook TextOf(Tile t) => (t.Look ??= new()).Text ??= new();
    static FrameLook FrameOf(Tile t) => (t.Look ??= new()).Frame ??= new();
    static IconLook IconLookOf(Tile t) => (t.Look ??= new()).Icon ??= new();
    static RichGraph GraphOf(Tile t) => t.Plugin!.Graph ??= new();

    // Eskiden elle verilmiş zemin rengi ilk değişiklikte yeni ayara geçer
    BackLook BackOf(Tile t)
    {
        var l = t.Look ??= new();
        var b = l.Back ??= new();
        if (t.Background is { } old)
        {
            if (b.Type is null) { (b.Type, b.Color) = ("solid", old); b.Fill ??= ThemeFill; }
            t.Background = null;
        }
        return b;
    }

    int ThemeFill => Wallpaper ? 100 - _profile.Theme.CardGlass : 100;
    bool Wallpaper => !string.IsNullOrWhiteSpace(_profile.Theme.Wallpaper);

    static string BackType(Tile t) => t.Look?.Back?.Type ?? (t.Background is null ? "" : "solid");

    static string Join(params string?[] parts) => string.Join(", ", parts.Where(p => !string.IsNullOrEmpty(p)));
    static string? NameIn<TKey>((TKey Key, string Name)[] list, TKey key) => key is null ? null : Array.Find(list, x => Equals(x.Key, key)).Name;
    static string Percent(int v) => MyDeck.Server.Core.L.Turkish ? "%" + v : v + "%";

    static string TextSummary(Tile t) => t.Look?.Text is not { } x ? "" : Join(x.Hide == true ? T("Hidden") : null, x.Size is { } s ? Percent(s) : null, NameIn(Weights, x.Weight), x.Color, NameIn(Aligns, x.Align));
    static string BackSummary(Tile t) => Join(NameIn(BackTypes, BackType(t) is { Length: > 0 } k ? k : null), t.Look?.Back?.Fill is { } f ? T("Fill {0}", Percent(f)) : null);
    static string FrameSummary(Tile t) => t.Look?.Frame is not { } f ? "" : Join(NameIn(FrameStyles, f.Style), f.Color, f.Line is { } n ? n == 0 ? T("No line") : T("Line {0}", n) : null, f.Radius is { } r ? T("Corner {0}", r) : null);
    static string IconSummary(Tile t) => Join(t.Look?.Icon?.Size is { } s ? Percent(s) : null, NameIn(Places, t.Look?.Icon?.Place), t.IconColor);
    static string RowsSummary(Tile t) => t.Plugin?.Rows is not { } r ? "" : Join(r.Count(x => x.Hide == true) is > 0 and var n ? T("{0} hidden", n) : null, r.Any(x => x.Name is not null) ? T("Renamed") : null) is { Length: > 0 } s ? s : T("Order changed");
    static string LimitsSummary(Tile t) => t.Plugin?.Limits is { Count: > 0 } l ? T("{0} limits", l.Count) : "";
    static string GraphSummary(Tile t) => t.Plugin?.Graph is not { } g ? "" : Join(NameIn(GraphStyles, g.Style), NameIn(Spans, g.Minutes), g.Mean == true ? T("Average") : null, g.Peak is { } p ? p ? T("Highest value") : T("No highest value") : null);

    void Chips<TKey>(FlowLayoutPanel b, string caption, (TKey Key, string Name)[] list, TKey now, Action<TKey> pick)
    {
        b.Controls.Add(Sub(caption));
        var c = new ChipRow(list.Select(x => x.Name).ToArray(), Array.FindIndex(list, x => Equals(x.Key, now))) { AccessibleName = caption };
        c.Picked += i => pick(list[i].Key);
        b.Controls.Add(c);
    }

    void Slide(FlowLayoutPanel b, string caption, int min, int max, int now, string unit, Action<int> set)
    {
        string Say(int v) => unit == "%" ? Percent(v) : v + unit;
        var row = Ui.Row();
        row.Margin = new Padding(0, 10, 0, 0);
        var name = new Label { Text = caption, ForeColor = Ui.Muted, Font = Ui.Small, AutoSize = false, Height = 18, Tag = "flex", Margin = Padding.Empty, AutoEllipsis = true };
        var val = new Label { Text = Say(now), ForeColor = Ui.Ink2, Font = Ui.Small, AutoSize = false, Size = new Size(46, 18), TextAlign = ContentAlignment.TopRight, Margin = Padding.Empty };
        row.Controls.AddRange(new Control[] { name, val });
        var s = new FlatSlider { Minimum = min, Maximum = max, Margin = Padding.Empty, AccessibleName = caption };
        s.Value = now;
        s.ValueChanged += (_, _) => { val.Text = Say(s.Value); set(s.Value); };
        b.Controls.Add(row);
        b.Controls.Add(s);
    }

    void Colors(FlowLayoutPanel b, string caption, string key, string? now, bool canEmpty, Action<Tile, string?> set, string? emptyTip = null)
    {
        b.Controls.Add(Sub(caption));
        var row = new ColorRow { NoEmpty = !canEmpty, EmptyTip = emptyTip ?? T("The theme's color"), AccessibleName = caption };
        row.Display(now, _profile.Theme);
        void Give(string? c) { row.Display(c, _profile.Theme); LookEdit(key, t => set(t, c)); }
        row.Picked += Give;
        row.Other += () =>
        {
            using var dlg = new ColorDialog { FullOpen = true, Color = Ui.ParseColor(row.Value) ?? Ui.Accent };
            if (dlg.ShowDialog(this) == DialogResult.OK) Give(Ui.Hex(dlg.Color));
        };
        b.Controls.Add(row);
    }

    static void Switch(FlowLayoutPanel b, string caption, bool now, Action<bool> set)
    {
        var s = new ModernToggle { Text = caption, Checked = now, Margin = new Padding(0, 10, 0, 0), AccessibleName = caption };
        s.CheckedChanged += (_, _) => set(s.Checked);
        b.Controls.Add(s);
    }

    static Label Sub(string text) { var l = Ui.Caption(text); l.Margin = new Padding(0, 10, 0, 5); return l; }

    void BuildText(FlowLayoutPanel b, Tile t)
    {
        var x = t.Look?.Text;
        if (HasTitle(t)) Switch(b, Press(t) || t.Kind == "slider" ? T("Show the text") : T("Show the title"), x?.Hide != true, on => LookEdit("hide", y => TextOf(y).Hide = on ? null : true));
        var room = _canvas.TileSize(t);
        var most = TileLook.MaxText(t, room.Width, room.Height);
        Slide(b, T("Size"), 90, most, Math.Min(x?.Size ?? 100, most), "%", v => LookEdit("text.size", y => TextOf(y).Size = v));
        if (most < 150) b.Controls.Add(Hint(T("This is the most that fits. Make the tile bigger for larger text.")));
        Chips(b, T("Weight"), Weights, x?.Weight, k => LookEdit("weight", y => TextOf(y).Weight = k));
        Colors(b, T("Text color"), "ink", x?.Color, true, (y, c) => TextOf(y).Color = c);
        if (CanAlign(t)) Chips(b, T("Alignment"), Aligns, x?.Align, k => LookEdit("align", y => TextOf(y).Align = k));
    }

    void BuildBack(FlowLayoutPanel b, Tile t)
    {
        var type = BackType(t);
        var k = t.Look?.Back;
        Chips(b, T("What should the background be?"), BackTypes, type.Length > 0 ? type : null, v =>
        {
            if (v is null) { LookEdit("back.type", y => { var x = BackOf(y); (x.Type, x.Fill) = (null, null); }, rebuild: true); return; }
            if (v == "image" && PickBack(v)) return;
            if (v == "image") { FillLookRows(t); return; }
            LookEdit("back.type", y =>
            {
                var x = BackOf(y);
                x.Type = v;
                x.Color ??= Ui.Hex(x.First);
                if (v == "gradient") x.Color2 ??= Ui.Hex(x.Second);
            }, rebuild: true);
        });
        if (type is "solid" or "gradient") Colors(b, type == "gradient" ? T("First color") : T("Background color"), "back.color", k?.Color ?? t.Background ?? Ui.Hex(new BackLook().First), false, (y, c) => BackOf(y).Color = c);
        if (type == "gradient")
        {
            Colors(b, T("Second color"), "back.color2", k?.Color2 ?? Ui.Hex(new BackLook().Second), false, (y, c) => BackOf(y).Color2 = c);
            Chips(b, T("Direction"), Angles, k?.Angle, v => LookEdit("back.angle", y => BackOf(y).Angle = v));
        }
        if (type == "image")
        {
            b.Controls.Add(Sub(T("The tile's own picture")));
            var row = Ui.Row();
            row.Margin = Padding.Empty;
            var pick = new ModernButton { Text = T("Choose a picture"), Height = 34, Margin = new Padding(0, 0, 8, 0) };
            pick.Width = pick.GetPreferredSize(Size.Empty).Width;
            pick.Click += (_, _) => PickBack("image");
            var name = new Label { Text = Path.GetFileName(k?.Image ?? ""), ForeColor = Ui.Ink2, AutoSize = false, Height = 34, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Tag = "flex", Margin = Padding.Empty };
            row.Controls.AddRange(new Control[] { pick, name });
            b.Controls.Add(row);
            Slide(b, T("Darken"), 0, 80, k?.Dim ?? TileLook.DefaultDim, "%", v => LookEdit("back.dim", y => BackOf(y).Dim = v));
        }
        if (TileLook.StyleOf(t, _profile.Theme) != "frost")
            Slide(b, T("Fill (the lower it is, the more of the page shows)"), 0, 100, k?.Fill ?? (k?.Type is null ? ThemeFill : 100), "%", v => LookEdit("back.fill", y => BackOf(y).Fill = v));
    }

    bool PickBack(string type)
    {
        using var dlg = new OpenFileDialog { Title = T("Choose a picture"), Filter = T("Pictures") + "|*.png;*.jpg;*.jpeg;*.bmp" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return false;
        LookEdit("back.image", y => { var x = BackOf(y); (x.Type, x.Image) = (type, dlg.FileName); }, rebuild: true);
        return true;
    }

    void BuildFrame(FlowLayoutPanel b, Tile t)
    {
        var f = t.Look?.Frame;
        var th = _profile.Theme;
        Chips(b, T("Card style"), FrameStyles, f?.Style, k => LookEdit("style", y => FrameOf(y).Style = k));
        Colors(b, T("Frame color"), "frame.color", f?.Color, true, (y, c) => FrameOf(y).Color = c);
        Slide(b, T("Thickness"), 0, 6, (int)Math.Round(f?.Line ?? th.Line ?? 1), " px", v => LookEdit("frame.line", y => FrameOf(y).Line = v));
        Slide(b, T("Corner rounding"), 0, 48, f?.Radius ?? th.Radius, " px", v => LookEdit("frame.radius", y => FrameOf(y).Radius = v));
    }

    void BuildIcon(FlowLayoutPanel b, Tile t)
    {
        Slide(b, T("Size"), 60, 220, t.Look?.Icon?.Size ?? 100, "%", v => LookEdit("icon.size", y => IconLookOf(y).Size = v));
        Chips(b, T("Where should it be?"), Places, t.Look?.Icon?.Place, k => LookEdit("icon.place", y => IconLookOf(y).Place = k));
        // Program ve resim simgeleri kendi renginde kalır
        if ((t.Icon ?? t.On?.Icon)?.StartsWith("glyph:", StringComparison.OrdinalIgnoreCase) == true)
            Colors(b, T("Icon color"), "icon.color", t.IconColor, true, (y, c) => y.IconColor = c, T("The tile's color"));
    }

    // ---- Eklenti kartının içi

    void BuildRows(FlowLayoutPanel b, Tile t, PluginRich r)
    {
        var given = r.Items.Select(i => i.Key).Distinct().ToList();
        var names = r.Items.DistinctBy(i => i.Key).ToDictionary(i => i.Key, i => i.Name);
        // O an gelmeyen satırların ayarı da saklı kalır, listede görünmez
        var all = (t.Plugin!.Rows ?? new()).DistinctBy(x => x.Key).Select(x => new RichRow { Key = x.Key, Name = x.Name, Hide = x.Hide }).ToList();
        all.AddRange(given.Where(k => all.All(x => x.Key != k)).Select(k => new RichRow { Key = k }).ToList());
        var seen = all.Where(x => given.Contains(x.Key)).ToList();
        List<RichRow>? Made() => all.All(x => x.Hide != true && x.Name is null) && all.Select(x => x.Key).SequenceEqual(given) ? null
            : all.Select(x => new RichRow { Key = x.Key, Name = x.Name, Hide = x.Hide }).ToList();

        for (var i = 0; i < seen.Count; i++)
        {
            var (row, at) = (seen[i], i);
            var line = Ui.Row();
            line.Margin = new Padding(0, 4, 0, 0);
            var hidden = row.Hide == true;
            var eye = ModernButton.Icon(hidden ? "\uED1A" : "\uE7B3", hidden ? T("Show") : T("Hide"), size: 30);
            eye.AccessibleName = $"{names[row.Key]}: {(hidden ? T("Show") : T("Hide"))}";
            eye.Margin = new Padding(0, 3, 4, 0);
            eye.Click += (_, _) => LookEdit("rows.hide", y => { row.Hide = hidden ? null : true; y.Plugin!.Rows = Made(); }, rebuild: true);
            var box = Ui.TextBox();
            (box.Text, box.PlaceholderText, box.Tag, box.Margin, box.AccessibleName) = (row.Name ?? "", names[row.Key], "flex", Padding.Empty, names[row.Key]);
            if (hidden) box.ForeColor = Ui.Muted;
            box.TextChanged += (_, _) => LookEdit("rows.name" + row.Key, y => { row.Name = Empty(box.Text)?.Trim(); y.Plugin!.Rows = Made(); });
            Button Arrow(string glyph, string tip, int step)
            {
                var a = ModernButton.Icon(glyph, tip, size: 28);
                a.Margin = new Padding(2, 4, 0, 0);
                a.Enabled = at + step >= 0 && at + step < seen.Count;
                a.Click += (_, _) => LookEdit("rows.move", y =>
                {
                    var (m, n) = (all.IndexOf(row), all.IndexOf(seen[at + step]));
                    (all[m], all[n]) = (all[n], all[m]);
                    y.Plugin!.Rows = Made();
                }, rebuild: true);
                return a;
            }
            line.Controls.AddRange(new Control[] { eye, box, Arrow("\uE70E", T("Move up"), -1), Arrow("\uE70D", T("Move down"), 1) });
            b.Controls.Add(line);
        }
        b.Controls.Add(Hint(T("To rename a row, type over it.")));
    }

    void BuildLimits(FlowLayoutPanel b, Tile t, List<(string Key, string Name)> rows, bool number)
    {
        var note = Hint(T("Red comes before yellow. Swap the two numbers."));
        note.ForeColor = Ui.ParseColor("#F87171")!.Value;
        bool Wrong(Tile y) => y.Plugin?.Limits?.Values.Any(l => l.Below == true ? l.Warn < l.Bad : l.Warn > l.Bad) == true;
        foreach (var (key, name) in rows)
        {
            var now = t.Plugin?.Limits?.GetValueOrDefault(key);
            var below = now?.Below == true;
            var (dw, db) = number ? (60d, 120d) : (85d, 95d);
            b.Controls.Add(Sub(number ? name : name + " (%)"));
            var line = Ui.Row();
            line.Margin = Padding.Empty;
            var way = new ModernButton { Text = below ? T("below") : T("above"), Height = 34, Width = 92, Padding = new Padding(4, 0, 4, 0), Margin = new Padding(0, 0, 8, 0) };
            ModernButton.SharedTip.SetToolTip(way, T("Warn when the value goes above the limit, or below it?"));
            way.Click += (_, _) => LookEdit("limits.way", y =>
            {
                var d = y.Plugin!.Limits ??= new();
                var l = d.GetValueOrDefault(key);
                d[key] = l is null ? number ? new RichLimit { Warn = db, Bad = dw, Below = true } : new RichLimit { Warn = 15, Bad = 5, Below = true }
                    : new RichLimit { Warn = l.Bad, Bad = l.Warn, Below = l.Below == true ? null : true };
            }, rebuild: true);
            line.Controls.Add(way);
            var boxes = new TextBox[2];
            for (var i = 0; i < 2; i++)
            {
                var dot = new Dot(i == 0 ? Ui.ParseColor("#FBBF24")!.Value : Ui.ParseColor("#F87171")!.Value);
                var box = boxes[i] = Ui.TextBox();
                (box.Tag, box.Margin, box.AccessibleName) = ("flex", new Padding(0, 0, i == 0 ? 8 : 0, 0), name + ": " + (i == 0 ? T("Yellow limit") : T("Red limit")));
                box.PlaceholderText = (i == 0 ? dw : db).ToString(CultureInfo.CurrentCulture);
                if (now is not null) box.Text = (i == 0 ? now.Warn : now.Bad).ToString("0.##", MyDeck.Server.Core.L.Culture);
                line.Controls.Add(dot);
                line.Controls.Add(box);
            }
            foreach (var box in boxes) box.TextChanged += (_, _) =>
            {
                double? Read(TextBox x) => double.TryParse(x.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;
                var (w, r) = (Read(boxes[0]), Read(boxes[1]));
                // Yarım yazılmış sayı eski sınırı bozmasın
                if ((w is null && boxes[0].Text.Trim().Length > 0) || (r is null && boxes[1].Text.Trim().Length > 0)) return;
                LookEdit("limits." + key, y =>
                {
                    var d = y.Plugin!.Limits ??= new();
                    if (w is null && r is null) d.Remove(key);
                    else d[key] = new RichLimit { Warn = w ?? dw, Bad = r ?? db, Below = d.GetValueOrDefault(key)?.Below };
                });
                if (_canvas.Selected is { } s && note.Visible != Wrong(s)) { Show(note, Wrong(s)); }
            };
            b.Controls.Add(line);
        }
        Show(note, Wrong(t));
        b.Controls.Add(note);
        b.Controls.Add(Hint(T("Leave both empty to keep the plugin's own warnings.")));
    }

    void BuildGraph(FlowLayoutPanel b, Tile t, bool big)
    {
        var g = t.Plugin?.Graph;
        Chips(b, T("Drawing"), GraphStyles, g?.Style, k => LookEdit("graph.style", y => GraphOf(y).Style = k));
        Chips(b, T("How much of the past should it show?"), Spans, g?.Minutes, k => LookEdit("graph.span", y => GraphOf(y).Minutes = k));
        Switch(b, T("Average line"), g?.Mean == true, on => LookEdit("graph.mean", y => GraphOf(y).Mean = on ? true : null));
        Switch(b, T("Write the highest value"), g?.Peak ?? big, on => LookEdit("graph.peak", y => GraphOf(y).Peak = on == big ? null : on));
    }
}

/// <summary>Açılır bölümün başlığı: simge, ad, sağda kısa özet.</summary>
sealed class FoldHead : Control
{
    readonly string _glyph;
    string _summary = "";
    bool _set, _open, _hover;

    public FoldHead(string title, string glyph)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        (Text, _glyph, Height, Cursor, TabStop) = (title, glyph, 40, Cursors.Hand, true);
        Margin = new Padding(0, 6, 0, 0);
        AccessibleRole = AccessibleRole.PushButton;
    }

    public void Fill(string summary, bool set, bool open)
    {
        (_summary, _set, _open) = (summary, set, open);
        AccessibleName = Text + ", " + summary;
        Invalidate();
    }

    internal string Summary => _summary;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Fx.ClearToParent(this, g);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var p = Fx.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 10))
        {
            using (var b = new SolidBrush(_open || _hover ? Ui.Field : Ui.Card)) g.FillPath(b, p);
            using var pen = new Pen(Focused && ShowFocusCues ? Ui.Cyan : Ui.Border);
            g.DrawPath(pen, p);
        }
        Fx.Glyph(g, _glyph, 15, _set ? Ui.Cyan : Ui.Ink2, new RectangleF(10, 0, 22, Height));
        var tw = Math.Min(TextRenderer.MeasureText(Text, Ui.Body).Width, Width - 80);
        const TextFormatFlags f = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(g, Text, Ui.Body, new Rectangle(40, 0, tw + 2, Height), Ui.Ink, f);
        TextRenderer.DrawText(g, _summary, Ui.Small, new Rectangle(46 + tw, 0, Math.Max(0, Width - 46 - tw - 32), Height), _set ? Ui.Cyan : Ui.Muted, f | TextFormatFlags.Right);
        Fx.Glyph(g, _open ? Fx.I.Up : Fx.I.ChevronDown, 11, Ui.Muted, new RectangleF(Width - 28, 0, 18, Height));
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode is Keys.Space or Keys.Enter) OnClick(EventArgs.Empty); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}

/// <summary>Yan yana seçenekler; sığmayan alt satıra iner.</summary>
sealed class ChipRow : Control
{
    readonly string[] _items;
    readonly RectangleF[] _cells;
    int _sel, _hot = -1;

    public event Action<int>? Picked;

    public ChipRow(string[] items, int selected)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        (_items, _cells, _sel, Margin, Cursor, TabStop) = (items, new RectangleF[items.Length], selected, Padding.Empty, Cursors.Hand, true);
        Place(260);
    }

    [Browsable(false)] internal int Selected => _sel;
    internal RectangleF Cell(int i) => _cells[i];

    int Place(int width)
    {
        float x = 1, y = 1;
        for (var i = 0; i < _items.Length; i++)
        {
            var w = Math.Min(width - 2, TextRenderer.MeasureText(_items[i], Ui.Small).Width + 18);
            if (x > 1 && x + w > width - 1) { x = 1; y += 36; }
            _cells[i] = new RectangleF(x, y, w, 30);
            x += w + 6;
        }
        return (int)y + 32;
    }

    protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified) =>
        base.SetBoundsCore(x, y, width, _cells is null ? height : Place(width), specified | BoundsSpecified.Height);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Fx.ClearToParent(this, g);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        for (var i = 0; i < _items.Length; i++)
        {
            var on = i == _sel;
            using var p = Fx.Round(_cells[i], 8);
            using (var b = new SolidBrush(on ? Ui.Mix(Ui.Card, Ui.Cyan, 0.16f) : i == _hot ? Ui.Field : Ui.Card)) g.FillPath(b, p);
            using (var pen = new Pen(on ? Ui.Cyan : Ui.Border, on && Focused && ShowFocusCues ? 2 : 1)) g.DrawPath(pen, p);
            TextRenderer.DrawText(g, _items[i], Ui.Small, Rectangle.Round(_cells[i]), on ? Ui.Cyan : Ui.Ink2,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    internal void Pick(int i)
    {
        if (i < 0 || i >= _items.Length || i == _sel) return;
        _sel = i;
        Invalidate();
        Picked?.Invoke(i);
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); var h = Array.FindIndex(_cells, c => c.Contains(e.Location)); if (h != _hot) { _hot = h; Invalidate(); } }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hot = -1; Invalidate(); }
    protected override void OnMouseClick(MouseEventArgs e) { base.OnMouseClick(e); Focus(); Pick(Array.FindIndex(_cells, c => c.Contains(e.Location))); }
    protected override bool IsInputKey(Keys k) => k is Keys.Left or Keys.Right || base.IsInputKey(k);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Left or Keys.Right) Pick(_sel + (e.KeyCode == Keys.Right ? 1 : -1));
    }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}

/// <summary>Altı çizili küçük yazı düğme.</summary>
sealed class LinkText : Label
{
    public LinkText(string text)
    {
        (Text, AutoSize, ForeColor, Cursor) = (text, true, Ui.Cyan, Cursors.Hand);
        Font = new Font(Ui.Small, FontStyle.Underline);
    }
}

/// <summary>Sınır kutusunun önündeki renkli nokta.</summary>
sealed class Dot : Control
{
    readonly Color _color;
    public Dot(Color color)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        (_color, Size, Margin) = (color, new Size(14, 34), new Padding(0, 0, 4, 0));
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        Fx.ClearToParent(this, e.Graphics);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var b = new SolidBrush(_color);
        e.Graphics.FillEllipse(b, 2, Height / 2f - 5, 10, 10);
    }
}
