using System.Text.Json;
using MyDeck.Server.Core;

namespace MyDeck.Server.Editor;

// Sağdaki kart ayarları ve iş listesi.
sealed partial class EditorForm
{
    TileStage _stage = null!;
    JobList _jobs = null!;
    Panel _side = null!;
    ScrollPanel _inspector = null!;
    Panel _props = null!, _noSelection = null!;

    readonly CardStack _slots = new() { Padding = new Padding(1), Margin = new Padding(0, 0, 0, 6) };
    readonly SlotRow _rowTap = new(), _rowOn = new(), _rowOff = new(), _rowHold = new(), _rowDouble = new();
    readonly SlotRow _halfHold = new() { Half = true, Height = 42, Tag = "flex" }, _halfDouble = new() { Half = true, Height = 42, Tag = "flex" };
    readonly FlowLayoutPanel _halves = Ui.Row(), _fields = Ui.Stack(), _kindHost = Ui.Stack(), _actionPanel = Ui.Stack(), _sourceBox = Ui.Stack(), _shapeRow = Ui.Stack();
    readonly Label _doesHead = Heading(), _looksHead = Heading();
    readonly FlowLayoutPanel _textRow = Ui.Row(), _labelBox = Ui.Stack(), _subBox = Ui.Stack();
    readonly TextBox _label = Ui.TextBox(), _sub = Ui.TextBox();
    readonly FlowLayoutPanel _iconBox = Ui.Stack(), _allIcons = Ui.Stack(), _gifBox = Ui.Stack();
    readonly IconGrid _strip = IconGrid.Compact(8, scrolls: false), _icons = IconGrid.Compact(8, scrolls: true);
    readonly TextBox _iconSearch = Ui.TextBox();
    readonly Button _allButton = Ui.Button(T("All icons")), _gifButton = Ui.Button("GIF"), _dropSlot = Ui.Button(T("Remove this job"));
    readonly Label _gifName = new() { ForeColor = Ui.Ink2, AutoSize = false, Height = 34, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Tag = "flex" };
    readonly ComboBox _gifFill = Ui.Combo(), _gifPlay = Ui.Combo(), _from = Ui.Combo(), _shapeKind = Ui.Combo();
    readonly ColorRow _colors = new();
    readonly ModernStepper _tileW = new() { Minimum = 1, Maximum = 15, Width = 92 }, _tileH = new() { Minimum = 1, Maximum = 15, Width = 92 };
    // Tuş kutusu ve düğmesi her açılışta yeniden kurulur; eskisini taşıyınca Windows sırasını bozuyor.
    TextBox _keys = Ui.TextBox();
    Button _recordKeys = Ui.Button("");

    static readonly (string Key, string Name)[] GifFills = { ("bg", T("Tile background (text on top)")), ("icon", T("Instead of the icon")) };
    static readonly (string Key, string Name)[] GifPlays = { ("always", T("Always play")), ("press", T("Play while pressed")), ("once", T("Play once when pressed")) };
    static readonly (string Kind, string Name)[] Shapes = { ("graph", T("Graph")), ("ring", T("Ring gauge")), ("gauge", T("Half-circle gauge")) };

    /// <summary>Panelde açık duran satır: tap, on, off, hold ya da double.</summary>
    string _open = "tap";
    /// <summary>Aç / kapa kartının hangi halinin görünüşü değiştiriliyor.</summary>
    bool _editOn;
    string? _shownTileId;

    Tile? _newTile, _listFor;
    Page? _newPage;
    string _listSlot = "tap";
    readonly Dictionary<string, Tile> _oldLooks = new();
    List<Job>? _catalog;

    static Label Heading() => new() { Font = new Font("Segoe UI Semibold", 10.5f), ForeColor = Ui.Ink, AutoSize = true, Margin = new Padding(0, 14, 0, 8) };

