using MyDeck.Server.Core;

namespace MyDeck.Server.Editor;

/// <summary>Bir kartın yapabileceği iş. Listede bir satır; seçilince kartın türünü ve ayarlarını kendisi kurar.</summary>
sealed class Job
{
    public required string Id { get; init; }
    public required string Cat { get; init; }
    public required string Name { get; init; }
    public required string Glyph { get; init; }
    public string Desc { get; init; } = "";
    public string Words { get; init; } = "";
    public string Kind { get; init; } = "button";

    /// <summary>Dokununca çalışacak eylemi hazırlar.</summary>
    public Func<TileAction>? Make { get; init; }
    /// <summary>Kart türü değiştikten sonra o işe özel ayarları yazar.</summary>
    public Action<Tile>? Setup { get; init; }

    public string? Label { get; init; }
    public string? Icon { get; init; }
    public string? Color { get; init; }
    public Func<TileVariant>? On { get; init; }
    public string OffState { get; init; } = T("When off");
    public string OnState { get; init; } = T("When on");
    public (int W, int H)[] Sizes { get; init; } = Array.Empty<(int, int)>();

    /// <summary>Açma ve kapatma işlerini kullanıcının kendi seçtiği kart.</summary>
    public bool Own { get; init; }
    /// <summary>Bölümde görünmez, aranınca çıkar.</summary>
    public bool OnlySearch { get; init; }
    public bool Program { get; init; }

    public bool Shows => Kind is not ("button" or "toggle" or "slider");
    public string TileIcon => Icon ?? "glyph:" + Glyph;
}

static class Jobs
{
    public const string Red = "#FF3D5A", Green = "#4ADE80";

    public static readonly (string Id, string Name, string Glyph)[] Cats =
    {
        ("sound", T("Sound and music"), "E767"), ("prog", T("Programs and web"), "E8A7"), ("keys", T("Keys and text"), "E765"),
        ("discord", "Discord", "E720"), ("info", T("Show information"), "E9D2"), ("pages", T("Pages"), "F0E2"),
        ("plugins", T("Plugins"), "EA86"), ("stream", T("Streaming and home"), "E714"), ("adv", T("Advanced"), "E945"),
    };

    static readonly Dictionary<string, string> Suggested = new()
    {
        ["sound"] = "E767 E74F E720 EC54 E7F6 E8D6 E768 E769", ["prog"] = "E8A7 E774 E7FC E8B7 E721 E80F E734 E8EF",
        ["keys"] = "E765 E722 E8C8 E77F E7A7 E72E E70F E945", ["discord"] = "E720 EC54 E7F6 E74F E767 E716 E8BD E77B",
        ["pages"] = "E8B7 E80F E72B E8F1 F0E2 E734 E713 E710", ["plugins"] = "EA86 E945 E720 E839 E734 E8FD E713 E8BD",
        ["stream"] = "E714 E7F4 E722 E80F E781 E706 E7E8 E708", ["adv"] = "E945 E8FD E713 E734 E72C E7E8 E81C E710",
    };

    /// <summary>Kartın işine yakışan sekiz simge; şu anki simge her zaman başta.</summary>
    public static List<string> SuggestIcons(Job? job, string? current)
    {
        var list = new List<string>();
        void Add(string? s) { if (s is { Length: > 0 } && !list.Contains(s)) list.Add(s); }
        if (current?.StartsWith("glyph:", StringComparison.OrdinalIgnoreCase) == true) Add(current[6..].ToUpperInvariant());
        Add(job?.Glyph);
        if (job?.On?.Invoke().Icon is { } on) Add(on[6..]);
        foreach (var s in Suggested.GetValueOrDefault(job?.Cat ?? "keys", Suggested["keys"]).Split(' ')) Add(s);
        foreach (var s in Suggested["prog"].Split(' ')) Add(s);
        return list.Take(8).ToList();
    }

    static TileVariant On(string label, string? icon, string color, string? sub = null) =>
        new() { Label = label, Icon = icon is null ? null : "glyph:" + icon, Color = color, Sub = sub };

    static Job Act(string id, string cat, string name, string glyph, string desc, Func<TileAction> make, string words = "", bool onlySearch = false) =>
        new() { Id = id, Cat = cat, Name = name, Glyph = glyph, Desc = desc, Make = make, Words = words, OnlySearch = onlySearch };

