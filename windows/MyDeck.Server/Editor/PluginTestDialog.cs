using System.Diagnostics;
using MyDeck.Server.Core;

namespace MyDeck.Server.Editor;

/// <summary>Eklentiyi düzene koymadan deneme ekranı: ayarları değiştir, kartı gör, çıktısını ve hatasını oku. Dosya kaydedilince yeniden çalışır.</summary>
sealed class PluginTestDialog : DarkForm
{
    static readonly (int W, int H)[] Sizes = { (1, 1), (2, 1), (2, 2), (3, 2) };

    readonly DeckServer _server;
    readonly string _id;
    readonly Func<Tile, string>? _add;
    readonly Dictionary<string, Dictionary<string, string>> _args = new();
    readonly ScrollPanel _left = new() { Dock = DockStyle.Fill, BackColor = Ui.Panel, Inset = new Padding(20, 14, 0, 14) };
    readonly FlowLayoutPanel _fields = Ui.Stack(), _tips = Ui.Stack();
    readonly CardView _view;
    readonly Label _state = new() { AutoSize = false, Font = Ui.Strong, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false, AutoEllipsis = true };
    readonly TextBox _out = new() { Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Ui.Bg, ForeColor = Ui.Ink2, Font = new Font("Consolas", 9.5f) };
    readonly ModernButton _run = new() { Kind = ButtonKind.Primary, Glyph = Fx.I.Play, Height = 38, Dock = DockStyle.Top };
    readonly ModernToggle _auto = new() { Text = T("Run again when I save a file"), Checked = true, Dock = DockStyle.Bottom, Height = 30 };
    readonly Button _place, _script;
    readonly System.Windows.Forms.Timer _soon = new() { Interval = 450 };
    readonly TextBox _row = Ui.TextBox();
    FileSystemWatcher? _watch;
    PluginInfo? _plugin;
    PluginItem? _item;
    bool _action, _busy, _again;
    string? _broken;
    DateTime _quiet;
    PluginSpec? _trial;

    PluginHost Plugins => _server.Plugins;

