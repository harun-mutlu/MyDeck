using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace MyDeck.Server.Core;

/// <summary>
/// The YouTube Music desktop app's own player volume (th-ch/youtube-music, "API Server" plugin).
/// Slider target "ytm". Reads are served from a cache that a background request keeps fresh,
/// so the slider and tile polling never wait on HTTP.
/// </summary>
public static class YtMusic
{
    public const string Target = "ytm";
    const string ClientId = "mydeck";

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(3) };
    static readonly SemaphoreSlim Auth = new(1, 1);
    static string? _token;
    static double? _vol;          // 0..1, null = app closed or API not reachable
    static bool _muted;
    static long _readAt = -100_000, _setAt = -100_000, _authRetryAt;
    static int _reading;
    static double? _pending;      // latest slider value not yet sent
    static int _sending;
    public static string? LastError { get; private set; }

    public static bool Running => Process.GetProcessesByName("YouTube Music").Length > 0;

    static JsonObject? ApiConfig()
    {
        try
        {
            var p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "YouTube Music", "config.json");
            return File.Exists(p) ? JsonNode.Parse(File.ReadAllText(p))?["plugins"]?["api-server"] as JsonObject : null;
        }
        catch { return null; }
    }

    static bool Allowed() => ApiConfig()?["authorizedClients"] is JsonArray a && a.Any(x => x?.GetValue<string>() == ClientId);

    static Uri Base
    {
        get
        {
            string host = "127.0.0.1"; var port = 26538;
            try
            {
                if (ApiConfig() is { } a)
                {
                    port = a["port"]?.GetValue<int>() ?? port;
                    var h = a["hostname"]?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(h) && h != "0.0.0.0") host = h;
                }
            }
            catch { }
            return new Uri($"http://{host}:{port}/");
        }
    }

    /// <summary>Cached volume (0..1) and mute state; refreshes in the background when older than 700 ms.</summary>
    public static float? GetVolume() { Refresh(); return _vol is null ? null : (float)_vol.Value; }
    public static bool? GetMute() { Refresh(); return _vol is null ? null : _muted; }

    public static void SetVolume(float value)
    {
        value = Math.Clamp(value, 0f, 1f);
        _vol = value; _setAt = Environment.TickCount64;
        _pending = value;
        if (Interlocked.Exchange(ref _sending, 1) == 1) return;   // the running sender picks up the latest value
        _ = Task.Run(async () =>
        {
            try
            {
                while (_pending is { } v)
                {
                    _pending = null;
                    var body = new StringContent($"{{\"volume\":{Math.Round(v * 100)}}}", Encoding.UTF8, "application/json");
                    await Send(HttpMethod.Post, "api/v1/volume", body);
                }
            }
            catch (Exception ex) { LastError = ex.Message; }
            finally { Interlocked.Exchange(ref _sending, 0); if (_pending is not null) SetVolume((float)_pending.Value); }
        });
    }

    public static void SetMute(bool mute)
    {
        if (_vol is not null && mute == _muted) return;
        _muted = mute; _setAt = Environment.TickCount64;
        _ = Task.Run(async () =>
        {
            try { await Send(HttpMethod.Post, "api/v1/toggle-mute", null); }
            catch (Exception ex) { LastError = ex.Message; }
        });
    }

    static void Refresh()
    {
        var now = Environment.TickCount64;
        if (now - _readAt < 700 || Interlocked.Exchange(ref _reading, 1) == 1) return;
        _readAt = now;
        _ = Task.Run(async () =>
        {
            try
            {
                if (!Running) { _vol = null; return; }
                var json = await Send(HttpMethod.Get, "api/v1/volume", null);
                // Don't let a read that started before the user's own change undo it on the tablet.
                if (Environment.TickCount64 - _setAt < 1200) return;
                var n = JsonNode.Parse(json);
                // POST takes the position of YouTube Music's own volume slider, but GET reports the player's
                // level, which the slider maps through (16^x - 1) / 15 (measured: 50 → 20, 25 → 6, 10 → 2).
                // Turn it back into the slider position so the tablet shows what the app shows.
                var level = Math.Clamp((n?["state"]?.GetValue<double>() ?? 0) / 100.0, 0, 1);
                _vol = Math.Clamp(Math.Log(15 * level + 1, 16), 0, 1);
                _muted = n?["isMuted"]?.GetValue<bool>() ?? false;
                LastError = null;
            }
            catch (Exception ex) { _vol = null; LastError = ex.Message; }
            finally { Interlocked.Exchange(ref _reading, 0); }
        });
    }

    static async Task<string> Send(HttpMethod method, string path, HttpContent? body, bool retried = false)
    {
        var token = await Token();
        using var req = new HttpRequestMessage(method, new Uri(Base, path)) { Content = body };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var res = await Http.SendAsync(req);
        if (res.StatusCode == HttpStatusCode.Unauthorized && !retried)
        {
            _token = null;   // secret changed in the app; get a new token once
            return await Send(method, path, body is null ? null : new StringContent(await body.ReadAsStringAsync(), Encoding.UTF8, "application/json"), true);
        }
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException(L.T("YouTube Music answered {0}.", (int)res.StatusCode));
        return await res.Content.ReadAsStringAsync();
    }

    /// <summary>
    /// The first request shows an "allow MyDeck?" dialog inside YouTube Music. After that the app
    /// remembers "mydeck" and hands out tokens silently, so the token is kept in memory only.
    /// </summary>
    static async Task<string> Token()
    {
        if (_token is { } t) return t;
        await Auth.WaitAsync();
        try
        {
            if (_token is { } t2) return t2;
            // Each request opens a new dialog in YouTube Music, so after a refusal or an unanswered
            // dialog wait 10 minutes, unless the user has allowed MyDeck in the meantime.
            if (Environment.TickCount64 < _authRetryAt && !Allowed()) throw new InvalidOperationException(L.T("YouTube Music didn't allow MyDeck."));
            _authRetryAt = Environment.TickCount64 + 10 * 60_000;
            // The dialog waits for the user, so this request gets a long timeout of its own.
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
            using var res = await http.PostAsync(new Uri(Base, "auth/" + ClientId), null);
            if (res.StatusCode == HttpStatusCode.Forbidden) throw new InvalidOperationException(L.T("YouTube Music didn't allow MyDeck."));
            res.EnsureSuccessStatusCode();
            _authRetryAt = 0;
            _token = JsonNode.Parse(await res.Content.ReadAsStringAsync())?["accessToken"]?.GetValue<string>()
                     ?? throw new InvalidOperationException(L.T("YouTube Music sent no token."));
            return _token;
        }
        finally { Auth.Release(); }
    }
}