    static TileAction New(string type) => ActionText.NewStep(type);

    public static bool IsDiscord(string? plugin) => plugin is DiscordLink.Id or "discord";

    /// <summary>Bir eklenti verisini değiştiren eylem. Aynı adlıysa kendiliğinden eşleşir.</summary>
    static string PairOf(string plugin, string data) => plugin == DiscordLink.Id
        ? data switch { "mic" => "mute", "sound" => "deafen", "inchannel" => "join", _ => data }
        : data;

    static string PluginGlyph(string plugin, string item) => plugin == DiscordLink.Id
        ? item switch { "mute" or "mic" => "E720", "deafen" or "sound" => "E7F6", "join" or "inchannel" => "E767", "people" => "E716", "leave" => "E711", _ => "E8BD" }
        : "EA86";

    static string? Glyph(PluginItem i) => i.Icon?.StartsWith("glyph:", StringComparison.OrdinalIgnoreCase) == true && i.Icon.Length == 10 && i.Icon[6..].All(char.IsAsciiHexDigit) ? i.Icon[6..].ToUpperInvariant() : null;

    public static List<Job> All(DeckServer server)
    {
        var l = new List<Job>
        {
            new() { Id = "micmute", Cat = "sound", Kind = "toggle", Name = T("Microphone on / off"), Glyph = "E720", Desc = T("Your Windows microphone. The tile shows its state"),
                Label = T("Mic on"), Color = Green, On = () => On(T("Mic off"), "EC54", Red), Setup = t => t.Source = "micmute",
                OffState = T("When the mic is on"), OnState = T("When muted"), Words = "mute mic sessiz" },
            new() { Id = "mute", Cat = "sound", Kind = "toggle", Name = T("Mute / unmute the speakers"), Glyph = "E74F", Desc = T("The computer's sound. The tile shows its state"),
                Label = T("Sound on"), Icon = "glyph:E767", On = () => On(T("Muted"), "E74F", Red), Setup = t => t.Source = "mute",
                OffState = T("When the sound is on"), OnState = T("When muted"), Words = "mute speaker sessiz" },
            Act("m:mute", "sound", T("Mute the sound"), "E74F", T("A plain button that doesn't show the state"), () => Media("mute")),
            Act("m:playpause", "sound", T("Play / Pause"), "E768", T("Whatever music or video is playing"), () => Media("playpause"), "müzik music youtube spotify"),
            Act("m:prev", "sound", T("Previous track"), "E892", "", () => Media("prev")),
            Act("m:next", "sound", T("Next track"), "E893", "", () => Media("next")),
            Act("m:stop", "sound", T("Stop"), "E71A", "", () => Media("stop")),
            Act("m:volup", "sound", T("Volume up"), "E995", T("A little louder on every tap"), () => Media("volup")),
            Act("m:voldown", "sound", T("Volume down"), "E993", T("A little quieter on every tap"), () => Media("voldown")),
            new() { Id = "slider", Cat = "sound", Kind = "slider", Name = T("Slider"), Glyph = "E9E9", Desc = T("Set the volume or brightness with your finger"),
                Label = T("Main volume"), Setup = t => t.Target = "master", Sizes = new[] { (1, 2), (2, 1) }, Words = "ses volume parlaklık brightness" },
            new() { Id = "media", Cat = "sound", Kind = "media", Name = T("Now playing"), Glyph = "E8D6", Desc = T("Cover, track name and buttons"),
                Setup = t => t.Media = new MediaSpec(), Sizes = new[] { (4, 2), (3, 2), (2, 2), (2, 1) }, Words = "müzik music spotify youtube" },

            Act("run", "prog", T("Open a program or file"), "E8A7", T("Pick from the list or show a file"), () => New("run"), "exe uygulama app"),
            Act("url", "prog", T("Open a web page"), "E774", T("Opens the address in your browser"), () => New("url"), "site internet link"),
            Act("keys", "keys", T("Press keys"), "E765", T("A keyboard shortcut. You record it by pressing"), () => New("keys"), "kısayol shortcut ctrl klavye"),
            Act("text", "keys", T("Type text"), "E70F", T("Types a ready text where the cursor is"), () => New("text"), "yazı"),
            Act("lock", "keys", T("Lock the screen"), "E72E", T("Locks the computer"), () => New("lock")),

            Graph("cpu", T("Processor"), "E950", 0), Graph("gpu", T("Graphics card"), "E7F4", 3),
            Meter("ram", "ring", T("Memory"), "E950", "ram"), Meter("disk", "ring", "Disk", "EDA2", "disk"),
            Meter("temp", "gauge", T("Processor temperature"), "E9CA", "cpu.temp"),
            new() { Id = "net", Cat = "info", Kind = "net", Name = T("Internet speed"), Glyph = "E839", Setup = t => t.Live = new LiveSpec { Metric = "net.down" }, Sizes = new[] { (3, 2), (2, 2), (2, 1) } },
            new() { Id = "procs", Cat = "info", Kind = "procs", Name = T("Top CPU users"), Glyph = "E9D9", Setup = t => t.Live = new LiveSpec(), Sizes = new[] { (2, 1) } },
            new() { Id = "clock", Cat = "info", Kind = "clock", Name = T("Clock and date"), Glyph = "E823", Setup = t => t.Clock = new ClockSpec(), Sizes = new[] { (2, 1) } },
            new() { Id = "weather", Cat = "info", Kind = "weather", Name = T("Weather"), Glyph = "E753", Setup = t => t.Weather = new WeatherSpec(), Sizes = new[] { (2, 2) } },
            new() { Id = "timer", Cat = "info", Kind = "timer", Name = T("Timer / stopwatch"), Glyph = "E81C", Label = T("Timer"), Setup = t => t.Timer = new TimerSpec() },

            Act("page", "pages", T("Go to page"), "F0E2", T("The tablet switches to the page you pick"), () => New("page")),
            Act("folder", "pages", T("Open a folder"), "E8B7", T("Opens the tiles inside; closes when you go back"), () => New("folder")),
            Act("back", "pages", T("Go back"), "E72B", T("Returns to the previous page"), () => New("back")),

            State("obsrecord", T("OBS recording"), "E714", T("Starts or stops recording"), T("When not recording"), T("When recording"), T("Recording")),
            State("obsstream", T("OBS streaming"), "E781", T("Starts or stops the stream"), T("When not live"), T("When live"), T("Live")),
            State("obsvcam", T("OBS virtual camera"), "E722", T("Turns the virtual camera on or off"), T("When off"), T("When on"), T("Camera on")),
        };
        foreach (var (key, name) in Obs.Commands)
            l.Add(Act("obs:" + key, "stream", key == "scene" ? T("Switch OBS scene") : "OBS: " + name, key switch { "scene" => "E7F4", "mute" => "E74F", "source" => "E890", "replay" => "E74E", _ => "E714" },
                key == "scene" ? T("Switches to the scene you pick") : "", () => { var a = New("obs"); a.Key = key; return a; }, onlySearch: key is "record" or "stream" or "vcam"));
        l.Add(Act("ha", "stream", T("Home Assistant"), "E80F", T("A light, plug or scene"), () => New("ha"), "ışık light ev home"));

        l.Add(Act("multi", "adv", T("Do several things in order"), "E8FD", T("More than one job with a single tap"), () => New("multi"), "makro macro sıra"));
        l.Add(new Job { Id = "local", Cat = "adv", Kind = "toggle", Own = true, Name = T("My own on / off tile"), Glyph = "EC11", Desc = T("Does one job when turning on, another when turning off"),
            Label = T("Off"), On = () => On(T("On"), null, Green), Setup = t => t.Source = "local", Words = "toggle anahtar switch" });
        l.Add(Act("setvar", "adv", T("Set a variable"), "E70F", T("Keeps a value other tiles can read"), () => New("setvar")));
        l.Add(Act("if", "adv", T("Do it depending on a condition"), "E9CE", T("One job if the condition holds, another if not"), () => New("if"), "koşul"));

        // Discord bağlıyken tuşla çalışan eski susturma işleri yalnızca aramada çıkar.
        var linked = server.Discord.State == DiscordState.Connected;
        foreach (var p in server.Plugins.All.Where(p => p.Enabled).OrderBy(p => p.Id == DiscordLink.Id ? 0 : 1)) AddPlugin(l, p, linked);
        return l;
    }