    void BuildPanel()
    {
        _side = new Panel { Dock = DockStyle.Right, Width = 372, BackColor = Ui.Panel };
        _props = new Panel { Dock = DockStyle.Fill, BackColor = Ui.Panel };

        _stage = new TileStage(_canvas);
        _stage.StatePicked += on => { _editOn = on; ShowSelection(); _canvas.Invalidate(); };
        _stage.IconClicked += () => { ShowAllIcons(true); _inspector.Reveal(_allIcons); };
        _stage.TextClicked += () => { _inspector.Reveal(_labelBox); _label.Focus(); _label.SelectAll(); };

        // Dokununca ne olsun
        foreach (var (row, slot) in new[] { (_rowTap, "tap"), (_rowOn, "on"), (_rowOff, "off"), (_rowHold, "hold"), (_rowDouble, "double") })
        {
            row.Click += (_, _) => RowClicked(slot);
            _slots.Controls.Add(row);
        }
        _halfHold.Fill(T("On hold"), null, "", false, "", null, null, false);
        _halfDouble.Fill(T("On double tap"), null, "", false, "", null, null, false);
        _halfHold.Click += (_, _) => OpenJobs("hold");
        _halfDouble.Click += (_, _) => OpenJobs("double");
        _halves.Controls.AddRange(new Control[] { _halfHold, _halfDouble });
        _slots.Controls.Add(_halves);

        _fields.Padding = new Padding(12, 0, 12, 12);
        BuildKindBoxes(_kindHost);
        BuildOwnBoxes();
        _dropSlot.Margin = new Padding(0, 10, 0, 0);
        _dropSlot.Click += (_, _) => { var s = _open; Edit("drop", t => SetSlot(t, s, null)); _open = s is "hold" or "double" ? "tap" : s; ShowSelection(); };
        _fields.Controls.AddRange(new Control[] { _kindHost, _actionPanel, _dropSlot });
        _slots.Controls.Add(_fields);

        // Nasıl görünsün
        _labelBox.Controls.AddRange(new Control[] { Caption(T("Text")), _label });
        _subBox.Controls.AddRange(new Control[] { Caption(T("Subtext")), _sub });
        _labelBox.Tag = _subBox.Tag = "flex";
        _labelBox.Margin = new Padding(0, 0, 0, 0);
        _subBox.Margin = new Padding(8, 0, 0, 0);
        _textRow.Controls.AddRange(new Control[] { _labelBox, _subBox });
        _label.TextChanged += (_, _) => Edit("label", t => Set(t, "label", Empty(_label.Text)));
        _sub.TextChanged += (_, _) => Edit("sub", t => Set(t, "sub", Empty(_sub.Text)));

        BuildIconBox();
        var color = Ui.Stack();
        color.Controls.AddRange(new Control[] { Caption(T("Color")), _colors });
        _colors.Picked += c => Edit("color", t => Set(t, "color", c), refresh: true);
        _colors.Other += PickColor;

        var size = Ui.Row();
        size.Margin = new Padding(0, 14, 0, 0);
        size.Controls.AddRange(new Control[]
        {
            new Label { Text = T("Tile size"), ForeColor = Ui.Muted, Font = Ui.Small, AutoSize = false, Height = 34, TextAlign = ContentAlignment.MiddleLeft, Tag = "flex", Margin = Padding.Empty },
            _tileW, new Label { Text = "×", AutoSize = true, ForeColor = Ui.Muted, Margin = new Padding(6, 9, 6, 0) }, _tileH,
        });
        ModernButton.SharedTip.SetToolTip(_tileW, T("Width in cells"));
        ModernButton.SharedTip.SetToolTip(_tileH, T("Height in cells"));
        _tileW.ValueChanged += (_, _) => { Edit("size", t => t.W = _tileW.Value); TileSizeChanged(); };
        _tileH.ValueChanged += (_, _) => { Edit("size", t => t.H = _tileH.Value); TileSizeChanged(); };

        _inspector = new ScrollPanel { Dock = DockStyle.Fill, BackColor = Ui.Panel, Inset = new Padding(18, 0, 0, 18) };
        _inspector.Content.Controls.AddRange(new Control[] { _doesHead, _slots, _looksHead, _textRow, _iconBox, color, size, _lookRows });

        var foot = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 58, BackColor = Ui.Panel, Padding = new Padding(18, 12, 12, 0), ColumnCount = 3, RowCount = 1 };
        foot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foot.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 42));
        foot.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 40));
        var test = new ModernButton { Text = T("Try on this PC"), Glyph = Fx.I.Play, Height = 34, Dock = DockStyle.Top, Margin = new Padding(0, 0, 6, 0) };
        test.Click += async (_, _) => await TestTile();
        var dup = ModernButton.Icon(Fx.I.Copy, T("Duplicate (Ctrl+D)")); dup.Kind = ButtonKind.Secondary; dup.Margin = Padding.Empty;
        dup.Click += (_, _) => Duplicate();
        var del = ModernButton.Icon(Fx.I.Delete, T("Delete (Del)")); del.Kind = ButtonKind.Danger; del.Margin = Padding.Empty;
        del.Click += (_, _) => DeleteTile();
        foot.Controls.Add(test, 0, 0); foot.Controls.Add(dup, 1, 0); foot.Controls.Add(del, 2, 0);

        _props.Controls.Add(_inspector);
        _props.Controls.Add(_stage);
        _props.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = Ui.Border });
        _props.Controls.Add(foot);

        _noSelection = new Panel { Dock = DockStyle.Fill, BackColor = Ui.Panel, Padding = new Padding(24, 44, 24, 0) };
        _noSelection.Controls.Add(new Label
        {
            Text = T("Click a tile to edit it. To add one, click an empty spot on the page.\n\n") + T("Drag to move a tile, drag its corner to resize."),
            ForeColor = Ui.Muted, Dock = DockStyle.Top, Height = 140, Font = Ui.Body,
        });
        _noSelection.Controls.Add(new Label
        {
            Text = Fx.I.Touch, Font = Fx.Icons(34), ForeColor = Ui.Border, Dock = DockStyle.Top, Height = 60, TextAlign = ContentAlignment.MiddleLeft,
        });
        _side.Controls.Add(_props);
        _side.Controls.Add(_noSelection);
        Resize += (_, _) => FitSide();
    }

    void BuildJobs(Panel center)
    {
        _jobs = new JobList(_server, _canvas);
        center.Controls.Add(_jobs);
        void Place() { var w = Math.Min(640, center.Width - 20); _jobs.SetBounds(center.Width - w - 10, 10, w, center.Height - 20); }
        center.Resize += (_, _) => Place();
        Place();
        _jobs.Picked += PickJob;
        _jobs.Cancelled += CancelJobs;
        _jobs.Hovered += TryJob;
        _jobs.ConnectDiscord += () =>
        {
            using (var dlg = new DiscordDialog(_server.Discord, null)) dlg.ShowDialog(this);
            _server.RefreshPlugins();
            _catalog = null;
            if (_jobs.Visible) _jobs.Reload();
        };
        _ = Programs.ListAsync();
    }

    static Label Caption(string text) { var l = Ui.Caption(text); l.Margin = new Padding(0, 2, 0, 5); return l; }

    void BuildIconBox()
    {
        _iconBox.Margin = new Padding(0, 8, 0, 8);
        _iconBox.Controls.Add(Caption(T("Icon")));
        _strip.Height = 38;
        _strip.Margin = Padding.Empty;
        _strip.Picked += SetGlyph;
        _iconBox.Controls.Add(_strip);

        var find = Ui.Row();
        _iconSearch.PlaceholderText = T("Search icons: volume, game, light…");
        _iconSearch.Tag = "flex";
        _iconSearch.Margin = new Padding(0, 0, 6, 0);
        _iconSearch.TextChanged += (_, _) => FillIcons();
        var none = Ui.Button(T("No icon")); none.Margin = Padding.Empty;
        none.Click += (_, _) => Edit("icon", t => Set(t, "icon", null), refresh: true);
        find.Controls.AddRange(new Control[] { _iconSearch, none });
        _icons.Height = 236;
        _icons.Margin = new Padding(0, 8, 0, 0);
        _icons.Picked += SetGlyph;
        _allIcons.Controls.AddRange(new Control[] { find, _icons });
        _allIcons.Visible = false;
        _iconBox.Controls.Add(_allIcons);

        var buttons = Ui.Row();
        buttons.Margin = new Padding(0, 8, 0, 0);
        _allButton.Click += (_, _) => ShowAllIcons(!_allShown);
        var own = Ui.Button(T("My picture…"));
        own.Click += (_, _) => PickPicture();
        _gifButton.Click += (_, _) => PickGif();
        foreach (var b in new[] { _allButton, own, _gifButton }) b.Margin = new Padding(0, 0, 6, 0);
        buttons.Controls.AddRange(new Control[] { _allButton, own, _gifButton });
        _iconBox.Controls.Add(buttons);

        _gifBox.Margin = new Padding(0, 6, 0, 0);
        var line = Ui.Row();
        _gifName.Margin = Padding.Empty;
        var drop = Ui.Button(T("Remove GIF")); drop.Margin = Padding.Empty;
        drop.Click += (_, _) => Edit("gif", t => t.Gif = null, refresh: true);
        line.Controls.AddRange(new Control[] { _gifName, drop });
        foreach (var (_, n) in GifFills) _gifFill.Items.Add(n);
        foreach (var (_, n) in GifPlays) _gifPlay.Items.Add(n);
        _gifFill.Margin = _gifPlay.Margin = new Padding(0, 4, 0, 0);
        _gifFill.SelectedIndexChanged += (_, _) => { if (_gifFill.SelectedIndex >= 0) Edit("gif.fill", t => { if (t.Gif is not null) t.Gif.Fill = GifFills[_gifFill.SelectedIndex].Key; }); };
        _gifPlay.SelectedIndexChanged += (_, _) => { if (_gifPlay.SelectedIndex >= 0) Edit("gif.play", t => { if (t.Gif is not null) t.Gif.Play = GifPlays[_gifPlay.SelectedIndex].Key; }); };
        _gifBox.Controls.AddRange(new Control[] { line, _gifFill, _gifPlay });
        _iconBox.Controls.Add(_gifBox);
    }

    void BuildOwnBoxes()
    {
        _sourceBox.Controls.Add(Ui.Caption(T("How does it know it's on?")));
        _from.SelectedIndexChanged += (_, _) =>
        {
            if (_loading) return;
            var ch = _from.SelectedItem as PluginChoice;
            Edit("source", t =>
            {
                t.Source = ch is null ? "local" : "plugin";
                t.Plugin = ch is null ? null : t.Plugin is { } s && s.Plugin == ch.Plugin && s.Item == ch.Item.Id ? s : new PluginSpec { Plugin = ch.Plugin, Item = ch.Item.Id };
            }, refresh: true);
        };
        _sourceBox.Controls.Add(_from);
        _kindHost.Controls.Add(_sourceBox);
        _kindHost.Controls.SetChildIndex(_sourceBox, 0);

        _shapeRow.Controls.Add(Ui.Caption(T("How is it drawn?")));
        foreach (var (_, n) in Shapes) _shapeKind.Items.Add(n);
        _shapeKind.SelectedIndexChanged += (_, _) => { if (_shapeKind.SelectedIndex >= 0) Edit("shape", t => t.Kind = Shapes[_shapeKind.SelectedIndex].Kind, refresh: true); };
        _shapeRow.Controls.Add(_shapeKind);
        _liveBox.Controls.Add(_shapeRow);
        _liveBox.Controls.SetChildIndex(_shapeRow, 0);
    }

    // ---- Genişlik

    void FitSide()
    {
        var w = ClientSize.Width <= 1300 ? 348 : 372;
        if (_side.Width != w) { _side.Width = w; FitBody(); }
    }

    void FitBody()
    {
        _inspector.Content.SuspendLayout();
        foreach (Control c in _inspector.Content.Controls) Fit(c, _side.Width - 36);
        _inspector.Content.ResumeLayout(true);
    }

    static void Fit(Control c, int w)
    {
        w -= c.Margin.Horizontal;
        switch (c)
        {
            case FlowLayoutPanel { FlowDirection: FlowDirection.TopDown } f:
                foreach (Control x in f.Controls)
                {
                    if (x is not Label && x.Margin.Horizontal > 0) x.Margin = new Padding(0, x.Margin.Top, 0, x.Margin.Bottom);
                    Fit(x, w - f.Padding.Horizontal);
                }
                break;
            case FlowLayoutPanel row:
                var kids = row.Controls.Cast<Control>().ToList();
                // Metin kutusu eklendiği an kendi çerçevesine giriyor; esneme işareti kutunun üstünde kalıyor.
                bool Flex(Control x) => (x.Tag ?? (x.Controls.Count == 1 ? x.Controls[0].Tag : null)) as string == "flex";
                var flex = kids.Where(Flex).ToList();
                var hidden = kids.Where(k => k.Tag as string == "flex" && k is FlowLayoutPanel && Off.Contains(k)).ToList();
                var n = Math.Max(1, flex.Count - hidden.Count);
                var left = w - kids.Except(flex).Sum(k => k.Width + k.Margin.Horizontal);
                foreach (var x in flex) if (!hidden.Contains(x)) Fit(x, left / n);
                break;
            case Label { AutoSize: true } l: l.MaximumSize = new Size(w, 0); break;
            case ModernStepper: break;
            case Panel { Controls: { Count: 1 } only } when only[0] is ModernTextBox box: box.Width = w; break;
            default: c.Width = w; break;
        }
    }

    /// <summary>Kapalı duran esnek sütunlar. Visible, panel henüz ekranda değilken yanlış söylediği için ayrıca tutuluyor.</summary>
    static readonly HashSet<Control> Off = new();
    static void Show(Control c, bool on) { c.Visible = on; if (on) Off.Remove(c); else Off.Add(c); }

    // ---- Seçili kart

    List<Job> Catalog => _catalog ??= Jobs.All(_server);
    Job? JobOf(string? id) => id is null ? null : Catalog.FirstOrDefault(j => j.Id == id);
    Job? JobOf(Tile t) => JobOf(Jobs.IdOf(t));

    static TileAction? Slot(Tile t, string slot) => ButtonAt(slot) is >= 0 and var n ? t.Plugin?.Buttons?.ElementAtOrDefault(n)?.Action : slot switch { "hold" => t.Hold, "double" => t.Double, "off" => t.On?.Action, _ => t.Action };

    static void SetSlot(Tile t, string slot, TileAction? a)
    {
        if (ButtonAt(slot) is >= 0 and var n)
        {
            if (t.Plugin?.Buttons?.ElementAtOrDefault(n) is { } b) b.Action = a;
            return;
        }
        switch (slot)
        {
            case "hold": t.Hold = a; break;
            case "double": t.Double = a; break;
            case "off": (t.On ??= new TileVariant()).Action = a; break;
            default: t.Action = a; break;
        }
    }

    TileAction Act(Tile t)
    {
        if (Slot(t, ActSlot) is { } a) return a;
        a = new TileAction();
        SetSlot(t, ActSlot, a);
        return a;
    }

    void ShowSelection()
    {
        var t = _canvas.Selected;
        if (_jobs.Visible && t != _listFor) CloseJobs();
        if (_newTile is not null && t != _newTile) DropNew();
        _props.Visible = t is not null;
        _noSelection.Visible = t is null;
        if (t is null) { _canvas.PreviewOn = null; return; }

        var was = _loading;
        _loading = true;
        _catalog = null;
        if (t.Id != _shownTileId)
        {
            _editOn = false;
            _btnOpen = -1;
            _open = Jobs.OwnToggle(t) ? "on" : "tap";
            ShowAllIcons(false);
            _inspector.ScrollTo(0);
            if (_recording) Record(false);
        }
        _shownTileId = t.Id;
        if (t.Kind != "toggle") _editOn = false;
        if (_open is "on" or "off" && !Jobs.OwnToggle(t)) _open = "tap";
        if (_open is "hold" or "double" && (Slot(t, _open) is null || Jobs.Shows(t) || t.Kind == "slider")) _open = "tap";

        _inspector.Content.SuspendLayout();
        FillFields(t);
        FillLooks(t);
        RefreshRows(t);
        FitBody();
        _inspector.Content.ResumeLayout(true);
        _loading = was;
        _canvas.PreviewOn = _editOn ? t.Id : null;
    }

    /// <summary>Satırları, büyük kartı ve başlıkları karttaki son hale göre yeniler; kutulara dokunmaz.</summary>
    void RefreshRows(Tile t)
    {
        var shows = Jobs.Shows(t);
        var slider = t.Kind == "slider";
        var job = JobOf(t);
        var own = Jobs.OwnToggle(t);
        _doesHead.Text = slider ? T("What does it slide?") : shows ? T("What does this tile show?") : T("What happens when you press it?");

        void Row(SlotRow row, string slot, string when, string? title, string detail, bool warn, string? glyph, Image? icon, bool filled) =>
            row.Fill(when, title, detail, warn, _open == slot || !filled ? (filled ? T("Change") : "") : T("Set up"), glyph, icon, row != _rowTap);

        void ActionRow(SlotRow row, string slot, string when)
        {
            var a = Slot(t, slot);
            var j = JobOf(Jobs.IdOf(a));
            var miss = a is null ? null : Jobs.Missing(a, _profile, _server);
            Row(row, slot, when, a is null ? T("Pick a job") : j?.Name ?? ActionText.Describe(a, _profile), a is null ? "" : miss ?? Jobs.Detail(a, j, _profile),
                miss is not null, a is null ? null : j?.Glyph ?? "EA86", IconOf(a), a is not null);
        }

        if (t.Kind is null or "button") ActionRow(_rowTap, "tap", T("Tap"));
        else
        {
            // Kendi aç / kapa kartının eksiği alttaki iki satırda yazıyor, burada tekrarlanmıyor.
            var miss = own ? null : Jobs.Missing(t, _profile, _server);
            var title = t.IsLive && t.Kind is not ("net" or "procs") ? _server.Sensors.Info(t.Live?.Metric)?.Name ?? job?.Name : job?.Name;
            var mood = miss is null ? MoodLine(t) : null;
            _moodShown = mood;
            var detail = miss ?? mood ?? (slider ? _sliderTarget.Text : t.Kind switch
            {
                "clock" => _clockZone.Text, "weather" => AppSettings.Current.WeatherCity ?? "", "media" => _mediaApp.Text, "timer" => _timerMode.Text,
                "toggle" when own => _from.Text,
                "toggle" when t.Plugin?.Args?.Values.FirstOrDefault(v => v.Length > 0) is { } arg => arg,
                _ when shows && t.IsLive => Array.Find(Shapes, s => s.Kind == t.Kind).Name ?? "", _ => job?.Desc ?? "",
            });
            Row(_rowTap, "tap", slider ? T("Slides") : shows ? T("Shows") : T("Tap"), title ?? T("Plugin"), detail, miss is not null || mood is not null, job?.Glyph ?? "EA86", null, true);
        }
        if (own)
        {
            ActionRow(_rowOn, "on", T("Turning on"));
            ActionRow(_rowOff, "off", T("Turning off"));
            if (t.Source == "plugin" && t.On?.Action is null && t.Action is not null)
                _rowOff.Fill(T("Turning off"), T("Same job"), T("Pick another if you like"), false, "", "E8AB", null, true);
        }
        var press = !shows && !slider;
        var extra = press && (t.Hold is not null || t.Double is not null);
        if (extra) { ActionRow(_rowHold, "hold", T("Hold")); ActionRow(_rowDouble, "double", T("Double tap")); }
        _rowOn.Visible = _rowOff.Visible = own;
        _rowHold.Visible = _rowDouble.Visible = extra;
        _halves.Visible = press && !extra;

        var states = t.Kind == "toggle" ? new[] { job?.OffState ?? T("When off"), job?.OnState ?? T("When on") } : null;
        _looksHead.Text = states is null ? T("How should it look?") : T("{0}: how should it look?", states[_editOn ? 1 : 0]);
        _stage.Display(_canvas.Trial ?? t, states, _editOn);
    }

    Image? IconOf(TileAction? a)
    {
        if (a?.Type != "run" || string.IsNullOrWhiteSpace(a.Path)) return null;
        var icon = Programs.Ready.FirstOrDefault(p => p.Make!().Path == a.Path)?.Icon ?? a.Path;
        return IconRenderer.Render(icon, 20, "#FFFFFF") is { } png ? Image.FromStream(new MemoryStream(png)) : null;
    }

    void FillFields(Tile t)
    {
        var tap = _open == "tap";
        var row = _open switch { "on" => _rowOn, "off" => _rowOff, "hold" => _rowHold, "double" => _rowDouble, _ => _rowTap };
        _slots.Controls.SetChildIndex(_fields, _slots.Controls.Count - 1);
        _slots.Controls.SetChildIndex(_fields, _slots.Controls.GetChildIndex(row) + 1);

        var own = Jobs.OwnToggle(t);
        var kind = t.Kind ?? "button";
        var spec = tap && t.UsesPluginData && _server.Plugins.Find(t.Plugin?.Plugin)?.Data.FirstOrDefault(d => d.Id == t.Plugin!.Item) is { } item ? item : null;
        var any = false;
        void Box(Control c, bool on) { c.Visible = on; any |= on; }
        Box(_sliderBox, tap && kind == "slider");
        Box(_liveBox, tap && t.IsLive);
        Box(_mediaBox, tap && kind == "media");
        Box(_clockBox, tap && kind == "clock");
        Box(_timerBox, tap && kind == "timer");
        Box(_weatherBox, tap && kind == "weather");
        Box(_sourceBox, tap && own);
        FillRich(tap ? t : null);
        Box(_pluginBox, spec is { Fields.Count: > 0 } || _richKeys.Length > 0);
        _kindHost.Visible = any;

        if (kind == "slider") FillSliderTargets(t);
        if (t.IsLive)
        {
            FillLive(t);
            var shape = Array.FindIndex(Shapes, s => s.Kind == kind);
            _shapeRow.Visible = _metricRow.Visible = shape >= 0;
            _colorModeRow.Visible = kind != "net";
            if (shape >= 0) _shapeKind.SelectedIndex = shape;
            _presetRow.Visible = _metric2Row.Visible = _infoRow.Visible = kind == "graph";
            _styleRow.Visible = kind is "graph" or "net";
            _color2Row.Visible = kind == "net" || (kind == "graph" && t.Live?.Metric2 is not null);
        }
        if (kind == "media")
        {
            FillMediaApps(t);
            _mediaTint.Checked = t.Media?.FollowArt ?? true;
            _mediaControls.Checked = t.Media?.Controls ?? true;
            _mediaTimes.Checked = t.Media?.Times ?? true;
        }
        if (kind == "clock")
        {
            _clockStyle.SelectedIndex = Math.Max(0, Array.FindIndex(ClockStyles, x => x.Key == (t.Clock?.Style ?? "digital")));
            _clockZone.SelectedIndex = Math.Max(0, Array.FindIndex(Zones, z => z.Zone == (t.Clock?.Zone ?? "")));
            _clockSec.Checked = t.Clock?.Seconds ?? true;
            _clockDate.Checked = t.Clock?.Date ?? true;
        }
        if (kind == "timer")
        {
            _timerMode.SelectedIndex = t.Timer?.Mode == "stopwatch" ? 1 : 0;
            _timerLength.Visible = t.Timer?.Mode != "stopwatch";
            var sec = t.Timer?.Seconds ?? 300;
            _timerMin.Value = Math.Min(1440, sec / 60); _timerSec.Value = sec % 60;
            _timerPreset.SelectedIndex = 0;
        }
        if (kind == "weather")
        {
            _city.ShowSaved();
            _weatherView.SelectedIndex = Math.Max(0, Array.FindIndex(WeatherViews, x => x.Key == (t.Weather?.View ?? (t.W >= 2 && t.H >= 2 ? "hours" : "now"))));
        }
        if (own) FillFrom(t);
        Clear(_pluginFields);
        if (spec is not null) BuildPluginFields(_pluginFields, spec, t.Plugin!);

        var action = kind is "button" or "toggle" && !(tap && kind == "toggle");
        BuildActionPanel(action ? Slot(t, _open) : null);
        _actionPanel.Visible = _actionPanel.Controls.Count > 0;
        any |= _actionPanel.Controls.Count > 0;
        var drop = _open is not "tap" && Slot(t, _open) is not null;
        _dropSlot.Visible = drop;
        _fields.Visible = any || drop;
    }

    // Hangi çizimlerin olduğu eklentinin ilk bilgisi gelince belli olur; seçenek yoksa hiç görünmez
    string[]? RichKeys(Tile t)
    {
        if (t.Kind != "plugin" || t.Plugin is not { } s) return Array.Empty<string>();
        if (_server.Plugins.Value(s) is not { } v) return null;
        return v.Rich is { ViewKeys: { Length: > 1 } keys } ? keys : Array.Empty<string>();
    }

    // Kutuya yazı yazılırken çalışabilir; yazılan kutuyu yeniden kurup elinden almasın
    void LateRich(Tile t)
    {
        if (_pluginFields.Controls.Count == 0) { FillFields(t); return; }
        FillRich(t);
    }

    void FillRich(Tile? t)
    {
        var was = _loading;
        _loading = true;
        _richKeys = t is null ? Array.Empty<string>() : RichKeys(t) ?? Array.Empty<string>();
        _richView.Items.Clear();
        foreach (var k in _richKeys) _richView.Items.Add(RichName(k));
        if (_richKeys.Length > 0) _richView.SelectedIndex = Math.Max(0, Array.IndexOf(_richKeys, t!.Plugin!.View));
        _richBox.Visible = _richKeys.Length > 0;
        _loading = was;
    }

    void FillFrom(Tile t)
    {
        _from.Items.Clear();
        _from.Items.Add(T("MyDeck remembers it"));
        foreach (var pl in _server.Plugins.All.Where(x => x.Enabled || x.Id == t.Plugin?.Plugin))
            foreach (var it in pl.Data) _from.Items.Add(new PluginChoice(pl.Id, it, $"{pl.Name} · {it.Name}"));
        _from.SelectedIndex = 0;
        if (t.Source == "plugin")
            for (var i = 1; i < _from.Items.Count; i++)
                if (_from.Items[i] is PluginChoice c && c.Plugin == t.Plugin?.Plugin && c.Item.Id == t.Plugin.Item) _from.SelectedIndex = i;
    }

    void FillLooks(Tile t)
    {
        var kind = t.Kind ?? "button";
        var press = kind is "button" or "toggle";
        _label.Text = Get(t, "label") ?? "";
        _sub.Text = Get(t, "sub") ?? "";
        _label.PlaceholderText = _editOn ? t.Label ?? "" : kind == "weather" ? T("City name if empty") : press ? T("Tile name") : "";
        _sub.PlaceholderText = _editOn && t.Sub is { Length: > 0 } ? t.Sub : T("If you like");
        Show(_labelBox, kind is not ("media" or "clock"));
        Show(_subBox, press || t.IsLive);
        _textRow.Visible = kind is not ("media" or "clock");
        _subBox.Margin = new Padding(8, 0, 0, 0);

        _iconBox.Visible = press;
        if (press)
        {
            var icon = Get(t, "icon") ?? t.Icon;
            var all = IconPicker.All();
            var hex = icon?.StartsWith("glyph:", StringComparison.OrdinalIgnoreCase) == true ? icon[6..].ToUpperInvariant() : null;
            _strip.SetItems(Jobs.SuggestIcons(_open is "tap" or "on" or "off" ? JobOf(t.Kind == "toggle" ? Jobs.IdOf(t) : Jobs.IdOf(t.Action)) : JobOf(t), icon)
                .Select(h => all.FirstOrDefault(a => a.Hex == h) is { Hex: not null } f ? f : (h, "", "")).ToList());
            _strip.Current = _icons.Current = hex;
            _gifBox.Visible = t.Gif?.Path is not null;
            _gifButton.Visible = t.Gif?.Path is null;
            _gifName.Text = Path.GetFileName(t.Gif?.Path ?? "");
            _gifFill.SelectedIndex = Math.Max(0, Array.FindIndex(GifFills, x => x.Key == (t.Gif?.Fill ?? "bg")));
            _gifPlay.SelectedIndex = Math.Max(0, Array.FindIndex(GifPlays, x => x.Key == (t.Gif?.Play ?? "always")));
        }
        _colors.Display(Get(t, "color") ?? (_editOn ? t.Color : null), _profile.Theme);
        SizeLimits();
        FillLookRows(t);
    }

    void TileSizeChanged()
    {
        if (_loading) return;
        SizeLimits();
        // En büyük yazı da, sığan düğme sayısı da kartın boyuna bağlı
        if (_lookOpen is "text" or "buttons" && _canvas.Selected is { } t) FillLookRows(t);
    }

    void SizeLimits()
    {
        if (_page is null || _canvas.Selected is not { } t) return;
        var was = _loading; _loading = true;
        int Max(Func<int, Rectangle> at, int from) { var n = from; while (_canvas.Fits(_page, at(n + 1), t)) n++; return n; }
        _tileW.Maximum = Max(n => new Rectangle(t.X, t.Y, n, t.H), t.W);
        _tileH.Maximum = Max(n => new Rectangle(t.X, t.Y, t.W, n), t.H);
        _tileW.Value = t.W;
        _tileH.Value = t.H;
        _loading = was;
    }

    void Edit(string key, Action<Tile> change, bool refresh = false)
    {
        if (_loading || _canvas.Selected is not { } t) return;
        PushUndo(key);
        change(t);
        if (refresh) ShowSelection();
        else
        {
            RefreshRows(t);
            if (ButtonAt(ActSlot) is >= 0 and var n && t.Plugin?.Buttons?.ElementAtOrDefault(n) is { } b)
            {
                Summaries(t);
                ShowMissing(b);
                if (_btnName is { IsDisposed: false }) _btnName.PlaceholderText = Jobs.Face(b.Action, _server, _profile).Name;
            }
        }
        _canvas.Invalidate();
        ScheduleSave();
    }

    string? Get(Tile t, string field) => field switch
    {
        "label" => _editOn ? t.On?.Label : t.Label,
        "sub" => _editOn ? t.On?.Sub : t.Sub,
        "icon" => _editOn ? t.On?.Icon : t.Icon,
        "color" => _editOn ? t.On?.Color : t.Color,
        _ => null,
    };

    void Set(Tile t, string field, string? value)
    {
        if (_editOn)
        {
            var o = t.On ??= new TileVariant();
            switch (field) { case "label": o.Label = value; break; case "sub": o.Sub = value; break; case "icon": o.Icon = value; break; case "color": o.Color = value; break; }
        }
        else
        {
            switch (field) { case "label": t.Label = value; break; case "sub": t.Sub = value; break; case "icon": t.Icon = value; break; case "color": t.Color = value; break; }
        }
    }

    // ---- Simge ve renk

    bool _allShown;
    void ShowAllIcons(bool on)
    {
        _allShown = on;
        _allButton.Text = on ? T("Show less") : T("All icons");
        if (on) { _iconSearch.Text = ""; FillIcons(); }
        _allIcons.Visible = on;
        _strip.Visible = !on;
        if (on) FitBody();
    }

    void FillIcons()
    {
        var q = _iconSearch.Text.Trim().ToLower(MyDeck.Server.Core.L.Culture);
        var all = IconPicker.All();
        _icons.SetItems(q.Length == 0 ? all : all.Where(i => i.Names.Contains(q) || i.Hex.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList());
    }

    void SetGlyph(string hex) => Edit("icon", t => Set(t, "icon", "glyph:" + hex), refresh: true);

    void PickPicture()
    {
        using var dlg = new OpenFileDialog
        {
            Title = T("File to use as the icon"),
            Filter = T("Image or program") + "|*.png;*.jpg;*.jpeg;*.bmp;*.ico;*.exe;*.lnk|" + T("All files") + "|*.*",
        };
        if (dlg.ShowDialog(this) == DialogResult.OK) Edit("icon", t => Set(t, "icon", dlg.FileName), refresh: true);
    }

    void PickColor()
    {
        if (_canvas.Selected is not { } t) return;
        using var dlg = new ColorDialog { FullOpen = true, Color = Ui.ParseColor(Get(t, "color")) ?? Ui.Accent, CustomColors = new[]
        {
            0x5A3DFF, 0xF0C83C, 0x80DE4A, 0x00B0FF, 0xFF4DA6, 0xFFFFFF, 0x80604C,
        } };
        if (dlg.ShowDialog(this) == DialogResult.OK) Edit("color", x => Set(x, "color", Ui.Hex(dlg.Color)), refresh: true);
    }

    // ---- İş listesi

    void RowClicked(string slot)
    {
        if (_canvas.Selected is not { } t) return;
        var filled = slot == "tap" ? t.Kind is not (null or "button") || t.Action is not null : Slot(t, slot) is not null;
        if (filled && _open != slot) { _open = slot; ShowSelection(); return; }
        OpenJobs(slot);
    }

    void OpenJobs(string slot, string? cat = null)
    {
        if (_canvas.Selected is not { } t) return;
        if (_recording) Record(false);
        _listFor = t; _listSlot = slot;
        var id = slot == "tap" ? Jobs.IdOf(t) : Jobs.IdOf(Slot(t, slot));
        _jobs.Open(slot switch
        {
            "hold" => T("What happens on hold?"), "double" => T("What happens on double tap?"),
            "on" => T("What should it do when turning on?"), "off" => T("What should it do when turning off?"), "tap" => T("What should this tile do?"), _ => T("What should this button do?"),
        }, cat ?? JobOf(id)?.Cat ?? "sound", id, j => slot == "tap" || (j.Make is not null && j.Kind == "button"));
    }

    void CloseJobs()
    {
        _jobs.Visible = false;
        _listFor = null;
        if (_canvas.Trial is null) return;
        _canvas.Trial = null;
        _canvas.Invalidate();
    }

    void DropNew()
    {
        if (_newTile is not { } n) return;
        _newTile = null;
        _newPage?.Tiles.Remove(n);
        if (_undo.Count > 0) _undo.Pop();
        _lastUndoKey = "";
        _canvas.Invalidate();
    }

    void CancelJobs()
    {
        var fresh = _newTile is not null;
        CloseJobs();
        if (fresh) { DropNew(); _canvas.Selected = null; }
        else ShowSelection();
        _canvas.Focus();
    }

    /// <summary>Listede üstüne gelinen işi kartın üstünde gösterir, karta dokunmaz.</summary>
    void TryJob(Job? j)
    {
        if (_canvas.Selected is not { } t || _listSlot != "tap" || !_jobs.Visible || j?.Id == "connect") j = null;
        if (j is null && _canvas.Trial is null) return;
        if (j is null) _canvas.Trial = null;
        else
        {
            var trial = Clone(_canvas.Selected!);
            ApplyJob(trial, j, trial: true);
            if (_newTile is not null) Grow(trial, j, _canvas.Selected!);
            _canvas.Trial = trial;
        }
        _canvas.Invalidate();
        var show = _canvas.Trial ?? _canvas.Selected!;
        var job = j ?? JobOf(show);
        _stage.Display(show, show.Kind == "toggle" ? new[] { job?.OffState ?? T("When off"), job?.OnState ?? T("When on") } : null, j is null && _editOn);
    }

    void PickJob(Job j)
    {
        if (_canvas.Selected is not { } t) return;
        var slot = _listSlot;
        var fresh = t == _newTile;
        _newTile = null;
        CloseJobs();
        if (slot == "tap" && !fresh && !j.Program && Jobs.IdOf(t) == j.Id) { _open = j.Own ? "on" : "tap"; ShowSelection(); return; }
        if (!fresh) { _lastUndoKey = ""; PushUndo("job"); }
        _lastUndoKey = "";
        if (slot == "tap")
        {
            ApplyJob(t, j);
            if (fresh) Grow(t, j, t);
            _editOn = false;
        }
        else if (ButtonAt(slot) is >= 0 and var n) GiveJob(t, n, j);
        else SetSlot(t, slot, j.Make!());
        if (Slot(t, slot) is { Type: "page" or "folder", Page: null } go)
        {
            // Hedefsiz sayfa kartı kaydı durdurur; ilk uygun sayfa seçili gelsin.
            var folder = go.Type == "folder";
            go.Page = (_profile.Pages.FirstOrDefault(p => p != _page && p.Folder == folder) ?? _profile.Pages.FirstOrDefault(p => p != _page) ?? _page)?.Id;
        }
        if (ButtonAt(slot) < 0) _open = slot == "tap" && j.Own ? "on" : slot;
        ShowSelection();
        _canvas.Invalidate();
        ScheduleSave();
        SetStatus(fresh ? T("Tile added") : T("Tile changed"), Ui.Good);
        if (_actionPanel.Controls.Count > 0 && _open != "on") _actionPanel.SelectNextControl(null, true, true, true, false);
        else _canvas.Focus();
    }

    /// <summary>İşi karta kurar. Kullanıcının koyduğu yazı, simge ve renk korunur.</summary>
    void ApplyJob(Tile t, Job j, bool trial = false)
    {
        var old = JobOf(t);
        var file = t.Action?.Type == "run" ? t.Action.Path : null;
        var plain = Jobs.Shows(t) || t.Kind == "slider";
        bool none(string? s) => string.IsNullOrWhiteSpace(s);
        var autoLabel = !none(t.Label) && (IsDefaultLabel(t.Label, "New tile", "Yeni kart") || t.Label == old?.Label || t.Label == old?.Name || (file is not null && t.Label == Path.GetFileNameWithoutExtension(file)));
        var autoIcon = !none(t.Icon) && (t.Icon == "glyph:E710" || t.Icon == old?.TileIcon || t.Icon == file || Programs.Ready.Any(p => p.Icon == t.Icon));
        var newLabel = none(t.Label) ? none(t.Icon) || autoIcon || plain : autoLabel;
        var newIcon = none(t.Icon) ? none(t.Label) || autoLabel || plain : autoIcon;

        if (j.Shows || j.Kind == "slider")
        {
            if (!plain && !trial && !(newLabel && newIcon)) _oldLooks[t.Id] = Clone(t);
            SetKind(t, j.Kind);
            t.Label = j.Label;
            t.Sub = null;
            t.Icon = null;
            if (t.IsLive) t.Color = null;
            j.Setup?.Invoke(t);
            return;
        }

        if (plain && _oldLooks.TryGetValue(t.Id, out var look))
        {
            (t.Label, t.Sub, t.Icon, t.IconColor, t.Color, t.Gif) = (look.Label, look.Sub, look.Icon, look.IconColor, look.Color, look.Gif);
            if (!trial) _oldLooks.Remove(t.Id);
        }
        else
        {
            if (newLabel) { t.Label = j.Label ?? j.Name; t.Sub = null; }
            if (newIcon) t.Icon = j.TileIcon;
            if (newLabel && newIcon) t.Color = j.Color;
        }
        var had = t.Kind is null or "button" ? t.Action : null;
        SetKind(t, j.Kind);
        t.Action = j.Own ? had : j.Make?.Invoke();
        if (j.Kind != "toggle") return;
        t.On = j.On?.Invoke() ?? new TileVariant { Color = Jobs.Red };
        j.Setup?.Invoke(t);
    }

    static void SetKind(Tile t, string kind)
    {
        t.Kind = kind == "button" ? null : kind;
        t.Action = null; t.Source = null; t.On = null; t.Target = null; t.Plugin = null;
        t.Live = null; t.Media = null; t.Clock = null; t.Timer = null; t.Weather = null;
        if (kind is not ("button" or "toggle")) t.Gif = null;
    }

    void Grow(Tile t, Job j, Tile self)
    {
        if (_page is null || t.W * t.H != 1) return;
        foreach (var (w, h) in j.Sizes)
            if (_canvas.Fits(_page, new Rectangle(t.X, t.Y, w, h), self)) { t.W = w; t.H = h; return; }
    }

    /// <summary>Boş hücreye kart koyar ve listeyi açar; vazgeçilirse kart kalmaz.</summary>
    void AddTile(Point cell) => AddTile(cell, null, null);

    void AddTile(Point cell, string? job, string? cat)
    {
        if (_page is null) return;
        if (_newTile is not null || _jobs.Visible) CancelJobs();
        _lastUndoKey = "";
        PushUndo("addTile");
        var t = new Tile { Id = NewTileId(), X = cell.X, Y = cell.Y };
        _page.Tiles.Add(t);
        (_newTile, _newPage) = (t, _page);
        _canvas.Selected = t;
        _listFor = t; _listSlot = "tap";
        if (job is not null && JobOf(job) is { } j) PickJob(j);
        else OpenJobs("tap", cat);
    }

    void AddFromStrip(string? job, string? cat)
    {
        if (_page is null) return;
        if (_newTile is not null || _jobs.Visible) CancelJobs();
        if (FreeCellNear(_page, 1, 1, Point.Empty) is not { } cell) { SetStatus(T("No empty cell on this page. Make the grid bigger or delete a tile"), Ui.Muted); return; }
        // Büyük kartlar sığacakları ilk boşluğa konur, yoksa tek hücrelik yere.
        foreach (var (w, h) in job is null ? Array.Empty<(int, int)>() : JobOf(job)?.Sizes ?? Array.Empty<(int, int)>())
            if (FreeCellNear(_page, w, h, Point.Empty) is { } big) { cell = big; break; }
        AddTile(cell, job, cat);
    }

    // ---- Eylemin ayrıntıları


    void Clear(FlowLayoutPanel p)
    {
        var old = p.Controls.Cast<Control>().ToList();
        p.Controls.Clear();
        void Drop() { foreach (var c in old) c.Dispose(); }
        // Temizliği başlatan düğme de bunların içinde olabilir, işi bitince silinsin.
        if (IsHandleCreated) BeginInvoke(Drop); else Drop();
    }

    /// <param name="into">Kutular başka bir yere kurulacaksa orası; boşsa kartın kendi eylem alanı.</param>
    void BuildActionPanel(TileAction? a, FlowLayoutPanel? into = null)
    {
        var host = into ?? _actionPanel;
        host.SuspendLayout();
        if (into is null) Clear(_actionPanel);
        void Add(params Control[] c) => host.Controls.AddRange(c);
        void Box(string caption, string? value, string hint, Action<TileAction, string?> set, bool tall = false)
        {
            var b = Ui.TextBox();
            b.PlaceholderText = hint;
            if (tall) { b.Multiline = true; b.AcceptsReturn = true; b.Height = 54; }
            b.Text = tall ? (value ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n") : value ?? "";
            b.TextChanged += (_, _) => Edit("act." + ActSlot + caption, t => set(Act(t), b.Text.Length == 0 ? null : tall ? b.Text.Replace("\r\n", "\n") : b.Text.Trim()));
            Add(Ui.Caption(caption), b);
        }
        void More(string text)
        {
            var b = Ui.Button(text);
            b.Margin = new Padding(0, 8, 0, 0);
            b.Click += (_, _) => EditComplexAction();
            Add(b);
        }
        switch (a?.Type)
        {
            case "keys":
                _recordKeys = Ui.Button("");
                _recordKeys.AutoSize = false;
                _recordKeys.Height = 44;
                _recordKeys.Font = Ui.Strong;
                _recordKeys.Margin = Padding.Empty;
                _recordKeys.Click += (_, _) => Record(!_recording);
                var keys = _keys = Ui.TextBox();
                keys.PlaceholderText = T("e.g. ctrl+shift+s");
                keys.Text = a.Keys ?? "";
                keys.TextChanged += (_, _) => { if (!_recording) { Edit("keys", t => Act(t).Keys = keys.Text.Trim().ToLowerInvariant()); ShowChord(); } };
                keys.KeyDown += RecordKey;
                keys.LostFocus += (_, _) => { if (_recording && keys == _keys) Record(false); };
                _recording = false;
                ShowChord();
                Add(_recordKeys, Ui.Caption(T("or type them")), keys);
                break;
            case "run":
                Box(T("Which program or file?"), a.Path, T("program, file or folder path"), (x, v) => x.Path = v);
                var pick = Ui.Row();
                var list = Ui.Button(T("Pick from the list")); list.Click += (_, _) => OpenJobs(ActSlot, "prog");
                var file = Ui.Button(T("Pick a file…")); file.Click += (_, _) => BrowseProgram();
                list.Margin = new Padding(0, 4, 6, 0); file.Margin = new Padding(0, 4, 0, 0);
                pick.Controls.AddRange(new Control[] { list, file });
                Add(pick);
                Box(T("Extra arguments"), a.Args, T("arguments (optional)"), (x, v) => x.Args = v);
                break;
            case "url":
                Box(T("Address"), a.Url, "youtube.com", (x, v) => x.Url = v);
                break;
            case "page" or "folder":
                var pages = Ui.Combo();
                foreach (var pg in _profile.Pages) pages.Items.Add($"{(pg.Folder ? T("Folder") : T("Page"))} · {pg.Name}");
                pages.SelectedIndex = _profile.Pages.FindIndex(p => p.Id == a.Page);
                pages.SelectedIndexChanged += (_, _) => { if (pages.SelectedIndex >= 0) Edit("target", t => Act(t).Page = _profile.Pages[pages.SelectedIndex].Id); };
                Add(Ui.Caption(T("Which page?")), pages);
                break;
            case "plugin":
                if (_server.Plugins.Find(a.Plugin?.Plugin)?.Actions.FirstOrDefault(i => i.Id == a.Plugin!.Item) is { Fields.Count: > 0 } item)
                    // Kartta zaten yazılı olan bilgi düğmede bir daha sorulmaz
                    BuildPluginFields(host, item, a.Plugin!, clear: false, skip: into is not null && _canvas.Selected?.Plugin is { } mine && mine.Plugin == a.Plugin!.Plugin ? _server.Plugins.DataItem(mine)?.Fields.Select(f => f.Id).ToHashSet() : null);
                break;
            case "text":
                Box(T("Text to type"), a.Text, T("Hello!"), (x, v) => x.Text = v, tall: true);
                Add(Hint(T("{date}, {time} and your variables are filled in.")));
                More(T("More settings…"));
                break;
            case "obs" when a.Key is "scene" or "mute" or "source" or null:
                if (a.Key == "source") Box(T("Source"), a.Text, "", (x, v) => x.Text = v);
                else Box(a.Key == "mute" ? T("Audio source") : T("Scene name"), a.Value, "", (x, v) => x.Value = v);
                if (!Obs.Connected) Add(Hint(T("OBS isn't connected. Set it up in Settings.")));
                More(T("Pick from OBS…"));
                break;
            case "ha":
                Box(T("Device"), a.Value, "light.living_room", (x, v) => x.Value = v);
                if (!HomeAssistant.Configured) Add(Hint(T("Home Assistant isn't set up. Set it up in Settings.")));
                More(T("Service and more…"));
                break;
            case "setvar":
                Box(T("Name"), a.Var, T("mode"), (x, v) => x.Var = v);
                Box(T("Value"), a.Value, T("game"), (x, v) => x.Value = v);
                Add(Hint(T("Show the variable on a tile as {name}, or use it in conditions and events.")));
                More(T("More settings…"));
                break;
            case "multi":
                var n = 0;
                foreach (var s in a.Steps ?? new())
                    Add(new Label { Text = $"{++n}.  {ActionText.Describe(s, _profile)}", ForeColor = Ui.Ink2, Height = 24, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Margin = Padding.Empty });
                More(n == 0 ? T("Add jobs…") : T("Edit the order and jobs…"));
                break;
            case "if":
                More(T("Set the condition and jobs…"));
                break;
        }
        host.ResumeLayout();
    }

    void EditComplexAction()
    {
        if (_canvas.Selected is not { } t || Slot(t, ActSlot) is not { } a) return;
        TileAction? result = null;
        if (a.Type == "multi")
        {
            using var dlg = new StepsDialog(T("Several actions"), a.Steps, _server, _profile);
            if (dlg.ShowDialog(this) == DialogResult.OK) result = new TileAction { Type = "multi", Steps = dlg.Result };
        }
        else
        {
            using var dlg = new StepDialog(a, _server, _profile);
            if (dlg.ShowDialog(this) == DialogResult.OK) result = dlg.Result;
        }
        if (result is not null) Edit("complex", x => SetSlot(x, ActSlot, result), refresh: true);
    }

    void BrowseProgram()
    {
        using var dlg = new OpenFileDialog { Title = T("Program or file to open"), Filter = T("Programs|*.exe;*.lnk;*.bat;*.cmd|All files|*.*") };
        if (dlg.ShowDialog(this) != DialogResult.OK || _canvas.Selected is not { } t) return;
        var tap = ActSlot == "tap";
        Edit("browse", x =>
        {
            var before = Act(x).Path;
            Act(x).Path = dlg.FileName;
            if (!tap) return;
            var job = JobOf("run");
            if (x.Icon is null || x.Icon == "glyph:E710" || x.Icon == job?.TileIcon || x.Icon == before) x.Icon = dlg.FileName;
            if (IsDefaultLabel(x.Label, "New tile", "Yeni kart") || x.Label == job?.Name || x.Label == Path.GetFileNameWithoutExtension(before)) x.Label = Path.GetFileNameWithoutExtension(dlg.FileName);
        }, refresh: true);
    }

    void ShowChord()
    {
        if (_recording) return;
        _recordKeys.Text = _keys.Text.Trim().Length == 0 ? T("Click, then press the keys") : Jobs.Keys(_keys.Text);
        _recordKeys.BackColor = Ui.Card;
    }

    void Record(bool on)
    {
        _recording = on;
        if (!on) { ShowChord(); return; }
        _recordKeys.Text = T("Press the keys now (Esc to cancel)");
        _recordKeys.BackColor = Ui.Accent;
        _recordKeys.ForeColor = Color.White;
        _keys.Focus();
    }

    void RecordKey(object? sender, KeyEventArgs e)
    {
        if (!_recording) return;
        e.SuppressKeyPress = true;
        e.Handled = true;
        if (e.KeyCode == Keys.Escape && e.Modifiers == Keys.None) { Record(false); return; }
        if (KeyName(e.KeyCode) is not { } name) return;
        var parts = new List<string>();
        if (e.Control) parts.Add("ctrl");
        if (e.Shift) parts.Add("shift");
        if (e.Alt) parts.Add("alt");
        if ((GetKeyState(0x5B) & 0x8000) != 0 || (GetKeyState(0x5C) & 0x8000) != 0) parts.Add("win");
        parts.Add(name);
        _recording = false;
        _keys.Text = string.Join("+", parts);
        ShowChord();
    }

    static bool Types(TileAction? a) => a?.Type is "keys" or "text" || a?.Steps?.Any(Types) == true || a?.Else?.Any(Types) == true;

    async Task TestTile()
    {
        if (_canvas.Selected is not { } t) return;
        if (Jobs.Shows(t) || t.Kind == "slider") { SetStatus(T("This tile shows information, there's nothing to press"), Ui.Muted); return; }
        var slot = _open is "hold" or "double" ? _open : "tap";
        if ((slot == "tap" ? Jobs.Missing(t, _profile, _server) : Jobs.Missing(Slot(t, slot), _profile, _server)) is { } miss) { SetStatus(miss, Ui.Warn); return; }
        var a = Slot(t, slot);
        if (a?.Type is "page" or "folder" or "back") { SetStatus(T("Navigation tiles only work on the tablet"), Ui.Muted); return; }
        try
        {
            // Tuş basan işler o an öndeki pencereye gider, o yüzden pencereyi değiştirecek zaman veriliyor.
            if (Types(a) || (t.Kind == "toggle" && slot == "tap" && Types(t.On?.Action)))
            {
                SetStatus(T("Runs in 3 seconds, switch to the target window…"), Ui.Cyan);
                await Task.Delay(3000);
                if (IsDisposed) return;
            }
            _canvas.Flash(t);
            var failed = false;
            if (t.Kind == "toggle" && slot == "tap")
                _server.Press(Clone(t), "tap", text => { failed = true; try { BeginInvoke(() => SetStatus(text, Ui.Accent)); } catch (InvalidOperationException) { } });
            else if (a is not null) await Actions.RunAsync(a);
            else return;
            if (!failed) SetStatus(T("Done"), Ui.Good);
        }
        catch (Exception ex) { SetStatus(T("Couldn't run: {0}", ex.Message), Ui.Accent); }
    }
}
