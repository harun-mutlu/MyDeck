#pragma warning disable CS8602, CS8604
using System.Text.Json;
using MyDeck.Server.Core;

namespace MyDeck.Server.Editor;

sealed partial class EditorForm : DarkForm
{
    readonly DeckServer _server;
    Profile _profile;
    Page? _page;

    readonly DeckCanvas _canvas;
    readonly PageGrid _pages;
    readonly TextBox _pageName;
    readonly ModernStepper _cols, _rows;
    readonly ModernToggle _startPage, _smartReturn, _folderToggle;
    readonly FlowLayoutPanel _appChips;
    readonly ModernSegmented _shape;
    readonly Label _pageTitle, _pageSub, _pageWarn, _saveState, _devicePill;
    readonly ModernTextBox _search;
    readonly Label _gridInfo;
    readonly Label _status;

    FlowLayoutPanel _sliderBox = null!;
    ComboBox _sliderTarget = null!;

    FlowLayoutPanel _liveBox = null!, _presetRow = null!, _metricRow = null!, _metric2Row = null!, _infoRow = null!, _styleRow = null!, _colorModeRow = null!, _color2Row = null!;
    ComboBox _preset = null!, _metric = null!, _metric2 = null!, _style = null!, _seconds = null!, _colorMode = null!;
    readonly ComboBox[] _info = new ComboBox[4];
    Button _color2 = null!, _color2Clear = null!;

    FlowLayoutPanel _mediaBox = null!;
    ComboBox _mediaApp = null!;
    ModernToggle _mediaTint = null!, _mediaControls = null!, _mediaTimes = null!;

    FlowLayoutPanel _clockBox = null!, _timerBox = null!, _weatherBox = null!;
    CityBox _city = null!;
    ComboBox _clockStyle = null!, _clockZone = null!, _timerMode = null!, _timerPreset = null!, _weatherView = null!;
    ModernToggle _clockSec = null!, _clockDate = null!;
    ModernStepper _timerMin = null!, _timerSec = null!;
    FlowLayoutPanel _timerLength = null!;

    FlowLayoutPanel _pluginBox = null!, _pluginFields = null!;

    sealed record PluginChoice(string Plugin, PluginItem Item, string Name)
    {
        public override string ToString() => Name;
    }
    static readonly (string Key, string Name)[] ClockStyles = { ("digital", T("Digital")), ("analog", T("Analog")) };
    static readonly (string Zone, string City, string Name)[] Zones =
    {
        ("", "", T("This tablet's time")), ("Europe/Istanbul", T("Istanbul"), T("Istanbul")), ("Europe/London", T("London"), T("London")),
        ("Europe/Berlin", "Berlin", "Berlin"), ("Europe/Paris", "Paris", "Paris"), ("Europe/Moscow", T("Moscow"), T("Moscow")),
        ("Asia/Dubai", "Dubai", "Dubai"), ("Asia/Shanghai", T("Beijing"), T("Beijing")), ("Asia/Seoul", T("Seoul"), T("Seoul")),
        ("Asia/Tokyo", "Tokyo", "Tokyo"), ("Australia/Sydney", T("Sydney"), T("Sydney")), ("America/New_York", "New York", "New York"),
        ("America/Chicago", "Chicago", "Chicago"), ("America/Los_Angeles", "Los Angeles", "Los Angeles"),
    };
    static readonly (string Key, string Name)[] TimerModes = { ("countdown", T("Countdown")), ("stopwatch", T("Stopwatch")) };
    static readonly (string Name, int Seconds)[] TimerPresets =
    {
        (T("Tea"), 180), (T("Egg"), 420), ("Pomodoro", 1500), (T("Break"), 300), (T("Brew"), 900), (T("Pasta"), 600), (T("Laundry"), 3600),
    };
    // Eklentinin zengin kartı birden çok biçimde çizilebiliyorsa burada seçilir
    FlowLayoutPanel _richBox = null!;
    ComboBox _richView = null!;
    string[] _richKeys = Array.Empty<string>();
    static string RichName(string key) => key switch
    {
        "values" => T("With bars"), "rings" => T("With rings"), "list" => T("As a list"),
        "graph" => T("Graph"), "number" => T("Only the last value"),
        "cover" => T("Fill the tile"), "whole" => T("Show the whole picture"),
        "status" => T("Status lights"), _ => key,
    };

    static readonly (string Key, string Name)[] WeatherViews =
        { ("now", T("Now")), ("hours", T("Now + hourly (2×2 and larger)")), ("tomorrow", T("Tomorrow")) };
    readonly System.Windows.Forms.Timer _liveTimer = new() { Interval = 1000 };

    readonly System.Windows.Forms.Timer _saveTimer = new() { Interval = 250 };
    readonly Stack<string> _undo = new(), _redo = new();
    string _lastUndoKey = "";
    DateTime _lastUndoAt;
    bool _loading, _recording;
    Tile? _clipboard;

    sealed record Preset(string Name, string Label, string Metric, string? Metric2, string[] Info);

    static readonly Preset[] Presets =
    {
        new("CPU", "CPU", "cpu", "cpu.temp", new[] { "cpu.clock", "cpu.temp", "cpu.power", "cpu.procs" }),
        new(T("CPU temperature"), T("CPU temperature"), "cpu.temp", null, new[] { "cpu.hotcore", "cpu.power" }),
        new(T("CPU power"), T("CPU power"), "cpu.power", null, new[] { "cpu.temp", "cpu.clock" }),
        new("GPU", "GPU", "gpu", "gpu.temp", new[] { "gpu.vram", "gpu.clock", "gpu.temp", "gpu.power" }),
        new("RAM", "RAM", "ram", null, new[] { "ram.used", "ram.free" }),
        new("RAM + Disk", "RAM · Disk", "ram", "disk", new[] { "disk", "disk.total" }),
        new("Disk", "Disk", "disk", null, new[] { "disk.read", "disk.write" }),
        new("VRAM", "VRAM", "gpu.vrampct", null, new[] { "gpu.vram" }),
        new(T("GPU power"), T("GPU power"), "gpu.power", null, new[] { "gpu.temp", "gpu.clock" }),
        new(T("GPU temperature"), T("GPU temperature"), "gpu.temp", null, new[] { "gpu.fan", "gpu.power" }),
    };

    static readonly (string Key, string Name)[] Styles = { ("area", T("Area")), ("line", T("Line")), ("bars", T("Bars")) };
    static readonly (int Sec, string Name)[] Durations = { (30, T("30 seconds")), (60, T("1 minute")), (300, T("5 minutes")) };
    static readonly (string Key, string Name)[] ColorModes = { ("card", T("Tile color")), ("load", T("By load (green → yellow → red)")) };

    sealed record MetricItem(string? Key, string Name)
    {
        public override string ToString() => Name;
    }