    static void AddPlugin(List<Job> l, PluginInfo p, bool linked)
    {
        var cat = IsDiscord(p.Id) ? "discord" : "plugins";
        var own = p.Id == DiscordLink.Id;
        var paired = new HashSet<string>();
        foreach (var d in p.Data)
        {
            if (p.Actions.FirstOrDefault(a => a.Id == PairOf(p.Id, d.Id)) is not { } a) continue;
            paired.Add(a.Id);
            var (pid, did, aid) = (p.Id, d.Id, a.Id);
            var job = new Job
            {
                Id = $"pair:{pid}:{did}", Cat = cat, Kind = "toggle", Glyph = Glyph(a) ?? Glyph(d) ?? PluginGlyph(pid, aid),
                Name = !own ? a.Name : did switch { "mic" => T("Discord microphone"), "sound" => T("Discord headphones"), _ => T("Join / leave a voice channel") },
                Desc = !own ? p.Name + ". " + T("The tile shows its state") : did switch
                {
                    "mic" => T("Mutes on tap, the tile shows its state"), "sound" => T("Deafens or undeafens you"),
                    _ => T("Joins the channel you pick with one tap"),
                },
                Words = p.Name + " " + d.Name,
                Label = !own ? d.Name : did switch { "mic" => T("Microphone"), "sound" => T("Headphones"), _ => T("Voice channel") },
                On = () => !own ? new TileVariant { Sub = T("On"), Color = Red } : did switch
                {
                    "mic" => On(T("Microphone"), "EC54", Red, T("Muted")), "sound" => On(T("Headphones"), "E74F", Red, T("Deafened")),
                    _ => On(T("Voice channel"), "E767", Green, T("You're here")),
                },
                OffState = !own ? T("When off") : did switch { "mic" => T("When the mic is on"), "sound" => T("When the sound is on"), _ => T("When not in the channel") },
                OnState = !own ? T("When on") : did switch { "mic" => T("When muted"), "sound" => T("When deafened"), _ => T("When in the channel") },
                Make = () => PluginAct(pid, aid),
                Setup = t => { t.Source = "plugin"; t.Plugin = new PluginSpec { Plugin = pid, Item = did }; },
            };
            l.Add(job);
        }
        foreach (var a in p.Actions.Where(a => !PluginHost.ForRows(p, a)))
            l.Add(Act($"act:{p.Id}:{a.Id}", cat, own && a.Id is "mute" or "deafen" && IsDiscord(p.Id) ? "Discord: " + a.Name : a.Name, Glyph(a) ?? PluginGlyph(p.Id, a.Id),
                a.Description is { Length: > 0 } s ? s : p.Name, () => PluginAct(p.Id, a.Id), p.Name, onlySearch: paired.Contains(a.Id) || (linked && p.Id == "discord" && a.Id is "mute" or "deafen")));
        foreach (var d in p.Data)
        {
            var spec = (Plugin: p.Id, Item: d.Id);
            var hidden = p.Actions.Any(a => a.Id == PairOf(p.Id, d.Id));
            l.Add(new Job
            {
                Id = $"data:{p.Id}:{d.Id}", Cat = cat, Kind = "plugin", Glyph = Glyph(d) ?? PluginGlyph(p.Id, d.Id), Label = d.Name,
                Name = hidden ? T("{0} (text only)", d.Name) : d.Name, OnlySearch = hidden, Words = p.Name,
                Desc = hidden ? T("Only writes the state, does nothing when tapped") : d.Description is { Length: > 0 } s ? s : T("{0} · shows information", p.Name),
                Setup = t => t.Plugin = new PluginSpec { Plugin = spec.Plugin, Item = spec.Item },
                Sizes = p.Id == DiscordLink.Id && d.Id == "people" ? new[] { (2, 1) } : Array.Empty<(int, int)>(),
            });
        }
    }

