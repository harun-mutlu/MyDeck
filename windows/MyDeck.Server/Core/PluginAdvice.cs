using System.Text.Json;
using System.Text.Json.Nodes;

namespace MyDeck.Server.Core;

/// <summary>Eklenti yazan kişiye: çıktıda sık yapılan bir hata varsa ne olduğunu ve nasıl düzeleceğini söyler.</summary>
public static class PluginAdvice
{
    public static List<string> For(PluginHost.Run run, PluginItem item)
    {
        var l = new List<string>();
        var line = run.Out.Split('\n').Select(x => x.Trim()).LastOrDefault(x => x.Length > 0) ?? "";
        JsonObject? o = null;
        try { o = line.StartsWith('{') ? JsonNode.Parse(line) as JsonObject : null; } catch (JsonException) { }

        if (run.Kind == "slow") l.Add(T("It was stopped because it took longer than {0} seconds. Raise \"seconds\" or do less work.", Math.Max(5, item.Seconds)));
        else if (run.Ok && line.Length == 0) l.Add(T("The command printed nothing, so the tile stays empty. The last line it prints is what the tile shows."));
        if (o is null && line is "}" or "]" or "},") l.Add(T("The JSON is spread over several lines, but MyDeck reads only the last one. In PowerShell add -Compress to ConvertTo-Json."));
        if (run.Kind == "broken" && line.StartsWith("{\"")) l.Add(T("The last line isn't valid JSON. ConvertTo-Json -Compress writes it correctly for you."));
        if ((run.Out + run.Err).Contains('\uFFFD')) l.Add(T("Some letters are broken. Put this at the top of the script: {0}", "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8"));
        if (run.Ok && o is null && line.Length > 60) l.Add(T("Plain text is cut at 60 characters."));
        if (run.Ok && run.Took.TotalSeconds > item.Seconds) l.Add(T("It takes {0} seconds but is run every {1} seconds. Raise \"seconds\".", run.Took.TotalSeconds.ToString("0.0", L.Culture), item.Seconds));
        if (o is null) return l;

        void Text(JsonNode? n, string key) { if (n is JsonValue v && v.TryGetValue<string>(out _)) l.Add(T("\"{0}\" is in quotes, so it's ignored. Write it without quotes.", key)); }
        Text(o["percent"], "percent");
        Text(o["on"], "on");
        Text(o["number"], "number");
        if (o["percent"] is JsonValue pv && pv.TryGetValue<double>(out var p) && p is > 1 or < 0) l.Add(T("\"percent\" goes from 0 to 1. Write 0.42 for 42 percent."));
        if (o["layout"] is { } layout && !PluginRich.Known(layout.ToString())) l.Add(T("There's no layout called \"{0}\".", layout));
        if (o["items"] is JsonObject) l.Add(T("\"items\" has to be a list. In PowerShell put @( ) around it."));
        if (o["items"] is JsonArray a)
        {
            if (a.Count > PluginRich.MaxItems) l.Add(T("Only the first {0} items are shown.", PluginRich.MaxItems));
            if (a.OfType<JsonObject>().Any(i => i["percent"] is JsonValue v && v.TryGetValue<string>(out _))) l.Add(T("\"{0}\" is in quotes, so it's ignored. Write it without quotes.", "percent"));
            if (a.OfType<JsonObject>().Any(i => i["percent"] is JsonValue v && v.TryGetValue<double>(out var x) && x is > 1 or < 0)) l.Add(T("\"percent\" goes from 0 to 1. Write 0.42 for 42 percent."));
            if (a.OfType<JsonObject>().Any(i => i["state"] is JsonValue v && v.TryGetValue<string>(out var st) && st is not ("good" or "warn" or "bad" or "wait"))) l.Add(T("\"state\" can be good, warn, bad or wait."));
        }
        return l.Distinct().ToList();
    }

    /// <summary>plugin.json okunamadıysa sebebi, varsa satırıyla.</summary>
    public static string Manifest(Exception ex) => ex is JsonException { LineNumber: { } n }
        ? T("plugin.json can't be read. Look at line {0}: a comma or a quote may be missing, or there's a comma after the last item.", n + 1)
        : ex is JsonException ? T("plugin.json can't be read. Look for a missing quote or bracket.") : "plugin.json: " + ex.Message;
}
