using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace MyDeck.Server.Core;

// Home Assistant REST API: bir servisi çağırır (light.toggle, switch.turn_on, scene.turn_on…).
// Adres ve uzun ömürlü erişim anahtarı ayarlardan gelir; anahtar DPAPI ile saklanır.
public static class HomeAssistant
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    public static readonly (string Key, string Name)[] Common =
    {
        ("light.toggle", T("Light: on / off")), ("light.turn_on", T("Light: turn on")), ("light.turn_off", T("Light: turn off")),
        ("switch.toggle", T("Switch / plug: on / off")), ("scene.turn_on", T("Activate a scene")), ("script.turn_on", T("Run a script")),
        ("media_player.media_play_pause", T("Media player: play / pause")), ("homeassistant.toggle", T("Any entity: on / off")),
    };

    public static bool Configured =>
        !string.IsNullOrWhiteSpace(AppSettings.Current.HaUrl) && !string.IsNullOrEmpty(Secret.Unprotect(AppSettings.Current.HaToken));

    static HttpRequestMessage Make(HttpMethod method, string path)
    {
        var s = AppSettings.Current;
        if (!Configured) throw new InvalidOperationException(T("Home Assistant isn't set up. Enter its address and token in MyDeck settings."));
        var req = new HttpRequestMessage(method, s.HaUrl!.Trim().TrimEnd('/') + path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Secret.Unprotect(s.HaToken));
        return req;
    }

    public static async Task CallAsync(string? service, string? entity, string? extraJson)
    {
        if (string.IsNullOrWhiteSpace(service) || !service.Contains('.')) throw new InvalidDataException(T("Choose a service, e.g. light.toggle"));
        var (domain, name) = (service.Split('.', 2)[0].Trim(), service.Split('.', 2)[1].Trim());
        var body = new JsonObject();
        if (!string.IsNullOrWhiteSpace(extraJson))
        {
            try { if (JsonNode.Parse(extraJson) is JsonObject extra) foreach (var kv in extra.ToList()) { extra.Remove(kv.Key); body[kv.Key] = kv.Value; } }
            catch { throw new InvalidDataException(T("The extra data isn't valid JSON.")); }
        }
        if (!string.IsNullOrWhiteSpace(entity)) body["entity_id"] = entity.Trim();
        using var req = Make(HttpMethod.Post, $"/api/services/{Uri.EscapeDataString(domain)}/{Uri.EscapeDataString(name)}");
        req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var res = await Http.SendAsync(req);
        if (!res.IsSuccessStatusCode)
            throw new InvalidOperationException(T("Home Assistant answered {0}.", (int)res.StatusCode + " " + res.ReasonPhrase));
    }

    // Bağlantı testi ve düzenleyicideki öneri listesi için varlıklar (entity_id · ad).
    public static async Task<List<(string Id, string Name)>> EntitiesAsync()
    {
        using var req = Make(HttpMethod.Get, "/api/states");
        using var res = await Http.SendAsync(req);
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException(T("Home Assistant answered {0}.", (int)res.StatusCode + " " + res.ReasonPhrase));
        var arr = JsonNode.Parse(await res.Content.ReadAsStringAsync()) as JsonArray ?? new();
        return arr.Select(x => (x?["entity_id"]?.GetValue<string>() ?? "", x?["attributes"]?["friendly_name"]?.GetValue<string>() ?? ""))
            .Where(x => x.Item1.Length > 0).OrderBy(x => x.Item1).ToList();
    }
}