    public PluginTestDialog(DeckServer server, string id, Func<Tile, string>? add)
    {
        (_server, _id, _add) = (server, id, add);
        BackColor = Ui.Panel; ForeColor = Ui.Ink; Font = Ui.Body;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(980, 640);

        // Sol: ne denenecek ve ayarları
        var side = new Panel { Dock = DockStyle.Left, Width = 340, BackColor = Ui.Panel };
        var go = new Panel { Dock = DockStyle.Bottom, Height = 96, BackColor = Ui.Panel, Padding = new Padding(20, 10, 20, 12) };
        go.Controls.Add(_run);
        go.Controls.Add(_auto);
        side.Controls.Add(_left);
        side.Controls.Add(go);
        _run.Click += (_, _) => Run();

        // Sağ: kart, sonuç, çıktı
        var main = new Panel { Dock = DockStyle.Fill, BackColor = Ui.Panel };
        _view = new CardView(server) { Bounds = new Rectangle(0, 0, 640, 300) };
        var sizes = new ChipRow(Sizes.Select(s => $"{s.W} × {s.H}").ToArray(), 1) { Location = new Point(16, 312), Width = 260, AccessibleName = T("Tile size") };
        sizes.Picked += i => { _view.Cells = Sizes[i]; _view.Invalidate(); };
        _state.SetBounds(290, 312, 330, 32);
        _tips.Location = new Point(16, 350);
        _tips.MaximumSize = new Size(604, 0);
        var frame = new Panel { BackColor = Ui.Bg, Padding = new Padding(12, 10, 4, 10) };
        _out.Dock = DockStyle.Fill;
        _out.AccessibleName = T("What the command printed");
        frame.Controls.Add(_out);
        main.Controls.AddRange(new Control[] { _view, sizes, _state, _tips, frame });
        void Place()
        {
            var top = _tips.Controls.Count == 0 ? 352 : _tips.Bottom + 8;
            frame.SetBounds(16, top, 604, Math.Max(60, main.Height - top - 12));
        }
        _tips.SizeChanged += (_, _) => Place();
        main.Resize += (_, _) => Place();

        var foot = new Panel { Dock = DockStyle.Bottom, Height = 58, BackColor = Ui.Panel };
        _script = Ui.Button(T("Open the script"));
        _script.Click += (_, _) => { if (ScriptFile() is { } f) Open(f); };
        var json = Ui.Button(T("Open plugin.json"));
        json.Click += (_, _) => { if (PluginManifest.Find(Dir) is { } f) Open(f); };
        var folder = ModernButton.Icon(Fx.I.Folder, T("Open the plugin's folder"));
        folder.Click += (_, _) => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Dir}\""));
        _place = Ui.Button(T("Add to the page"));
        _place.Visible = add is not null;
        _place.Click += (_, _) => { if (_item is not null) Say(_add!(TileOf(_item)), Ui.Good); };
        var ok = Ui.Button(T("Close"), width: 100);
        ok.DialogResult = DialogResult.OK;
        foot.Controls.AddRange(new Control[] { _script, json, folder, _place, ok });
        _script.Location = new Point(20, 11);
        json.Location = new Point(_script.Right + 6, 11);
        folder.Location = new Point(json.Right + 4, 11);
        ok.Location = new Point(ClientSize.Width - 20 - ok.Width, 11);
        _place.Location = new Point(ok.Left - 8 - _place.Width, 11);

        Controls.Add(main);
        Controls.Add(side);
        Controls.Add(foot);
        CancelButton = ok;

        _soon.Tick += (_, _) => { _soon.Stop(); Load(); if (_auto.Checked && !_action && _broken is null) Run(); };
        FormClosed += (_, _) =>
        {
            _watch?.Dispose(); _soon.Dispose();
            if (_trial is not null) Plugins.DropTrial(_trial);
        };
        Load();
        Watch();
        Shown += (_, _) => { if (!_action && _broken is null) Run(); };
    }

    string Dir => Path.Combine(Plugins.Folder, _id);

    void Say(string text, Color color) { _state.Text = text; _state.ForeColor = color; }

    static void Open(string file)
    {
        try { Process.Start(new ProcessStartInfo("notepad.exe", $"\"{file}\"")); }
        catch (System.ComponentModel.Win32Exception) { }
    }

    // Komutta adı geçen ve klasörde duran ilk dosya
    string? ScriptFile() => _item?.Command.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w.Trim('"', '\''))
        .Where(w => w.Length > 0 && w.IndexOfAny(Path.GetInvalidPathChars()) < 0 && !w.Contains('{') && Path.GetExtension(w).ToLowerInvariant() is not ("" or ".exe" or ".dll"))
        .Select(w => { try { return Path.GetFullPath(Path.Combine(Dir, w)); } catch (Exception e) when (e is ArgumentException or NotSupportedException) { return ""; } })
        .FirstOrDefault(f => f.StartsWith(Dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && File.Exists(f));

    // ---- Dosyalar değişince

    void Watch()
    {
        try
        {
            _watch = new FileSystemWatcher(Dir) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size };
            foreach (var x in new[] { "*.json", "*.ps1", "*.py", "*.js", "*.cmd", "*.bat", "*.vbs", "*.rb", "*.lua" }) _watch.Filters.Add(x);
            void Touched(object s, FileSystemEventArgs e)
            {
                try { BeginInvoke(() => { if (IsDisposed || _busy || DateTime.UtcNow < _quiet) return; _soon.Stop(); _soon.Start(); }); }
                catch (InvalidOperationException) { }
            }
            _watch.Changed += Touched; _watch.Created += Touched; _watch.Renamed += Touched;
            _watch.EnableRaisingEvents = true;
        }
        catch (Exception e) when (e is ArgumentException or IOException) { _auto.Visible = false; }
    }

    // ---- Eklentiyi oku

    string? _shape;

    new void Load()
    {
        try
        {
            var file = PluginManifest.Find(Dir) ?? throw new InvalidDataException(T("No plugin.json file found in the package."));
            var p = PluginManifest.Parse(ReadCalm(file));
            Plugins.Reload();
            _plugin = Plugins.Find(_id) ?? throw new InvalidDataException(T("There's no plugin '{0}'.", _id));
            _broken = null;
            Text = T("Try: {0}", _plugin.Name);
            var all = _plugin.Data.Select(d => (Action: false, Item: d)).Concat(_plugin.Actions.Select(a => (Action: true, Item: a))).ToList();
            var pick = all.FirstOrDefault(x => x.Item.Id == _item?.Id && x.Action == _action);
            if (pick.Item is null) pick = all[0];
            (_action, _item) = pick;
            // Betik kaydedilince kutular boşuna yeniden kurulmasın, yazılan yarıda kalmasın
            var shape = File.ReadAllText(file) + "|" + _action + _item.Id;
            if (shape == _shape) return;
            _shape = shape;
            Build(all);
        }
        catch (Exception ex)
        {
            _broken = PluginAdvice.Manifest(ex);
            Fail(_broken);
        }
        _auto.Visible = !_action;
        _run.Text = _action ? T("Run it") : T("Read again");
        _run.Enabled = _broken is null;
        _place.Enabled = _script.Enabled = _broken is null;
    }

    // Düzenleyici dosyayı kaydederken kısa süre kilitleyebilir
    static string ReadCalm(string file)
    {
        for (var i = 0; ; i++)
            try { return File.ReadAllText(file); }
            catch (IOException) when (i < 5) { Thread.Sleep(60); }
    }

    void Fail(string text)
    {
        Say(T("It didn't work"), Ui.Bad);
        Tips(new() { text });
        _out.Text = "";
    }

    Dictionary<string, string> Args => _args.TryGetValue(_item!.Id + _action, out var a) ? a : _args[_item.Id + _action] = new();

    void Build(List<(bool Action, PluginItem Item)> all)
    {
        var c = _left.Content;
        c.SuspendLayout();
        foreach (var x in c.Controls.Cast<Control>().Where(x => x != _fields && x != _row && x.Controls.Count == 0 || x is Panel { Controls: { Count: 1 } only } && only[0] == _row).ToList()) c.Controls.Remove(x);
        c.Controls.Clear();
        if (all.Count > 1)
        {
            c.Controls.Add(Ui.Caption(T("What do you want to try?")));
            var pick = Ui.Combo();
            foreach (var (act, it) in all) pick.Items.Add(act ? T("{0} (job)", it.Name) : it.Name);
            pick.SelectedIndex = all.FindIndex(x => x.Item == _item && x.Action == _action);
            pick.SelectedIndexChanged += (_, _) =>
            {
                (_action, _item) = all[pick.SelectedIndex];
                Forget();
                BeginInvoke(() => { Load(); if (!_action) Run(); else Idle(); });
            };
            c.Controls.Add(pick);
        }
        else c.Controls.Add(new Label { Text = _item!.Name, Font = Ui.Strong, AutoSize = true, UseMnemonic = false });
        if (_item!.Description is { Length: > 0 } d) c.Controls.Add(new Label { Text = d, ForeColor = Ui.Muted, Font = Ui.Small, AutoSize = true, Margin = new Padding(0, 6, 0, 0), UseMnemonic = false });

        foreach (var x in _fields.Controls.Cast<Control>().ToList()) x.Dispose();
        _fields.Controls.Clear();
        new PluginFieldBoxes
        {
            Host = _fields, Plugins = Plugins, Plugin = _plugin!, Item = _item, Args = () => Args, Fit = Fit, Say = Say,
            Set = (id, v) => { Args[id] = v; if (!_action) { _soon.Stop(); _soon.Start(); } },
            KeyChanged = () => { if (!_action) Run(); },
        }.Build();
        c.Controls.Add(_fields);
        if (_action && _plugin!.Data.Any(x => x.RowAction == _item.Id))
        {
            c.Controls.Add(Ui.Caption(T("Which row was tapped?")));
            c.Controls.Add(_row.Parent ?? _row);
        }
        c.ResumeLayout();
        Fit();
    }

    void Fit()
    {
        void Wide(Control c, int w)
        {
            switch (c)
            {
                case FlowLayoutPanel { FlowDirection: FlowDirection.TopDown } f: foreach (Control x in f.Controls) Wide(x, w - x.Margin.Horizontal); break;
                case FlowLayoutPanel row:
                    var kids = row.Controls.Cast<Control>().ToList();
                    bool Flex(Control x) => (x.Tag ?? (x.Controls.Count == 1 ? x.Controls[0].Tag : null)) as string == "flex";
                    foreach (var x in kids.Where(Flex)) Wide(x, w - kids.Where(k => k != x).Sum(k => k.Width + k.Margin.Horizontal) - x.Margin.Horizontal);
                    break;
                case Label { AutoSize: true } l: l.MaximumSize = new Size(w, 0); break;
                case Panel { Controls: { Count: 1 } only } when only[0] is ModernTextBox box: box.Width = w; break;
                default: c.Width = w; break;
            }
        }
        Wide(_left.Content, 340 - 40);
    }

    // ---- Çalıştır

    void Forget()
    {
        if (_trial is not null) Plugins.DropTrial(_trial);
        _trial = null;
        _view.Tile = null;
        _view.Invalidate();
    }

    void Idle()
    {
        _view.Tile = TileOf(_item!);
        _view.Invalidate();
        Say("", Ui.Muted);
        Tips(new() { T("This does the real thing. It only runs when you press the button.") }, calm: true);
        _out.Text = "";
    }

    Tile TileOf(PluginItem item) => TileOf(item, _view.Cells);
    Tile TileOf(PluginItem item, (int W, int H) cells) => _action
        ? new Tile { Id = "deneme", W = 1, H = 1, Label = item.Name, Icon = item.Icon ?? "glyph:EA86", Action = new TileAction { Type = "plugin", Plugin = new PluginSpec { Plugin = _id, Item = item.Id, Args = Args.Count > 0 ? new(Args) : null } } }
        : new Tile { Id = "deneme", W = cells.W, H = cells.H, Kind = "plugin", Label = item.Name, Plugin = new PluginSpec { Plugin = _id, Item = item.Id, Args = Args.Count > 0 ? new(Args) : null } };

    async void Run()
    {
        if (_item is null || _plugin is null || _broken is not null) return;
        if (_busy) { _again = true; return; }
        _busy = true;
        _soon.Stop();
        var (item, plugin, action) = (_item, _plugin, _action);
        var spec = PluginHost.TrialSpec(_id, item.Id, Args);
        try
        {
            if (!action && _trial is not null && PluginHost.Key(_trial) != PluginHost.Key(spec)) Plugins.DropTrial(_trial);
            _trial = action ? null : spec;
            var tile = TileOf(item);
            if (!action) tile.Plugin = spec;
            _view.Tile = tile;
            _view.Invalidate();
            if (Plugins.Unset(plugin, item, Args) is { } f)
            {
                Say(T("{0} is empty", f.Name), Ui.Warn);
                Tips(new());
                _out.Text = "";
                return;
            }
            Say(T("Running"), Ui.Muted);
            _run.Enabled = false;
            var run = action ? await Plugins.TryActionAsync(plugin, item, Args, _row.Text.Trim() is { Length: > 0 } row ? row : null) : await Plugins.TryAsync(plugin, item, spec);
            if (IsDisposed || _item != item && _item?.Id != item.Id) return;
            _view.Invalidate();
            var took = run.Took.TotalSeconds.ToString("0.0", L.Culture);
            if (run.Ok) Say(action ? T("Done in {0} s", took) : T("Read in {0} s, repeats every {1} s", took, Math.Max(2, item.Seconds)), Ui.Good);
            else Say(T("It didn't work"), Ui.Bad);
            var tips = action ? new List<string>() : PluginAdvice.For(run, item);
            // Sebep hep yazar; bozuk JSON'da ve uzun sürende ipucu zaten sebebin kendisidir
            if (!run.Ok && (tips.Count == 0 || run.Kind is not ("broken" or "slow"))) tips.Insert(0, Reason(run));
            Tips(tips);
            var text = Printed(run);
            _out.ScrollBars = text.Length > 900 || text.Count(c => c == '\n') > 10 ? ScrollBars.Vertical : ScrollBars.None;
            _out.Text = text;
        }
        finally
        {
            _busy = false;
            // Betik kendi klasörüne bir şey yazdıysa bu yeni bir kayıt sayılmasın
            _quiet = DateTime.UtcNow.AddMilliseconds(300);
            if (!IsDisposed) _run.Enabled = _broken is null;
        }
        if (_again && !IsDisposed) { _again = false; Run(); }
    }

    static string Reason(PluginHost.Run run) => run.Kind switch
    {
        "net" => T("Couldn't reach the server"),
        "own" => T("The plugin said this itself: {0}", run.Why),
        "broken" => run.Why,
        "slow" => T("the command didn't finish in time"),
        _ => run.Why.Split('\n')[0].Trim(),
    };

    static string Printed(PluginHost.Run run)
    {
        var parts = new List<string>();
        if (run.Err.Length > 0) parts.Add(T("Error output:") + "\n" + run.Err);
        if (run.Out.Length > 0) parts.Add((run.Err.Length > 0 ? T("What it printed:") + "\n" : "") + run.Out);
        if (parts.Count == 0) parts.Add(run.Ok || run.Why.Length == 0 ? T("The command printed nothing.") : run.Why);
        var text = string.Join("\n\n", parts).Replace("\r\n", "\n").Replace("\n", "\r\n");
        return text.Length > 20_000 ? text[..20_000] + "…" : text;
    }

    void Tips(List<string> list, bool calm = false)
    {
        _tips.SuspendLayout();
        foreach (var c in _tips.Controls.Cast<Control>().ToList()) c.Dispose();
        _tips.Controls.Clear();
        foreach (var t in list.Take(4))
            _tips.Controls.Add(new Label { Text = t.Length > 260 ? t[..259] + "…" : t, ForeColor = calm ? Ui.Muted : Ui.Warn, AutoSize = true, MaximumSize = new Size(600, 0), Margin = new Padding(0, 0, 0, 4), UseMnemonic = false });
        _tips.ResumeLayout();
        // Hiç ipucu yokken boyu değişmeyebilir, yerleşim yine de yenilensin
        _tips.Parent?.PerformLayout();
        if (_tips.Parent is { } p) { p.Width++; p.Width--; }
    }

    /// <summary>Kartı temadaki haliyle, seçilen ölçüde çizer.</summary>
    sealed class CardView : Control
    {
        readonly DeckServer _server;
        readonly DeckCanvas _canvas = new();
        public Tile? Tile;
        public (int W, int H) Cells = (2, 1);

        public CardView(DeckServer server)
        {
            _server = server;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            AccessibleName = T("Tile preview");
            var profile = server.CurrentProfile;
            (_canvas.Server, _canvas.Profile, _canvas.Page) = (server, profile, new Page { Id = "deneme", Cols = 6, Rows = 4, Wallpaper = profile.Pages.FirstOrDefault()?.Wallpaper });
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            _canvas.PaintBackdrop(g, ClientRectangle);
            using (var line = new Pen(Ui.Border)) { g.DrawLine(line, 0, Height - 1, Width, Height - 1); g.DrawLine(line, 0, 0, 0, Height); }
            if (Tile is not { } t) return;
            (t.X, t.Y, t.W, t.H) = (0, 0, Cells.W, Cells.H);
            var size = _canvas.TileSize(t);
            var k = Math.Min(1.25f, Math.Min((Width - 60) / size.Width, (Height - 44) / size.Height));
            _canvas.PaintTile(g, t, new RectangleF((Width - size.Width * k) / 2, (Height - size.Height * k) / 2, size.Width * k, size.Height * k), false);
        }

        protected override void Dispose(bool d) { if (d) _canvas.Dispose(); base.Dispose(d); }
    }
}
