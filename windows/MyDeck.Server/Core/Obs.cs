using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace MyDeck.Server.Core;

// OBS Studio 28+ ile gelen obs-websocket (v5) istemcisi. Ayarlarda adres girilmişse bağlı kalır,
// koparsa birkaç saniyede bir yeniden dener. Durumu değişkenlere yazar: {obs_scene}, {obs_recording}…
public static class Obs
{
    public static readonly (string Key, string Name)[] Commands =
    {
        ("scene", T("Switch scene")), ("record", T("Start / stop recording")), ("recordpause", T("Pause / resume recording")),
        ("stream", T("Start / stop streaming")), ("mute", T("Mute / unmute an audio source")), ("source", T("Show / hide a source")),
        ("replay", T("Save replay buffer")), ("vcam", T("Start / stop virtual camera")),
    };

    public static readonly string[] VarNames = { "obs_connected", "obs_scene", "obs_recording", "obs_paused", "obs_streaming", "obs_vcam" };

    public static Variables? Vars { get; set; }
    public static event Action? Changed;
    public static event Action<string>? Log;

    public static bool Connected { get; private set; }
    public static bool Recording { get; private set; }
    public static bool Streaming { get; private set; }
    public static bool VirtualCam { get; private set; }
    public static string Scene { get; private set; } = "";
    public static string? LastError { get; private set; }

    static ClientWebSocket? _ws;
    static CancellationTokenSource? _cts;
    static readonly ConcurrentDictionary<string, TaskCompletionSource<JsonNode?>> _pending = new();
    static readonly SemaphoreSlim _send = new(1, 1);
    static int _started;

    public static bool Configured => !string.IsNullOrWhiteSpace(AppSettings.Current.ObsHost);

