using MyDeck.Server.Core;

namespace MyDeck.Server.Editor;

sealed class DiscordDialog : DarkForm
{
    const int W = 432;
    readonly DiscordLink _discord;
    readonly Func<string>? _addTiles;
    readonly FlowLayoutPanel _body = Ui.Stack();
    string? _error;
    string? _note;
    bool _keys;

    public DiscordDialog(DiscordLink discord, Func<string>? addTiles)
    {
        _discord = discord; _addTiles = addTiles;
        Text = "Discord";
        BackColor = Ui.Panel; ForeColor = Ui.Ink; Font = Ui.Body;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(W + 48, 200);
        _body.Location = new Point(24, 18);
        Controls.Add(_body);
        Build();
        _discord.Changed += OnChanged;
        FormClosed += (_, _) =>
        {
            _discord.Changed -= OnChanged;
            if (_discord.State == DiscordState.WaitingApproval) _discord.CancelConnect();
        };
    }

    DiscordState _shown;
    void OnChanged()
    {
        if (!IsHandleCreated || IsDisposed) return;
        try { BeginInvoke(() => { if (!IsDisposed && !_keys && _shown != _discord.State) Build(); }); }
        catch (InvalidOperationException) { }
    }

    Label Line(string text, Color? color = null, int top = 0, int bottom = 0, Font? font = null) => new()
    {
        Text = text, ForeColor = color ?? Ui.Ink2, Font = font ?? Ui.Body, AutoSize = true,
        MaximumSize = new Size(W, 0), Margin = new Padding(0, top, 0, bottom),
    };

    Button Do(string text, Action click, bool primary = false)
    {
        var b = Ui.Button(text, primary);
        b.Click += (_, _) => click();
        return b;
    }

    void Build()
    {
        _shown = _discord.State;
        SuspendLayout(); _body.SuspendLayout();
        foreach (Control c in _body.Controls.Cast<Control>().ToList()) c.Dispose();
        _body.Controls.Clear();
        var row = Ui.Row();
        row.Margin = new Padding(0, 16, 0, 0);
        if (_keys || _shown == DiscordState.Keys) BuildKeys(row);
        else
            switch (_shown)
            {
                case DiscordState.Off or DiscordState.NeedsPermission: BuildStart(row); break;
                case DiscordState.WaitingApproval:
                    Head(T("Waiting for you in Discord"));
                    _body.Controls.Add(Line(T("Discord opened a window. Press Authorize there and you're done.")));
                    row.Controls.Add(Do(T("Cancel"), _discord.CancelConnect));
                    break;
                default: BuildConnected(row); break;
            }
        if (_error is not null) _body.Controls.Add(Line(_error, Ui.Bad, top: 12));
        if (_note is not null) _body.Controls.Add(Line(_note, Ui.Good, top: 12));
        _body.Controls.Add(row);
        _body.ResumeLayout(); ResumeLayout();
        ClientSize = new Size(W + 48, _body.PreferredSize.Height + 34);
    }

    void Head(string text) => _body.Controls.Add(Line(text, Ui.Ink, bottom: 6, font: Ui.Title));

    void BuildStart(FlowLayoutPanel row)
    {
        Head(_shown == DiscordState.NeedsPermission ? _discord.StateText : T("Connect to Discord"));
        _body.Controls.Add(Line(T("Mute, deafen and switch voice channels from your tablet. Tiles show what's really on in Discord.")));
        _body.Controls.Add(Line(T("Discord asks for your permission once. MyDeck keeps it encrypted on this PC.")
            , top: 8));
        _body.Controls.Add(Line(T("This is a trial: Discord may not allow every account. If it doesn't, shortcuts work instead."), Ui.Muted, top: 8, font: Ui.Small));
        row.Controls.Add(Do(T("Connect to Discord"), Connect, primary: true));
        row.Controls.Add(Do(T("Use shortcuts"), () => { _keys = true; _error = _note = null; Build(); }));
    }

    async void Connect()
    {
        _error = _note = null;
        var error = await _discord.ConnectAsync();
        if (IsDisposed) return;
        _error = error;
        Build();
    }

    void BuildConnected(FlowLayoutPanel row)
    {
        var ok = _shown == DiscordState.Connected;
        Head(ok && _discord.User is { Length: > 0 } u ? T("Connected: {0}", u) : _discord.StateText);
        if (_shown == DiscordState.DiscordClosed) _body.Controls.Add(Line(T("MyDeck connects by itself when you open Discord. It won't ask for permission again.")));
        if (ok)
        {
            _body.Controls.Add(Line(T("Add tiles puts the microphone, headphones and channel tiles on the page you're editing. Join a voice channel first to get a tile for it too.")));
            _body.Controls.Add(Line(T("If you mute from the tablet and then close MyDeck, Discord goes back to its earlier setting, so your microphone may turn on."), Ui.Muted, top: 8, font: Ui.Small));
            if (_addTiles is not null) row.Controls.Add(Do(T("Add tiles"), () => { _note = _addTiles(); Build(); }, primary: true));
        }
        row.Controls.Add(Do(T("Disconnect"), () => { _error = _note = null; _discord.Disconnect(); Build(); }));
    }