    static TileAction Media(string key) => new() { Type = "media", Key = key };
    static TileAction PluginAct(string plugin, string item) => new() { Type = "plugin", Plugin = new PluginSpec { Plugin = plugin, Item = item } };

    static Job Graph(string id, string name, string glyph, int preset) => new()
    {
        Id = id, Cat = "info", Kind = "graph", Name = name, Glyph = glyph, Words = "grafik graph",
        Setup = t => EditorForm.UsePreset(t, preset), Sizes = new[] { (3, 2), (2, 2), (2, 1) },
    };

    static Job Meter(string id, string kind, string name, string glyph, string metric) => new()
    {
        Id = id, Cat = "info", Kind = kind, Name = name, Glyph = glyph, Setup = t => t.Live = new LiveSpec { Metric = metric },
    };

    static Job State(string source, string name, string glyph, string desc, string off, string on, string onLabel) => new()
    {
        Id = source, Cat = "stream", Kind = "toggle", Name = name, Glyph = glyph, Desc = desc, OffState = off, OnState = on, Label = name,
        On = () => On(onLabel, null, Red), Setup = t => t.Source = source,
    };

    static Dictionary<string, Job>? _plain;

    /// <summary>Kart içindeki düğmenin kendi adı ve simgesi.</summary>
    public static (string Name, string Icon) Face(TileAction? a, DeckServer server, Profile p)
    {
        if (a?.Type == "plugin")
        {
            var info = server.Plugins.Find(a.Plugin?.Plugin);
            var item = info?.Actions.FirstOrDefault(i => i.Id == a.Plugin!.Item);
            return item is null ? (T("Plugin"), "glyph:EA86") : (item.Name, "glyph:" + (Glyph(item) ?? PluginGlyph(info!.Id, item.Id)));
        }
        _plain ??= All(server).Where(j => j.Make is not null && j.Kind == "button" && !j.Id.StartsWith("act:")).DistinctBy(j => j.Id).ToDictionary(j => j.Id);
        var job = _plain.GetValueOrDefault(IdOf(a) ?? "");
        var name = a?.Type switch
        {
            "run" => Path.GetFileNameWithoutExtension((a.Path ?? "").TrimEnd('\\', '/')),
            "url" => Uri.TryCreate(a.Url?.Contains("://") == true ? a.Url : "http://" + a.Url, UriKind.Absolute, out var u) ? u.Host.StartsWith("www.") ? u.Host[4..] : u.Host : null,
            "page" or "folder" => p.Pages.FirstOrDefault(x => x.Id == a.Page)?.Name,
            "keys" => Keys(a.Keys),
            _ => null,
        };
        var icon = a?.Type == "run" && Path.GetExtension(a.Path ?? "").ToLowerInvariant() is ".exe" or ".lnk" ? a!.Path! : "glyph:" + (job?.Glyph ?? "E945");
        return (string.IsNullOrWhiteSpace(name) ? job?.Name ?? T("Button") : name, icon);
    }