    public static void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 1) return;
        _ = Task.Run(Loop);
    }

    // Ayarlar değişince eski bağlantıyı kapatır; döngü yeni ayarlarla bağlanır.
    public static void Reconnect()
    {
        try { _cts?.Cancel(); } catch { }
        Start();
    }

    static async Task Loop()
    {
        while (true)
        {
            if (Configured)
            {
                _cts = new CancellationTokenSource();
                try { await RunOnce(_cts.Token); }
                catch (Exception ex) when (ex is not OperationCanceledException) { LastError = ex.Message; }
                catch (OperationCanceledException) { }
                SetConnected(false);
            }
            try { await Task.Delay(Configured ? 5000 : 3000); } catch { }
        }
    }

    static async Task RunOnce(CancellationToken ct)
    {
        var s = AppSettings.Current;
        using var ws = new ClientWebSocket();
        ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);
        using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            connectCts.CancelAfter(4000);
            await ws.ConnectAsync(new Uri($"ws://{s.ObsHost!.Trim()}:{(s.ObsPort is > 0 ? s.ObsPort : 4455)}"), connectCts.Token);
        }
        _ws = ws;
        try
        {
            var hello = await Receive(ws, ct) ?? throw new InvalidDataException("OBS didn't say hello.");
            var identify = new JsonObject { ["rpcVersion"] = 1, ["eventSubscriptions"] = 1 | 4 | 8 | 64 };
            if (hello["d"]?["authentication"] is JsonObject auth)
            {
                var pass = Secret.Unprotect(s.ObsPassword);
                if (string.IsNullOrEmpty(pass)) throw new InvalidOperationException(T("OBS asks for a password. Enter it in MyDeck settings."));
                identify["authentication"] = Auth(pass, auth["salt"]!.GetValue<string>(), auth["challenge"]!.GetValue<string>());
            }
            await SendRaw(ws, new JsonObject { ["op"] = 1, ["d"] = identify }, ct);
            var ident = await Receive(ws, ct);
            if (ident?["op"]?.GetValue<int>() != 2) throw new InvalidOperationException(T("OBS refused the connection. Check the password."));

            LastError = null;
            SetConnected(true);
            Log?.Invoke(T("Connected to OBS"));
            _ = Task.Run(() => RefreshState(ct), ct);

            while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                var msg = await Receive(ws, ct);
                if (msg is null) break;
                switch (msg["op"]?.GetValue<int>())
                {
                    case 5: OnEvent(msg["d"]); break;
                    case 7:
                        var id = msg["d"]?["requestId"]?.GetValue<string>();
                        if (id is not null && _pending.TryRemove(id, out var tcs)) tcs.TrySetResult(msg["d"]);
                        break;
                }
            }
        }
        finally
        {
            _ws = null;
            foreach (var p in _pending) if (_pending.TryRemove(p.Key, out var t)) t.TrySetException(new InvalidOperationException(T("OBS connection closed.")));
        }
    }

    static string Auth(string password, string salt, string challenge)
    {
        var secret = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(password + salt)));
        return Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(secret + challenge)));
    }

    static async Task RefreshState(CancellationToken ct)
    {
        try
        {
            var scene = await Request("GetCurrentProgramScene");
            Scene = scene?["currentProgramSceneName"]?.GetValue<string>() ?? scene?["sceneName"]?.GetValue<string>() ?? "";
            Recording = (await Request("GetRecordStatus"))?["outputActive"]?.GetValue<bool>() ?? false;
            Streaming = (await Request("GetStreamStatus"))?["outputActive"]?.GetValue<bool>() ?? false;
            try { VirtualCam = (await Request("GetVirtualCamStatus"))?["outputActive"]?.GetValue<bool>() ?? false; } catch { }
            Publish();
        }
        catch { }
    }

    static void OnEvent(JsonNode? d)
    {
        var data = d?["eventData"];
        switch (d?["eventType"]?.GetValue<string>())
        {
            case "CurrentProgramSceneChanged":
                Scene = data?["sceneName"]?.GetValue<string>() ?? "";
                break;
            case "RecordStateChanged":
                Recording = data?["outputActive"]?.GetValue<bool>() ?? false;
                var state = data?["outputState"]?.GetValue<string>();
                if (state == "OBS_WEBSOCKET_OUTPUT_PAUSED") Vars?.Set("obs_paused", "on");
                else if (state is "OBS_WEBSOCKET_OUTPUT_RESUMED" or "OBS_WEBSOCKET_OUTPUT_STOPPED" or "OBS_WEBSOCKET_OUTPUT_STARTED") Vars?.Set("obs_paused", "off");
                break;
            case "StreamStateChanged":
                Streaming = data?["outputActive"]?.GetValue<bool>() ?? false;
                break;
            case "VirtualcamStateChanged":
                VirtualCam = data?["outputActive"]?.GetValue<bool>() ?? false;
                break;
            case "InputMuteStateChanged":
                if (data?["inputName"]?.GetValue<string>() is { } input && VarName("obs_muted_" + input) is { } vn)
                    Vars?.Set(vn, data["inputMuted"]?.GetValue<bool>() == true ? "on" : "off");
                return;
            default:
                return;
        }
        Publish();
    }

    // "Mikrofon/Aux" gibi adları değişken adına çevirir: obs_muted_mikrofon_aux
    public static string? VarName(string raw)
    {
        var sb = new StringBuilder();
        foreach (var ch in raw.ToLowerInvariant()) sb.Append(char.IsLetterOrDigit(ch) || ch is '_' or '-' ? ch : '_');
        var n = sb.ToString().Trim('_');
        if (n.Length > 40) n = n[..40];
        return Variables.IsValidName(n) ? n : null;
    }

    static void SetConnected(bool on)
    {
        if (Connected == on && Vars?.Get("obs_connected") == (on ? "on" : "off")) return;
        Connected = on;
        if (!on) { Recording = Streaming = VirtualCam = false; }
        Publish();
    }

    static void Publish()
    {
        if (Vars is { } v)
        {
            v.Set("obs_connected", Connected ? "on" : "off");
            v.Set("obs_scene", Scene);
            v.Set("obs_recording", Recording ? "on" : "off");
            v.Set("obs_streaming", Streaming ? "on" : "off");
            v.Set("obs_vcam", VirtualCam ? "on" : "off");
        }
        Changed?.Invoke();
    }

    public static async Task<JsonNode?> Request(string type, JsonObject? data = null)
    {
        var ws = _ws;
        if (ws is null || ws.State != WebSocketState.Open)
            throw new InvalidOperationException(Configured ? T("OBS isn't connected. Is OBS open with WebSocket server turned on?") : T("OBS isn't set up. Enter its address in MyDeck settings."));
        var id = Guid.NewGuid().ToString("N");
        var tcs = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        var d = new JsonObject { ["requestType"] = type, ["requestId"] = id };
        if (data is not null) d["requestData"] = data;
        await SendRaw(ws, new JsonObject { ["op"] = 6, ["d"] = d }, CancellationToken.None);
        var done = await Task.WhenAny(tcs.Task, Task.Delay(5000));
        if (done != tcs.Task) { _pending.TryRemove(id, out _); throw new TimeoutException(T("OBS didn't answer.")); }
        var res = await tcs.Task;
        if (res?["requestStatus"]?["result"]?.GetValue<bool>() != true)
            throw new InvalidOperationException(T("OBS: {0}", res?["requestStatus"]?["comment"]?.GetValue<string>() ?? type));
        return res["responseData"];
    }

    public static async Task RunAsync(string? command, string? name, string? source)
    {
        switch (command)
        {
            case "scene":
                if (string.IsNullOrWhiteSpace(name)) throw new InvalidDataException(T("Choose a scene."));
                await Request("SetCurrentProgramScene", new JsonObject { ["sceneName"] = name });
                break;
            case "record": await Request("ToggleRecord"); break;
            case "recordpause": await Request("ToggleRecordPause"); break;
            case "stream": await Request("ToggleStream"); break;
            case "replay": await Request("SaveReplayBuffer"); break;
            case "vcam": await Request("ToggleVirtualCam"); break;
            case "mute":
                if (string.IsNullOrWhiteSpace(name)) throw new InvalidDataException(T("Choose an audio source."));
                await Request("ToggleInputMute", new JsonObject { ["inputName"] = name });
                break;
            case "source":
                if (string.IsNullOrWhiteSpace(source)) throw new InvalidDataException(T("Choose a source."));
                var scene = string.IsNullOrWhiteSpace(name) ? Scene : name;
                var item = await Request("GetSceneItemId", new JsonObject { ["sceneName"] = scene, ["sourceName"] = source });
                var itemId = item?["sceneItemId"]?.GetValue<int>() ?? throw new InvalidOperationException(T("OBS: source not found in that scene."));
                var cur = await Request("GetSceneItemEnabled", new JsonObject { ["sceneName"] = scene, ["sceneItemId"] = itemId });
                var enabled = cur?["sceneItemEnabled"]?.GetValue<bool>() ?? true;
                await Request("SetSceneItemEnabled", new JsonObject { ["sceneName"] = scene, ["sceneItemId"] = itemId, ["sceneItemEnabled"] = !enabled });
                break;
            default:
                throw new InvalidDataException(T("Unknown OBS command: {0}", command));
        }
    }

    public static async Task<List<string>> Scenes()
    {
        var r = await Request("GetSceneList");
        return (r?["scenes"] as JsonArray ?? new()).Select(x => x?["sceneName"]?.GetValue<string>() ?? "").Where(x => x.Length > 0).Reverse().ToList();
    }

    public static async Task<List<string>> Inputs()
    {
        var r = await Request("GetInputList");
        return (r?["inputs"] as JsonArray ?? new()).Select(x => x?["inputName"]?.GetValue<string>() ?? "").Where(x => x.Length > 0).ToList();
    }

    static async Task SendRaw(ClientWebSocket ws, JsonNode msg, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(msg.ToJsonString());
        await _send.WaitAsync(ct);
        try { await ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct); }
        finally { _send.Release(); }
    }

    static async Task<JsonNode?> Receive(ClientWebSocket ws, CancellationToken ct)
    {
        var buf = new byte[16 * 1024];
        using var ms = new MemoryStream();
        while (true)
        {
            var r = await ws.ReceiveAsync(buf, ct);
            if (r.MessageType == WebSocketMessageType.Close) return null;
            ms.Write(buf, 0, r.Count);
            if (r.EndOfMessage) break;
            if (ms.Length > 8 * 1024 * 1024) throw new InvalidDataException("OBS message too large.");
        }
        return JsonNode.Parse(Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
    }
}

// Parola ve anahtarları Windows hesabına bağlı olarak şifreler (DPAPI); app.json'da düz metin durmaz.
public static class Secret
{
    public static string? Protect(string? plain)
    {
        if (string.IsNullOrEmpty(plain)) return null;
        try { return "dpapi:" + Convert.ToBase64String(Dpapi.Protect(Encoding.UTF8.GetBytes(plain))); }
        catch { return null; }
    }

    public static string? Unprotect(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return null;
        if (!stored.StartsWith("dpapi:")) return stored;
        try { return Encoding.UTF8.GetString(Dpapi.Unprotect(Convert.FromBase64String(stored[6..]))); }
        catch { return null; }
    }
}

static class Dpapi
{
    public static byte[] Protect(byte[] data) =>
        System.Security.Cryptography.ProtectedData.Protect(data, null, System.Security.Cryptography.DataProtectionScope.CurrentUser);

    public static byte[] Unprotect(byte[] data) =>
        System.Security.Cryptography.ProtectedData.Unprotect(data, null, System.Security.Cryptography.DataProtectionScope.CurrentUser);
}
