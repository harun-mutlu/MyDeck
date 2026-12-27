using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MyDeck.Server.Core;

/// <summary>Listeden seçilen bir şey: eklentiye giden değer ve ekranda yazan adı.</summary>
[JsonConverter(typeof(PluginOptionReader))]
public sealed record PluginOption(string Value, string Name);

/// <summary>Eklentinin kullanıcıya sorduğu bir ayar.</summary>
public sealed class PluginField
{
    public static readonly string[] Types = { "text", "list", "switch", "number", "secret" };

    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("type")] public string Type { get; set; } = "text";
    [JsonPropertyName("default"), JsonConverter(typeof(LooseText))] public string? Default { get; set; }
    [JsonPropertyName("hint")] public string? Hint { get; set; }
    /// <summary>Boşken komut hiç çalıştırılmaz. Yazılmadıysa yalnız gizli anahtar için böyledir.</summary>
    [JsonPropertyName("required")] public bool? Required { get; set; }

    // list
    [JsonPropertyName("options")] public List<PluginOption>? Options { get; set; }
    [JsonPropertyName("optionsCommand")] public string? OptionsCommand { get; set; }
    [JsonPropertyName("other")] public bool Other { get; set; }

    // number
    [JsonPropertyName("min")] public double? Min { get; set; }
    [JsonPropertyName("max")] public double? Max { get; set; }
    [JsonPropertyName("step")] public double? Step { get; set; }
    [JsonPropertyName("unit")] public string? Unit { get; set; }

    [JsonIgnore] public bool Secret => Type == "secret";
    [JsonIgnore] public bool Needed => Required ?? Secret;

    /// <summary>Eksikleri tamamlar; anlaşılmayan bir ayar varsa sebebini söyler.</summary>
    public void Check(string command)
    {
        Type = string.IsNullOrWhiteSpace(Type) ? "text" : Type.Trim().ToLowerInvariant();
        if (Type == "text") return;
        void Bad(string why) => throw new InvalidDataException(T("The setting \"{0}\": {1}", Name.Length > 0 ? Name : Id, why));
        if (!Types.Contains(Type)) Bad(T("\"{0}\" isn't a type MyDeck knows. The types are {1}.", Type, string.Join(", ", Types)));
        if (string.IsNullOrWhiteSpace(Id)) Bad(T("it needs an id."));
        switch (Type)
        {
            case "switch":
                Default = IsOn(Default) ? "true" : "false";
                break;
            case "number":
                if (Min > Max) Bad(T("\"min\" is bigger than \"max\"."));
                if (Step <= 0) Bad(T("\"step\" has to be bigger than 0."));
                if (Default is { Length: > 0 } && Number(Default) is null) Bad(T("the default isn't a number."));
                Default = Say(Within(Number(Default) ?? Min ?? 0));
                break;
            case "list":
                if (Options is not { Count: > 0 } && string.IsNullOrWhiteSpace(OptionsCommand)) Bad(T("a list needs \"options\" or \"optionsCommand\"."));
                if (Options is { Count: > 0 } o) Default ??= o[0].Value;
                break;
            case "secret":
                // Komut satırını o bilgisayardaki her program görebilir
                if (command.Contains("{" + Id + "}")) Bad(T("a secret can't be put in the command. Read it from the {0} environment variable.", Variable));
                Default = null;
                break;
        }
    }

    /// <summary>Değerin komuta verildiği ortam değişkeni.</summary>
    [JsonIgnore] public string Variable => "MYDECK_FIELD_" + new string(Id.Select(c => char.IsAsciiLetterOrDigit(c) ? char.ToUpperInvariant(c) : '_').ToArray());

    /// <summary>Kartta yazan değer, türüne uygun hale getirilmiş. Gizli anahtar burada hiç bulunmaz.</summary>
    public string Read(Dictionary<string, string>? args)
    {
        if (Secret) return "";
        var v = args?.GetValueOrDefault(Id) ?? Default ?? "";
        return Type switch
        {
            "switch" => IsOn(v) ? "true" : "false",
            "number" => Number(v) is { } n ? Say(Within(n)) : Default ?? "0",
            _ => v,
        };
    }

    public static bool IsOn(string? v) => v?.Trim().ToLowerInvariant() is "true" or "1" or "yes" or "on";

    /// <summary>Türkçe klavyeyle yazılan virgül de olur.</summary>
    public static double? Number(string? v) =>
        double.TryParse(v?.Trim().Replace(',', '.'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d : null;

    public double Within(double v) => Math.Min(Max ?? double.MaxValue, Math.Max(Min ?? double.MinValue, v));
    public static string Say(double v) => Math.Round(v, 6).ToString("0.######", CultureInfo.InvariantCulture);
}

sealed class PluginOptionReader : JsonConverter<PluginOption>
{
    public override PluginOption Read(ref Utf8JsonReader r, Type type, JsonSerializerOptions o)
    {
        if (r.TokenType != JsonTokenType.StartObject) { var s = LooseText.Text(ref r); return new(s, s); }
        string? value = null, name = null;
        while (r.Read() && r.TokenType == JsonTokenType.PropertyName)
        {
            var key = r.GetString();
            r.Read();
            if (key == "value") value = LooseText.Text(ref r);
            else if (key == "name") name = LooseText.Text(ref r);
            else r.Skip();
        }
        if ((value ?? name) is not { } v) throw new JsonException(T("an option needs a \"value\""));
        return new(v, name ?? v);
    }

    public override void Write(Utf8JsonWriter w, PluginOption v, JsonSerializerOptions o)
    {
        w.WriteStartObject(); w.WriteString("value", v.Value); w.WriteString("name", v.Name); w.WriteEndObject();
    }
}

/// <summary>"default": 15 ya da true da yazılabilsin.</summary>
sealed class LooseText : JsonConverter<string?>
{
    public static string Text(ref Utf8JsonReader r) => r.TokenType switch
    {
        JsonTokenType.String => r.GetString()!,
        JsonTokenType.True => "true",
        JsonTokenType.False => "false",
        JsonTokenType.Number => PluginField.Say(r.GetDouble()),
        _ => throw new JsonException(T("text, a number or true / false was expected")),
    };

    public override string? Read(ref Utf8JsonReader r, Type type, JsonSerializerOptions o) => Text(ref r);
    public override void Write(Utf8JsonWriter w, string? v, JsonSerializerOptions o) => w.WriteStringValue(v);
}

/// <summary>
/// Eklentilerin gizli anahtarları. Karta değil eklentiye bağlıdır, Windows'un şifresiyle ayrı dosyada durur; yedeğe ve paylaşılan sayfaya girmez.
/// </summary>
sealed class PluginKeys
{
    readonly string _file;
    readonly object _lock = new();
    readonly Dictionary<string, string> _stored;
    // Her karede şifre çözülmesin; yalnız bellekte durur
    readonly ConcurrentDictionary<string, string?> _open = new();

    public PluginKeys(string file)
    {
        _file = file;
        try { _stored = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file)) ?? new(); }
        catch { _stored = new(); }
    }

    static string Name(string plugin, string field) => plugin.ToLowerInvariant() + "/" + field;

    /// <summary>Kayıtlı anahtar; yoksa ya da başka bilgisayardan geldiği için açılamıyorsa boş.</summary>
    public string? Get(string plugin, string field) => _open.GetOrAdd(Name(plugin, field), n =>
    {
        lock (_lock) return _stored.GetValueOrDefault(n) is { } s && s.StartsWith("dpapi:") ? Secret.Unprotect(s) : null;
    });

    /// <summary>Boş değer anahtarı siler. Şifrelenemez ya da yazılamazsa hiçbir şey değişmez.</summary>
    public bool Set(string plugin, string field, string? value)
    {
        var n = Name(plugin, field);
        lock (_lock)
        {
            var old = _stored.GetValueOrDefault(n);
            if (string.IsNullOrEmpty(value)) _stored.Remove(n);
            else if (Secret.Protect(value) is { } safe) _stored[n] = safe;
            else return false;
            if (!Save())
            {
                if (old is null) _stored.Remove(n); else _stored[n] = old;
                return false;
            }
        }
        _open.TryRemove(n, out _);
        return true;
    }

    public bool Any(string plugin) { lock (_lock) return _stored.Keys.Any(k => k.StartsWith(plugin.ToLowerInvariant() + "/")); }

    public void Forget(string plugin)
    {
        lock (_lock)
        {
            var gone = _stored.Keys.Where(k => k.StartsWith(plugin.ToLowerInvariant() + "/")).ToList();
            if (gone.Count == 0) return;
            foreach (var k in gone) { _stored.Remove(k); _open.TryRemove(k, out _); }
            Save();
        }
    }

    bool Save()
    {
        try
        {
            File.WriteAllText(_file + ".new", JsonSerializer.Serialize(_stored));
            File.Move(_file + ".new", _file, true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