    public static string RowIcon(PluginItem action) => "glyph:" + (Glyph(action) ?? "E777");

    /// <summary>Eylemin listedeki karşılığı.</summary>
    public static string? IdOf(TileAction? a) => a?.Type switch
    {
        null or "" => null,
        "media" => "m:" + (a.Key ?? "playpause"),
        "obs" => "obs:" + (a.Key ?? "scene"),
        "plugin" => $"act:{a.Plugin?.Plugin}:{a.Plugin?.Item}",
        var t => t,
    };

    public static bool IsPair(Tile t) =>
        t is { Kind: "toggle", Source: "plugin", Plugin: { Plugin: { } p, Item: { } i }, On: null or { Action: null } }
        && t.Action is { Type: "plugin", Plugin: { } a } && a.Plugin == p && a.Item == PairOf(p, i);

    public static string? IdOf(Tile t) => t.Kind switch
    {
        null or "button" => IdOf(t.Action),
        "toggle" => t.Source is null or "local" ? "local" : t.Source != "plugin" ? t.Source : IsPair(t) ? $"pair:{t.Plugin!.Plugin}:{t.Plugin.Item}" : "local",
        "plugin" => $"data:{t.Plugin?.Plugin}:{t.Plugin?.Item}",
        "graph" or "ring" or "gauge" => (t.Live?.Metric ?? "cpu") switch
        {
            "cpu.temp" => "temp", var m when m.StartsWith("gpu") => "gpu", var m when m.StartsWith("ram") => "ram", var m when m.StartsWith("disk") => "disk",
            var m when m.StartsWith("net") => "net", _ => "cpu",
        },
        var k => k,
    };