    public EditorForm(DeckServer server)
    {
        _server = server;
        _profile = Profile.Load(server.ProfilePath);

        Text = T("MyDeck · Editor");
        BackColor = Ui.Bg;
        ForeColor = Ui.Ink;
        Font = new Font("Segoe UI", 9.5f);
        ClientSize = new Size(1380, 760);
        MinimumSize = new Size(1100, 620);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;

        var left = new ScrollPanel { Dock = DockStyle.Left, Width = 268, BackColor = Ui.Panel, Inset = new Padding(16, 14, 0, 14) };
        var leftStack = left.Content;

        var pagesHead = new Panel { Width = 236, Height = 30, BackColor = Ui.Panel, Margin = new Padding(0, 0, 0, 6) };
        pagesHead.Controls.Add(new Label { Text = T("Pages"), Font = Ui.Strong, ForeColor = Ui.Ink2, AutoSize = true, Location = new Point(0, 6) });
        var addPageBtn = ModernButton.Icon(Fx.I.Add, T("Add a page or folder"), size: 30);
        addPageBtn.Location = new Point(206, 0);
        addPageBtn.Click += (_, _) =>
        {
            var m = new ContextMenuStrip { ShowImageMargin = false };
            m.Items.Add(T("New page"), null, (_, _) => AddPage(folder: false));
            m.Items.Add(T("New folder"), null, (_, _) => AddPage(folder: true));
            m.Show(addPageBtn, new Point(0, addPageBtn.Height));
        };
        pagesHead.Controls.Add(addPageBtn);
        leftStack.Controls.Add(pagesHead);

        _pages = new PageGrid { Width = 236 };
        _pages.Bind(() => _profile.Pages, pg => pg.Id == _profile.Start);
        _pages.SelectedIndexChanged += (_, _) => { if (!_loading && _pages.SelectedIndex >= 0 && _pages.SelectedIndex < _profile.Pages.Count) ShowPage(_profile.Pages[_pages.SelectedIndex]); };
        _pages.ContextMenuAt += (i, pt) =>
        {
            var m = new ContextMenuStrip { ShowImageMargin = false };
            m.Items.Add(T("Move up"), null, (_, _) => MovePage(-1)).Enabled = i > 0;
            m.Items.Add(T("Move down"), null, (_, _) => MovePage(1)).Enabled = i < _profile.Pages.Count - 1;
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(T("Share this page…"), null, (_, _) => SharePage());
            m.Items.Add(T("Delete page"), null, (_, _) => DeletePage());
            m.Show(_pages, pt);
        };
        leftStack.Controls.Add(_pages);

        var pageCard = new CardStack { Width = 236, AutoSize = true };
        pageCard.Controls.Add(Ui.Caption(T("Page name")));
        _pageName = Ui.TextBox(); _pageName.Width = 210;
        _pageName.TextChanged += (_, _) => { if (_loading || _page is null) return; PushUndo("pageName"); _page.Name = _pageName.Text; _pages.Invalidate(); UpdatePageHeader(); ScheduleSave(); };
        pageCard.Controls.Add(_pageName);

        pageCard.Controls.Add(Ui.Caption(T("Grid · columns × rows")));
        var gridRow = Ui.Row();
        _cols = new ModernStepper { Minimum = 1, Maximum = 15, Width = 96 };
        _rows = new ModernStepper { Minimum = 1, Maximum = 15, Width = 96 };
        _cols.ValueChanged += (_, _) => ResizeGrid();
        _rows.ValueChanged += (_, _) => ResizeGrid();
        gridRow.Controls.AddRange(new Control[] { _cols, new Label { Text = "×", AutoSize = true, ForeColor = Ui.Muted, Margin = new Padding(6, 9, 6, 0) }, _rows });
        pageCard.Controls.Add(gridRow);

        pageCard.Controls.Add(Ui.Caption(T("Tile shape")));
        _shape = new ModernSegmented { Width = 210 };
        _shape.Items = new[] { T("Fill"), T("Square") };
        _shape.Glyphs = new[] { Fx.I.Expand, Fx.I.Square };
        _shape.SelectedIndexChanged += (_, _) =>
        {
            if (_loading || _page is null) return;
            PushUndo("shape");
            _page.Shape = _shape.SelectedIndex == 1 ? "square" : null;
            UpdateGridInfo();
            _canvas.Invalidate();
            ScheduleSave();
        };
        pageCard.Controls.Add(_shape);
        _gridInfo = new Label { ForeColor = Ui.Muted, AutoSize = false, Width = 210, Height = 36, Margin = new Padding(0, 2, 0, 4), Font = Ui.Small };
        pageCard.Controls.Add(_gridInfo);

        _startPage = new ModernToggle { Text = T("Start page"), Width = 210 };
        _startPage.CheckedChanged += (_, _) =>
        {
            if (_loading || _page is null) return;
            if (!_startPage.Checked) { _loading = true; _startPage.Checked = _profile.Start == _page.Id; _loading = false; return; }
            if (_page.Folder) { _loading = true; _startPage.Checked = false; _loading = false; SetStatus(T("A folder can't be the start page"), Ui.Muted); return; }
            PushUndo("start"); _profile.Start = _page.Id; _pages.Invalidate(); ScheduleSave();
        };
        pageCard.Controls.Add(_startPage);
        _folderToggle = new ModernToggle { Text = T("Folder page"), Width = 210 };
        ModernButton.SharedTip.SetToolTip(_folderToggle, T("Folders are skipped when swiping; they open from a tile."));
        _folderToggle.CheckedChanged += (_, _) =>
        {
            if (_loading || _page is null) return;
            if (_folderToggle.Checked && _profile.Start == _page.Id)
            {
                _loading = true; _folderToggle.Checked = false; _loading = false;
                SetStatus(T("The start page can't be a folder. Make another page the start page first"), Ui.Muted);
                return;
            }
            if (_folderToggle.Checked && _profile.Pages.Count(x => !x.Folder) <= 1)
            {
                _loading = true; _folderToggle.Checked = false; _loading = false;
                SetStatus(T("At least one normal page must remain"), Ui.Muted);
                return;
            }
            PushUndo("folder"); _page.Folder = _folderToggle.Checked; _startPage.Enabled = !_page.Folder; _pages.Invalidate(); ScheduleSave();
        };
        pageCard.Controls.Add(_folderToggle);
        leftStack.Controls.Add(pageCard);

        var smartCard = new CardStack { Width = 236, AutoSize = true };
        smartCard.Controls.Add(Ui.Caption(T("Smart profile · open in these apps")));
        _appChips = new FlowLayoutPanel { Width = 212, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, BackColor = Ui.Card, Margin = new Padding(0, 0, 0, 4), MaximumSize = new Size(212, 0) };
        smartCard.Controls.Add(_appChips);
        _smartReturn = new ModernToggle { Text = T("Go back to the previous page when I leave"), Width = 210 };
        _smartReturn.CheckedChanged += (_, _) => { if (_loading) return; PushUndo("smartReturn"); _profile.SmartReturn = _smartReturn.Checked; ScheduleSave(); };
        smartCard.Controls.Add(_smartReturn);
        leftStack.Controls.Add(smartCard);

        leftStack.Controls.Add(new Label
        {
            Text = T("Right-click a page to reorder or delete it."),
            ForeColor = Ui.Muted, Width = 236, Height = 48, Margin = new Padding(0, 2, 0, 0), Font = Ui.Small,
        });

        _canvas = new DeckCanvas { Dock = DockStyle.Fill, Profile = _profile, Device = server.LastDeviceSize, Server = server };
        _canvas.Missing = t => t == _newTile ? null : Jobs.Missing(t, _profile, _server);
        BuildPanel();

        _liveTimer.Tick += (_, _) =>
        {
            var gifs = _page?.Tiles.Any(t => t.Gif?.Path is not null) == true;
            var sliders = _page?.Tiles.Any(t => t.Kind == "slider") == true;
            _liveTimer.Interval = _page?.Tiles.Any(t => t.Kind == "weather") == true ? 33 : gifs ? 60 : sliders ? 250 : 1000;
            if ((gifs || sliders || _page?.Tiles.Any(t => t.IsLive || t.Kind is "media" or "clock" or "weather" or "plugin") == true) && _drag0()) _canvas.Invalidate();
            if (_canvas.Selected is { Kind: "plugin" } pt && _open == "tap" && RichKeys(pt) is { } keys && !keys.SequenceEqual(_richKeys)) LateRich(pt);
            if (_canvas.Selected is { Kind: "plugin" } lt) LateLook(lt);
            if (_canvas.Selected is { } st && (Jobs.Shows(st) || st.Kind == "slider" || st.Gif?.Path is not null)) _stage.Invalidate();
        };
        _liveTimer.Start();
        FormClosed += (_, _) => _liveTimer.Dispose();
        _canvas.SelectionChanged += ShowSelection;
        _canvas.BeforeChange += PushUndo;
        _canvas.Changed += ScheduleSave;
        _canvas.EmptyCellClicked += AddTile;
        _canvas.ContextMenuAt += ShowContextMenu;

        var center = new Panel { Dock = DockStyle.Fill, BackColor = Ui.Bg, Padding = new Padding(22, 16, 22, 12) };
        var centerHead = new Panel { Dock = DockStyle.Top, Height = 56, BackColor = Ui.Bg };
        _pageTitle = new Label { Font = new Font("Segoe UI Semibold", 17f), ForeColor = Ui.Ink, AutoSize = true, Location = new Point(0, 0) };
        _pageSub = new Label { Font = Ui.Small, ForeColor = Ui.Muted, AutoSize = true, Location = new Point(2, 34) };
        var showOnTablet = Ui.Button(T("Show on tablet")); ((ModernButton)showOnTablet).Glyph = Fx.I.Tablet;
        showOnTablet.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        showOnTablet.Click += (_, _) =>
        {
            if (_page is null) return;
            Save();
            _server.ShowPageOnTablets(_page.Id);
            SetStatus(T("Tablet switched to “{0}”", _page.Name), Ui.Good);
        };
        _pageWarn = new Label { Font = Ui.Small, ForeColor = Ui.Warn, AutoSize = true };
        centerHead.Controls.AddRange(new Control[] { _pageTitle, _pageSub, _pageWarn, showOnTablet });
        centerHead.Resize += (_, _) => showOnTablet.Location = new Point(centerHead.Width - showOnTablet.Width, 6);

        var lib = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 60, BackColor = Ui.Bg, ColumnCount = 9, RowCount = 1, Padding = new Padding(0, 6, 0, 0) };
        var libHead = new Label
        {
            Dock = DockStyle.Bottom, Height = 24, ForeColor = Ui.Muted, Font = Ui.Small, TextAlign = ContentAlignment.BottomLeft,
            Text = T("Add a tile: pick a kind or click an empty spot on the page"),
        };
        var n = 0;
        foreach (var (name, glyph, job, cat) in new (string, string, string?, string?)[]
        {
            (T("Button"), Fx.I.Touch, null, "prog"), (T("On / off"), Fx.I.ToggleIcon, "local", null), (T("Slider"), Fx.I.Sliders, "slider", null),
            (T("Graph"), Fx.I.Chart, "cpu", null), (T("Media"), Fx.I.Music, "media", null), (T("Clock"), Fx.I.Clock, "clock", null),
            (T("Counter"), Fx.I.History, "timer", null), (T("Forecast"), Fx.I.Cloud, "weather", null), ("Discord", Fx.I.Mic, null, "discord"),
        })
        {
            lib.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 9));
            var b = new ModernButton { Text = name, Glyph = glyph, Stacked = true, Dock = DockStyle.Fill, Margin = new Padding(n == 0 ? 0 : 3, 0, n == 8 ? 0 : 3, 0), Font = Ui.Small };
            b.Click += (_, _) => AddFromStrip(job, cat);
            lib.Controls.Add(b, n++, 0);
        }
        center.Controls.Add(_canvas);
        center.Controls.Add(centerHead);
        center.Controls.Add(libHead);
        center.Controls.Add(lib);
        BuildJobs(center);
        _canvas.BackColor = Ui.Bg;

        var top = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = Ui.Panel, Padding = new Padding(14, 0, 14, 0) };
        var logo = Fx.Logo(30); logo.Location = new Point(14, 12);
        var brand = new Label { Text = "MyDeck", Font = new Font("Segoe UI Semibold", 12f), ForeColor = Ui.Ink, AutoSize = true, Location = new Point(52, 15) };
        _search = (ModernTextBox)Ui.TextBox();
        _search.Width = 300;
        _search.PlaceholderText = T("Search tiles or pages · Enter  (Ctrl+K)");
        _search.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; RunSearch(); } else if (e.KeyCode == Keys.Escape) { _search.Text = ""; _canvas.Focus(); } };
        var searchHost = new FlowLayoutPanel { Location = new Point(140, 9), Size = new Size(300, 38), BackColor = Ui.Panel, Margin = Padding.Empty, WrapContents = false };
        _search.Margin = Padding.Empty;
        searchHost.Controls.Add(_search);
        _devicePill = new Label { AutoSize = false, Size = new Size(230, 28), Location = new Point(456, 13), Font = Ui.Small, TextAlign = ContentAlignment.MiddleCenter };
        _devicePill.Paint += PaintDevicePill;
        var tools = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 470, BackColor = Ui.Panel, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Padding = new Padding(0, 10, 0, 0) };
        var virt = Ui.Button(T("Virtual deck"), primary: true); ((ModernButton)virt).Glyph = Fx.I.Monitor;
        virt.Margin = new Padding(10, 0, 0, 0);
        virt.Click += (_, _) => { Save(); VirtualDeck.Open(_server); };
        var backupBtn = ModernButton.Icon(Fx.I.Library, T("Backup and sharing"));
        backupBtn.Click += (_, _) =>
        {
            var m = new ContextMenuStrip { ShowImageMargin = false };
            m.Items.Add(T("Back up…"), null, (_, _) => ExportBackup());
            m.Items.Add(T("Load a backup or add a package…"), null, (_, _) => ImportBackup());
            m.Items.Add(T("Share this page…"), null, (_, _) => SharePage());
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(T("Restore an earlier version…"), null, (_, _) => RestoreAuto());
            m.Show(backupBtn, new Point(0, backupBtn.Height));
        };
        var sep1 = new Panel { Width = 1, Height = 22, BackColor = Ui.Border, Margin = new Padding(8, 6, 8, 0) };
        var sep2 = new Panel { Width = 1, Height = 22, BackColor = Ui.Border, Margin = new Padding(8, 6, 8, 0) };
        var tabletB = ModernButton.Icon(Fx.I.Tablet, T("Tablet settings")); tabletB.Click += (_, _) => EditTablet();
        var pluginsB = ModernButton.Icon(Fx.I.Puzzle, T("Plugins")); pluginsB.Click += (_, _) => EditPlugins();
        var eventsB = ModernButton.Icon(Fx.I.Bolt, T("Variables and events")); eventsB.Click += (_, _) => EditEvents();
        var looksB = ModernButton.Icon(Fx.I.Palette, T("Appearance and wallpaper (tablet)")); looksB.Click += (_, _) => EditAppearance();
        var redoB = ModernButton.Icon(Fx.I.Redo, T("Redo (Ctrl+Y)")); redoB.Click += (_, _) => Redo();
        var undoB = ModernButton.Icon(Fx.I.Undo, T("Undo (Ctrl+Z)")); undoB.Click += (_, _) => Undo();
        var feedback = new ModernButton { Glyph = Fx.I.Feedback, Height = 34, AutoSize = true, Margin = new Padding(6, 0, 0, 0), AccessibleName = T("Send feedback") };
        ModernButton.SharedTip.SetToolTip(feedback, T("Send feedback"));
        feedback.Click += (_, _) => { using var dlg = new FeedbackDialog(_server); dlg.ShowDialog(this); };
        // Dar pencerede yalnız simgesi kalır, tablet yazısının üstüne binmesin
        void FitTop()
        {
            var text = top.Width >= 1330 ? T("Feedback") : "";
            if (feedback.Text != text) feedback.Text = text;
            tools.Width = 470 + feedback.GetPreferredSize(Size.Empty).Width + 6;
            tools.Left = top.ClientSize.Width - top.Padding.Right - tools.Width;
            tools.PerformLayout();
            // Bağlantı yazısı düğmelerin üstüne binmesin; sığmayan ad kısalır
            if (tools.Controls.Count > 0) _devicePill.Width = Math.Clamp(tools.Left + tools.Controls.Cast<Control>().Min(c => c.Left) - _devicePill.Left - 8, 60, 230);
        }
        top.Resize += (_, _) => FitTop();
        tools.Controls.AddRange(new Control[] { virt, feedback, sep1, backupBtn, tabletB, pluginsB, eventsB, looksB, sep2, redoB, undoB });
        FitTop();
        top.Controls.AddRange(new Control[] { logo, brand, searchHost, _devicePill, tools });
        var topLine = new Panel { Dock = DockStyle.Top, Height = 1, BackColor = Ui.Border };

        var statusBar = new Panel { Dock = DockStyle.Bottom, Height = 32, BackColor = Ui.Panel, Padding = new Padding(16, 0, 16, 0) };
        _status = new Label { Dock = DockStyle.Fill, ForeColor = Ui.Muted, TextAlign = ContentAlignment.MiddleLeft, Font = Ui.Small };
        _saveState = new Label { Dock = DockStyle.Right, Width = 200, ForeColor = Ui.Good, TextAlign = ContentAlignment.MiddleRight, Font = Ui.Small, Text = T("Saved") };
        statusBar.Controls.Add(_status);
        statusBar.Controls.Add(_saveState);
        var statusLine = new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = Ui.Border };
        var leftLine = new Panel { Dock = DockStyle.Left, Width = 1, BackColor = Ui.Border };
        var rightLine = new Panel { Dock = DockStyle.Right, Width = 1, BackColor = Ui.Border };

        Controls.Add(center);
        Controls.Add(rightLine);
        Controls.Add(_side);
        Controls.Add(leftLine);
        Controls.Add(left);
        Controls.Add(statusLine);
        Controls.Add(statusBar);
        Controls.Add(topLine);
        Controls.Add(top);
        server.ClientsChanged += OnClientsChanged;
        FormClosed += (_, _) => server.ClientsChanged -= OnClientsChanged;

        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); Save(); };
        server.DeviceSizeChanged += OnDeviceSize;
        FormClosed += (_, _) => server.DeviceSizeChanged -= OnDeviceSize;

        FitSide();
        RefreshPages();
        ShowPage(_profile.Pages.FirstOrDefault(pg => pg.Id == _profile.Start) ?? _profile.Pages[0]);
        SetStatus(T("Preview {0}×{1} · changes go to the tablet right away", _canvas.Device.Width, _canvas.Device.Height), Ui.Muted);
    }

    void BuildKindBoxes(FlowLayoutPanel p)
    {
        _sliderBox = Ui.Stack();
        _sliderBox.Controls.Add(Ui.Caption(T("Which audio")));
        _sliderTarget = Ui.Combo();
        _sliderTarget.SelectedIndexChanged += (_, _) =>
        {
            if (_loading || _canvas.Selected is not { } t || _sliderTarget.SelectedItem is not TargetItem item) return;
            PushUndo("sliderTarget");
            t.Target = item.Target;
            if (IsDefaultLabel(t.Label, "New tile", "Yeni kart", "Main volume", "Ana ses", "Microphone", "Mikrofon") || (t.Label?.Length > 0 && SliderTargets().Any(x => x.Name == t.Label)))
            {
                t.Label = item.Name;
                _loading = true; _label.Text = item.Name; _loading = false;
            }
            _canvas.Invalidate();
            ScheduleSave();
        };
        var refresh = Ui.Button(T("Refresh list"), width: 260);
        refresh.Click += (_, _) => { if (_canvas.Selected is { } t) FillSliderTargets(t); };
        _sliderBox.Controls.AddRange(new Control[] { _sliderTarget, refresh,
            Hint(T("Apps are listed from the ones playing sound right now. The slider shows '—' while the app is closed.")) });
        p.Controls.Add(_sliderBox);

        _liveBox = Ui.Stack();
        _presetRow = Ui.Stack();
        _presetRow.Controls.Add(Ui.Caption(T("Preset")));
        _preset = Ui.Combo();
        _preset.Items.Add(T("Choose… (fills in the settings)"));
        foreach (var pr in Presets) _preset.Items.Add(pr.Name);
        _preset.SelectedIndexChanged += (_, _) =>
        {
            if (_loading || _preset.SelectedIndex <= 0 || _canvas.Selected is not { } t) return;
            PushUndo("preset");
            ApplyPreset(t, Presets[_preset.SelectedIndex - 1]);
            ShowSelection();
            _canvas.Invalidate();
            ScheduleSave();
        };
        _presetRow.Controls.Add(_preset);
        _liveBox.Controls.Add(_presetRow);

        _metricRow = Ui.Stack();
        _metricRow.Controls.Add(Ui.Caption(T("Main metric")));
        _metric = MetricCombo(includeNone: false, includeText: false);
        _metric.SelectedIndexChanged += (_, _) =>
        {
            if (_metric.SelectedItem is MetricItem m) Edit("live.metric", t => L(t).Metric = m.Key);
        };
        _metricRow.Controls.Add(_metric);
        _liveBox.Controls.Add(_metricRow);

        _metric2Row = Ui.Stack();
        _metric2Row.Controls.Add(Ui.Caption(T("Second metric (dashed)")));
        _metric2 = MetricCombo(includeNone: true, includeText: false);
        _metric2.SelectedIndexChanged += (_, _) =>
        {
            if (_metric2.SelectedItem is MetricItem m) Edit("live.metric2", t => L(t).Metric2 = m.Key, refresh: true);
        };
        _metric2Row.Controls.Add(_metric2);
        _liveBox.Controls.Add(_metric2Row);

        _infoRow = Ui.Stack();
        _infoRow.Controls.Add(Ui.Caption(T("Info shown on the tile")));
        for (var i = 0; i < _info.Length; i++)
        {
            var cb = _info[i] = MetricCombo(includeNone: true, includeText: true);
            cb.Margin = new Padding(0, 0, 0, 4);
            cb.SelectedIndexChanged += (_, _) => Edit("live.info", t =>
                L(t).Info = _info.Select(x => (x.SelectedItem as MetricItem)?.Key).OfType<string>().ToList());
            _infoRow.Controls.Add(cb);
        }
        _infoRow.Controls.Add(Hint(T("Shown side by side on large tiles, stacked on small ones.")));
        _liveBox.Controls.Add(_infoRow);

        _styleRow = Ui.Stack();
        _styleRow.Controls.Add(Ui.Caption(T("Graph type and period")));
        var styleLine = Ui.Row();
        _style = Ui.Combo(); _style.Width = 127; _style.Margin = new Padding(0, 0, 6, 0); _style.Tag = "flex";
        foreach (var (_, name) in Styles) _style.Items.Add(name);
        _style.SelectedIndexChanged += (_, _) => { if (_style.SelectedIndex >= 0) Edit("live.style", t => L(t).Style = Styles[_style.SelectedIndex].Key); };
        _seconds = Ui.Combo(); _seconds.Tag = "flex"; _seconds.Margin = Padding.Empty;
        foreach (var (_, name) in Durations) _seconds.Items.Add(name);
        _seconds.SelectedIndexChanged += (_, _) => { if (_seconds.SelectedIndex >= 0) Edit("live.sec", t => L(t).Seconds = Durations[_seconds.SelectedIndex].Sec); };
        styleLine.Controls.AddRange(new Control[] { _style, _seconds });
        _styleRow.Controls.Add(styleLine);
        _liveBox.Controls.Add(_styleRow);

        _colorModeRow = Ui.Stack();
        _colorModeRow.Controls.Add(Ui.Caption(T("Color")));
        _colorMode = Ui.Combo();
        foreach (var (_, name) in ColorModes) _colorMode.Items.Add(name);
        _colorMode.SelectedIndexChanged += (_, _) => { if (_colorMode.SelectedIndex >= 0) Edit("live.cm", t => L(t).ColorMode = ColorModes[_colorMode.SelectedIndex].Key); };
        _colorModeRow.Controls.Add(_colorMode);
        _liveBox.Controls.Add(_colorModeRow);

        _color2Row = Ui.Stack();
        _color2Row.Controls.Add(Ui.Caption(T("Second line color")));
        var c2Line = Ui.Row();
        _color2 = Ui.Button(T("Automatic"), width: 120); _color2.Height = 34; _color2.Tag = "flex";
        _color2.Click += (_, _) => PickColor2();
        _color2Clear = Ui.Button("×", width: 40); _color2Clear.Height = 34;
        _color2Clear.Click += (_, _) => Edit("live.color2", t => L(t).Color2 = null, refresh: true);
        c2Line.Controls.AddRange(new Control[] { _color2, _color2Clear });
        _color2Row.Controls.Add(c2Line);
        _liveBox.Controls.Add(_color2Row);

        _mediaBox = Ui.Stack();
        _mediaBox.Controls.Add(Ui.Caption(T("Which app")));
        _mediaApp = Ui.Combo();
        _mediaApp.SelectedIndexChanged += (_, _) =>
        {
            if (_mediaApp.SelectedItem is MetricItem m) Edit("media.app", t => M(t).App = m.Key);
        };
        var mediaRefresh = Ui.Button(T("Refresh list"), width: 260);
        mediaRefresh.Click += (_, _) => { if (_canvas.Selected is { } t) FillMediaApps(t); };
        ModernToggle Check(string text, string key, Action<MediaSpec, bool> set)
        {
            var cb = new ModernToggle { Text = text, Width = 262, Margin = new Padding(0, 6, 0, 0) };
            cb.CheckedChanged += (_, _) => Edit(key, t => set(M(t), cb.Checked));
            return cb;
        }
        _mediaTint = Check(T("Take the color from the cover"), "media.tint", (m, v) => m.FollowArt = v ? null : false);
        _mediaControls = Check(T("Previous / play / next buttons"), "media.ctl", (m, v) => m.Controls = v ? null : false);
        _mediaTimes = Check(T("Elapsed and remaining time"), "media.times", (m, v) => m.Times = v ? null : false);
        var mediaHint = Hint(T("Automatic means the app playing right now."));
        _mediaBox.Controls.AddRange(new Control[] { _mediaApp, mediaRefresh, _mediaTint, _mediaControls, _mediaTimes, mediaHint });

        _liveBox.Controls.Add(Hint(T("If the subtext is empty, the hardware name is shown.")));
        p.Controls.Add(_liveBox);
        p.Controls.Add(_mediaBox);

        ModernToggle Box(string text, Action<bool> set)
        {
            var cb = new ModernToggle { Text = text, Width = 262, Margin = new Padding(0, 6, 0, 0) };
            cb.CheckedChanged += (_, _) => set(cb.Checked);
            return cb;
        }

        _clockBox = Ui.Stack();
        _clockBox.Controls.Add(Ui.Caption(T("Style")));
        _clockStyle = Ui.Combo();
        foreach (var (_, n) in ClockStyles) _clockStyle.Items.Add(n);
        _clockStyle.SelectedIndexChanged += (_, _) => { if (_clockStyle.SelectedIndex >= 0) Edit("clock.style", t => C(t).Style = ClockStyles[_clockStyle.SelectedIndex].Key); };
        _clockBox.Controls.Add(_clockStyle);
        _clockBox.Controls.Add(Ui.Caption(T("City")));
        _clockZone = Ui.Combo();
        foreach (var z in Zones) _clockZone.Items.Add(z.Name);
        _clockZone.SelectedIndexChanged += (_, _) =>
        {
            if (_clockZone.SelectedIndex < 0) return;
            var z = Zones[_clockZone.SelectedIndex];
            Edit("clock.zone", t => { C(t).Zone = z.Zone.Length == 0 ? null : z.Zone; C(t).City = z.City.Length == 0 ? null : z.City; });
        };
        _clockBox.Controls.Add(_clockZone);
        _clockSec = Box(T("Seconds"), v => Edit("clock.sec", t => C(t).Seconds = v ? null : false));
        _clockDate = Box(T("Date"), v => Edit("clock.date", t => C(t).Date = v ? null : false));
        _clockBox.Controls.AddRange(new Control[] { _clockSec, _clockDate,
            Hint(T("The tablet keeps the time, even while the computer is off.")) });
        p.Controls.Add(_clockBox);

        _timerBox = Ui.Stack();
        _timerBox.Controls.Add(Ui.Caption(T("Type")));
        _timerMode = Ui.Combo();
        foreach (var (_, n) in TimerModes) _timerMode.Items.Add(n);
        _timerMode.SelectedIndexChanged += (_, _) =>
        {
            if (_timerMode.SelectedIndex < 0) return;
            Edit("timer.mode", t =>
            {
                var m = TimerModes[_timerMode.SelectedIndex].Key;
                Tm(t).Mode = m == "countdown" ? null : m;
                if (IsDefaultLabel(t.Label, "Timer", "Zamanlayıcı", "Stopwatch", T("Stopwatch"))) t.Label = m == "stopwatch" ? T("Stopwatch") : T("Timer");
            }, refresh: true);
        };
        _timerBox.Controls.Add(_timerMode);
        _timerLength = Ui.Stack();
        _timerLength.Controls.Add(Ui.Caption(T("Preset time")));
        _timerPreset = Ui.Combo();
        _timerPreset.Items.Add(T("Choose…"));
        foreach (var (n, sec) in TimerPresets) _timerPreset.Items.Add($"{n} · {(sec >= 3600 ? T("{0} h", sec / 3600) : T("{0} min", sec / 60))}");
        _timerPreset.SelectedIndexChanged += (_, _) =>
        {
            if (_loading || _timerPreset.SelectedIndex <= 0) return;
            var (n, sec) = TimerPresets[_timerPreset.SelectedIndex - 1];
            Edit("timer.preset", t => { Tm(t).Seconds = sec; t.Label = n; });
            _loading = true;
            _label.Text = n; _timerMin.Value = sec / 60; _timerSec.Value = sec % 60; _timerPreset.SelectedIndex = 0;
            _loading = false;
        };
        _timerLength.Controls.Add(_timerPreset);
        _timerLength.Controls.Add(Ui.Caption(T("Length (minutes · seconds)")));
        var len = Ui.Row();
        _timerMin = Ui.Number(0, 1440); _timerMin.Width = 116;
        _timerSec = Ui.Number(0, 59); _timerSec.Width = 104;
        void SetLen() => Edit("timer.len", t => Tm(t).Seconds = Math.Max(5, (int)_timerMin.Value * 60 + (int)_timerSec.Value));
        _timerMin.ValueChanged += (_, _) => SetLen();
        _timerSec.ValueChanged += (_, _) => SetLen();
        len.Controls.AddRange(new Control[] { _timerMin, new Label { Text = T("min"), ForeColor = Ui.Muted, AutoSize = true, Margin = new Padding(4, 8, 12, 0) },
            _timerSec, new Label { Text = T("sec"), ForeColor = Ui.Muted, AutoSize = true, Margin = new Padding(4, 8, 0, 0) } });
        _timerLength.Controls.Add(len);
        _timerBox.Controls.Add(_timerLength);
        var timerHint = Hint(T("Tap the middle to start or pause. +1 adds a minute, ↺ resets."));
        _timerBox.Controls.Add(timerHint);
        p.Controls.Add(_timerBox);

        _weatherBox = Ui.Stack();
        _weatherBox.Controls.Add(Ui.Caption(T("What to show")));
        _weatherView = Ui.Combo();
        foreach (var (_, n) in WeatherViews) _weatherView.Items.Add(n);
        _weatherView.SelectedIndexChanged += (_, _) => { if (_weatherView.SelectedIndex >= 0) Edit("wx.view", t => W(t).View = WeatherViews[_weatherView.SelectedIndex].Key); };
        _weatherBox.Controls.Add(_weatherView);
        _weatherBox.Controls.Add(Ui.Caption(T("City for all weather tiles")));
        _city = new CityBox(_server, 262);
        _city.Picked += () => _canvas?.Invalidate();
        _weatherBox.Controls.Add(_city);
        _weatherBox.Controls.Add(Hint(T("If the tile's text is empty, the city name is shown.")));
        p.Controls.Add(_weatherBox);

        _pluginBox = Ui.Stack();
        _pluginFields = Ui.Stack();
        _pluginBox.Controls.Add(_pluginFields);
        _richBox = Ui.Stack();
        _richBox.Controls.Add(Ui.Caption(T("How should it be drawn?")));
        _richView = Ui.Combo();
        _richView.SelectedIndexChanged += (_, _) =>
        {
            var i = _richView.SelectedIndex;
            if (i >= 0) Edit("plugin.view", t => { if (t.Plugin is { } s) s.View = i == 0 ? null : _richKeys[i]; });
        };
        _richBox.Controls.Add(_richView);
        _pluginBox.Controls.Add(_richBox);
        p.Controls.Add(_pluginBox);
    }

    void OnDeviceSize()
    {
        if (IsDisposed) return;
        BeginInvoke(() =>
        {
            _canvas.Device = _server.LastDeviceSize;
            _canvas.Invalidate();
        });
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var dark = 1;
        DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    static string? Empty(string s) => string.IsNullOrWhiteSpace(s) ? null : s;

    bool _drag0() => MouseButtons == MouseButtons.None;

    static LiveSpec L(Tile t) => t.Live ??= new LiveSpec();

    void PickGif()
    {
        if (_canvas.Selected is not { } t) return;
        using var dlg = new OpenFileDialog { Title = T("Choose a GIF"), Filter = "GIF|*.gif" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        Edit("gif", x =>
        {
            x.Gif ??= new TileGif();
            x.Gif.Path = dlg.FileName;
            x.Gif.Fill ??= "bg";
            x.Gif.Play ??= "always";
        }, refresh: true);
    }

    void BuildPluginFields(FlowLayoutPanel host, PluginItem item, PluginSpec spec, bool clear = true, HashSet<string>? skip = null)
    {
        if (clear) Clear(host);
        if (_server.Plugins.Find(spec.Plugin) is not { } plugin) return;
        new PluginFieldBoxes
        {
            Host = host, Plugins = _server.Plugins, Plugin = plugin, Item = item, Skip = skip, Args = () => spec.Args,
            Fit = FitBody, Say = SetStatus,
            KeyChanged = () => { if (_canvas.Selected is { } t) RefreshRows(t); _canvas.Invalidate(); },
            Set = (fid, value) => Edit("plugin.f." + fid, t =>
            {
                spec.Args ??= new();
                spec.Args[fid] = value;
                // Hal gösteren kartta aynı bilgi (kanal gibi) basınca çalışan işe de lazım.
                if (ReferenceEquals(spec, t.Plugin) && Jobs.IsPair(t) && _server.Plugins.Find(spec.Plugin)?.Actions.FirstOrDefault(a => a.Id == t.Action!.Plugin!.Item)?.Fields.Any(f => f.Id == fid) == true)
                    (t.Action!.Plugin!.Args ??= new())[fid] = value;
            }),
        }.Build();
    }

    void EditPlugins()
    {
        using var dlg = new PluginsDialog(_server, AddDiscordTiles, AddTried);
        dlg.ShowDialog(this);
        _server.RefreshPlugins();
        if (_canvas.Selected is not null) ShowSelection();
        _canvas.Invalidate();
    }

    /// <summary>Deneme ekranındaki kartı, denendiği ayarlar ve ölçüyle sayfaya koyar.</summary>
    string AddTried(Tile t)
    {
        if (_page is null) return T("No room on this page");
        var spot = FreeCellNear(_page, t.W, t.H, Point.Empty);
        if (spot is null) { (t.W, t.H) = (1, 1); spot = FreeCellNear(_page, 1, 1, Point.Empty); }
        if (spot is null) return T("No room on this page");
        PushUndo("tried");
        (t.Id, t.X, t.Y) = (NewTileId(), spot.Value.X, spot.Value.Y);
        _page.Tiles.Add(t);
        ScheduleSave();
        _canvas.Invalidate();
        return T("Added to \"{0}\"", _page.Name);
    }

    string AddDiscordTiles()
    {
        if (_page is null) return T("No room on this page");
        var tiles = DiscordDialog.Tiles(_server.Discord);
        var added = 0;
        foreach (var t in tiles)
        {
            var spot = FreeCellNear(_page, t.W, t.H, Point.Empty);
            if (spot is null && t.W > 1) { t.W = 1; spot = FreeCellNear(_page, 1, 1, Point.Empty); }
            if (spot is null) break;
            if (added == 0) PushUndo("discord");
            (t.Id, t.X, t.Y) = (NewTileId(), spot.Value.X, spot.Value.Y);
            _page.Tiles.Add(t);
            added++;
        }
        if (added > 0) { ScheduleSave(); _canvas.Invalidate(); }
        return added == tiles.Count ? T("Added {0} tiles to \"{1}\".", added, _page.Name)
            : T("Added {0} of {1} tiles, the page is full.", added, tiles.Count);
    }

    void ExportBackup()
    {
        Save();
        using var dlg = new SaveFileDialog
        {
            Title = T("MyDeck backup"), Filter = T("MyDeck backup|*.mydeck"), FileName = $"MyDeck-{DateTime.Now:yyyy-MM-dd}.mydeck",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            Cursor = Cursors.WaitCursor;
            var n = Backup.Export(_profile, dlg.FileName);
            SetStatus(T("Backed up · {0} ({1} files inside)", Path.GetFileName(dlg.FileName), n), Ui.Good);
        }
        catch (Exception ex) { SetStatus(T("Couldn't back up: {0}", ex.Message), Ui.Accent); }
        finally { Cursor = Cursors.Default; }
    }

    void ImportBackup()
    {
        using var dlg = new OpenFileDialog
        {
            Title = T("Load a backup"), Filter = T("MyDeck backup|*.mydeck|Profile file|*.json"),
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var p = dlg.FileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                ? Profile.Load(dlg.FileName)
                : Backup.Import(dlg.FileName, _server.ConfigDir);
            var answer = MessageBox.Show(this, T("The file has {0} pages and {1} tiles.\n\n", p.Pages.Count, p.Pages.Sum(x => x.Tiles.Count)) +
                    T("Yes: ADD the pages to your current layout (for shared pages).\n") +
                    T("No: REPLACE your current layout (for a full backup; the current state is backed up too).\n") +
                    T("Cancel: do nothing."),
                    T("Backup or package"), MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (answer == DialogResult.Cancel) return;
            if (answer == DialogResult.Yes)
            {
                PushUndo("merge");
                var (pages, tiles) = Backup.Merge(_profile, p);
                RefreshPages();
                ShowPage(_profile.Pages[^pages]);
                ScheduleSave();
                SetStatus(T("Added {0} pages and {1} tiles (Ctrl+Z undoes it)", pages, tiles), Ui.Good);
                return;
            }
            ApplyProfile(p, T("Backup loaded"));
        }
        catch (Exception ex) { SetStatus(T("Couldn't open the backup: {0}", ex.Message), Ui.Accent); }
    }

    void RestoreAuto()
    {
        using var dlg = new RestoreDialog(Backup.ListAuto(_server.ConfigDir));
        if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Result is not { } item) return;
        try { ApplyProfile(Profile.Load(item.Path), T("Restored the version from {0:d MMMM HH:mm}", item.When)); }
        catch (Exception ex) { SetStatus(T("Couldn't restore: {0}", ex.Message), Ui.Accent); }
    }

    void ApplyProfile(Profile p, string message)
    {
        Save();
        Backup.SaveBeforeRestore(_server.ConfigDir, _server.ProfilePath);
        _lastUndoKey = "";
        PushUndo("restore");
        Restore(JsonSerializer.Serialize(p, Profile.Json));
        _saveTimer.Stop();
        Save();
        SetStatus(message + T(" · sent to the tablet (Ctrl+Z undoes it)"), Ui.Good);
    }

    void EditEvents()
    {
        using var dlg = new EventsDialog(_profile, _server);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        PushUndo("events");
        _profile.Events = dlg.Events.Count > 0 ? dlg.Events : null;
        _profile.Vars = dlg.Vars.Count > 0 ? dlg.Vars : null;
        _lastUndoKey = "";
        ScheduleSave();
        SetStatus(T("{0} events on · {1} variables", dlg.Events.Count(e => e.Enabled), dlg.Vars.Count), Ui.Good);
    }

    void PickPageApp(Control anchor) => AppPicker.Show(anchor, AddPageApp);

    void SharePage()
    {
        if (_page is null) return;
        Save();
        var name = string.IsNullOrWhiteSpace(_page.Name) ? _page.Id : _page.Name;
        using var dlg = new SaveFileDialog
        {
            Title = T("Share page"), Filter = T("MyDeck package|*.mydeck"), FileName = $"{name}.mydeck",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            Cursor = Cursors.WaitCursor;
            var (pages, files) = Backup.ExportPages(_profile, new[] { _page }, dlg.FileName);
            SetStatus(T("Package ready · {0} pages, {1} files · import it with “Load a backup → Yes (add)”", pages, files), Ui.Good);
        }
        catch (Exception ex) { SetStatus(T("Couldn't write the package: {0}", ex.Message), Ui.Accent); }
        finally { Cursor = Cursors.Default; }
    }

    void UpdatePageHeader()
    {
        if (_page is null) return;
        _pageTitle.Text = string.IsNullOrWhiteSpace(_page.Name) ? _page.Id : _page.Name;
        _pageSub.Text = T("{0} tiles, {1} × {2}", _page.Tiles.Count, _page.Cols, _page.Rows) +
                        (_page.Folder ? T(", folder") : _page.Id == _profile.Start ? T(", start page") : "");
        var missing = _page.Tiles.Count(t => t != _newTile && Jobs.Missing(t, _profile, _server) is not null);
        _pageWarn.Visible = missing > 0;
        _pageWarn.Text = missing == 1 ? T("1 tile's job is incomplete, it has a mark on it") : T("{0} tiles' jobs are incomplete, they have a mark on them", missing);
        _pageWarn.Location = new Point(_pageSub.Left + _pageSub.PreferredWidth + 8, _pageSub.Top);
    }

    void OnClientsChanged()
    {
        if (IsDisposed || !IsHandleCreated) return;
        BeginInvoke(() => _devicePill.Invalidate());
    }

    void PaintDevicePill(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Ui.Panel);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var devices = _server.ConnectedDevices;
        var on = devices.Count > 0;
        var text = on ? T("{0} · connected", string.Join(", ", devices)) : T("Waiting for a tablet");
        var tw = TextRenderer.MeasureText(text, Ui.Small).Width;
        var w = Math.Min(_devicePill.Width - 2, tw + 34);
        var r = new RectangleF(0.5f, 0.5f, w, _devicePill.Height - 1.5f);
        var fg = on ? Ui.Good : Ui.Muted;
        using (var path = Fx.Round(r, r.Height / 2))
        using (var b = new SolidBrush(Color.FromArgb(on ? 30 : 0, fg)))
        {
            g.FillPath(b, path);
            if (!on) using (var p = new Pen(Ui.Border)) g.DrawPath(p, path);
        }
        using (var d = new SolidBrush(fg)) g.FillEllipse(d, 12, r.Height / 2 - 3, 7, 7);
        TextRenderer.DrawText(g, text, Ui.Small, new Rectangle(26, 0, (int)w - 30, _devicePill.Height), fg,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
    }

    void RefreshAppChips()
    {
        _appChips.SuspendLayout();
        foreach (Control c in _appChips.Controls) c.Dispose();
        _appChips.Controls.Clear();
        foreach (var app in _page?.Apps ?? new())
        {
            var chip = new ModernButton { Text = app + "  ×", Height = 28, AutoSize = true, Margin = new Padding(0, 0, 6, 6), Radius = 14, Font = Ui.Small, BackColor = Ui.Field, ForeColor = Ui.Ink2 };
            ModernButton.SharedTip.SetToolTip(chip, T("Remove"));
            var name = app;
            chip.Click += (_, _) =>
            {
                if (_page?.Apps is null) return;
                PushUndo("apps");
                _page.Apps.Remove(name);
                if (_page.Apps.Count == 0) _page.Apps = null;
                RefreshAppChips();
                ScheduleSave();
            };
            _appChips.Controls.Add(chip);
        }
        var add = new ModernButton { Text = T("Add app"), Glyph = Fx.I.Add, Height = 28, AutoSize = true, Margin = new Padding(0, 0, 6, 6), Radius = 14, Font = Ui.Small, Kind = ButtonKind.Ghost };
        add.Click += (_, _) => PickPageApp(add);
        _appChips.Controls.Add(add);
        _appChips.ResumeLayout();
    }

    void AddPageApp(string name)
    {
        if (_page is null) return;
        name = DeckEvent.AppName(name);
        if (name.Length == 0) return;
        _page.Apps ??= new();
        if (_page.Apps.Contains(name)) return;
        PushUndo("apps");
        _page.Apps.Add(name);
        RefreshAppChips();
        ScheduleSave();
    }

    void RunSearch()
    {
        var q = _search.Text.Trim();
        if (q.Length == 0) return;
        var tr = new System.Globalization.CultureInfo("tr-TR");
        bool Hit(string? s) => s is not null && tr.CompareInfo.IndexOf(s, q, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0;
        var m = new ContextMenuStrip { ShowImageMargin = false };
        foreach (var pg in _profile.Pages)
        {
            if (Hit(pg.Name) || Hit(pg.Id))
            {
                var page = pg;
                m.Items.Add(T("Page · {0}", pg.Name), null, (_, _) => ShowPage(page));
            }
            foreach (var t in pg.Tiles.Where(t => Hit(t.Label) || Hit(t.Sub) || Hit(t.Action?.Text) || Hit(t.Action?.Keys)))
            {
                var page = pg; var tile = t;
                m.Items.Add($"{t.Label ?? T("(untitled)")}  ·  {pg.Name}", null, (_, _) => { ShowPage(page); _canvas.Selected = tile; });
            }
            if (m.Items.Count >= 20) break;
        }
        if (m.Items.Count == 0) m.Items.Add(T("No results")).Enabled = false;
        m.Show(_search, new Point(0, _search.Height + 8));
    }

    void EditTablet()
    {
        using var dlg = new TabletDialog(_profile.Tablet);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        PushUndo("tablet");
        _profile.Tablet = dlg.Result;
        ScheduleSave();
    }

    void EditAppearance()
    {
        if (_page is null) return;
        var original = JsonSerializer.Deserialize<Theme>(JsonSerializer.Serialize(_profile.Theme, Profile.Json), Profile.Json)!;
        var originalPageWall = _page.Wallpaper;
        using var dlg = new AppearanceDialog(_profile.Theme, _page, _server.ConfigDir);

        dlg.Preview += (t, pw) => { _profile.Theme = t; _page.Wallpaper = pw; _canvas.Invalidate(); };
        var ok = dlg.ShowDialog(this) == DialogResult.OK;
        _profile.Theme = original;
        _page.Wallpaper = originalPageWall;
        if (ok)
        {
            PushUndo("appearance");
            _profile.Theme = dlg.Result;
            _page.Wallpaper = dlg.PageWallpaper;
            _lastUndoKey = "";
            ScheduleSave();
            var any = dlg.Result.Wallpaper ?? dlg.PageWallpaper;
            if (any is not null && Assets.IsVideo(any) && (any != original.Wallpaper && any != originalPageWall))
                SetStatus(T("Preparing the live wallpaper for the tablet. The first time, the video converter is downloaded too."), Ui.Cyan);
        }
        _canvas.Invalidate();
    }
    static MediaSpec M(Tile t) => t.Media ??= new MediaSpec();
    static ClockSpec C(Tile t) => t.Clock ??= new ClockSpec();
    static bool IsDefaultLabel(string? label, params string[] defaults) =>
        label is null || defaults.Contains(label) || defaults.Any(d => T(d) == label);

    static TimerSpec Tm(Tile t) => t.Timer ??= new TimerSpec();
    static WeatherSpec W(Tile t) => t.Weather ??= new WeatherSpec();

    void FillMediaApps(Tile t)
    {
        var was = _loading;
        _loading = true;
        var cur = t.Media?.App ?? "";
        var items = new List<MetricItem> { new(null, T("Automatic (whatever is playing)")) };
        foreach (var (id, name) in _server.Media.ListApps())
        {
            var key = MediaKey(id);
            if (!items.Any(i => string.Equals(i.Key, key, StringComparison.OrdinalIgnoreCase))) items.Add(new(key, name));
        }
        if (cur.Length > 0 && !items.Any(i => string.Equals(i.Key, cur, StringComparison.OrdinalIgnoreCase)))
            items.Add(new(cur, T("{0} (closed now)", MediaWatcher.FriendlyApp(cur))));
        _mediaApp.Items.Clear();
        foreach (var i in items) _mediaApp.Items.Add(i);
        _mediaApp.SelectedIndex = Math.Max(0, items.FindIndex(i => string.Equals(i.Key ?? "", cur, StringComparison.OrdinalIgnoreCase)));
        _loading = was;
    }

    static string MediaKey(string id)
    {
        var l = id.ToLowerInvariant();
        foreach (var k in new[] { "youtube-music", "spotify", "chrome", "msedge", "firefox", "zen", "vlc" })
            if (l.Contains(k)) return k;
        var name = id.Split('!')[0].Split('\\', '/').Last();
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    ComboBox MetricCombo(bool includeNone, bool includeText)
    {
        var cb = Ui.Combo();
        cb.MaxDropDownItems = 20;
        if (includeNone) cb.Items.Add(new MetricItem(null, T("— none —")));
        foreach (var m in Sensors.Catalog)
        {
            if (!includeText && m.Unit == "süre") continue;
            cb.Items.Add(new MetricItem(m.Key, m.Name + (m.Unit is { Length: > 0 } u && u != "süre" ? $"  ({u})" : "")));
        }
        return cb;
    }

    static void SelectMetric(ComboBox cb, string? key)
    {
        for (var i = 0; i < cb.Items.Count; i++)
            if (cb.Items[i] is MetricItem m && m.Key == key) { cb.SelectedIndex = i; return; }
        cb.SelectedIndex = 0;
    }

    /// <summary>Hazır grafik ayarlarından birini karta yazar.</summary>
    public static void UsePreset(Tile t, int index) => ApplyPreset(t, Presets[index]);

    static void ApplyPreset(Tile t, Preset pr)
    {
        var l = L(t);
        l.Metric = pr.Metric;
        l.Metric2 = pr.Metric2;
        l.Info = pr.Info.ToList();
        l.Color2 = null;
        t.Color = null;
        if (IsDefaultLabel(t.Label, "New tile", "Yeni kart") || Presets.Any(x => x.Label == t.Label)) t.Label = pr.Label;
    }

    void FillLive(Tile t)
    {
        var l = L(t);
        _preset.SelectedIndex = 0;
        SelectMetric(_metric, l.Metric ?? "cpu");
        SelectMetric(_metric2, l.Metric2);
        for (var i = 0; i < _info.Length; i++) SelectMetric(_info[i], l.Info?.ElementAtOrDefault(i));
        _style.SelectedIndex = Math.Max(0, Array.FindIndex(Styles, x => x.Key == (l.Style ?? "area")));
        _seconds.SelectedIndex = Math.Max(0, Array.FindIndex(Durations, x => x.Sec == l.Seconds));
        _colorMode.SelectedIndex = Math.Max(0, Array.FindIndex(ColorModes, x => x.Key == (l.ColorMode ?? "card")));
        var c2 = Ui.ParseColor(l.Color2);
        _color2.BackColor = c2 ?? Ui.Card;
        _color2.ForeColor = c2 is { } cc && cc.GetBrightness() > 0.6f ? Color.Black : Ui.Ink;
        _color2.Text = c2 is null ? T("Automatic") : Ui.Hex(c2.Value);
    }

    void PickColor2()
    {
        if (_canvas.Selected is not { } t) return;
        using var dlg = new ColorDialog { FullOpen = true, Color = Ui.ParseColor(L(t).Color2) ?? ColorTranslator.FromHtml("#FFB000") };
        if (dlg.ShowDialog(this) == DialogResult.OK) Edit("live.color2", x => L(x).Color2 = Ui.Hex(dlg.Color), refresh: true);
    }

    sealed record TargetItem(string Target, string Name)
    {
        public override string ToString() => Name;
    }

    static List<TargetItem> SliderTargets()
    {
        var list = new List<TargetItem> { new("master", T("Main volume")), new("mic", "Mikrofon"), new("tablet", T("Tablet brightness")) };
        if (YtMusic.Running) list.Add(new(YtMusic.Target, T("YouTube Music (player volume)")));
        foreach (var app in Audio.ListApps()) list.Add(new($"app:{app}", app));
        return list;
    }

    void FillSliderTargets(Tile t)
    {
        var was = _loading;
        _loading = true;
        var items = SliderTargets();
        var cur = t.Target ?? "master";
        if (!items.Any(i => i.Target.Equals(cur, StringComparison.OrdinalIgnoreCase)))
            items.Add(new TargetItem(cur, cur.StartsWith("app:") ? T("{0} (closed now)", cur[4..]) : cur == YtMusic.Target ? T("{0} (closed now)", T("YouTube Music (player volume)")) : cur));
        _sliderTarget.Items.Clear();
        foreach (var i in items) _sliderTarget.Items.Add(i);
        _sliderTarget.SelectedIndex = items.FindIndex(i => i.Target.Equals(cur, StringComparison.OrdinalIgnoreCase));
        _loading = was;
    }

    void SetStatus(string text, Color color)
    {
        _status.Text = text;
        _status.ForeColor = color;
    }

    void RefreshPages()
    {
        _loading = true;
        var sel = _page;
        _pages.RefreshItems();
        if (sel is not null) _pages.SetSilently(_profile.Pages.IndexOf(sel));
        _loading = false;
    }

    void ShowPage(Page pg)
    {
        _page = pg;
        _loading = true;
        _pages.SetSilently(_profile.Pages.IndexOf(pg));
        _pageName.Text = pg.Name;

        _cols.Minimum = Math.Max(1, pg.Tiles.Select(t => t.X + t.W).DefaultIfEmpty(1).Max());
        _rows.Minimum = Math.Max(1, pg.Tiles.Select(t => t.Y + t.H).DefaultIfEmpty(1).Max());
        _cols.Value = pg.Cols;
        _rows.Value = pg.Rows;
        _shape.SetSilently(pg.Shape == "square" ? 1 : 0);
        _folderToggle.Checked = pg.Folder;
        _startPage.Checked = _profile.Start == pg.Id;
        RefreshAppChips();
        _smartReturn.Checked = _profile.SmartReturn;
        _startPage.Enabled = !pg.Folder;
        _loading = false;
        _canvas.Profile = _profile;
        _canvas.Page = pg;
        _canvas.Selected = null;
        _canvas.Invalidate();
        UpdateGridInfo();
        UpdatePageHeader();
    }

    void UpdateGridInfo()
    {
        if (_page is null) return;
        var dev = _server.LastDeviceSize;
        var g = Grid.Layout(dev.Width, dev.Height, _page, _profile.Theme);
        var shape = Math.Abs(g.Cw - g.Ch) < 0.5f ? T("square") : T("ratio 1 : {0:0.00}", g.Ch / g.Cw);
        _gridInfo.Text = T("One tile {0:0} × {1:0} px · {2}\nFull-screen grid ({3}×{4})", g.Cw, g.Ch, shape, dev.Width, dev.Height);
    }

    void ResizeGrid()
    {
        if (_loading || _page is null) return;
        PushUndo("grid");
        _page.Cols = (int)_cols.Value;
        _page.Rows = (int)_rows.Value;
        UpdateGridInfo();
        _pages.Invalidate();
        _canvas.Invalidate();
        ScheduleSave();
    }

    string NewPageId(string name)
    {
        var baseId = new string(name.ToLowerInvariant()
            .Replace('ı', 'i').Replace('ğ', 'g').Replace('ü', 'u').Replace('ş', 's').Replace('ö', 'o').Replace('ç', 'c')
            .Where(c => char.IsLetterOrDigit(c) || c == '-').ToArray());
        if (baseId.Length == 0) baseId = T("page");
        var id = baseId;
        for (var i = 2; _profile.Pages.Any(p => p.Id == id); i++) id = $"{baseId}-{i}";
        return id;
    }

    void AddPage(bool folder)
    {
        PushUndo("addPage");
        var name = folder ? T("New folder") : T("New page");
        var pg = new Page { Id = NewPageId(name), Name = name, Cols = 5, Rows = 3, Folder = folder, Shape = "square" };
        if (folder) pg.Tiles.Add(new Tile { Id = pg.Id + "-geri", X = 0, Y = 0, Label = T("Back"), Icon = "glyph:E72B", Color = "#3CC8F0", Action = new TileAction { Type = "back" } });
        _profile.Pages.Add(pg);
        RefreshPages();
        ShowPage(pg);
        ScheduleSave();
        _pageName.Focus();
        _pageName.SelectAll();
    }

    void MovePage(int dir)
    {
        if (_page is null) return;
        var i = _profile.Pages.IndexOf(_page);
        var j = i + dir;
        if (j < 0 || j >= _profile.Pages.Count) return;
        PushUndo("movePage");
        (_profile.Pages[i], _profile.Pages[j]) = (_profile.Pages[j], _profile.Pages[i]);
        RefreshPages();
        ScheduleSave();
    }

    void DeletePage()
    {
        if (_page is null) return;
        if (_profile.Pages.Count(p => !p.Folder) <= 1 && !_page.Folder)
        {
            MessageBox.Show(this, T("At least one normal page must remain."), "MyDeck", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (MessageBox.Show(this, T("Delete '{0}' and its {1} tiles?", _page.Name, _page.Tiles.Count), "MyDeck",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        PushUndo("deletePage");
        var id = _page.Id;
        _profile.Pages.Remove(_page);

        foreach (var t in _profile.Pages.SelectMany(p => p.Tiles))
        {
            if (t.Action?.Type is "page" or "folder" && t.Action.Page == id) t.Action = null;
            if (t.On?.Action?.Type is "page" or "folder" && t.On.Action.Page == id) t.On.Action = null;
            foreach (var b in t.Plugin?.Buttons ?? new()) if (b.Action?.Page == id) b.Action.Page = null;
        }
        if (_profile.Start == id) _profile.Start = _profile.Pages.First(p => !p.Folder).Id;
        _page = null;
        RefreshPages();
        ShowPage(_profile.Pages[0]);
        ScheduleSave();
    }

    string NewTileId() => $"{_page!.Id}-{Guid.NewGuid().ToString("N")[..6]}";

    Point? FreeCellNear(Page pg, int w, int h, Point from)
    {
        for (var dy = 0; dy < pg.Rows; dy++)
            for (var dx = 0; dx < pg.Cols; dx++)
            {
                var r = new Rectangle((from.X + dx) % pg.Cols, (from.Y + dy) % pg.Rows, w, h);
                if (_canvas.Fits(pg, r, null)) return r.Location;
            }
        return null;
    }

    Tile Clone(Tile t) => JsonSerializer.Deserialize<Tile>(JsonSerializer.Serialize(t, Profile.Json), Profile.Json)!;

    void Duplicate()
    {
        if (_page is null || _canvas.Selected is not { } t) return;
        PasteTile(Clone(t), new Point(t.X + t.W, t.Y));
    }

    void Copy()
    {
        if (_canvas.Selected is { } t) { _clipboard = Clone(t); SetStatus(T("Copied '{0}'", t.Label), Ui.Muted); }
    }

    void PasteTile(Tile t, Point at)
    {
        if (_page is null) return;
        var spot = FreeCellNear(_page, t.W, t.H, at) ?? FreeCellNear(_page, 1, 1, at);
        if (spot is null) { SetStatus(T("No room on this page"), Ui.Accent); return; }
        PushUndo("paste");
        t.Id = NewTileId();
        t.X = spot.Value.X; t.Y = spot.Value.Y;
        if (!_canvas.Fits(_page, new Rectangle(t.X, t.Y, t.W, t.H), null)) { t.W = 1; t.H = 1; }
        _page.Tiles.Add(t);
        _canvas.Selected = t;
        ScheduleSave();
    }

    void DeleteTile()
    {
        if (_page is null || _canvas.Selected is not { } t) return;
        PushUndo("deleteTile");
        _page.Tiles.Remove(t);
        _canvas.Selected = null;
        ScheduleSave();
    }

    void Nudge(int dx, int dy)
    {
        if (_page is null || _canvas.Selected is not { } t) return;
        var r = new Rectangle(t.X + dx, t.Y + dy, t.W, t.H);
        if (!_canvas.Fits(_page, r, t)) return;
        PushUndo("nudge");
        t.X = r.X; t.Y = r.Y;
        _canvas.Invalidate();
        ScheduleSave();
    }

    void ShowContextMenu(Point screen, Point cell)
    {
        var m = new ContextMenuStrip { BackColor = Ui.Card, ForeColor = Ui.Ink, ShowImageMargin = false };
        var has = _canvas.Selected is not null && _page!.Tiles.Contains(_canvas.Selected);
        if (has)
        {
            m.Items.Add(T("Duplicate"), null, (_, _) => Duplicate());
            m.Items.Add(T("Copy"), null, (_, _) => Copy());
            m.Items.Add(T("Delete"), null, (_, _) => DeleteTile());
        }
        else m.Items.Add(T("New tile here"), null, (_, _) => AddTile(cell));
        if (_clipboard is not null) m.Items.Add(T("Paste here"), null, (_, _) => PasteTile(Clone(_clipboard), cell));
        m.Show(_canvas, screen);
    }

    static Label Hint(string text) => new() { Text = text, ForeColor = Ui.Muted, AutoSize = true, MaximumSize = new Size(262, 0), Margin = new Padding(0, 4, 0, 6), Font = Ui.Small };

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern short GetKeyState(int key);

    static string? KeyName(Keys k) => k switch
    {
        >= Keys.A and <= Keys.Z => ((char)('a' + (k - Keys.A))).ToString(),
        >= Keys.D0 and <= Keys.D9 => ((char)('0' + (k - Keys.D0))).ToString(),
        >= Keys.NumPad0 and <= Keys.NumPad9 => ((char)('0' + (k - Keys.NumPad0))).ToString(),
        >= Keys.F1 and <= Keys.F24 => "f" + (k - Keys.F1 + 1),
        Keys.Enter => "enter", Keys.Escape => "esc", Keys.Tab => "tab", Keys.Space => "space",
        Keys.Back => "backspace", Keys.Delete => "delete", Keys.Insert => "insert",
        Keys.Home => "home", Keys.End => "end", Keys.PageUp => "pgup", Keys.PageDown => "pgdn",
        Keys.Up => "up", Keys.Down => "down", Keys.Left => "left", Keys.Right => "right",
        Keys.PrintScreen => "printscreen", Keys.Pause => "pause",
        Keys.Oemplus => "=", Keys.OemMinus => "-", Keys.OemPeriod => ".", Keys.Oemcomma => ",",
        Keys.MediaPlayPause => "media_play_pause", Keys.MediaNextTrack => "media_next", Keys.MediaPreviousTrack => "media_prev",
        Keys.VolumeUp => "volume_up", Keys.VolumeDown => "volume_down", Keys.VolumeMute => "volume_mute",
        _ => null,
    };

    static Control? FindFocused(Control c)
    {
        foreach (Control x in c.Controls)
        {
            if (x.Focused) return x;
            if (x.ContainsFocus && FindFocused(x) is { } inner) return inner;
        }
        return null;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_recording) return base.ProcessCmdKey(ref msg, keyData);
        if (_jobs.Visible)
        {
            if (keyData == Keys.Escape) { CancelJobs(); return true; }
            if (keyData is not (Keys.Control | Keys.Z) and not (Keys.Control | Keys.Y) and not (Keys.Control | Keys.S)) return base.ProcessCmdKey(ref msg, keyData);
        }
        var typing = ActiveControl is TextBox or ModernStepper or ComboBox || FindFocused(this) is TextBox or ComboBox;
        switch (keyData)
        {
            case Keys.Control | Keys.K: _search.Focus(); _search.SelectAll(); return true;
            case Keys.Control | Keys.Z: Undo(); return true;
            case Keys.Control | Keys.Y: Redo(); return true;
            case Keys.Control | Keys.S: _saveTimer.Stop(); Save(); return true;
        }
        if (!typing)
        {
            switch (keyData)
            {
                case Keys.Delete: DeleteTile(); return true;
                case Keys.Control | Keys.C: Copy(); return true;
                case Keys.Control | Keys.V when _clipboard is not null:
                    PasteTile(Clone(_clipboard), _canvas.Selected is { } s ? new Point(s.X, s.Y) : Point.Empty); return true;
                case Keys.Control | Keys.D: Duplicate(); return true;
                case Keys.Left: Nudge(-1, 0); return true;
                case Keys.Right: Nudge(1, 0); return true;
                case Keys.Up: Nudge(0, -1); return true;
                case Keys.Down: Nudge(0, 1); return true;
                case Keys.Escape: _canvas.Selected = null; return true;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    void PushUndo(string key)
    {
        if (_newTile is not null) CancelJobs();
        var now = DateTime.Now;
        if (key == _lastUndoKey && (now - _lastUndoAt).TotalMilliseconds < 1500) { _lastUndoAt = now; return; }
        _lastUndoKey = key;
        _lastUndoAt = now;
        _undo.Push(JsonSerializer.Serialize(_profile, Profile.Json));
        if (_undo.Count > 200) { var keep = _undo.Take(150).Reverse().ToList(); _undo.Clear(); foreach (var s in keep) _undo.Push(s); }
        _redo.Clear();
    }

    void Restore(string json)
    {
        var pageId = _page?.Id;
        var tileId = _canvas.Selected?.Id;
        _profile = JsonSerializer.Deserialize<Profile>(json, Profile.Json)!;
        _page = null;
        RefreshPages();
        var pg = _profile.Pages.FirstOrDefault(p => p.Id == pageId) ?? _profile.Pages[0];
        ShowPage(pg);
        _canvas.Selected = pg.Tiles.FirstOrDefault(t => t.Id == tileId);
        _lastUndoKey = "";
        ScheduleSave();
    }

    void Undo()
    {
        if (_jobs.Visible) CancelJobs();
        if (_undo.Count == 0) { SetStatus(T("Nothing to undo"), Ui.Muted); return; }
        _redo.Push(JsonSerializer.Serialize(_profile, Profile.Json));
        Restore(_undo.Pop());
        SetStatus(T("Undone"), Ui.Muted);
    }

    void Redo()
    {
        if (_jobs.Visible) CancelJobs();
        if (_redo.Count == 0) return;
        _undo.Push(JsonSerializer.Serialize(_profile, Profile.Json));
        Restore(_redo.Pop());
        SetStatus(T("Redone"), Ui.Muted);
    }

    void ScheduleSave()
    {
        _saveState.Text = T("Saving…");
        _saveState.ForeColor = Ui.Muted;
        UpdatePageHeader();
        _pages.Invalidate();
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    void Save()
    {
        try
        {
            var copy = JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(_profile, Profile.Json), Profile.Json)!;
            if (_newTile is { } half) foreach (var pg in copy.Pages) pg.Tiles.RemoveAll(t => t.Id == half.Id);
            copy.Validate();
            copy.Save(_server.ProfilePath);
            SetStatus(T("Saved {0:HH:mm:ss} · sent to the tablet", DateTime.Now), Ui.Good);
        }
        catch (Exception ex)
        {
            SetStatus(T("Couldn't save: {0}", ex.Message), Ui.Accent);
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_newTile is not null) CancelJobs();
        if (_saveTimer.Enabled) { _saveTimer.Stop(); Save(); }
        base.OnFormClosing(e);
    }
}
