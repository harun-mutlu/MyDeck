using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MyDeck.Server.Core;

public enum DiscordState { Off, Connecting, WaitingApproval, Connected, DiscordClosed, NeedsPermission, Keys }

// Bilgisayardaki Discord'a bağlanan yerleşik eklenti. İzin bir kez istenir, anahtar şifreli saklanır ve
// kendiliğinden yenilenir. Bağlantı hep açık kalır; sık sık yeniden bağlanınca Discord bekletiyor.
public sealed partial class DiscordLink : ILivePlugin, IDisposable
{
    // MyDeck'in Discord'daki kayıt numarası. Gizli değildir.
    public const string DefaultClientId = "1548029633964941372";
    public const string Id = "discord-account";

    sealed class RpcException(int code, string message) : Exception(message) { public int Code => code; }
    sealed class ClosedException : Exception { }
    sealed class ReauthorizeException : Exception { }

    readonly string _clientId, _pipePrefix, _tokenUrl;
    readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };
    readonly CancellationTokenSource _cts = new();
    readonly SemaphoreSlim _wake = new(0, 1);
    readonly SemaphoreSlim _write = new(1, 1);
    readonly SemaphoreSlim _press = new(1, 1);
    readonly ConcurrentDictionary<string, TaskCompletionSource<JsonNode>> _pending = new();
    readonly object _gate = new();
    TaskCompletionSource<string?>? _request;
    CancellationTokenSource? _session;
    Stream? _pipe;
    bool _mute, _deaf;
    string? _channelId, _channelName, _subscribed;
    List<string> _members = new();
    int _channelDirty;

    public DiscordState State { get; private set; }
    public string? User => AppSettings.Current.DiscordUser;
    public string? ChannelName => _channelName;
    public string? ChannelLink { get; private set; }

    public event Action? Changed;
    public event Action<string, bool>? Log;

    public DiscordLink(string clientId = DefaultClientId, string pipePrefix = "discord-ipc-", string tokenUrl = "https://discord.com/api/v10/oauth2/token")
    {
        (_clientId, _pipePrefix, _tokenUrl) = (clientId, pipePrefix, tokenUrl);
        State = Mode == "keys" ? DiscordState.Keys : HasToken ? DiscordState.Connecting : DiscordState.Off;
    }

    static string Mode => AppSettings.Current.DiscordMode ?? "";
    static bool HasToken => Mode == "account" && !string.IsNullOrEmpty(AppSettings.Current.DiscordToken);

    public void Start() => _ = Task.Run(Loop);

    // ---- Eklenti yüzü ----

    public PluginInfo Info
    {
        get
        {
            var channel = new PluginField { Id = "channel", Name = T("Voice channel link"), Hint = T("In Discord: right-click the channel → Copy Link") };
            var p = new PluginInfo
            {
                Id = Id, Name = "Discord", Author = "MyDeck", BuiltIn = true,
                Description = T("Mute, deafen and switch voice channels. Tiles show what's really on in Discord."),
                Enabled = State is not (DiscordState.Off or DiscordState.WaitingApproval) && (HasToken || Mode == "keys"),
                Actions =
                {
                    new PluginItem { Id = "mute", Name = T("Microphone on / off") },
                    new PluginItem { Id = "deafen", Name = T("Headphones on / off") },
                },
            };
            if (Mode == "keys") return p;
            p.Actions.Add(new PluginItem { Id = "join", Name = T("Join / leave a voice channel"), Fields = { channel } });
            p.Actions.Add(new PluginItem { Id = "leave", Name = T("Leave the voice channel") });
            p.Data.Add(new PluginItem { Id = "mic", Name = T("Microphone") });
            p.Data.Add(new PluginItem { Id = "sound", Name = T("Headphones") });
            p.Data.Add(new PluginItem { Id = "people", Name = T("Who's in the channel") });
            p.Data.Add(new PluginItem { Id = "inchannel", Name = T("Am I in this channel?"), Fields = { channel } });
            return p;
        }
    }

    public PluginValue? Read(string? item, Dictionary<string, string>? args)
    {
        if (Mode == "keys") return null;
        if (State != DiscordState.Connected) return new PluginValue("—", StateText, null, null, DateTime.Now);
        const string red = "#FF3D5A";
        switch (item)
        {
            // Sağırken karşı taraf da duymaz; Discord da mikrofonu kapalı gösterir.
            case "mic": return new PluginValue(_mute || _deaf ? T("Muted") : T("On"), null, _mute || _deaf ? red : null, null, DateTime.Now, _mute || _deaf);
            case "sound": return new PluginValue(_deaf ? T("Deafened") : T("On"), null, _deaf ? red : null, null, DateTime.Now, _deaf);
            case "people":
                if (_channelId is null) return new PluginValue("—", T("Not in a voice channel"), null, null, DateTime.Now, false);
                return new PluginValue(_channelName ?? "—", string.Join(", ", _members), null, null, DateTime.Now, true);
            case "inchannel":
                var here = _channelId is not null && ChannelOf(args) == _channelId;
                return new PluginValue(here ? T("You're here") : T("Tap to join"), null, null, null, DateTime.Now, here);
            default: return null;
        }
    }

    public async Task RunAsync(string? item, Dictionary<string, string>? args)
    {
        if (Mode == "keys")
        {
            var s = AppSettings.Current;
            var keys = item switch { "mute" => s.DiscordMuteKeys, "deafen" => s.DiscordDeafenKeys, _ => null };
            if (string.IsNullOrWhiteSpace(keys)) throw new InvalidOperationException(T("Discord isn't connected. Open Plugins → Discord."));
            Actions.SendChord(keys);
            return;
        }
        if (State != DiscordState.Connected) throw new InvalidOperationException(StateText);
        // Arka arkaya basışlar sırayla işlensin, ikisi de aynı eski duruma bakmasın.
        await _press.WaitAsync();
        try
        {
            switch (item)
            {
                case "mute":
                    await SetVoice(_mute || _deaf ? new JsonObject { ["mute"] = false, ["deaf"] = false } : new JsonObject { ["mute"] = true });
                    break;
                case "deafen":
                    await SetVoice(new JsonObject { ["deaf"] = !_deaf });
                    break;
                case "leave": await Select(null); break;
                case "join":
                    var id = ChannelOf(args) ?? throw new InvalidOperationException(T("Paste the voice channel's link into the tile first."));
                    await Select(id == _channelId ? null : id);
                    break;
                default: throw new InvalidOperationException(T("The plugin '{0}' has no such action.", "Discord"));
            }
        }
        catch (RpcException ex) when (ex.Code is 4005 or 4006) { throw new InvalidOperationException(T("Discord couldn't open that channel.")); }
        catch (Exception ex) when (ex is ClosedException or IOException or ObjectDisposedException) { throw new InvalidOperationException(T("Discord is closed")); }
        finally { _press.Release(); }
    }

    static string? ChannelOf(Dictionary<string, string>? args)
    {
        var m = LastNumber().Match(args?.GetValueOrDefault("channel") ?? "");
        return m.Success ? m.Groups[1].Value : null;
    }

    [GeneratedRegex(@"(\d{15,21})/?\s*$")] private static partial Regex LastNumber();

    public string StateText => State switch
    {
        DiscordState.Connected => T("Connected"),
        DiscordState.Connecting => T("Connecting…"),
        DiscordState.WaitingApproval => T("Waiting for you in Discord"),
        DiscordState.DiscordClosed => T("Discord is closed"),
        DiscordState.NeedsPermission => T("Discord needs your permission again"),
        DiscordState.Keys => T("Using shortcuts"),
        _ => T("Not connected"),
    };

    // ---- Pencereden gelen istekler ----

    /// <summary>İzin ister. Sorun yoksa null, varsa kullanıcıya gösterilecek yazı döner.</summary>
    public Task<string?> ConnectAsync()
    {
        lock (_gate)
        {
            if (_request is { } running) return running.Task;
            _request = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var task = _request.Task;
            Restart();
            return task;
        }
    }

    public void CancelConnect() => FinishRequest(null, cancel: true);

    public void UseKeys(string mute, string deafen)
    {
        Forget();
        AppSettings.Current.DiscordMode = "keys";
        AppSettings.Current.DiscordMuteKeys = mute;
        AppSettings.Current.DiscordDeafenKeys = deafen;
        AppSettings.Save();
        SetState(DiscordState.Keys);
        Restart();
    }

    public void Disconnect()
    {
        var token = Token()?["refresh_token"]?.ToString();
        Forget();
        SetState(DiscordState.Off);
        Restart();
        if (token is not null)
            _ = Task.Run(async () =>
            {
                try { using var r = await _http.PostAsync(_tokenUrl + "/revoke", new FormUrlEncodedContent(new Dictionary<string, string> { ["client_id"] = _clientId, ["token"] = token })); }
                catch { }
            });
    }

    static void Forget()
    {
        var s = AppSettings.Current;
        s.DiscordMode = s.DiscordToken = s.DiscordUser = null;
        AppSettings.Save();
    }

    void Restart()
    {
        try { _session?.Cancel(); } catch (ObjectDisposedException) { }
        try { _wake.Release(); } catch (SemaphoreFullException) { }
    }

    void FinishRequest(string? error, bool cancel = false)
    {
        TaskCompletionSource<string?>? r;
        lock (_gate) { r = _request; _request = null; }
        r?.TrySetResult(error);
        if (cancel && r is not null) Restart();
    }

    void SetState(DiscordState s)
    {
        if (State == s) return;
        State = s;
        Changed?.Invoke();
    }

    // ---- Bağlantı ----

    async Task Loop()
    {
        var fails = 0;
        while (!_cts.IsCancellationRequested)
        {
            TaskCompletionSource<string?>? request;
            lock (_gate) request = _request;
            if (request is null && !HasToken)
            {
                if (State is not (DiscordState.NeedsPermission or DiscordState.Keys)) SetState(DiscordState.Off);
                try { await _wake.WaitAsync(_cts.Token); } catch (OperationCanceledException) { return; }
                continue;
            }
            var wait = TimeSpan.Zero;
            var session = _session = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            try
            {
                await Session(request is not null, session.Token);
                fails = 0;
                SetState(DiscordState.DiscordClosed);
                wait = TimeSpan.FromSeconds(5);
            }
            catch (OperationCanceledException) when (session.IsCancellationRequested) { }
            catch (ReauthorizeException)
            {
                Log?.Invoke(T("Discord needs your permission again"), true);
                Forget();
                SetState(DiscordState.NeedsPermission);
            }
            catch (Exception ex)
            {
                if (request is not null) FinishRequest(Explain(ex));
                var closed = ex is ClosedException or TimeoutException && State != DiscordState.Connected;
                if (HasToken) SetState(closed ? DiscordState.DiscordClosed : DiscordState.Connecting);
                fails = closed ? 0 : fails + 1;
                wait = TimeSpan.FromSeconds(closed ? 5 : Math.Min(60, 15 * fails));
            }
            finally
            {
                _session = null;
                _pipe = null;
                session.Dispose();
                (_channelId, _channelName, ChannelLink, _subscribed) = (null, null, null, null);
                _members = new();
                foreach (var p in _pending) if (_pending.TryRemove(p.Key, out var t)) t.TrySetException(new ClosedException());
            }
            if (wait > TimeSpan.Zero && (HasToken || _request is not null))
                try { await _wake.WaitAsync(wait, _cts.Token); } catch (OperationCanceledException) { return; }
        }
    }

    static string Explain(Exception ex) => ex switch
    {
        ClosedException => T("Discord isn't open. Open it and try again."),
        TimeoutException => T("Discord didn't answer. Try again in a minute."),
        RpcException r when r.Message.Contains("access_denied", StringComparison.OrdinalIgnoreCase) => T("You didn't give permission, so nothing changed."),
        RpcException r when r.Message.Contains("rate limit", StringComparison.OrdinalIgnoreCase) => T("Discord didn't answer. Try again in a minute."),
        HttpRequestException h when h.StatusCode is null or HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError => T("Couldn't reach Discord. Check your internet connection."),
        _ => T("Discord didn't allow this account to connect. You can use shortcuts instead."),
    };

    string? FindPipe()
    {
        try
        {
            var names = Directory.GetFiles(@"\\.\pipe\").Select(Path.GetFileName).Where(n => n!.StartsWith(_pipePrefix, StringComparison.Ordinal)).ToHashSet();
            return Enumerable.Range(0, 10).Select(i => _pipePrefix + i).FirstOrDefault(names.Contains);
        }
        catch (IOException) { return null; }
    }

    async Task Session(bool ask, CancellationToken ct)
    {
        if (FindPipe() is not { } name) throw new ClosedException();
        SetState(DiscordState.Connecting);
        await using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(5000, ct);
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var ready = new TaskCompletionSource<JsonNode>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = ready.Task.Exception;
        _pipe = pipe;
        await Send(pipe, 0, new JsonObject { ["v"] = 1, ["client_id"] = _clientId }, ct);
        var reader = Task.Run(() => ReadLoop(pipe, ready, ending.Token), CancellationToken.None);
        try
        {
            // Selam bazen gecikiyor: kısa arayla bağlanınca Discord yaklaşık yarım dakika bekletebiliyor.
            await Answer(ready.Task, 75, ct);

            if (ask) await Authorize(ct);
            else if (ExpiresWithin(TimeSpan.FromDays(1))) await TryRefresh(ct);

            JsonNode who;
            try { who = await Command("AUTHENTICATE", new JsonObject { ["access_token"] = Token()?["access_token"]?.ToString() }, ct); }
            catch (RpcException) when (!ask)
            {
                await Refresh(ct);
                try { who = await Command("AUTHENTICATE", new JsonObject { ["access_token"] = Token()?["access_token"]?.ToString() }, ct); }
                catch (RpcException) { throw new ReauthorizeException(); }
            }
            var user = who["user"]?["global_name"]?.ToString() is { Length: > 0 } g ? g : who["user"]?["username"]?.ToString();
            if (user != AppSettings.Current.DiscordUser) { AppSettings.Current.DiscordUser = user; AppSettings.Save(); }

            foreach (var evt in new[] { "VOICE_SETTINGS_UPDATE", "VOICE_CHANNEL_SELECT" }) await Command("SUBSCRIBE", new JsonObject(), ct, evt);
            TakeVoice(await Command("GET_VOICE_SETTINGS", new JsonObject(), ct));
            await RefreshChannel(ct);
            SetState(DiscordState.Connected);
            Changed?.Invoke();
            Log?.Invoke(T("Connected to Discord"), false);
            FinishRequest(null);

            while (true)
            {
                var done = await Task.WhenAny(reader, Task.Delay(TimeSpan.FromHours(1), ct));
                ct.ThrowIfCancellationRequested();
                if (done == reader) return;
                if (ExpiresWithin(TimeSpan.FromDays(1))) await TryRefresh(ct);
            }
        }
        finally
        {
            ending.Cancel();
            try { await reader; } catch { }
        }
    }

    async Task Authorize(CancellationToken ct)
    {
        SetState(DiscordState.WaitingApproval);
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        var answer = await Command("AUTHORIZE", new JsonObject
        {
            ["client_id"] = _clientId,
            ["scopes"] = new JsonArray("rpc", "rpc.voice.read", "rpc.voice.write"),
            ["code_challenge"] = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),
            ["code_challenge_method"] = "S256",
        }, ct, seconds: 300);
        var token = await PostToken(new() { ["grant_type"] = "authorization_code", ["code"] = answer["code"]!.ToString(), ["code_verifier"] = verifier }, ct);
        AppSettings.Current.DiscordMode = "account";
        Keep(token);
        SetState(DiscordState.Connecting);
    }

    static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    // ---- Anahtar ----

    static JsonNode? Token()
    {
        try { return Secret.Unprotect(AppSettings.Current.DiscordToken) is { Length: > 0 } s ? JsonNode.Parse(s) : null; }
        catch (JsonException) { return null; }
    }

    static void Keep(JsonNode answer)
    {
        var o = new JsonObject
        {
            ["access_token"] = answer["access_token"]!.ToString(),
            ["refresh_token"] = answer["refresh_token"]?.ToString() ?? Token()?["refresh_token"]?.ToString(),
            ["expires"] = DateTimeOffset.UtcNow.AddSeconds(answer["expires_in"]?.GetValue<long>() ?? 604800).ToUnixTimeSeconds(),
        };
        AppSettings.Current.DiscordToken = Secret.Protect(o.ToJsonString());
        AppSettings.Save();
    }

    static bool ExpiresWithin(TimeSpan t) =>
        DateTimeOffset.FromUnixTimeSeconds(Token()?["expires"]?.GetValue<long>() ?? 0) < DateTimeOffset.UtcNow + t;

    // Süre dolmadan yenileme: internet yoksa eldeki anahtarla devam eder.
    async Task TryRefresh(CancellationToken ct)
    {
        try { await Refresh(ct); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested) { }
    }

    async Task Refresh(CancellationToken ct)
    {
        if (Token()?["refresh_token"]?.ToString() is not { Length: > 0 } refresh) throw new ReauthorizeException();
        try { Keep(await PostToken(new() { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh }, ct)); }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized) { throw new ReauthorizeException(); }
    }

    async Task<JsonNode> PostToken(Dictionary<string, string> form, CancellationToken ct)
    {
        form["client_id"] = _clientId;
        using var r = await _http.PostAsync(_tokenUrl, new FormUrlEncodedContent(form), ct);
        r.EnsureSuccessStatusCode();
        return JsonNode.Parse(await r.Content.ReadAsStringAsync(ct))!;
    }

    // ---- Ses ve kanal ----

    async Task SetVoice(JsonObject change) { TakeVoice(await Command("SET_VOICE_SETTINGS", change, _cts.Token)); }

    void TakeVoice(JsonNode? d)
    {
        if (d is null) return;
        var (m, s) = (_mute, _deaf);
        if (d["mute"] is JsonValue mv && mv.TryGetValue<bool>(out var mute)) _mute = mute;
        if (d["deaf"] is JsonValue dv && dv.TryGetValue<bool>(out var deaf)) _deaf = deaf;
        if ((m, s) != (_mute, _deaf)) Changed?.Invoke();
    }

    async Task Select(string? id)
    {
        try { await Command("SELECT_VOICE_CHANNEL", new JsonObject { ["channel_id"] = id }, _cts.Token); }
        // Başka bir kanaldaysa Discord onay ister; karta basmak o onaydır.
        catch (RpcException ex) when (ex.Code == 5003) { await Command("SELECT_VOICE_CHANNEL", new JsonObject { ["channel_id"] = id, ["force"] = true }, _cts.Token); }
        ChannelChanged();
    }

    // Kanal olayları art arda gelir; hepsi tek okumada toplanır.
    void ChannelChanged()
    {
        if (Interlocked.Exchange(ref _channelDirty, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(150, _cts.Token);
                Interlocked.Exchange(ref _channelDirty, 0);
                await RefreshChannel(_cts.Token);
            }
            catch { Interlocked.Exchange(ref _channelDirty, 0); }
        });
    }

    async Task RefreshChannel(CancellationToken ct)
    {
        var c = (await Command("GET_SELECTED_VOICE_CHANNEL", new JsonObject(), ct)) as JsonObject;
        var id = c?["id"]?.ToString();
        _channelName = c?["name"]?.ToString();
        ChannelLink = id is null ? null : $"https://discord.com/channels/{c!["guild_id"]?.ToString() ?? "@me"}/{id}";
        _members = (c?["voice_states"] as JsonArray)?.Select(v =>
            v?["nick"]?.ToString() is { Length: > 0 } n ? n : v?["user"]?["global_name"]?.ToString() is { Length: > 0 } g ? g : v?["user"]?["username"]?.ToString() ?? "?").ToList() ?? new();
        _channelId = id;
        Changed?.Invoke();
        if (_subscribed == id) return;
        var old = _subscribed;
        _subscribed = id;
        foreach (var evt in new[] { "VOICE_STATE_CREATE", "VOICE_STATE_UPDATE", "VOICE_STATE_DELETE" })
        {
            if (old is not null) try { await Command("UNSUBSCRIBE", new JsonObject { ["channel_id"] = old }, ct, evt); } catch (RpcException) { }
            if (id is not null) try { await Command("SUBSCRIBE", new JsonObject { ["channel_id"] = id }, ct, evt); } catch (RpcException) { }
        }
    }

    // ---- Borudan okuma ve yazma ----

    static async Task<T> Answer<T>(Task<T> t, int seconds, CancellationToken ct) => await t.WaitAsync(TimeSpan.FromSeconds(seconds), ct);

    async Task<JsonNode> Command(string cmd, JsonObject args, CancellationToken ct, string? evt = null, int seconds = 15)
    {
        var pipe = _pipe ?? throw new ClosedException();
        var nonce = Guid.NewGuid().ToString();
        var tcs = _pending[nonce] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var msg = new JsonObject { ["cmd"] = cmd, ["args"] = args, ["nonce"] = nonce };
            if (evt is not null) msg["evt"] = evt;
            await Send(pipe, 1, msg, ct);
            return await Answer(tcs.Task, seconds, ct);
        }
        finally { _pending.TryRemove(nonce, out _); }
    }

    async Task Send(Stream pipe, int op, JsonNode body, CancellationToken ct)
    {
        var d = Encoding.UTF8.GetBytes(body.ToJsonString());
        var b = new byte[8 + d.Length];
        BitConverter.TryWriteBytes(b, op);
        BitConverter.TryWriteBytes(b.AsSpan(4), d.Length);
        d.CopyTo(b, 8);
        await _write.WaitAsync(ct);
        // Boruda Flush karşı tarafın okumasını bekler; iki taraf birbirini beklerse kilitlenir.
        try { await pipe.WriteAsync(b, ct); }
        catch (IOException) { throw new ClosedException(); }
        finally { _write.Release(); }
    }

    async Task ReadLoop(Stream pipe, TaskCompletionSource<JsonNode> ready, CancellationToken ct)
    {
        Exception end = new ClosedException();
        try
        {
            var head = new byte[8];
            while (true)
            {
                await pipe.ReadExactlyAsync(head, ct);
                var (op, n) = (BitConverter.ToInt32(head), BitConverter.ToInt32(head, 4));
                if (n is < 0 or > 16 << 20) throw new InvalidDataException("bad frame");
                var data = new byte[n];
                await pipe.ReadExactlyAsync(data, ct);
                var msg = JsonNode.Parse(data);
                if (msg is null) continue;
                if (op == 3) { _ = Pong(pipe, msg, ct); continue; }
                if (op == 2) { end = new RpcException(Num(msg["code"]), msg["message"]?.ToString() ?? "closed"); break; }
                var evt = msg["evt"]?.ToString();
                if (msg["nonce"]?.ToString() is { } nonce && _pending.TryRemove(nonce, out var tcs))
                {
                    if (evt == "ERROR") tcs.TrySetException(new RpcException(Num(msg["data"]?["code"]), msg["data"]?.ToJsonString() ?? "error"));
                    else tcs.TrySetResult(msg["data"] ?? new JsonArray());
                    continue;
                }
                switch (evt)
                {
                    case "READY": ready.TrySetResult(msg); break;
                    case "VOICE_SETTINGS_UPDATE": TakeVoice(msg["data"]); break;
                    case "VOICE_CHANNEL_SELECT" or "VOICE_STATE_CREATE" or "VOICE_STATE_UPDATE" or "VOICE_STATE_DELETE": ChannelChanged(); break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or ClosedException) { }
        catch (Exception ex) { end = ex; }
        _pipe = null;
        ready.TrySetException(end);
        foreach (var p in _pending) if (_pending.TryRemove(p.Key, out var t)) t.TrySetException(end);
    }

    async Task Pong(Stream pipe, JsonNode msg, CancellationToken ct)
    {
        try { await Send(pipe, 4, msg, ct); } catch { }
    }

    static int Num(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out var i) ? i : 0;

    public void Dispose()
    {
        _cts.Cancel();
        _http.Dispose();
    }
}