    public static bool Shows(Tile t) => t.Kind is not (null or "button" or "toggle" or "slider");
    public static bool OwnToggle(Tile t) => t.Kind == "toggle" && IdOf(t) == "local";

    static bool No(string? s) => string.IsNullOrWhiteSpace(s);

    static string? MissingPlugin(PluginSpec? s, DeckServer server, bool data)
    {
        if (No(s?.Plugin) || No(s?.Item)) return T("No plugin chosen");
        if (server.Plugins.Find(s!.Plugin) is not { } p) return T("This plugin isn't installed");
        if (!p.Enabled) return T("This plugin is turned off");
        if ((data ? p.Data : p.Actions).FirstOrDefault(i => i.Id == s.Item) is not { } item) return T("The plugin no longer has this");
        // Düğmenin eksik yazısı kartın kendisinden gelebilir; orada yalnız gizli anahtara bakılır
        if (server.Plugins.Unset(p, item, s.Args) is { } f && (data || f.Secret)) return T("{0} is empty", f.Name);
        return p.Id == DiscordLink.Id && s.Item is "join" or "inchannel" && No(s.Args?.GetValueOrDefault("channel")) ? T("The channel link is missing") : null;
    }

    /// <summary>Eylemin eksiği; sorun yoksa boş.</summary>
    public static string? Missing(TileAction? a, Profile p, DeckServer server) => a?.Type switch
    {
        null or "" => T("No job chosen yet"),
        "keys" => No(a.Keys) ? T("No keys chosen") : Actions.BadKey(a.Keys!) is { } bad ? T("Unknown key: '{0}'", bad) : null,
        "run" => No(a.Path) ? T("No program chosen") : null,
        "url" => No(a.Url) ? T("No address yet") : null,
        "page" or "folder" => p.Pages.Any(x => x.Id == a.Page) ? null : T("No page chosen"),
        "text" => string.IsNullOrEmpty(a.Text) ? T("No text yet") : null,
        "obs" => a.Key is "scene" && No(a.Value) ? T("No scene chosen") : a.Key is "mute" && No(a.Value) || a.Key is "source" && No(a.Text) ? T("No source chosen") : null,
        "ha" => No(a.Value) && a.Key?.StartsWith("script.") != true ? T("No device chosen") : null,
        "multi" => a.Steps is { Count: > 0 } ? null : T("No jobs in the list yet"),
        "setvar" => No(a.Var) ? T("No variable name yet") : null,
        "if" => No(a.Var) ? T("No condition yet") : null,
        "plugin" => MissingPlugin(a.Plugin, server, data: false),
        _ => null,
    };

    /// <summary>Kartın eksiği. Yalnızca yazı, değişken ya da GIF göstersin diye konmuş kartlara karışmaz.</summary>
    public static string? Missing(Tile t, Profile p, DeckServer server)
    {
        switch (t.Kind)
        {
            case null or "button":
                if (t.Action is null && (t.Hold is not null || t.Double is not null || t.Gif?.Path is not null || t.Label?.Contains('{') == true || t.Sub?.Contains('{') == true)) return null;
                return Missing(t.Action, p, server);
            case "plugin": return MissingPlugin(t.Plugin, server, data: true) ?? t.Plugin?.Buttons?.Select(b => Missing(b.Action, p, server)).FirstOrDefault(m => m is not null);
            case "toggle" when t.Source == "plugin":
                return MissingPlugin(t.Plugin, server, data: true) ?? (t.Action is null && t.On?.Action is null ? T("No job chosen for turning on") : t.Action is null ? null : Missing(t.Action, p, server));
            case "toggle" when t.Source is null or "local":
                if (t.Action is null && t.On?.Action is null) return T("No job chosen for turning on");
                return (t.Action is null ? null : Missing(t.Action, p, server)) ?? (t.On?.Action is null ? null : Missing(t.On.Action, p, server));
            default: return null;
        }
    }

    static readonly Dictionary<string, string> KeyNames = new()
    {
        ["ctrl"] = "Ctrl", ["shift"] = "Shift", ["alt"] = "Alt", ["win"] = "Win", ["esc"] = "Esc", ["enter"] = "Enter", ["tab"] = "Tab", ["space"] = T("Space"),
        ["delete"] = "Delete", ["backspace"] = "Backspace", ["up"] = "↑", ["down"] = "↓", ["left"] = "←", ["right"] = "→", ["printscreen"] = "PrtSc",
    };

