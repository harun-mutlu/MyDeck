using System.Text.Json.Nodes;

namespace MyDeck.Server.Core;

/// <summary>Tabletin bağlantı yokken tuttuğu Wi-Fi notlarını okunur satırlara çevirir.</summary>
static class WifiLog
{
    public static List<(string Text, bool Warn)> Lines(JsonNode msg, DateTime now)
    {
        var lines = new List<(string, bool)>();
        if (msg["e"] is not JsonArray list) return lines;
        var tabletNow = Num(msg["now"]);
        foreach (var e in list.Take(40))
        {
            if (e is not JsonObject) continue;
            // Tabletin saati yanlış olabilir; notun kaç dakika önce düştüğüne bakılır.
            var ago = Math.Clamp(tabletNow - Num(e["at"]), 0, 365L * 86400_000);
            var when = now.AddMilliseconds(-ago).ToString("dd.MM HH:mm");
            var min = Math.Max(1, Num(e["sec"]) / 60);
            var kind = e["k"]?.ToString();
            if (kind == "repair")
            {
                var link = new string((e["link"]?.ToString() ?? "?").Where(char.IsLetterOrDigit).Take(24).ToArray());
                var fixedIt = e["ok"]?.ToString() == "true";
                lines.Add((fixedIt
                    ? T("Tablet Wi-Fi was stuck for {1} min, turned off and on · fixed ({0} · {2} · {3} dBm)", when, min, link, Num(e["rssi"]))
                    : T("Tablet Wi-Fi was stuck for {1} min, turned off and on · still no router ({0} · {2} · {3} dBm)", when, min, link, Num(e["rssi"])), !fixedIt));
            }
            else if (kind == "search")
                lines.Add((T("Tablet searched for {0} min · router answered {1}, silent {2} · Wi-Fi restarts: {3}",
                    min, Num(e["ok"]), Num(e["bad"]), Num(e["fix"])), false));
        }
        return lines;
    }

    static long Num(JsonNode? n) => long.TryParse(n?.ToString(), out var v) ? v : 0;
}
