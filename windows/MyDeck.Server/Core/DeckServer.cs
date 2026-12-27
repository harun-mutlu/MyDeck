using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MyDeck.Server.Core;

public sealed class DeckServer : IDisposable
{
    public const int DiscoveryPort = 47800;
    public const int TcpPort = 47801;
    public const int HttpPort = 47802;

    public string Root { get; }
    public string ConfigDir => Path.Combine(Root, "config");
    public string ProfilePath => Path.Combine(ConfigDir, "profile.json");
    string? _apkPath;
    string ApkPath => _apkPath ??= FindApk();

    string FindApk()
    {
        var dev = Path.Combine(Root, "out", "MyDeck.apk");
        var bundled = Path.Combine(AppContext.BaseDirectory, "MyDeck.apk");
        return !File.Exists(dev) && File.Exists(bundled) ? bundled : dev;
    }

    public event Action<string, LogKind>? Log;
    public event Action? ClientsChanged;

    public Func<string, string, CancellationToken, Task<bool>>? ConfirmPairing;

    readonly CancellationTokenSource _cts = new();
    readonly ConcurrentDictionary<Client, byte> _clients = new();
    readonly object _profileLock = new();
    Profile _profile;
    int _rev = 1;
    FileSystemWatcher? _watcher, _apkWatcher;
    System.Threading.Timer? _apkTimer;
    System.Threading.Timer? _reloadTimer;
    TcpListener? _tcp, _http;
    Identity? _identity;
    readonly TabletStore _tablets;

    readonly ConcurrentDictionary<string, bool> _local = new();
    readonly ConcurrentDictionary<string, string> _lastSent = new();

    public Sensors Sensors { get; } = new();

    public MediaWatcher Media { get; } = new();

    public WeatherWatcher Weather { get; } = new();

    public PluginHost Plugins { get; }

    public DiscordLink Discord { get; }

    public Assets Assets { get; }

    public Variables Vars { get; }

    public DeckServer(string root)
    {
        Root = root;
        Assets = new Assets(root);
        Assets.Log += (t, k) => Log?.Invoke(t, k);
        Assets.Ready += () => { foreach (var c in _clients.Keys.Where(c => c.Paired)) SendLayout(c); };
        Directory.CreateDirectory(ConfigDir);
        _tablets = new TabletStore(ConfigDir);
        if (!File.Exists(ProfilePath)) DefaultProfile.Create().Save(ProfilePath);
        _profile = Profile.Load(ProfilePath);
        Vars = new Variables(ConfigDir);
        Vars.Seed(_profile.Vars);
        Vars.Changed += OnVarChanged;
        Actions.Vars = Vars;
        Actions.GoTo = GoToAll;
        Obs.Vars = Vars;
        Obs.Changed += PushStateChanges;
        Obs.Log += m => Log?.Invoke(m, LogKind.Good);
        Obs.Start();
        Sensors.NeedProcesses = HasKind(_profile, "procs");
        Sensors.Sampled += OnSampled;
        Media.SetKeys(MediaKeys(_profile));
        Media.Changed += OnMediaChanged;
        Media.Warn += m => Log?.Invoke(m, LogKind.Warn);
        Plugins = new PluginHost(root, ConfigDir);
        Plugins.Log += (t, k) => Log?.Invoke(t, k == "warn" ? LogKind.Warn : LogKind.Info);
        Actions.Plugins = Plugins;
        Discord = new DiscordLink();
        Discord.Log += (m, warn) => Log?.Invoke(m, warn ? LogKind.Warn : LogKind.Good);
        Plugins.Add(Discord);
        Discord.Changed += OnDiscordChanged;
        Plugins.SetJobs(_profile);
        Plugins.ValueChanged += OnPluginValue;
        Discord.Start();
        Backup.AutoDaily(ConfigDir, ProfilePath);
        Weather.Warn += m => Log?.Invoke(m, LogKind.Warn);
        Weather.Changed += wx =>
        {
            Profile p; lock (_profileLock) p = _profile;
            if (HasKind(p, "weather")) Broadcast(wx);
        };
    }

    static IEnumerable<string> MediaKeys(Profile p) =>
        p.Pages.SelectMany(pg => pg.Tiles).Where(t => t.Kind == "media").Select(t => t.Media?.App?.Trim() ?? "").Distinct();

    static bool HasKind(Profile p, string kind) => p.Pages.Any(pg => pg.Tiles.Any(t => t.Kind == kind));
    static bool HasLive(Profile p) => p.Pages.Any(pg => pg.Tiles.Any(t => t.IsLive));

    public Size LastDeviceSize { get; private set; } = new(1024, 600);
    public event Action? DeviceSizeChanged;

    public event Action? ProfileReloaded;

    public string DeviceSummary() => string.Join("; ", _clients.Keys.Where(c => c.Paired)
        .Select(c => $"{c.Name}, Android {c.Os} (API {c.Sdk}), {c.Width}x{c.Height} @{c.Density:0.##}"));

    public IReadOnlyCollection<string> ConnectedDevices => _clients.Keys.Where(c => c.Paired).Select(c => c.Name).ToList();