    public static string Keys(string? chord) => string.Join(" + ", (chord ?? "").Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(k => KeyNames.GetValueOrDefault(k, k.Length <= 3 ? k.ToUpperInvariant() : char.ToUpperInvariant(k[0]) + k[1..])));

    static string? FirstArg(PluginSpec? s) => s?.Args?.Values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    /// <summary>Satırın altındaki küçük yazı.</summary>
    public static string Detail(TileAction a, Job? job, Profile p) => a.Type switch
    {
        "keys" => Keys(a.Keys),
        "run" => Path.GetFileNameWithoutExtension(a.Path ?? ""),
        "url" => a.Url ?? "",
        "page" or "folder" => p.Pages.FirstOrDefault(x => x.Id == a.Page)?.Name ?? "",
        "text" => (a.Text ?? "").Replace("\r", "").Replace("\n", " "),
        "obs" => a.Key == "source" ? a.Text ?? "" : a.Value ?? "",
        "ha" => a.Value ?? "",
        "multi" => string.Join(", ", (a.Steps ?? new()).Select(s => ActionText.Describe(s, p))),
        "setvar" => ActionText.Describe(a, p),
        "if" => ActionText.Condition(a),
        "plugin" => FirstArg(a.Plugin) ?? job?.Desc ?? "",
        _ => job?.Desc ?? "",
    };
}

/// <summary>Başlat menüsündeki ve masaüstündeki programlar. Arka planda bir kez okunur.</summary>
static class Programs
{
    static Task<List<Job>>? _list;
    public static Task<List<Job>> ListAsync() => _list is { IsFaulted: false } ? _list : _list = Task.Run(Scan);
    public static List<Job> Ready => ListAsync() is { IsCompletedSuccessfully: true } t ? t.Result : new();
    public static void Forget() => _list = null;

    static readonly string[] Skip = { "uninstall", "kaldır", "readme", "release notes", "documentation", "license", "manual", "website", "web site", "faq", "sürüm notları", "help" };

    static List<Job> Scan()
    {
        var found = new Dictionary<string, Job>(StringComparer.CurrentCultureIgnoreCase);
        var deep = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 4 };
        foreach (var (folder, all) in new[]
        {
            (Environment.SpecialFolder.DesktopDirectory, false), (Environment.SpecialFolder.CommonDesktopDirectory, false),
            (Environment.SpecialFolder.Programs, true), (Environment.SpecialFolder.CommonPrograms, true),
        })
        {
            var root = Environment.GetFolderPath(folder);
            if (root.Length == 0 || !Directory.Exists(root)) continue;
            try
            {
                foreach (var f in Directory.EnumerateFiles(root, "*.*", all ? deep : new EnumerationOptions { IgnoreInaccessible = true }))
                {
                    var ext = Path.GetExtension(f).ToLowerInvariant();
                    var name = Path.GetFileNameWithoutExtension(f);
                    if (ext is not (".lnk" or ".url") || found.ContainsKey(name) || Skip.Any(s => name.Contains(s, StringComparison.OrdinalIgnoreCase))) continue;
                    var icon = ext == ".url" ? UrlIcon(f) : f;
                    // Düz web kısayolları program sayılmaz; oyun mağazalarının kısayolları kendi simgesiyle gelir.
                    if (icon is null) continue;
                    found[name] = new Job
                    {
                        Id = "run", Cat = "prog", Name = name, Glyph = "E8A7", Icon = icon, Label = name, Program = true,
                        Make = () => new TileAction { Type = "run", Path = f },
                    };
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return found.Values.OrderBy(j => j.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    static string? UrlIcon(string file)
    {
        try
        {
            var lines = File.ReadAllLines(file);
            var game = lines.Any(x => x.StartsWith("URL=", StringComparison.OrdinalIgnoreCase) && !x.StartsWith("URL=http", StringComparison.OrdinalIgnoreCase));
            var icon = lines.FirstOrDefault(x => x.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase))?[9..].Trim();
            return game && File.Exists(icon) ? icon : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
