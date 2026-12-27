using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MyDeck.Server.Core;

/// <summary>"Yeni eklenti": seçilen düzene göre çalışan küçük bir eklenti klasörü hazırlar. Rehberdeki örnekler de bu dosyalardır.</summary>
public static class PluginStarter
{
    public static readonly string[] Kinds = { "number", "values", "list", "graph", "status", "image", "summary", "action" };

    static JsonObject Field(string id, string name, string type, string standard, params (string Key, JsonNode? Value)[] more)
    {
        var o = new JsonObject { ["id"] = id, ["name"] = name, ["type"] = type, ["default"] = standard };
        foreach (var (k, v) in more) o[k] = v;
        return o;
    }

    static JsonObject Option(string value, string name) => new() { ["value"] = value, ["name"] = name };

    static (int Seconds, string Args, JsonObject[] Fields) Shape(string kind) => kind switch
    {
        "number" => (30, " -Drive \"{drive}\" -Used \"{used}\"", new[]
        {
            Field("drive", T("Drive"), "list", "C", ("optionsCommand", "powershell -NoProfile -Command \"(Get-PSDrive -PSProvider FileSystem).Name\"")),
            Field("used", T("Show the used space instead of the free space"), "switch", "false"),
        }),
        "values" => (60, "", Array.Empty<JsonObject>()),
        "list" => (15, " -Folder \"{folder}\\.\" -Count \"{count}\"", new[]
        {
            Field("folder", T("Folder"), "text", "%USERPROFILE%\\Downloads"),
            Field("count", T("How many files?"), "number", "6", ("min", 1), ("max", 20)),
        }),
        "graph" => (5, " -Address \"{address}\"", new[] { Field("address", T("Address"), "text", "1.1.1.1", ("hint", T("e.g. 1.1.1.1 or google.com"))) }),
        "status" => (10, " -Programs \"{programs}\"", new[] { Field("programs", T("Programs, with commas between them"), "text", "explorer, notepad") }),
        "image" => (15, " -Folder \"{folder}\\.\"", new[] { Field("folder", T("Folder"), "text", "%USERPROFILE%\\Pictures\\Screenshots") }),
        "summary" => (5, "", Array.Empty<JsonObject>()),
        "action" => (0, " -Format \"{format}\"", new[]
        {
            Field("format", T("How should the date look?"), "list", "yyyy-MM-dd", ("options", new JsonArray(Option("yyyy-MM-dd", "2030-01-31"), Option("dd.MM.yyyy", "31.01.2030"), Option("MM/dd/yyyy", "01/31/2030")))),
        }),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static string Manifest(string id, string name, string kind)
    {
        var (seconds, args, fields) = Shape(kind);
        var item = new JsonObject
        {
            ["id"] = "main", ["name"] = name,
            ["command"] = $"powershell -NoProfile -ExecutionPolicy Bypass -File {id}.ps1{args}",
        };
        if (seconds > 0) item["seconds"] = seconds;
        if (fields.Length > 0) item["fields"] = new JsonArray(fields);
        var o = new JsonObject
        {
            ["id"] = id, ["name"] = name, ["description"] = "", ["version"] = "1.0", ["format"] = PluginManifest.Format, ["author"] = "",
            [kind == "action" ? "actions" : "data"] = new JsonArray(item),
        };
        return o.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    /// <summary>Betiğin kendisi. İçindeki açıklamalar iki dilde yazılı durur, seçilen dilinki kalır.</summary>
    public static string Script(string kind, bool turkish)
    {
        using var s = typeof(PluginStarter).Assembly.GetManifestResourceStream($"plugin-{kind}.ps1") ?? throw new InvalidOperationException(kind);
        var lines = new StreamReader(s, Encoding.UTF8).ReadToEnd().Replace("\r\n", "\n").Split('\n');
        static bool Local(string l) => l.TrimStart().StartsWith("#tr ");
        static bool Note(string l) => l.TrimStart().StartsWith("# ");
        var keep = new List<string>();
        for (var i = 0; i < lines.Length; i++)
        {
            if (Local(lines[i])) { if (turkish) keep.Add(lines[i].Replace("#tr ", "# ")); continue; }
            if (turkish && Note(lines[i]))
            {
                var n = i;
                while (n < lines.Length && Note(lines[n])) n++;
                if (n < lines.Length && Local(lines[n])) continue;
            }
            keep.Add(lines[i]);
        }
        return string.Join("\r\n", keep);
    }

    static string IdOf(string name)
    {
        var plain = new string(name.Replace('ı', 'i').Replace('İ', 'I').Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
        return PluginHost.SafeId(plain);
    }

    /// <summary>Klasörü oluşturur ve kimliğini döndürür. Var olan bir eklentinin üstüne yazmaz.</summary>
    public static string Create(PluginHost host, string name, string kind)
    {
        name = name.Trim();
        var (stem, id) = (IdOf(name), "");
        for (var n = 1; ; n++)
        {
            id = n == 1 ? stem : $"{(stem.Length > 36 ? stem[..36].TrimEnd('-') : stem)}-{n}";
            if (host.Find(id) is null && !Directory.Exists(Path.Combine(host.Folder, id))) break;
        }
        var dir = Path.Combine(host.Folder, id);
        Directory.CreateDirectory(dir);
        // Windows'taki PowerShell, başında işareti olmayan dosyada Türkçe harfleri bozar
        File.WriteAllText(Path.Combine(dir, id + ".ps1"), Script(kind, L.Turkish), new UTF8Encoding(true));
        File.WriteAllText(Path.Combine(dir, "plugin.json"), Manifest(id, name, kind));
        host.Reload();
        return id;
    }
}