    static IEnumerable<IPAddress> BroadcastAddresses()
    {
        yield return IPAddress.Broadcast;
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            foreach (var a in n.GetIPProperties().UnicastAddresses)
            {
                if (a.Address.AddressFamily != AddressFamily.InterNetwork || a.IPv4Mask is null) continue;
                var ip = a.Address.GetAddressBytes();
                var mask = a.IPv4Mask.GetAddressBytes();
                var b = new byte[4];
                for (var i = 0; i < 4; i++) b[i] = (byte)(ip[i] | ~mask[i]);
                yield return new IPAddress(b);
            }
        }
    }

    async Task AnnounceLoop()
    {
        using var udp = new UdpClient { EnableBroadcast = true };
        var msg = Encoding.UTF8.GetBytes($"MYDECK! {TcpPort} {Environment.MachineName}");
        while (!_cts.IsCancellationRequested)
        {
            foreach (var addr in BroadcastAddresses().Distinct())
                    try { await udp.SendAsync(msg, msg.Length, new IPEndPoint(addr, DiscoveryPort)); } catch { }
            try { await Task.Delay(3000, _cts.Token); } catch (OperationCanceledException) { break; }
        }
    }

    public static IEnumerable<IPAddress> LocalIPv4() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(a => a.Address);

    public void Start()
    {
        try { _identity = Identity.LoadOrCreate(ConfigDir, m => Log?.Invoke(m, LogKind.Warn)); }
        catch (Exception ex) { Log?.Invoke(T("Couldn't set up the secure connection: {0}", ex.Message), LogKind.Error); }
        _ = Task.Run(DiscoveryLoop);
        _ = Task.Run(AnnounceLoop);
        _ = Task.Run(TcpLoop);
        _ = Task.Run(HttpLoop);
        _ = Task.Run(StateLoop);
        _watcher = new FileSystemWatcher(ConfigDir, "profile.json")
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
            EnableRaisingEvents = true,
        };
        FileSystemEventHandler onChange = (_, _) => _reloadTimer?.Change(350, Timeout.Infinite);
        _watcher.Changed += onChange;
        _watcher.Created += onChange;
        _watcher.Renamed += (_, _) => _reloadTimer?.Change(350, Timeout.Infinite);
        _reloadTimer = new System.Threading.Timer(_ => ReloadProfile(), null, Timeout.Infinite, Timeout.Infinite);
        var outDir = Path.GetDirectoryName(ApkPath)!;
        Directory.CreateDirectory(outDir);
        _apkWatcher = new FileSystemWatcher(outDir, "MyDeck.apk")
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
            EnableRaisingEvents = true,
        };
        _apkWatcher.Changed += (_, _) => _apkTimer?.Change(1000, Timeout.Infinite);
        _apkWatcher.Created += (_, _) => _apkTimer?.Change(1000, Timeout.Infinite);
        _apkTimer = new System.Threading.Timer(_ => OnApkChanged(), null, Timeout.Infinite, Timeout.Infinite);
        Log?.Invoke(T("Server started · profile: {0} pages", _profile.Pages.Count), LogKind.Info);
        RunEvents("start", null);
    }

    public void ReloadProfile()
    {
        try
        {
            Profile p = null!;

            for (var i = 0; ; i++)
            {
                try { p = Profile.Load(ProfilePath); break; }
                catch (IOException) when (i < 5) { Thread.Sleep(120); }
            }
            lock (_profileLock) { _profile = p; _rev++; }
            Vars.Seed(p.Vars);
            Sensors.NeedProcesses = HasKind(p, "procs");
            Media.SetKeys(MediaKeys(p));
            Plugins.SetJobs(p);
            Backup.AutoDaily(ConfigDir, ProfilePath);
            Log?.Invoke(T("Profile reloaded · {0} pages · sending to tablets", p.Pages.Count), LogKind.Good);
            foreach (var c in _clients.Keys.Where(c => c.Paired)) SendLayout(c);
            ProfileReloaded?.Invoke();
        }
        catch (Exception ex)
        {
            Log?.Invoke(T("Couldn't read the profile: {0}", ex.Message), LogKind.Error);
            Broadcast(new JsonObject { ["t"] = "toast", ["text"] = T("There's an error in the profile. Check the computer.") });
        }
    }

    async Task DiscoveryLoop()
    {
        try
        {
            using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, DiscoveryPort)) { EnableBroadcast = true };
            while (!_cts.IsCancellationRequested)
            {
                UdpReceiveResult res;
                try { res = await udp.ReceiveAsync(_cts.Token); }
                catch (OperationCanceledException) { break; }
                catch (SocketException) { continue; }
                if (Encoding.UTF8.GetString(res.Buffer).Trim() != "MYDECK?") continue;
                var reply = Encoding.UTF8.GetBytes($"MYDECK! {TcpPort} {Environment.MachineName}");
                await udp.SendAsync(reply, reply.Length, res.RemoteEndPoint);
            }
        }
        catch (SocketException ex)
        {
            Log?.Invoke(T("Couldn't open discovery port {0} ({1}). Another MyDeck may be running.", DiscoveryPort, ex.SocketErrorCode), LogKind.Error);
        }
    }

    async Task TcpLoop()
    {
        try { _tcp = new TcpListener(IPAddress.Any, TcpPort); _tcp.Start(); }
        catch (SocketException ex) { Log?.Invoke(T("Couldn't open connection port {0} ({1}).", TcpPort, ex.SocketErrorCode), LogKind.Error); return; }

        while (!_cts.IsCancellationRequested)
        {
            TcpClient tc;
            try { tc = await _tcp.AcceptTcpClientAsync(_cts.Token); }
            catch (OperationCanceledException) { break; }
            catch (SocketException) { continue; }
            _ = Task.Run(() => HandleClient(tc));
        }
    }

    sealed class Client
    {
        public required TcpClient Tcp;
        public required StreamWriter Writer;
        public required LineReader Reader;
        public readonly object WriteLock = new();
        public Task<JsonNode?>? Pending;
        public bool Legacy;
        public string Id = "", Name = "Tablet";
        public int Width = 1024, Height = 600;
        public float Density = 1f;
        public bool Paired;
        public string Address = "";
        public string LocalAddress = "";
        public string ApkHash = "";
        public string Os = "";
        public int Sdk;

        public string? Page;

        public string? AutoPage, AutoFrom;
    }

    async Task HandleClient(TcpClient tc)
    {
        using var _ = tc;
        tc.NoDelay = true;
        try
        {
            using var hurry = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            hurry.CancelAfter(TimeSpan.FromSeconds(10));
            var first = new byte[1];
            if (await tc.Client.ReceiveAsync(first, SocketFlags.Peek, hurry.Token) == 0) return;
            // Şifreli bağlantı her zaman 0x16 ile başlar. Gerisi ya eski tablet uygulaması ya da bizi ilgilendirmeyen biri.
            if (first[0] != 0x16) { await LegacyClient(tc); return; }
            if (_identity is null) return;

            await using var tls = new SslStream(tc.GetStream());
            await tls.AuthenticateAsServerAsync(_identity.Tls, hurry.Token);
            var c = NewClient(tc, tls);
            var msg = await Next(c, hurry.Token);
            switch (msg?["t"]?.GetValue<string>())
            {
                case "get": await ServeFile(c, tls, msg); break;
                case "hello": await Session(c, msg); break;
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or SocketException or ObjectDisposedException
            or AuthenticationException or JsonException or InvalidOperationException or FormatException) { }
    }

    static Client NewClient(TcpClient tc, Stream stream) => new()
    {
        Tcp = tc,
        Reader = new LineReader(stream),
        Writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" },
        Address = (tc.Client.RemoteEndPoint as IPEndPoint)?.Address.MapToIPv4().ToString() ?? "?",
        LocalAddress = (tc.Client.LocalEndPoint as IPEndPoint)?.Address.MapToIPv4().ToString() ?? "",
    };

    static async Task<JsonNode?> Next(Client c, CancellationToken ct)
    {
        if (c.Pending is { } p) { c.Pending = null; return await p; }
        while (await c.Reader.ReadLineAsync(ct) is { } line)
            try { if (JsonNode.Parse(line) is JsonObject o) return o; } catch (JsonException) { }
        return null;
    }

    void Pong(Client c, JsonNode msg) => Send(c, new JsonObject { ["t"] = "pong", ["n"] = msg["n"]?.DeepClone() });

    // 1.0.x tablet uygulaması şifreli konuşamaz. Ona yalnızca güncelleme önerilir; bastığı kart çalışmaz, bilgi de gitmez.
    async Task LegacyClient(TcpClient tc)
    {
        var c = NewClient(tc, tc.GetStream());
        c.Legacy = true;
        _clients[c] = 0;
        try
        {
            while (await Next(c, _cts.Token) is { } msg)
                switch (msg["t"]?.GetValue<string>())
                {
                    case "hello":
                        ReadDevice(c, msg);
                        Log?.Invoke(T("{0} ({1}) has an old MyDeck app and has to be updated", c.Name, c.Address), LogKind.Warn);
                        Send(c, new JsonObject { ["t"] = "toast", ["text"] = T("Update MyDeck on this tablet to connect.") });
                        OfferUpdate(c);
                        break;
                    case "ping": Pong(c, msg); break;
                }
        }
        finally { _clients.TryRemove(c, out _); }
    }

    async Task Session(Client c, JsonNode hello)
    {
        _clients[c] = 0;
        try
        {
            if (!await OnHello(c, hello)) return;
            while (await Next(c, _cts.Token) is { } msg)
                switch (msg["t"]?.GetValue<string>())
                {
                    case "ping": Pong(c, msg); break;
                    case "press": OnPress(c, msg); break;
                    case "card": OnCard(c, msg); break;
                    case "slide": OnSlide(msg); break;
                    case "slidemute": OnSlideMute(c, msg); break;
                    case "media": OnMediaCommand(msg); break;
                    case "wifilog": OnWifiLog(c, msg); break;
                    case "timerdone": OnTimerDone(msg); break;
                    case "page":
                        c.Page = msg["id"]?.GetValue<string>();
                        if (c.AutoPage is not null && c.Page != c.AutoPage) { c.AutoPage = null; c.AutoFrom = null; }
                        break;
                }
        }
        finally
        {
            _clients.TryRemove(c, out _);
            if (c.Paired)
            {
                Log?.Invoke(T("{0} disconnected", c.Name), LogKind.Muted);
                ClientsChanged?.Invoke();
            }
        }
    }

    // Resimler, videolar ve tablet uygulaması ayrı bir şifreli bağlantıdan gider; büyük dosya kartları bekletmesin.
    async Task ServeFile(Client c, Stream stream, JsonNode msg)
    {
        string? file = null;
        if (_tablets.Check(msg["id"]?.GetValue<string>() ?? "", msg["key"]?.GetValue<string>()))
        {
            var name = msg["name"]?.GetValue<string>() ?? "";
            file = name == "MyDeck.apk" ? (File.Exists(ApkPath) ? ApkPath : null) : Assets.Resolve(name);
        }
        if (file is null) { Send(c, new JsonObject { ["len"] = -1 }); return; }
        if (file == ApkPath) Log?.Invoke(T("Downloading the APK → {0}", c.Address), LogKind.Info);
        await using var f = File.OpenRead(file);
        Send(c, new JsonObject { ["len"] = f.Length });
        await f.CopyToAsync(stream, 64 * 1024, _cts.Token);
        await stream.FlushAsync(_cts.Token);
    }

    static void ReadDevice(Client c, JsonNode msg)
    {
        c.Id = msg["id"]?.GetValue<string>() ?? "";
        // Ad onay penceresinde görünüyor; satır atlayıp pencereye başka şey yazdırmasın.
        var name = new string((msg["name"]?.GetValue<string>() ?? "").Where(ch => !char.IsControl(ch)).Take(40).ToArray()).Trim();
        c.Name = name.Length > 0 ? name : "Tablet";
        c.Width = msg["w"]?.GetValue<int>() ?? 1024;
        c.Height = msg["h"]?.GetValue<int>() ?? 600;
        c.Density = msg["density"]?.GetValue<float>() ?? 1f;
        c.ApkHash = msg["apk"]?.GetValue<string>() ?? "";
        c.Os = msg["os"]?.GetValue<string>() ?? "";
        c.Sdk = msg["sdk"]?.GetValue<int>() ?? 0;
    }

    async Task<bool> OnHello(Client c, JsonNode msg)
    {
        ReadDevice(c, msg);
        if (c.Id.Length == 0) return false;
        if (!_tablets.Check(c.Id, msg["key"]?.GetValue<string>()))
        {
            if (!await Pair(c, Pairing.Bytes32(msg["commit"]?.GetValue<string>()))) return false;
            Send(c, new JsonObject { ["t"] = "key", ["k"] = _tablets.Add(c.Id, c.Name) });
        }

        c.Paired = true;
        if (LastDeviceSize != new Size(c.Width, c.Height))
        {
            LastDeviceSize = new Size(c.Width, c.Height);
            DeviceSizeChanged?.Invoke();
        }
        Log?.Invoke(T("{0} connected ({1}) · {2}×{3}", c.Name, c.Address, c.Width, c.Height), LogKind.Good);
        ClientsChanged?.Invoke();
        SendLayout(c);
        OfferUpdate(c);
        RunEvents("connect", null);
        return true;
    }

    // Okunmamış veri varken kapatılan bağlantıda son mesaj yolda kaybolur; tablet kapatana kadar kısa süre beklenir.
    async Task Farewell(Client c)
    {
        var end = Task.Delay(1500, _cts.Token);
        while (true)
        {
            c.Pending ??= Next(c, _cts.Token);
            if (await Task.WhenAny(c.Pending, end) == end) return;
            var m = await c.Pending;
            c.Pending = null;
            if (m is null) return;
        }
    }

    // Tablet önce rastgele sayısının özetini yollar, sayıyı ancak bizimkini aldıktan sonra açar.
    // Böylece araya giren biri, kodu tutturana kadar sayı deneyemez. Kodu iki taraf da onaylar.
    async Task<bool> Pair(Client c, byte[]? commit)
    {
        if (commit is null) return false;
        if (Interlocked.CompareExchange(ref _pairingBusy, 1, 0) != 0)
        {
            Send(c, new JsonObject { ["t"] = "toast", ["text"] = T("Another pairing is waiting on the computer. Try again in a moment.") });
            await Farewell(c);
            return false;
        }
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        try
        {
            stop.CancelAfter(TimeSpan.FromMinutes(2));
            var mine = RandomNumberGenerator.GetBytes(32);
            Send(c, new JsonObject { ["t"] = "pair", ["n"] = Convert.ToHexString(mine).ToLowerInvariant() });
            byte[]? theirs = null;
            while (theirs is null)
            {
                if (await Next(c, stop.Token) is not { } m) return false;
                switch (m["t"]?.GetValue<string>())
                {
                    case "ping": Pong(c, m); break;
                    case "reveal":
                        theirs = Pairing.Bytes32(m["n"]?.GetValue<string>());
                        if (theirs is null || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(theirs), commit)) return false;
                        break;
                }
            }
            var code = Pairing.Code(_identity!.Fingerprint, theirs, mine);
            Log?.Invoke(T("{0} ({1}) wants to pair · code {2}", c.Name, c.Address, code), LogKind.Warn);
            if (ConfirmPairing is null) return false;

            var ask = ConfirmPairing(c.Name, code, stop.Token);
            var timeout = Task.Delay(Timeout.Infinite, stop.Token);
            bool pc = false, tablet = false;
            while (!pc || !tablet)
            {
                c.Pending ??= Next(c, _cts.Token);
                var done = pc ? await Task.WhenAny(c.Pending, timeout) : await Task.WhenAny(c.Pending, timeout, ask);
                if (done == timeout) return false;
                if (done == ask)
                {
                    if (!await ask)
                    {
                        Send(c, new JsonObject { ["t"] = "denied" });
                        Log?.Invoke(T("Pairing with {0} declined", c.Name), LogKind.Muted);
                        await Farewell(c);
                        return false;
                    }
                    pc = true;
                    continue;
                }
                var m = await c.Pending;
                c.Pending = null;
                switch (m?["t"]?.GetValue<string>())
                {
                    case null: return false;
                    case "ping": Pong(c, m); break;
                    case "pairok": tablet = true; break;
                    case "pairno":
                        Log?.Invoke(T("Pairing with {0} declined", c.Name), LogKind.Muted);
                        return false;
                }
            }
            return true;
        }
        finally
        {
            stop.Cancel();
            Interlocked.Exchange(ref _pairingBusy, 0);
        }
    }

    string? _apkHash;
    DateTime _apkHashTime;

    string? CurrentApkHash()
    {
        try
        {
            if (!File.Exists(ApkPath)) return null;
            var t = File.GetLastWriteTimeUtc(ApkPath);
            if (_apkHash is null || t != _apkHashTime)
            {
                using var f = File.OpenRead(ApkPath);
                _apkHash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(f)).ToLowerInvariant();
                _apkHashTime = t;
            }
            return _apkHash;
        }
        catch (IOException) { return null; }
    }

    void OfferUpdate(Client c)
    {
        var hash = CurrentApkHash();
        if (hash is null || c.ApkHash.Length == 0 || string.Equals(hash, c.ApkHash, StringComparison.OrdinalIgnoreCase)) return;
        if (c.Legacy)
        {
            var host = c.LocalAddress.Length > 0 ? c.LocalAddress : LocalIPv4().FirstOrDefault()?.ToString();
            Send(c, new JsonObject { ["t"] = "update", ["url"] = $"http://{host}:{HttpPort}/MyDeck.apk" });
        }
        else
        {
            string sha;
            try { using var f = File.OpenRead(ApkPath); sha = Convert.ToHexString(SHA256.HashData(f)).ToLowerInvariant(); }
            catch (IOException) { return; }
            Send(c, new JsonObject { ["t"] = "update", ["url"] = "MyDeck.apk", ["sha256"] = sha });
        }
        Log?.Invoke(T("New version ready for {0} · offered to the tablet", c.Name), LogKind.Info);
    }

    void OnApkChanged()
    {
        Thread.Sleep(1500);
        foreach (var c in _clients.Keys.Where(c => c.Paired || c.Legacy)) OfferUpdate(c);
    }

    void OnPluginValue(string key, PluginValue? _)
    {
        Profile p; lock (_profileLock) p = _profile;
        var s = new JsonObject();
        foreach (var t in p.Pages.SelectMany(pg => pg.Tiles))
            if (t.Kind == "plugin" && t.Plugin is not null && PluginHost.Key(t.Plugin) == key && Plugins.ValueJson(t) is { } v) s[t.Id] = v;
        if (s.Count > 0) Broadcast(new JsonObject { ["t"] = "pv", ["s"] = s });
    }

    // Discord kapalıyken aç / kapat kartının altında "Açık" değil, sebebi yazsın.
    string? Unavailable(Tile t) =>
        t.Kind == "toggle" && t.Source == "plugin" && t.Plugin?.Plugin == DiscordLink.Id && Plugins.Value(t.Plugin) is { On: null } v ? v.Sub : null;

    DiscordState _discordShown;
    void OnDiscordChanged()
    {
        if (_discordShown == Discord.State) return;
        _discordShown = Discord.State;
        Profile p; lock (_profileLock) p = _profile;
        if (p.Pages.Any(pg => pg.Tiles.Any(t => t.Plugin?.Plugin == DiscordLink.Id))) ScheduleRelayout();
    }

    bool? PluginOn(Tile t) => t.Plugin is null || Plugins.Down(t.Plugin) ? null : Plugins.Value(t.Plugin)?.On;

    public void RefreshPlugins()
    {
        Plugins.Reload();
        Profile p; lock (_profileLock) p = _profile;
        Plugins.SetJobs(p);
        Plugins.TellAll();
    }

    void OnWifiLog(Client c, JsonNode msg)
    {
        foreach (var (text, warn) in WifiLog.Lines(msg, DateTime.Now)) Log?.Invoke(text, warn ? LogKind.Warn : LogKind.Info);
        Send(c, new JsonObject { ["t"] = "wifiok", ["c"] = (msg["e"] as JsonArray)?.Count ?? 0 });
    }

    void OnTimerDone(JsonNode msg)
    {
        var id = msg["tile"]?.GetValue<string>();
        Tile? tile;
        lock (_profileLock) tile = _profile.Pages.SelectMany(p => p.Tiles).FirstOrDefault(t => t.Id == id);
        if (tile?.Kind == "timer") TimerFinished(tile);
    }

    public void TimerFinished(Tile tile)
    {
        var name = string.IsNullOrWhiteSpace(tile.Label) ? T("Timer") : tile.Label!.Trim();
        Log?.Invoke(T("{0}: time is up", name), LogKind.Info);
    }


    void OnPress(Client c, JsonNode msg)
    {
        var tileId = msg["tile"]?.GetValue<string>();
        Tile? tile;
        lock (_profileLock) tile = _profile.Pages.SelectMany(p => p.Tiles).FirstOrDefault(t => t.Id == tileId);
        if (tile is null) return;
        Press(tile, msg["g"]?.GetValue<string>() ?? "tap", text => Send(c, new JsonObject { ["t"] = "toast", ["text"] = text }));
    }

    public void Press(Tile tile, string gesture, Action<string>? toast = null)
    {
        if (gesture == "tap" && tile.Kind == "toggle")
        {
            _ = Task.Run(() => OnToggle(tile, toast));
            return;
        }
        var action = gesture switch
        {
            "hold" => tile.Hold,
            "double" => tile.Double,
            _ => tile.Kind == "slider" ? null : tile.Action,
        };
        if (action is null) return;
        _ = Task.Run(async () =>
        {
            try { await Actions.RunAsync(action); }
            catch (Exception ex)
            {
                Log?.Invoke(T("Couldn't run '{0}': {1}", tile.Label ?? tile.Id, ex.Message), LogKind.Error);
                toast?.Invoke(T("{0}: couldn't run", tile.Label));
            }
        });
    }

    void OnCard(Client c, JsonNode msg)
    {
        var id = msg["tile"]?.GetValue<string>();
        var (button, row) = (msg["b"]?.GetValue<int>(), msg["row"]?.GetValue<string>());
        Tile? tile;
        lock (_profileLock) tile = _profile.Pages.SelectMany(p => p.Tiles).FirstOrDefault(t => t.Id == id);
        _ = Task.Run(async () =>
        {
            var error = tile is null ? "" : await PressCard(tile, button, row);
            Send(c, new JsonObject { ["t"] = "card", ["tile"] = id, ["b"] = button, ["row"] = row, ["ok"] = error is null });
            if (!string.IsNullOrEmpty(error)) Send(c, new JsonObject { ["t"] = "toast", ["text"] = error });
        });
    }

    /// <summary>Kartın içindeki düğmeyi ya da satırı çalıştırır. Olduysa boş, olmadıysa sebebini döndürür.</summary>
    public async Task<string?> PressCard(Tile tile, int? button, string? row)
    {
        var name = tile.Label ?? tile.Id;
        try
        {
            if (tile.Kind != "plugin" || tile.Plugin is not { } spec) return "";
            if (row is null && button is null or < 0) { Plugins.Retry(spec); return null; }
            if (row is not null)
            {
                // Tablet yalnız ekranda duran satırın adını söyler; kartta olmayan bir şey için komut çalışmaz
                if (spec.RowTap != true || Plugins.RowAction(spec) is not { } act) return "";
                if (Plugins.Rich(Plugins.Value(spec), spec)?.Items.FirstOrDefault(i => i.Key == row) is not { } item) throw new InvalidOperationException(T("That row isn't there any more."));
                name = item.Name;
                await Plugins.RunActionAsync(spec.Plugin, act.Id, Plugins.ArgsFor(spec, act.Id, null), row);
            }
            else
            {
                if (button is not { } n || spec.Buttons is not { } list || n < 0 || n >= list.Count || list[n].Action is not { } action) return "";
                name = list[n].Label ?? Editor.Jobs.Face(action, this, CurrentProfile).Name;
                if (action is { Type: "plugin", Plugin: { } own } && own.Plugin == spec.Plugin) await Plugins.RunActionAsync(own.Plugin, own.Item, Plugins.ArgsFor(spec, own.Item, own.Args));
                else await Actions.RunAsync(action);
            }
            Plugins.ReadSoon(spec);
            return null;
        }
        catch (Exception ex)
        {
            Log?.Invoke(T("Couldn't run '{0}': {1}", name, ex.Message), LogKind.Error);
            var why = ex.Message.Split('\n')[0].Trim();
            return $"{name}: {(why.Length > 90 ? why[..89] + "…" : why)}";
        }
    }

    // Düğmelerin tablete giden hali. Sayfa değiştiren düğmeyi tablet kendi yapar, öbür tabletler yerinde kalır.
    JsonArray? ButtonsJson(Tile t, float w, float h, float density)
    {
        if (t.Kind != "plugin" || t.Plugin?.Buttons is not { Count: > 0 } list) return null;
        var size = (int)Math.Round((CardButtons.IsTall(list.Count, w / density, h / density) ? 21 : 18) * density);
        var made = new JsonArray();
        foreach (var b in list)
        {
            var (name, icon) = Editor.Jobs.Face(b.Action, this, CurrentProfile);
            icon = b.Icon ?? icon;
            var png = IconRenderer.Render(icon, size, "#FFFFFF");
            var nav = b.Action?.Type is "page" or "folder" or "back" ? b.Action.Type : null;
            made.Add(new JsonObject
            {
                ["l"] = Vars.Expand(b.Label ?? name), ["i"] = png is null ? null : Convert.ToBase64String(png),
                // Düz simge kartın yazı renginde çizilir, program simgesi kendi renginde kalır
                ["g"] = icon.StartsWith("glyph:", StringComparison.OrdinalIgnoreCase) ? true : null,
                ["ask"] = b.Ask, ["nav"] = nav, ["to"] = nav is "page" or "folder" ? b.Action!.Page : null,
            });
        }
        return made;
    }

    JsonObject? RowsJson(Tile t, float density)
    {
        if (t.Kind != "plugin" || t.Plugin?.RowTap != true || Plugins.RowAction(t.Plugin) is not { } act) return null;
        var png = IconRenderer.Render(Editor.Jobs.RowIcon(act), (int)Math.Round(18 * density), "#FFFFFF");
        return new JsonObject { ["i"] = png is null ? null : Convert.ToBase64String(png), ["ask"] = t.Plugin.RowAsk != false };
    }

    public bool IsOn(Tile t) => t.Kind == "toggle" && (t.Source switch
    {
        "mute" => Audio.GetMute(false),
        "micmute" => Audio.GetMute(true),
        "obsrecord" => Obs.Recording,
        "obsstream" => Obs.Streaming,
        "obsvcam" => Obs.VirtualCam,
        "plugin" => PluginOn(t),
        _ => _local.GetValueOrDefault(t.Id),
    } ?? false);

    public event Action<string?, bool>? ExternalGoTo;

    public event Action<string>? VarChanged;

    public void ShowPageOnTablets(string pageId) => GoToAll(pageId, false);

    void GoToAll(string? pageId, bool back)
    {
        if (!back && string.IsNullOrWhiteSpace(pageId)) return;
        foreach (var c in _clients.Keys.Where(c => c.Paired))
        {
            if (!back) { c.Page = pageId; c.AutoPage = null; c.AutoFrom = null; }
            Send(c, new JsonObject { ["t"] = "goto", ["page"] = back ? null : pageId, ["back"] = back });
        }
        ExternalGoTo?.Invoke(pageId, back);
    }

    string? _lastApp;
    long _nextFgCheck;
    string _lastMinute = "";
    System.Threading.Timer? _relayoutTimer;

    void AutomationTick()
    {
        var now = Environment.TickCount64;
        if (now >= _nextFgCheck)
        {
            _nextFgCheck = now + 400;
            var app = Foreground.Current();
            if (app is not null && app != _lastApp)
            {
                var prev = _lastApp;
                _lastApp = app;
                Vars.SetApp(app);
                OnAppChanged(prev, app);
            }
        }
        var minute = DateTime.Now.ToString("HH:mm");
        if (minute != _lastMinute)
        {
            var first = _lastMinute.Length == 0;
            _lastMinute = minute;
            if (!first)
            {
                RunEvents("time", minute);
                if (LabelsUse("saat") || LabelsUse("tarih") || LabelsUse("gün") || LabelsUse("time") || LabelsUse("date") || LabelsUse("day")) ScheduleRelayout();
            }
        }
    }

    void OnAppChanged(string? prev, string app)
    {
        Profile p;
        lock (_profileLock) p = _profile;
        if (prev is not null) RunEvents("appleave", prev);
        RunEvents("app", app);
        var match = p.Pages.FirstOrDefault(pg => pg.Apps?.Contains(app) == true);
        foreach (var c in _clients.Keys.Where(c => c.Paired))
        {
            if (match is not null)
            {
                if (c.Page == match.Id) continue;
                if (c.AutoPage is null) c.AutoFrom = c.Page;
                c.AutoPage = match.Id;
                c.Page = match.Id;
                Send(c, new JsonObject { ["t"] = "goto", ["page"] = match.Id });
            }
            else if (c.AutoPage is not null)
            {
                var back = p.SmartReturn && c.AutoFrom is { } from && p.Pages.Any(pg => pg.Id == from) ? c.AutoFrom : null;
                c.AutoPage = null; c.AutoFrom = null;
                if (back is not null && back != c.Page)
                {
                    c.Page = back;
                    Send(c, new JsonObject { ["t"] = "goto", ["page"] = back });
                }
            }
        }
        if (match is not null) Log?.Invoke(T("Smart profile · {0} → {1}", app, (match.Name.Length > 0 ? match.Name : match.Id)), LogKind.Muted);
        SmartPage?.Invoke(match?.Id);
        if (LabelsUse("uygulama") || LabelsUse("app")) ScheduleRelayout();
    }

    public event Action<string?>? SmartPage;

    void OnVarChanged(string name, string old, string value)
    {
        if (name is not ("uygulama" or "app"))
        {
            RunEvents("var", name);
            if (LabelsUse(name)) ScheduleRelayout();
        }
        VarChanged?.Invoke(name);
    }

    bool LabelsUse(string name)
    {
        Profile p;
        lock (_profileLock) p = _profile;
        return p.Pages.Any(pg => pg.Tiles.Any(t =>
            Variables.Uses(t.Label, name) || Variables.Uses(t.Sub, name) || Variables.Uses(t.On?.Label, name) || Variables.Uses(t.On?.Sub, name) || t.Plugin?.Buttons?.Any(b => Variables.Uses(b.Label, name)) == true));
    }

    void ScheduleRelayout()
    {
        _relayoutTimer ??= new System.Threading.Timer(_ =>
        {
            foreach (var c in _clients.Keys.Where(c => c.Paired)) SendLayout(c);
        }, null, Timeout.Infinite, Timeout.Infinite);
        _relayoutTimer.Change(150, Timeout.Infinite);
    }

    void RunEvents(string when, string? arg)
    {
        Profile p;
        lock (_profileLock) p = _profile;
        if (p.Events is null) return;
        foreach (var ev in p.Events)
        {
            if (!ev.Enabled || ev.When != when || ev.Do is null) continue;
            var match = when switch
            {
                "app" or "appleave" => DeckEvent.AppName(ev.Arg) == arg,
                "var" => string.Equals(ev.Arg?.Trim(), arg, StringComparison.OrdinalIgnoreCase),
                "time" => ev.Arg?.Trim() == arg,
                _ => true,
            };
            if (!match) continue;
            var action = ev.Do;
            _ = Task.Run(async () =>
            {
                try { await Actions.RunAsync(action); }
                catch (Exception ex) { Log?.Invoke(T("Event ({0}{1}) couldn't run: {2}", when, (arg is null ? "" : " · " + arg), ex.Message), LogKind.Error); }
            });
        }
    }

    public Profile CurrentProfile { get { lock (_profileLock) return _profile; } }

    int _pairingBusy;

    void Send(Client c, JsonObject msg)
    {
        try { lock (c.WriteLock) c.Writer.WriteLine(msg.ToJsonString()); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException) { }
    }

    void Broadcast(JsonObject msg)
    {
        foreach (var c in _clients.Keys.Where(c => c.Paired)) Send(c, msg);
    }

    // Kartın kendi görünümü. Hesabı burada yapılır; tablet yalnız çizer.
    JsonObject? LookJson(Tile t, Theme theme, float w, float h, float density)
    {
        if (t.Look is not { } l) return null;
        var pic = l.Back?.Type == "image" ? Assets.TilePicture(l.Back.Image, (int)Math.Round(w), (int)Math.Round(h), l.Back.Dim ?? TileLook.DefaultDim) : null;
        var th = l.Apply(theme, pic?.Average);
        string? img = null;
        if (pic is { } p)
        {
            using var ms = new MemoryStream();
            using var prm = new System.Drawing.Imaging.EncoderParameters(1);
            prm.Param[0] = new System.Drawing.Imaging.EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 85L);
            var jpg = System.Drawing.Imaging.ImageCodecInfo.GetImageEncoders().First(e => e.FormatID == System.Drawing.Imaging.ImageFormat.Jpeg.Guid);
            lock (p.Image) p.Image.Save(ms, jpg, prm);
            img = Convert.ToBase64String(ms.ToArray());
        }
        return new JsonObject
        {
            ["tile"] = th.Tile, ["text"] = th.Text, ["sub"] = th.SubText, ["style"] = th.Style, ["radius"] = th.Radius * density,
            ["back"] = l.Back?.Type,
            ["c1"] = l.Back?.Type is "solid" or "gradient" ? Editor.Ui.Hex(l.Back.First) : null,
            ["c2"] = l.Back?.Type == "gradient" ? Editor.Ui.Hex(l.Back.Second) : null,
            ["ang"] = l.Back?.Type == "gradient" ? l.Back.Angle ?? 135 : null,
            ["img"] = img,
            ["fill"] = l.Back?.Fill is { } f ? f / 100.0 : null,
            ["lc"] = l.Frame?.Color, ["ln"] = l.Frame?.Line,
            ["ts"] = l.Text?.Size is not null ? Math.Round(TileLook.TextScale(t, w, h, density), 2) : null, ["tw"] = l.Text?.Weight, ["al"] = l.Text?.Align,
            ["hide"] = l.Text?.Hide, ["ip"] = l.Icon?.Place,
        };
    }

    void SendLayout(Client c)
    {
        Profile p; int rev;
        lock (_profileLock) { p = _profile; rev = _rev; }
        var th = p.Theme;
        var gap = th.Gap * c.Density;
        var pad = (th.Margin ?? th.Gap) * c.Density;

        var pages = new JsonArray();
        foreach (var page in p.Pages)
        {
            var geo = Grid.Layout(c.Width, c.Height, page, th, c.Density);
            var (cellW, cellH) = (geo.Cw, geo.Ch);
            var tiles = new JsonArray();
            foreach (var t in page.Tiles)
            {
                var tr = geo.Rect(t.X, t.Y, t.W, t.H);
                var tw = tr.Width;
                var tht = tr.Height;
                var hasText = !string.IsNullOrWhiteSpace(t.Label);
                var iconPx = TileLook.IconSize(t, tw, tht, hasText, c.Density);
                // Renk seçilmediyse simge, yazıyla aynı renkte
                var look = LookJson(t, th, tw, tht, c.Density);
                var plain = (string?)look?["text"] ?? th.Text;
                var iconColor = t.IconColor ?? t.Color ?? plain;
                var png = IconRenderer.Render(t.Icon, iconPx, iconColor);
                var nav = t.Kind is null or "button" && t.Action?.Type is "page" or "folder" or "back" ? t.Action!.Type : null;
                JsonObject? on = null;
                if (t.Kind == "toggle")
                {
                    var v = t.On ?? new TileVariant();
                    var onIcon = IconRenderer.Render(v.Icon ?? t.Icon, iconPx, v.Color ?? t.IconColor ?? t.Color ?? plain);
                    on = new JsonObject
                    {
                        ["label"] = Vars.Expand(v.Label ?? t.Label),
                        ["sub"] = Vars.Expand(v.Sub ?? t.Sub),
                        ["color"] = v.Color ?? t.Color,
                        ["icon"] = onIcon is null ? null : Convert.ToBase64String(onIcon),
                    };
                }
                JsonObject? gif = null;
                if (t.Gif?.Path is { Length: > 0 } gp && t.Kind is null or "button" or "toggle")
                {
                    var bgMode = t.Gif.Fill != "icon";
                    var gw = bgMode ? (int)Math.Round(tw) : iconPx;
                    var gh = bgMode ? (int)Math.Round(tht) : iconPx;
                    var ga = Assets.Gif(gp, gw, gh, bgMode, t.Background ?? th.Tile);
                    if (ga is not null)
                    {
                        var d = new JsonArray();
                        foreach (var x in ga.Delays) d.Add(x);
                        gif = new JsonObject
                        {
                            ["url"] = AssetUrl(ga.Name), ["n"] = ga.Frames, ["w"] = ga.W, ["h"] = ga.H, ["d"] = d,
                            ["fill"] = bgMode ? "bg" : "icon", ["play"] = t.Gif.Play ?? "always",
                        };
                    }
                }
                tiles.Add(new JsonObject
                {
                    ["gif"] = gif,
                    ["lk"] = look,
                    ["live"] = LiveJson(t, th),
                    ["media"] = t.Kind == "media" ? new JsonObject
                    {
                        ["k"] = t.Media?.App?.Trim() ?? "",
                        ["tint"] = t.Media?.FollowArt ?? true,
                        ["ctl"] = t.Media?.Controls ?? true,
                        ["times"] = t.Media?.Times ?? true,
                    } : null,
                    ["clock"] = t.Kind == "clock" ? new JsonObject
                    {
                        ["style"] = t.Clock?.Style ?? "digital",
                        ["sec"] = t.Clock?.Seconds ?? true,
                        ["date"] = t.Clock?.Date ?? true,
                        ["tz"] = string.IsNullOrWhiteSpace(t.Clock?.Zone) ? null : t.Clock!.Zone,
                        ["city"] = t.Clock?.City ?? t.Label,
                    } : null,
                    ["timer"] = t.Kind == "timer" ? new JsonObject
                    {
                        ["mode"] = t.Timer?.Mode ?? "countdown",
                        ["secs"] = t.Timer?.Seconds ?? 300,
                    } : null,
                    ["wx"] = t.Kind == "weather" ? new JsonObject
                    {
                        ["view"] = t.Weather?.View ?? (t.W >= 2 && t.H >= 2 ? "hours" : "now"),
                    } : null,
                    ["pv"] = t.Kind == "plugin" ? new JsonObject
                    {
                        ["name"] = Plugins.Find(t.Plugin?.Plugin)?.Data.FirstOrDefault(d => d.Id == t.Plugin?.Item)?.Name ?? T("Plugin"),
                        ["view"] = t.Plugin?.View,
                        ["bt"] = ButtonsJson(t, tw, tht, c.Density),
                        ["rt"] = RowsJson(t, c.Density),
                    } : null,
                    ["pulse"] = t.Kind == "toggle" && t.Source == "plugin" && Plugins.DataItem(t.Plugin)?.Pulse == true ? true : null,
                    ["kind"] = t.Kind ?? "button",
                    ["on"] = on,
                    ["id"] = t.Id,
                    ["x"] = t.X, ["y"] = t.Y, ["w"] = t.W, ["h"] = t.H,
                    ["label"] = Vars.Expand(t.Label),
                    ["sub"] = Unavailable(t) ?? Vars.Expand(t.Sub),
                    ["hold"] = t.Hold is not null ? true : null,
                    ["dbl"] = t.Double is not null ? true : null,
                    ["color"] = t.Color,
                    ["bg"] = t.Background,
                    ["nav"] = nav,
                    ["target"] = nav is "page" or "folder" ? t.Action!.Page : null,
                    ["sm"] = t.Kind == "slider" ? (t.Target switch { "mic" => "mic", "tablet" => "bri", _ => "spk" }) : null,
                    ["icon"] = png is null ? null : Convert.ToBase64String(png),
                });
            }
            pages.Add(new JsonObject
            {
                ["wall"] = string.IsNullOrWhiteSpace(page.Wallpaper) ? null : WallJson(c, page.Wallpaper),
                ["id"] = page.Id, ["name"] = page.Name, ["cols"] = page.Cols, ["rows"] = page.Rows,
                ["sq"] = page.Shape == "square" ? true : null,
                ["folder"] = page.Folder, ["tiles"] = tiles,
            });
        }

        Send(c, new JsonObject
        {
            ["t"] = "layout",
            ["lang"] = L.Lang,
            ["rev"] = rev,
            ["start"] = p.Start,
            ["theme"] = new JsonObject
            {
                ["bg"] = th.Background, ["tile"] = th.Tile, ["border"] = th.TileBorder, ["text"] = th.Text,
                ["sub"] = th.SubText, ["accent"] = th.Accent, ["press"] = th.Press,
                ["radius"] = th.Radius * c.Density, ["gap"] = gap, ["pad"] = pad,
                ["wall"] = WallJson(c, th.Wallpaper),
                ["dim"] = Math.Clamp(th.WallpaperDim, 0, 80) / 100.0,
                ["glass"] = Math.Clamp(th.CardGlass, 0, 80) / 100.0,
                ["style"] = th.Style, ["line"] = th.Line ?? 1,
            },
            ["pages"] = pages,
            ["tablet"] = new JsonObject
            {
                ["idle"] = p.Tablet.SleepWhenIdle ? Math.Clamp(p.Tablet.IdleMinutes, 1, 240) * 60 : 0,
                ["pcoff"] = p.Tablet.SleepWhenPcOff,
            },
        });
        Send(c, new JsonObject { ["t"] = "screen", ["idle"] = _pcIdle });

        if (HasKind(p, "media"))
            foreach (var st in Media.All()) Send(c, MediaJson(st, withArt: true));

        var pvs = new JsonObject();
        foreach (var t in p.Pages.SelectMany(pg => pg.Tiles))
            if (t.Kind == "plugin" && t.Plugin is not null && Plugins.ValueJson(t) is { } pvj) pvs[t.Id] = pvj;
        if (pvs.Count > 0) Send(c, new JsonObject { ["t"] = "pv", ["s"] = pvs });

        if (HasKind(p, "weather") && Weather.Current is { } wx) Send(c, (JsonObject)wx.DeepClone());

        if (HasLive(p)) SendHistory(c);

        var all = ComputeStates(p);
        foreach (var (id, st) in all) _lastSent[id] = st.ToJsonString();
        if (all.Count > 0) Send(c, new JsonObject { ["t"] = "state", ["s"] = ToJson(all) });
    }

    static readonly Dictionary<string, string> GroupColors = new()
    {
        ["cpu"] = "#FF3D5A", ["gpu"] = "#3CC8F0", ["ram"] = "#A78BFA", ["disk"] = "#FFB000", ["net"] = "#3CC8F0",
    };

    public string DefaultColor(string? metric) =>
        GroupColors.GetValueOrDefault(Sensors.Info(metric)?.Group ?? "", "#FF3D5A");

    public string AutoDetail(string? metric) => Sensors.Info(metric)?.Group switch
    {
        "cpu" => Sensors.CpuName,
        "gpu" => Sensors.GpuName,
        "ram" => Sensors.RamTotalGb > 0 ? $"{Math.Round(Sensors.RamTotalGb)} GB" : "",
        _ => "",
    };

    JsonObject Series(string key, string color, bool dash = false)
    {
        var m = Sensors.Info(key);
        return new JsonObject
        {
            ["k"] = key, ["name"] = m?.Short ?? key, ["unit"] = m?.Unit ?? "", ["dec"] = m?.Dec ?? 0,
            ["max"] = m?.Max ?? 0, ["min"] = m?.GaugeMin ?? 0, ["color"] = color, ["dash"] = dash, ["load"] = m?.Loadable ?? false,
        };
    }

    JsonObject? LiveJson(Tile t, Theme th)
    {
        if (!t.IsLive) return null;
        var l = t.Live ?? new LiveSpec();
        var s = new JsonArray();
        string color;
        if (t.Kind == "net")
        {
            color = t.Color ?? "#3CC8F0";
            s.Add(Series("net.down", color));
            s.Add(Series("net.up", l.Color2 ?? "#FF3D5A"));
        }
        else
        {
            color = t.Color ?? DefaultColor(l.Metric);
            if (t.Kind != "procs") s.Add(Series(l.Metric ?? "cpu", color));
            if (t.Kind == "graph" && !string.IsNullOrWhiteSpace(l.Metric2))
            {
                var c2 = l.Color2 ?? DefaultColor(l.Metric2);
                if (l.Color2 is null && c2 == color) c2 = "#FFB000";
                s.Add(Series(l.Metric2, c2, dash: true));
            }
        }
        var info = new JsonArray();
        foreach (var key in l.Info ?? new())
        {
            var m = Sensors.Info(key);
            if (m is null) continue;
            info.Add(new JsonObject { ["k"] = key, ["name"] = m.Short, ["unit"] = m.Unit, ["dec"] = m.Dec, ["max"] = m.Max });
        }
        return new JsonObject
        {
            ["style"] = l.Style ?? "area",
            ["cm"] = l.ColorMode ?? "card",
            ["sec"] = l.Seconds,
            ["detail"] = DetailFor(t),
            ["s"] = s,
            ["info"] = info,
        };
    }

    public string? DetailFor(Tile t)
    {
        if (!string.IsNullOrWhiteSpace(t.Sub)) return t.Sub;
        if (t.Kind is "net" or "procs") return null;
        var a = AutoDetail(t.Live?.Metric);
        return a.Length > 0 ? a : null;
    }

    static string AssetUrl(string name) => "/a/" + name;

    JsonObject? WallJson(Client c, string? path)
    {
        var a = Assets.Wallpaper(path, (int)c.Width, (int)c.Height);
        return a is null ? null : new JsonObject { ["type"] = a.Type, ["url"] = AssetUrl(a.Name), ["name"] = a.Name };
    }

    void SendHistory(Client c)
    {
        var h = new JsonObject();
        foreach (var m in Sensors.Catalog)
        {
            var arr = new JsonArray();
            foreach (var v in Sensors.History(m.Key)) arr.Add(Math.Round(v, 2));
            h[m.Key] = arr;
        }
        Send(c, new JsonObject { ["t"] = "sysh", ["h"] = h });
    }

    string _hwLogged = "";

    void OnSampled()
    {
        var hw = Sensors.HwinfoState;
        if (hw != _hwLogged && hw.Length > 0)
        {
            _hwLogged = hw;
            Log?.Invoke(hw switch
                {
                    "gadget" => T("HWiNFO Gadget connected · reading CPU temperature and power"),
                    "bağlı" => T("HWiNFO connected (shared memory) · reading CPU temperature and power"),
                    "etiket" => T("CPU temperature/power not found in HWiNFO Gadget · visible sensors: {0}", Sensors.HwinfoLabels),
                    _ => T("HWiNFO not found · in HWiNFO, right-click CPU Package temperature and CPU Package Power and tick 'Report value in Gadget'"),
                },
                hw is "gadget" or "bağlı" ? LogKind.Good : LogKind.Warn);
        }
        if (!_clients.Keys.Any(c => c.Paired)) return;
        Profile p;
        lock (_profileLock) p = _profile;
        if (!HasLive(p)) return;
        var v = new JsonObject();
        foreach (var (k, val) in Sensors.Latest) v[k] = Math.Round(val, 2);
        var msg = new JsonObject { ["t"] = "sys", ["v"] = v };
        if (Sensors.NeedProcesses)
        {
            var arr = new JsonArray();
            foreach (var (name, cpu) in Sensors.TopProcesses) arr.Add(new JsonArray(name, cpu));
            msg["p"] = arr;
        }
        Broadcast(msg);
    }

    readonly ConcurrentDictionary<string, int> _artSent = new();

    JsonObject MediaJson(MediaState s, bool withArt) => new()
    {
        ["t"] = "media", ["k"] = s.Key, ["app"] = s.App, ["title"] = s.Title, ["artist"] = s.Artist, ["album"] = s.Album,
        ["playing"] = s.Playing, ["pos"] = Math.Round(s.PosNow, 2), ["dur"] = Math.Round(s.Dur, 2),
        ["seek"] = s.CanSeek, ["next"] = s.CanNext, ["prev"] = s.CanPrev, ["tint"] = s.Tint, ["rev"] = s.ArtRev,
        ["art"] = withArt && s.Art is not null ? Convert.ToBase64String(s.Art) : null,
    };

    void OnMediaChanged(MediaState s)
    {
        if (!_clients.Keys.Any(c => c.Paired)) return;
        Profile p;
        lock (_profileLock) p = _profile;
        if (!HasKind(p, "media")) return;
        var newArt = _artSent.GetValueOrDefault(s.Key) != s.ArtRev;
        _artSent[s.Key] = s.ArtRev;
        Broadcast(MediaJson(s, withArt: newArt));
    }

    void OnMediaCommand(JsonNode msg)
    {
        var id = msg["tile"]?.GetValue<string>();
        Tile? tile;
        lock (_profileLock) tile = _profile.Pages.SelectMany(p => p.Tiles).FirstOrDefault(t => t.Id == id);
        if (tile is not null) MediaCommand(tile, msg["cmd"]?.GetValue<string>() ?? "", msg["v"]?.GetValue<double>() ?? 0);
    }

    public void MediaCommand(Tile tile, string cmd, double v)
    {
        if (tile.Kind != "media" || cmd is not ("play" or "next" or "prev" or "seek")) return;
        _ = Task.Run(async () =>
        {
            try { await Media.Command(tile.Media?.App?.Trim() ?? "", cmd, v); }
            catch (Exception ex) { Log?.Invoke(T("The media command didn't work: {0}", ex.Message), LogKind.Warn); }
        });
    }


    static JsonObject ToJson(Dictionary<string, JsonObject> states)
    {
        var o = new JsonObject();
        foreach (var (id, st) in states) o[id] = st;
        return o;
    }

    Dictionary<string, JsonObject> ComputeStates(Profile p)
    {
        var result = new Dictionary<string, JsonObject>();
        bool? master = null, mic = null; var masterRead = false; var micRead = false;
        bool? Master() { if (!masterRead) { master = Audio.GetMute(false); masterRead = true; } return master; }
        bool? Mic() { if (!micRead) { mic = Audio.GetMute(true); micRead = true; } return mic; }
        foreach (var t in p.Pages.SelectMany(pg => pg.Tiles))
        {
            if (t.Kind == "toggle")
            {
                bool? on = t.Source switch
                {
                    "mute" => Master(),
                    "micmute" => Mic(),
                    "obsrecord" => Obs.Recording,
                    "obsstream" => Obs.Streaming,
                    "obsvcam" => Obs.VirtualCam,
                    "plugin" => PluginOn(t),
                    _ => _local.GetValueOrDefault(t.Id),
                };
                if (on is not null) result[t.Id] = new JsonObject { ["on"] = on.Value };
            }
            else if (t.Kind == "slider" && t.Target != "tablet")
            {
                var v = Audio.GetVolume(t.Target ?? "master");
                var m = Audio.GetMuteOf(t.Target ?? "master");
                result[t.Id] = new JsonObject { ["v"] = v is null ? -1 : Math.Round(v.Value, 3), ["m"] = m ?? false };
            }
        }
        return result;
    }

    void PushStateChanges()
    {
        Profile p;
        lock (_profileLock) p = _profile;
        var diff = new Dictionary<string, JsonObject>();
        foreach (var (id, st) in ComputeStates(p))
        {
            var text = st.ToJsonString();
            if (_lastSent.TryGetValue(id, out var old) && old == text) continue;
            _lastSent[id] = text;
            diff[id] = st;
        }
        if (diff.Count > 0) Broadcast(new JsonObject { ["t"] = "state", ["s"] = ToJson(diff) });
    }

    bool _pcIdle;

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

    public static double IdleSeconds()
    {
        var li = new LASTINPUTINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref li)) return 0;
        return unchecked((uint)Environment.TickCount - li.dwTime) / 1000.0;
    }

    void CheckIdle()
    {
        Profile p;
        lock (_profileLock) p = _profile;
        var limit = p.Tablet.SleepWhenIdle ? Math.Clamp(p.Tablet.IdleMinutes, 1, 240) * 60 : double.MaxValue;
        var idle = IdleSeconds() >= limit;
        if (idle == _pcIdle) return;
        _pcIdle = idle;
        Log?.Invoke(idle ? T("Computer is idle · turning the tablet screen off") : T("Computer in use · waking the tablet"), LogKind.Muted);
        Broadcast(new JsonObject { ["t"] = "screen", ["idle"] = idle });
    }

    async Task StateLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                AutomationTick();
                if (_clients.Keys.Any(c => c.Paired)) { PushStateChanges(); CheckIdle(); }
            }
            catch (Exception ex) { Log?.Invoke(T("Couldn't read the state: {0}", ex.Message), LogKind.Error); await Task.Delay(3000); }
            try { await Task.Delay(200, _cts.Token); } catch (OperationCanceledException) { break; }
        }
    }

    async Task OnToggle(Tile t, Action<string>? toast)
    {
        try
        {
            switch (t.Source)
            {
                case "mute":
                    Audio.SetMute(false, !(Audio.GetMute(false) ?? false));
                    break;
                case "micmute":
                    Audio.SetMute(true, !(Audio.GetMute(true) ?? false));
                    break;
                case "obsrecord": await Obs.RunAsync("record", null, null); break;
                case "obsstream": await Obs.RunAsync("stream", null, null); break;
                case "obsvcam": await Obs.RunAsync("vcam", null, null); break;
                case "plugin":
                    var press = PluginOn(t) == true ? t.On?.Action ?? t.Action : t.Action;
                    if (press is not null) await Actions.RunAsync(press);
                    if (t.Plugin is not null) Plugins.ReadSoon(t.Plugin);
                    break;
                default:
                    var on = _local.GetValueOrDefault(t.Id);
                    var action = on ? t.On?.Action : t.Action;
                    _local[t.Id] = !on;
                    PushStateChanges();
                    if (action is not null) await Actions.RunAsync(action);
                    break;
            }
        }
        catch (Exception ex)
        {
            Log?.Invoke(T("Couldn't change '{0}': {1}", t.Label ?? t.Id, ex.Message), LogKind.Error);
            toast?.Invoke(T("{0}: couldn't change", t.Label));
        }
        PushStateChanges();
    }

    readonly ConcurrentDictionary<string, (double? V, bool M, long At)> _volCache = new();

    public (double? Value, bool Muted) SliderState(Tile t)
    {
        var target = t.Target ?? "master";
        if (target == "tablet") return (null, false);
        var now = Environment.TickCount64;
        if (_volCache.TryGetValue(target, out var c) && now - c.At < 150) return (c.V, c.M);
        double? v = null; var m = false;
        try { v = Audio.GetVolume(target); m = Audio.GetMuteOf(target) ?? false; } catch { }
        _volCache[target] = (v, m, now);
        return (v, m);
    }

    /// <summary>Sliders move in 2% steps on every device and target.</summary>
    public static double SnapSlider(double v) => Math.Round(Math.Clamp(v, 0, 1) * 50) / 50;

    public void SetSlider(Tile t, double v)
    {
        if (t.Kind != "slider" || t.Target == "tablet") return;
        v = SnapSlider(v);
        var target = t.Target ?? "master";
        try
        {
            if (Audio.GetMuteOf(target) == true) Audio.SetMuteOf(target, false);
            Audio.SetVolume(target, (float)Math.Clamp(v, 0, 1));
            _volCache[target] = (Math.Clamp(v, 0, 1), false, Environment.TickCount64);
            if (_clients.Keys.Any(c => c.Paired)) PushStateChanges();
        }
        catch (Exception ex) { Log?.Invoke(T("Couldn't set the volume: {0}", ex.Message), LogKind.Error); }
    }

    public void ToggleSliderMute(Tile t)
    {
        if (t.Kind != "slider" || t.Target == "tablet") return;
        var target = t.Target ?? "master";
        try
        {
            Audio.SetMuteOf(target, !(Audio.GetMuteOf(target) ?? false));
            _volCache.TryRemove(target, out _);
            if (_clients.Keys.Any(c => c.Paired)) PushStateChanges();
        }
        catch (Exception ex) { Log?.Invoke(T("Couldn't mute: {0}", ex.Message), LogKind.Error); }
    }

    void OnSlide(JsonNode msg)
    {
        var id = msg["tile"]?.GetValue<string>();
        var v = msg["v"]?.GetValue<double>() ?? -1;
        if (v < 0) return;
        Tile? tile;
        lock (_profileLock) tile = _profile.Pages.SelectMany(p => p.Tiles).FirstOrDefault(t => t.Id == id);
        if (tile?.Kind != "slider" || tile.Target == "tablet") return;
        v = SnapSlider(v);
        try
        {
            var target = tile.Target ?? "master";

            if (Audio.GetMuteOf(target) == true) Audio.SetMuteOf(target, false);
            Audio.SetVolume(target, (float)v);
            _volCache[target] = (v, false, Environment.TickCount64);

            _lastSent[tile.Id] = new JsonObject { ["v"] = Math.Round(v, 3), ["m"] = false }.ToJsonString();

            var tileId = tile.Id;
            _ = Task.Delay(1500).ContinueWith(_ => _lastSent.TryRemove(tileId, out var _));
        }
        catch (Exception ex) { Log?.Invoke(T("Couldn't set the volume: {0}", ex.Message), LogKind.Error); }
    }

    void OnSlideMute(Client c, JsonNode msg)
    {
        var id = msg["tile"]?.GetValue<string>();
        Tile? tile;
        lock (_profileLock) tile = _profile.Pages.SelectMany(p => p.Tiles).FirstOrDefault(t => t.Id == id);
        if (tile?.Kind != "slider" || tile.Target == "tablet") return;
        try
        {
            var target = tile.Target ?? "master";
            Audio.SetMuteOf(target, !(Audio.GetMuteOf(target) ?? false));
            _volCache.TryRemove(target, out _);
            PushStateChanges();
        }
        catch (Exception ex)
        {
            Log?.Invoke(T("Couldn't mute: {0}", ex.Message), LogKind.Error);
            Send(c, new JsonObject { ["t"] = "toast", ["text"] = T("{0}: couldn't mute", tile.Label) });
        }
    }

    async Task HttpLoop()
    {
        try { _http = new TcpListener(IPAddress.Any, HttpPort); _http.Start(); }
        catch (SocketException ex) { Log?.Invoke(T("Couldn't open download port {0} ({1}).", HttpPort, ex.SocketErrorCode), LogKind.Error); return; }
        while (!_cts.IsCancellationRequested)
        {
            TcpClient tc;
            try { tc = await _http.AcceptTcpClientAsync(_cts.Token); }
            catch (OperationCanceledException) { break; }
            catch (SocketException) { continue; }
            _ = Task.Run(() => ServeHttp(tc));
        }
    }

    async Task ServeHttp(TcpClient client)
    {
        try
        {
            using (client)
            using (var stream = client.GetStream())
            {
                var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
                var requestLine = await reader.ReadLineAsync(_cts.Token) ?? "";
                string? h;
                while (!string.IsNullOrEmpty(h = await reader.ReadLineAsync(_cts.Token))) { }
                var path = requestLine.Split(' ').ElementAtOrDefault(1) ?? "/";

                if (path.StartsWith("/MyDeck.apk", StringComparison.OrdinalIgnoreCase))
                {
                    if (!File.Exists(ApkPath)) { await WriteHttp(stream, 404, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(T("APK not found"))); return; }
                    var bytes = await File.ReadAllBytesAsync(ApkPath, _cts.Token);
                    Log?.Invoke(T("Downloading the APK → {0}", (client.Client.RemoteEndPoint as IPEndPoint)?.Address), LogKind.Info);
                    await WriteHttp(stream, 200, "application/vnd.android.package-archive", bytes,
                        "Content-Disposition: attachment; filename=\"MyDeck.apk\"\r\n");
                    return;
                }

                var info = File.Exists(ApkPath)
                    ? $"{new FileInfo(ApkPath).Length / 1024} KB · {File.GetLastWriteTime(ApkPath):dd.MM.yyyy HH:mm}"
                    : T("not built yet");
                var html = $$"""
<!doctype html><html lang="{{L.Lang}}"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>{{T("Install MyDeck")}}</title>
<style>
body{margin:0;background:#07090E;color:#E8ECF4;font-family:sans-serif;display:flex;min-height:100vh;align-items:center;justify-content:center}
.box{background:#11151F;border:1px solid #222938;border-radius:20px;padding:36px 40px;max-width:520px;text-align:center}
h1{margin:0 0 6px;font-size:28px} p{color:#9AA4B8;font-size:16px;line-height:1.5;margin:8px 0}
a.btn{display:block;margin:24px 0 12px;padding:20px;border-radius:14px;background:#FF3D5A;color:#fff;font-size:22px;font-weight:bold;text-decoration:none}
ol{text-align:left;color:#C9D2E3;font-size:15px;line-height:1.7;padding-left:22px}
</style></head><body><div class="box">
<h1>MyDeck</h1><p>{{info}}</p>
<a class="btn" href="/MyDeck.apk">{{T("Download MyDeck")}}</a>
<ol><li>{{T("When the download finishes, tap the file in the notification.")}}</li>
<li>{{T("Install → Open.")}}</li></ol>
</div></body></html>
""";
                await WriteHttp(stream, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(html));
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or SocketException) { }
    }

    static async Task WriteHttp(NetworkStream s, int code, string type, byte[] body, string extra = "")
    {
        var status = code switch { 200 => "200 OK", _ => "404 Not Found" };
        var head = $"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\n{extra}Connection: close\r\n\r\n";
        await s.WriteAsync(Encoding.ASCII.GetBytes(head));
        await s.WriteAsync(body);
        await s.FlushAsync();
    }

    public void Dispose()
    {
        _cts.Cancel();
        _identity?.Dispose();
        Sensors.Dispose();
        Media.Dispose();
        Weather.Dispose();
        Discord.Dispose();
        Plugins.Dispose();
        _watcher?.Dispose();
        _apkWatcher?.Dispose();
        _apkTimer?.Dispose();
        _reloadTimer?.Dispose();
        _tcp?.Stop();
        _http?.Stop();
        foreach (var c in _clients.Keys) c.Tcp.Dispose();
    }
}

public enum LogKind { Info, Good, Warn, Error, Muted }