    void BuildKeys(FlowLayoutPanel row)
    {
        Head(T("Use shortcuts"));
        _body.Controls.Add(Line(T("In Discord, open Settings → Keybinds. Add “Toggle Mute” and “Toggle Deafen” with the keys below.")));
        _body.Controls.Add(Line(T("Tiles can't show what's on this way, and some games block these keys."), Ui.Muted, top: 8, bottom: 4, font: Ui.Small));
        var s = AppSettings.Current;
        var mute = Ui.TextBox(); mute.Text = s.DiscordMuteKeys ?? "ctrl+alt+shift+m";
        var deaf = Ui.TextBox(); deaf.Text = s.DiscordDeafenKeys ?? "ctrl+alt+shift+d";
        _body.Controls.AddRange(new Control[] { Ui.Caption(T("Mute")), mute, Ui.Caption(T("Deafen")), deaf });
        row.Controls.Add(Do(T("Save"), () =>
        {
            _error = _note = null;
            var (m, d) = (mute.Text.Trim(), deaf.Text.Trim());
            if (Actions.BadKey(m) is { } bad || (bad = Actions.BadKey(d)!) is not null)
            {
                (_error, s.DiscordMuteKeys, s.DiscordDeafenKeys) = (T("Unknown key: '{0}'", bad), m, d);
                Build();
                return;
            }
            _keys = false;
            _discord.UseKeys(m, d);
            _note = T("Saved.");
            Build();
        }, primary: true));
        if (_shown == DiscordState.Keys)
        {
            if (_addTiles is not null) row.Controls.Add(Do(T("Add tiles"), () => { _note = _addTiles(); Build(); }));
            row.Controls.Add(Do(T("Connect to Discord"), () => { _keys = false; _discord.Disconnect(); Build(); Connect(); }));
        }
        else row.Controls.Add(Do(T("Cancel"), () => { _keys = false; _error = null; Build(); }));
    }

    /// <summary>Discord kartlarını hazırlar. Yerlerini çağıran taraf belirler.</summary>
    public static List<Tile> Tiles(DiscordLink d)
    {
        TileAction Do(string id, Dictionary<string, string>? args = null) => new() { Type = "plugin", Plugin = new PluginSpec { Plugin = DiscordLink.Id, Item = id, Args = args } };
        PluginSpec Data(string id, Dictionary<string, string>? args = null) => new() { Plugin = DiscordLink.Id, Item = id, Args = args };
        var mic = new Tile { Label = T("Microphone"), Icon = "glyph:E720", Color = "#7C8CFF", Action = Do("mute") };
        var sound = new Tile { Label = T("Headphones"), Icon = "glyph:E7F6", Color = "#7C8CFF", Action = Do("deafen") };
        var list = new List<Tile> { mic, sound };
        if (d.State == DiscordState.Keys) return list;
        void Toggle(Tile t, PluginSpec data, string sub, TileVariant on) => (t.Kind, t.Source, t.Plugin, t.Sub, t.On) = ("toggle", "plugin", data, sub, on);
        Toggle(mic, Data("mic"), T("On"), new TileVariant { Label = T("Microphone"), Sub = T("Muted"), Icon = "glyph:EC54", Color = "#FF3D5A" });
        Toggle(sound, Data("sound"), T("On"), new TileVariant { Label = T("Headphones"), Sub = T("Deafened"), Icon = "glyph:E74F", Color = "#FF3D5A" });
        if (d.ChannelLink is { } link)
        {
            Dictionary<string, string> Args() => new() { ["channel"] = link };
            var name = d.ChannelName ?? T("Voice channel");
            var room = new Tile { Label = name, Icon = "glyph:E767", Color = "#7C8CFF", Action = Do("join", Args()) };
            Toggle(room, Data("inchannel", Args()), T("Tap to join"), new TileVariant { Label = name, Sub = T("You're here"), Icon = "glyph:E767", Color = "#4ADE80" });
            list.Add(room);
        }
        list.Add(new Tile { Kind = "plugin", Label = T("In the channel"), Plugin = Data("people"), Color = "#7C8CFF", W = 2 });
        return list;
    }
}
