using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace MyDeck.Server.Core;

public sealed class PluginInfo
{
    [JsonIgnore] public string Id { get; set; } = "";
    [JsonIgnore] public string Dir { get; set; } = "";
    [JsonIgnore] public bool Enabled { get; set; } = true;
    [JsonIgnore] public bool BuiltIn { get; set; }
    [JsonPropertyName("id")] public string? ManifestId { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("version")] public string? Version { get; set; }
    [JsonPropertyName("author")] public string? Author { get; set; }
    [JsonPropertyName("actions")] public List<PluginItem> Actions { get; set; } = new();
    [JsonPropertyName("data")] public List<PluginItem> Data { get; set; } = new();
}

public sealed class PluginItem
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("command")] public string Command { get; set; } = "";
    [JsonPropertyName("seconds")] public int Seconds { get; set; } = 10;
    [JsonPropertyName("icon")] public string? Icon { get; set; }
    // Aç/kapat kartı açıkken tablette parıldasın mı
    [JsonPropertyName("pulse")] public bool Pulse { get; set; }
    // Veri kartında: satıra dokununca çalışacak eylemin kimliği
    [JsonPropertyName("rowAction")] public string? RowAction { get; set; }
    // Eylemde: düğme yapılınca "Emin misin?" sorusu açık gelsin
    [JsonPropertyName("confirm")] public bool Confirm { get; set; }
    [JsonPropertyName("fields")] public List<PluginField> Fields { get; set; } = new();
}

public static class PluginManifest
{
    /// <summary>
    /// Bu MyDeck'in tanıdığı en yeni eklenti biçimi. Eski eklentileri bozacak bir değişiklik olmadıkça artmaz;
    /// numarası olmayan eklenti 1 sayılır.
    /// </summary>
    public const int Format = 1;

    public static readonly string[] FileNames = { "plugin.json", "eklenti.json" };

    static readonly Dictionary<string, string> Legacy = new()
    {
        ["ad"] = "name", ["aciklama"] = "description", ["surum"] = "version", ["yazar"] = "author",
        ["eylemler"] = "actions", ["veriler"] = "data", ["komut"] = "command", ["saniye"] = "seconds",
        ["ikon"] = "icon", ["alanlar"] = "fields", ["varsayilan"] = "default", ["ipucu"] = "hint",
    };

    public static PluginInfo Parse(string json)
    {
        var node = JsonNode.Parse(json) ?? throw new InvalidDataException(T("The manifest is empty."));
        CheckFormat(node);
        Normalize(node);
        var p = node.Deserialize<PluginInfo>(Profile.Json) ?? throw new InvalidDataException(T("The manifest is empty."));
        if (string.IsNullOrWhiteSpace(p.Name)) throw new InvalidDataException(T("The manifest has no name."));
        if (p.Actions.Count == 0 && p.Data.Count == 0) throw new InvalidDataException(T("The plugin has no actions or data tiles."));
        foreach (var it in p.Actions.Concat(p.Data))
            if (string.IsNullOrWhiteSpace(it.Id) || string.IsNullOrWhiteSpace(it.Command))
                throw new InvalidDataException(T("Every action and data tile needs an id and a command."));
        foreach (var it in p.Actions.Concat(p.Data))
            foreach (var f in it.Fields) f.Check(it.Command + string.Concat(it.Fields.Select(x => x.OptionsCommand)));
        foreach (var d in p.Data)
            if (d.RowAction is { Length: > 0 } row && p.Actions.All(a => a.Id != row))
                throw new InvalidDataException(T("The data tile '{0}' has a \"rowAction\" that isn't one of the actions: {1}", d.Name, row));
        return p;
    }

    // Her şeyden önce bakılır: yeni biçimli eklenti anlaşılmaz bir hata yerine "MyDeck'i güncelle" desin.
    static void CheckFormat(JsonNode node)
    {
        if (node is not JsonObject obj || !obj.TryGetPropertyValue("format", out var f)) return;
        if (f is not JsonValue v || !v.TryGetValue(out int n) || n < 1)
            throw new InvalidDataException(T("\"format\" has to be a whole number, like 1."));
        if (n > Format)
            throw new InvalidDataException(T("This plugin was made for a newer MyDeck. Update MyDeck and try again."));
    }

    static void Normalize(JsonNode node)
    {
        if (node is JsonArray arr) { foreach (var x in arr) if (x is not null) Normalize(x); return; }
        if (node is not JsonObject obj) return;
        foreach (var key in obj.Select(k => k.Key).ToList())
        {
            if (Legacy.TryGetValue(key, out var en) && !obj.ContainsKey(en))
            {
                var v = obj[key];
                obj.Remove(key);
                obj[en] = v;
            }
        }
        foreach (var kv in obj.ToList()) if (kv.Value is not null) Normalize(kv.Value);
    }

    public static string? Find(string dir) =>
        FileNames.Select(f => Path.Combine(dir, f)).FirstOrDefault(File.Exists);
}

public sealed record PluginValue(string Value, string? Sub, string? Color, double? Percent, DateTime At, bool? On = null, PluginRich? Rich = null)
{
    /// <summary>Okuma olmadıysa sebebi: own (eklentinin kendi yazısı) ya da broken (cevap anlaşılmadı).</summary>
    public string? Error { get; init; }
}

// MyDeck'in içinde çalışan eklenti: komut çalıştırmaz, durumu değişince kendisi haber verir.
public interface ILivePlugin
{
    PluginInfo Info { get; }
    PluginValue? Read(string? item, Dictionary<string, string>? args);
    Task RunAsync(string? item, Dictionary<string, string>? args);
    event Action? Changed;
}

public sealed class PluginHost : IDisposable
{
    readonly List<ILivePlugin> _live = new();
    Profile? _profile;
    readonly string _root;
    readonly string _stateFile;
    readonly object _lock = new();
    List<PluginInfo> _plugins = new();
    readonly ConcurrentDictionary<string, PluginValue> _values = new();
    readonly ConcurrentDictionary<string, PluginHistory> _history = new();
    readonly ConcurrentDictionary<string, PluginHealth> _health = new();
    readonly PluginShapes _shapes;
    readonly PluginKeys _keys;
    // Anahtar değişince artar; eski anahtarla başlamış okumanın sonucu sayılmaz
    int _keyTurn;
    readonly ConcurrentDictionary<string, DateTime> _due = new();
    readonly ConcurrentDictionary<string, bool> _running = new();
    readonly CancellationTokenSource _cts = new();
    List<(string Key, PluginInfo P, PluginItem Item, Dictionary<string, string> Args)> _jobs = new();

    public string Folder => _root;
    public event Action<string, string>? Log;

    /// <summary>Kartın bilgisi ya da hali değişti; henüz hiç bilgi gelmediyse değer boştur.</summary>
    public event Action<string, PluginValue?>? ValueChanged;

    public PluginHost(string root, string configDir)
    {
        _root = Path.Combine(root, "plugins");
        _stateFile = Path.Combine(configDir, "plugins.json");
        _shapes = new PluginShapes(Path.Combine(configDir, "plugin-shapes.json"));
        _keys = new PluginKeys(Path.Combine(configDir, "plugin-keys.json"));
        var legacy = Path.Combine(root, "eklentiler");
        if (!Directory.Exists(_root) && Directory.Exists(legacy))
            try { Directory.Move(legacy, _root); } catch { _root = legacy; }
        var legacyState = Path.Combine(configDir, "eklentiler.json");
        if (!File.Exists(_stateFile) && File.Exists(legacyState))
            try { File.Move(legacyState, _stateFile); } catch { }
        Directory.CreateDirectory(_root);
        Reload();
        _ = Task.Run(Loop);
    }

    public void Add(ILivePlugin plugin)
    {
        _live.Add(plugin);
        plugin.Changed += () => ReadLive(plugin);
        Reload();
    }

    void ReadLive(ILivePlugin plugin)
    {
        var info = plugin.Info;
        // Bağlantı kurulunca ya da kopunca kullanılabilirliği de değişir
        if (Find(info.Id) is { } known && (known.Enabled != (info.Enabled && !Disabled().Contains(info.Id)) || known.Data.Count != info.Data.Count)) Reload();
        Profile? profile; lock (_lock) profile = _profile;
        foreach (var t in profile?.Pages.SelectMany(p => p.Tiles).Where(t => t.UsesPluginData && t.Plugin?.Plugin == info.Id).ToList() ?? new())
        {
            var key = Key(t.Plugin!);
            if (plugin.Read(t.Plugin!.Item, t.Plugin.Args) is not { } v) { _values.TryRemove(key, out _); continue; }
            var old = _values.GetValueOrDefault(key);
            _values[key] = v;
            if (old is null || old with { At = v.At } != v) ValueChanged?.Invoke(key, v);
        }
    }

    public IReadOnlyList<PluginInfo> All { get { lock (_lock) return _plugins.ToList(); } }
    public PluginInfo? Find(string? id) { lock (_lock) return _plugins.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase)); }

    public void Reload()
    {
        var off = Disabled();
        var list = new List<PluginInfo>();
        foreach (var dir in Directory.GetDirectories(_root))
        {
            if (PluginManifest.Find(dir) is not { } file) continue;
            try
            {
                var p = PluginManifest.Parse(File.ReadAllText(file));
                p.Id = Path.GetFileName(dir);
                p.Dir = dir;
                p.Enabled = !off.Contains(p.Id);
                if (p.Author == "MyDeck") Translate(p);
                list.Add(p);
            }
            catch (Exception ex) { Log?.Invoke(T("Couldn't read the plugin '{0}': {1}", Path.GetFileName(dir), ex.Message), "warn"); }
        }
        foreach (var live in _live)
        {
            var info = live.Info;
            info.Enabled &= !off.Contains(info.Id);
            list.RemoveAll(p => p.Id == info.Id);
            list.Add(info);
        }
        lock (_lock) _plugins = list.OrderBy(p => p.Name, StringComparer.CurrentCulture).ToList();
    }

    /// <summary>MyDeck ile gelen eklentilerin yazıları da arayüz dilinde çıksın.</summary>
    static void Translate(PluginInfo p)
    {
        static string? Tr(string? s) => string.IsNullOrEmpty(s) ? s : T(s);
        p.Description = Tr(p.Description);
        foreach (var i in p.Actions.Concat(p.Data))
        {
            i.Name = T(i.Name);
            i.Description = Tr(i.Description);
            foreach (var f in i.Fields) { f.Name = T(f.Name); f.Hint = Tr(f.Hint); f.Unit = Tr(f.Unit); f.Options = f.Options?.Select(o => o with { Name = T(o.Name) }).ToList(); }
        }
    }

    public sealed record Package(PluginInfo Info, string Id, string Source, string Temp, PluginInfo? Existing);

    public static readonly string[] ForeignExtensions = { ".streamdeckplugin", ".tpp", ".lbplugin" };

    public Package Inspect(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ForeignExtensions.Contains(ext))
            throw new InvalidDataException(T("This is a plugin for another app. MyDeck can only install its own plugins (.mydeckplugin or .zip with a plugin.json file)."));
        var temp = Path.Combine(Path.GetTempPath(), "MyDeck-plugin-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            if (Directory.Exists(path)) CopyDir(path, temp);
            else System.IO.Compression.ZipFile.ExtractToDirectory(path, temp);
            var dir = temp;
            if (PluginManifest.Find(dir) is null)
            {
                var subs = Directory.GetDirectories(dir);
                if (subs.Length == 1 && Directory.GetFiles(dir).Length == 0) dir = subs[0];
            }
            if (PluginManifest.Find(dir) is not { } manifest)
            {
                if (Directory.EnumerateFiles(temp, "manifest.json", SearchOption.AllDirectories).Any())
                    throw new InvalidDataException(T("This is a plugin for another app. MyDeck can only install its own plugins (.mydeckplugin or .zip with a plugin.json file)."));
                throw new InvalidDataException(T("No plugin.json file found in the package."));
            }
            var info = PluginManifest.Parse(File.ReadAllText(manifest));
            var id = SafeId(info.ManifestId ?? info.Name);
            return new Package(info, id, dir, temp, Find(id));
        }
        catch (InvalidDataException) { TryDelete(temp); throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            TryDelete(temp);
            throw new InvalidDataException(T("The file couldn't be read as a plugin: {0}", ex.Message));
        }
    }

    public void Install(Package pkg)
    {
        var target = Path.Combine(_root, pkg.Id);
        var backup = target + ".old";
        try
        {
            if (Directory.Exists(backup)) Directory.Delete(backup, true);
            if (Directory.Exists(target)) Directory.Move(target, backup);
            CopyDir(pkg.Source, target);
            if (Directory.Exists(backup)) Directory.Delete(backup, true);
        }
        catch
        {
            if (!Directory.Exists(target) && Directory.Exists(backup)) Directory.Move(backup, target);
            throw;
        }
        finally { TryDelete(pkg.Temp); }
        Reload();
        Log?.Invoke(T("Plugin installed: {0}", pkg.Info.Name), "info");
    }

    public void Discard(Package pkg) => TryDelete(pkg.Temp);

    public void Uninstall(string id)
    {
        if (Find(id) is not { BuiltIn: false } p) return;
        // O an çalışan komutu klasörü kısa süre tutar, bitmesi beklenir
        for (var i = 0; ; i++)
            try { Directory.Delete(p.Dir, true); break; }
            catch (IOException) when (i < 12) { Thread.Sleep(200); }
        _keys.Forget(p.Id);
        Reload();
        Log?.Invoke(T("Plugin removed: {0}", p.Name), "info");
    }

    internal static string SafeId(string s)
    {
        var chars = s.Trim().ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) && c < 128 ? c : '-').ToArray();
        var id = string.Join("-", new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        return id.Length == 0 ? "plugin" : id.Length > 40 ? id[..40] : id;
    }

    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    static void TryDelete(string dir) { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }

    HashSet<string> Disabled()
    {
        try { return JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(_stateFile)) ?? new(); }
        catch { return new(); }
    }

    public void SetEnabled(string id, bool on)
    {
        var off = Disabled();
        if (on) off.Remove(id); else off.Add(id);
        File.WriteAllText(_stateFile, JsonSerializer.Serialize(off));
        if (Find(id) is { BuiltIn: true }) Reload();
        else if (Find(id) is { } p) p.Enabled = on;
        Profile? profile; lock (_lock) profile = _profile;
        if (profile is not null) SetJobs(profile);
        TellAll();
    }

    /// <summary>Satıra dokununca çalışacak eylem; eklenti böyle bir şey vermiyorsa boş.</summary>
    public PluginItem? RowAction(PluginSpec? s) =>
        Find(s?.Plugin) is { Enabled: true } p && p.Data.FirstOrDefault(d => d.Id == s!.Item)?.RowAction is { Length: > 0 } id ? p.Actions.FirstOrDefault(a => a.Id == id) : null;

    /// <summary>Yalnız satırla çalışan eylem mi; böylesi tek başına bir düğmeye konmaz.</summary>
    public static bool ForRows(PluginInfo p, PluginItem action) => p.Data.Any(d => d.RowAction == action.Id);

    /// <summary>Kartın kendi eklentisinin işine, kartta yazılı bilgileri de verir. Sunucu adresi gibi alanlar iki kez yazılmaz.</summary>
    public Dictionary<string, string> ArgsFor(PluginSpec tile, string? itemId, Dictionary<string, string>? own)
    {
        var made = own is null ? new Dictionary<string, string>() : new(own);
        foreach (var f in Find(tile.Plugin)?.Actions.FirstOrDefault(a => a.Id == itemId)?.Fields ?? new())
            if (string.IsNullOrEmpty(made.GetValueOrDefault(f.Id)) && tile.Args?.GetValueOrDefault(f.Id) is { Length: > 0 } v) made[f.Id] = v;
        return made;
    }

    // ---- Ayarlar ve gizli anahtarlar

    public bool HasKey(string plugin, string field) => _keys.Get(plugin, field) is { Length: > 0 };
    public bool HasKeys(string plugin) => _keys.Any(plugin);

    /// <summary>Anahtarı kaydeder, boşsa siler; eklentinin bütün kartları hemen yeniden okunur.</summary>
    public bool SetKey(string plugin, string field, string? value)
    {
        if (!_keys.Set(plugin, field, value)) return false;
        Interlocked.Increment(ref _keyTurn);
        List<string> mine; lock (_lock) mine = _jobs.Where(j => j.P.Id.Equals(plugin, StringComparison.OrdinalIgnoreCase)).Select(j => j.Key).ToList();
        foreach (var k in mine) { _health.TryRemove(k, out _); _due[k] = DateTime.MinValue; }
        foreach (var k in _lists.Keys.Where(k => k.StartsWith(plugin + "|", StringComparison.OrdinalIgnoreCase)).ToList()) _lists.TryRemove(k, out _);
        TellAll();
        return true;
    }

    /// <summary>Doldurulmadan komutun çalışamayacağı ilk ayar; hepsi tamamsa boş.</summary>
    public PluginField? Unset(PluginInfo p, PluginItem item, Dictionary<string, string>? args) =>
        item.Fields.FirstOrDefault(f => f.Needed && (f.Secret ? !HasKey(p.Id, f.Id) : string.IsNullOrWhiteSpace(f.Read(args))));

    // Bazı programlar hata yazısına anahtarı da koyar
    string Hide(PluginInfo p, PluginItem item, string text)
    {
        foreach (var f in item.Fields)
            if (f.Secret && _keys.Get(p.Id, f.Id) is { Length: >= 4 } key) text = text.Replace(key, "••••");
        return text;
    }

    readonly ConcurrentDictionary<string, (DateTime At, List<PluginOption> List)> _lists = new();

    static string ListKey(PluginInfo p, PluginItem item, PluginField f, Dictionary<string, string>? args) => $"{p.Id}|{Fill(f.OptionsCommand!, item, args, null)}";

    /// <summary>Eklentinin hazırladığı listenin son hali; Fresh ise yeniden istemeye gerek yok.</summary>
    public (List<PluginOption> List, bool Fresh)? KnownOptions(PluginInfo p, PluginItem item, PluginField f, Dictionary<string, string>? args) =>
        _lists.TryGetValue(ListKey(p, item, f, args), out var l) ? (l.List, DateTime.UtcNow - l.At < TimeSpan.FromSeconds(20)) : null;

    public async Task<List<PluginOption>> OptionsAsync(PluginInfo p, PluginItem item, PluginField f, Dictionary<string, string>? args)
    {
        var key = ListKey(p, item, f, args);
        var (code, output, err) = await Exec(p, new PluginItem { Id = item.Id, Command = f.OptionsCommand!, Fields = item.Fields }, args, 15_000);
        if (code != 0) throw new InvalidOperationException(OwnError(output) ?? (err.Length > 0 ? Hide(p, item, err) : T("exit code {0}", code)));
        var lines = output.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        var list = lines.Count > 0 && lines[^1].StartsWith('[')
            ? JsonSerializer.Deserialize<List<PluginOption>>(lines[^1]) ?? new()
            : lines.Select(l => new PluginOption(l, l)).ToList();
        list = list.DistinctBy(o => o.Value).Take(300).ToList();
        _lists[key] = (DateTime.UtcNow, list);
        return list;
    }

    // ---- Deneme ekranı

    /// <summary>Bir çalıştırmanın sonucu. Kind boşsa oldu; değilse own, net, slow, broken ya da other.</summary>
    public sealed record Run(string? Kind, string Why, string Out, string Err, TimeSpan Took, PluginValue? Value)
    {
        public bool Ok => Kind is null;
    }

    readonly ConcurrentDictionary<string, PluginHistory> _trials = new();

    /// <summary>Denenen kart; anahtarı başka hiçbir kartınkine benzemez, o yüzden düzendeki kartlara dokunmaz.</summary>
    public static PluginSpec TrialSpec(string plugin, string item, Dictionary<string, string> args) => new() { Plugin = plugin, Item = item, Args = new(args) { ["\u0001"] = "trial" } };

    /// <summary>Kartı bir kez okur; sonucu denenen kartta görünür.</summary>
    public async Task<Run> TryAsync(PluginInfo p, PluginItem item, PluginSpec trial)
    {
        var key = Key(trial);
        var past = _trials.GetOrAdd(key, _ => new());
        _history[key] = past;
        var run = await ReadOnce(p, item, trial.Args!, past, _values.GetValueOrDefault(key)?.Rich);
        // Pencere bu arada kapandıysa sonuç bir yerde kalmasın
        if (!_trials.ContainsKey(key)) return run;
        if (run.Ok)
        {
            _values[key] = run.Value!;
            _health[key] = new PluginHealth { LastOk = DateTime.UtcNow };
        }
        else
        {
            if (past.Any) past.Add(null);
            _values.TryRemove(key, out _);
            // Kart hatayı ilk seferde göstersin diye iki kez sayılır
            _health[key] = new PluginHealth { Misses = 2, Since = DateTime.UtcNow, Kind = run.Kind!, Why = run.Why };
        }
        return run;
    }

    /// <summary>Eylemi gerçekten çalıştırır.</summary>
    public async Task<Run> TryActionAsync(PluginInfo p, PluginItem item, Dictionary<string, string> args, string? row)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            var (code, output, err) = await Exec(p, item, args, 30_000, row);
            err = Hide(p, item, err);
            return code == 0 ? new Run(null, "", output, err, clock.Elapsed, null) : new Run("other", err.Length > 0 ? err : T("exit code {0}", code), output, err, clock.Elapsed, null);
        }
        catch (TimeoutException ex) { return new Run("slow", ex.Message, "", "", clock.Elapsed, null); }
        catch (Exception ex) { return new Run("other", ex.Message, "", "", clock.Elapsed, null); }
    }

    public void DropTrial(PluginSpec trial)
    {
        var key = Key(trial);
        _trials.TryRemove(key, out _);
        _values.TryRemove(key, out _);
        _health.TryRemove(key, out _);
        _history.TryRemove(key, out _);
    }

    /// <summary>Okur ama hiçbir karta yazmaz; hata da sonuç olarak döner.</summary>
    async Task<Run> ReadOnce(PluginInfo p, PluginItem item, Dictionary<string, string> args, PluginHistory past, PluginRich? before)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            var (code, output, err) = await Exec(p, item, args, Math.Max(5000, item.Seconds * 1000));
            err = Hide(p, item, err);
            Run Bad(string kind, string why) => new(kind, Hide(p, item, why), output, err, clock.Elapsed, null);
            if (code != 0)
                return OwnError(output) is { } said ? Bad("own", said) : err.Length > 0 ? Bad(PluginHealth.KindOf(err), err) : Bad("other", T("error ({0})", code));
            var v = Parse(output, p.Dir, past, before);
            return v.Error is { } why ? Bad(why, v.Sub ?? "") : new Run(null, "", output, err, clock.Elapsed, v);
        }
        catch (TimeoutException ex) { return new Run("slow", ex.Message, "", "", clock.Elapsed, null); }
        catch (Exception ex) { return new Run("other", ex.Message, "", "", clock.Elapsed, null); }
    }

    public async Task RunActionAsync(string? pluginId, string? itemId, Dictionary<string, string>? args, string? row = null)
    {
        var p = Find(pluginId) ?? throw new InvalidOperationException(T("There's no plugin '{0}'.", pluginId));
        if (!p.Enabled) throw new InvalidOperationException(T("The plugin '{0}' is turned off.", p.Name));
        var item = p.Actions.FirstOrDefault(a => a.Id == itemId) ?? throw new InvalidOperationException(T("The plugin '{0}' has no such action.", p.Name));
        if (_live.FirstOrDefault(l => l.Info.Id == p.Id) is { } live) { await live.RunAsync(item.Id, args); return; }
        if (Unset(p, item, args) is { } f) throw new InvalidOperationException(T("{0} is empty", f.Name));
        var (code, _, err) = await Exec(p, item, args, 30_000, row);
        if (code != 0) throw new InvalidOperationException(err.Length > 0 ? Hide(p, item, err) : T("exit code {0}", code));
    }

    static string Safe(string v) =>
        v.Replace("\"", "'").Replace("\r", " ").Replace("\n", " ").Replace("&", " ").Replace("|", " ").Replace("<", " ").Replace(">", " ").Replace("^", " ");

    static string Fill(string command, PluginItem item, Dictionary<string, string>? args, string? row)
    {
        var s = command;
        foreach (var f in item.Fields)
        {
            if (f.Secret) continue;
            s = s.Replace("{" + f.Id + "}", Safe(f.Read(args)));
        }
        // Satır adı dışarıdan gelebilir. Yüzde işareti kalırsa Windows onu değişken sanıp açar, o yüzden o da gider.
        if (row is not null) s = s.Replace("{row}", Safe(row).Replace("%", " "));
        return s;
    }

    async Task<(int Code, string Out, string Err)> Exec(PluginInfo p, PluginItem item, Dictionary<string, string>? args, int timeoutMs, string? row = null)
    {
        var psi = new ProcessStartInfo("cmd.exe", "/d /s /c \"" + Fill(item.Command, item, args, row) + "\"")
        {
            WorkingDirectory = p.Dir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        // Değerler komutta sadeleşir, burada harfi harfine durur; gizli anahtar yalnız buradan verilir
        foreach (var f in item.Fields.Where(f => f.Id.Length > 0)) psi.Environment[f.Variable] = f.Secret ? _keys.Get(p.Id, f.Id) ?? "" : f.Read(args).Replace("\0", "");
        // Satırın adı komutta sadeleşir, burada harfi harfine durur
        if (row is not null) psi.Environment["MYDECK_ROW"] = row;
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException(T("couldn't start the command"));
        var outTask = proc.StandardOutput.ReadToEndAsync();
        var errTask = proc.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(timeoutMs);
        try { await proc.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException(T("the command didn't finish in time"));
        }
        return (proc.ExitCode, (await outTask).Trim(), (await errTask).Trim());
    }

    public static string Key(PluginSpec s) =>
        $"{s.Plugin}|{s.Item}|{string.Join("&", (s.Args ?? new()).OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value))}";

    public PluginValue? Value(PluginSpec s) => _values.GetValueOrDefault(Key(s));

    /// <summary>Eklentinin verdiği zengin bilgi, kartın kendi satır, sınır ve grafik ayarları uygulanmış haliyle.</summary>
    public PluginRich? Rich(PluginValue? v, PluginSpec? s) =>
        v?.Rich is { } r ? s is { HasRich: true } ? r.For(s, _history.GetValueOrDefault(Key(s))) : r : null;

    /// <summary>Kartın değerini sırasını beklemeden yeniden okutur.</summary>
    public void ReadSoon(PluginSpec s) => _due[Key(s)] = DateTime.MinValue;

    /// <summary>Kullanıcı "yeniden dene" dedi: hemen okur, o arada kart denediğini söyler.</summary>
    public void Retry(PluginSpec s)
    {
        var key = Key(s);
        if (_health.GetValueOrDefault(key) is not { Misses: > 0 } h) { ReadSoon(s); return; }
        bool known; lock (_lock) known = _jobs.Any(j => j.Key == key);
        if (!known) return;
        h.Trying = true;
        ReadSoon(s);
        Tell(key);
    }

    /// <summary>Son okumalar üst üste olmadıysa doğru; eldeki değer artık güncel sayılmaz.</summary>
    public bool Down(PluginSpec s) => _health.GetValueOrDefault(Key(s))?.Down == true;

    /// <summary>Eklenti kuruldu, silindi, açıldı ya da kapandı: kartların hali değişmiş olabilir.</summary>
    public void TellAll()
    {
        Profile? profile; lock (_lock) profile = _profile;
        foreach (var key in (profile?.Pages.SelectMany(p => p.Tiles) ?? Enumerable.Empty<Tile>()).Where(t => t.Kind == "plugin" && t.Plugin is not null).Select(t => Key(t.Plugin!)).Distinct().ToList()) Tell(key);
    }

    void Tell(string key)
    {
        if (_health.GetValueOrDefault(key) is { } h) h.Shown = h.Stamp(DateTime.UtcNow);
        ValueChanged?.Invoke(key, _values.GetValueOrDefault(key));
    }

    /// <summary>Kart yolundaysa boş; değilse nasıl görüneceği.</summary>
    public PluginMood? Mood(Tile t)
    {
        if (t.Kind != "plugin" || t.Plugin is not { Plugin.Length: > 0 } s) return null;
        var p = Find(s.Plugin);
        if (p is { BuiltIn: true }) return null;
        PluginMood Fix(string title, string hint) => new("fail") { Title = title, Hint = hint, Icon = "EA86", Tone = "warn" };
        if (p is null) return Fix(T("Plugin not found"), T("It may have been removed"));
        if (!p.Enabled) return Fix(T("The plugin is turned off"), T("Turn it on in MyDeck's plugins window"));
        if (p.Data.FirstOrDefault(d => d.Id == s.Item) is not { } item) return Fix(T("Information not found"), T("The plugin doesn't offer it any more"));

        if (Unset(p, item, s.Args) is { } unset)
            return new PluginMood("fail")
            {
                Title = T("{0} is empty", unset.Name), Hint = T("Fill it in in the tile's settings on the computer"), HintShort = T("Set it on the computer"), Icon = "E713", Tone = "warn",
            };

        var key = Key(s);
        var (has, h, now) = (_values.ContainsKey(key), _health.GetValueOrDefault(key), DateTime.UtcNow);
        if (h is null or { Misses: 0 }) return has ? null : new PluginMood("wait") { Shape = _shapes.Get(key) };
        if (has && !h.Down) return null;
        var keep = s.Keep ?? PluginSpec.KeepNormally;
        if (has && keep != 0 && (keep < 0 || now - h.Since < TimeSpan.FromMinutes(keep)))
        {
            if (!h.Old(now)) return null;
            var (age, brief) = Ago(now - h.LastOk);
            return new PluginMood("old") { Age = age, AgeShort = brief, Busy = h.Trying, Raw = h.Why, Title = Reason(h, item, s).Title };
        }
        var (title, icon, tone) = Reason(h, item, s);
        // Kartın kendi işi varsa dokunuş onundur
        var tap = t.Action is null;
        return new PluginMood("fail")
        {
            Title = title, Icon = icon, Tone = tone, Tap = tap, Busy = h.Trying, Raw = h.Why,
            Hint = h.Trying ? T("Trying again") : tone == "warn" ? T("Fill it in in the tile's settings on the computer") : tap ? T("Tap to try again") : T("It will be tried again by itself"),
            HintShort = h.Trying ? null : tone == "warn" ? T("Set it on the computer") : T("Try again"),
        };
    }

    (string Title, string Icon, string Tone) Reason(PluginHealth h, PluginItem item, PluginSpec s)
    {
        // Boş bırakılan alan ancak okuma olmayınca suçlanır; bazı alanlar gerçekten boş kalabilir
        if (h.Kind != "own" && item.Fields.FirstOrDefault(f => f.Secret ? !HasKey(s.Plugin!, f.Id) : string.IsNullOrWhiteSpace(f.Default) && string.IsNullOrWhiteSpace(s.Args?.GetValueOrDefault(f.Id))) is { } f)
            return (T("{0} is empty", f.Name), "E713", "warn");
        return h.Kind switch
        {
            "net" => (T("Couldn't reach the server"), "F384", "bad"),
            "slow" => (T("No answer in time"), "E916", "bad"),
            "broken" => (T("Couldn't understand the plugin's answer"), "E7BA", "bad"),
            "own" => (h.Why.Length > 70 ? h.Why[..69] + "…" : h.Why, "E7BA", "bad"),
            _ => (T("Couldn't get the information"), "E7BA", "bad"),
        };
    }

    static (string Long, string Short) Ago(TimeSpan t)
    {
        var m = Math.Max(1, (int)t.TotalMinutes);
        return m < 60 ? (T("{0} min ago", m), T("{0} min", m)) : m < 48 * 60 ? (T("{0} h ago", m / 60), T("{0} h", m / 60)) : (T("{0} days ago", m / 1440), T("{0} days", m / 1440));
    }

    public PluginItem? DataItem(PluginSpec? s) => Find(s?.Plugin)?.Data.FirstOrDefault(d => d.Id == s?.Item);

    public void SetJobs(Profile profile)
    {
        var jobs = new List<(string, PluginInfo, PluginItem, Dictionary<string, string>)>();
        var seen = new HashSet<string>();
        foreach (var t in profile.Pages.SelectMany(p => p.Tiles).Where(t => t.UsesPluginData && t.Plugin is not null))
        {
            var key = Key(t.Plugin!);
            if (!seen.Add(key)) continue;
            var p = Find(t.Plugin!.Plugin);
            var item = p?.Data.FirstOrDefault(d => d.Id == t.Plugin.Item);
            if (p is null || item is null || !p.Enabled || p.BuiltIn) continue;
            jobs.Add((key, p, item, t.Plugin.Args ?? new()));
        }
        lock (_lock) { _jobs = jobs; _profile = profile; }
        seen.UnionWith(_trials.Keys);
        foreach (var gone in _history.Keys.Where(k => !seen.Contains(k)).ToList()) _history.TryRemove(gone, out _);
        foreach (var gone in _health.Keys.Where(k => !seen.Contains(k)).ToList()) _health.TryRemove(gone, out _);
        _shapes.Keep(seen);
        foreach (var live in _live) ReadLive(live);
        foreach (var j in jobs) _due.TryAdd(j.Item1, DateTime.MinValue);
    }

    async Task Loop()
    {
        while (!_cts.IsCancellationRequested)
        {
            List<(string Key, PluginInfo P, PluginItem Item, Dictionary<string, string> Args)> jobs;
            lock (_lock) jobs = _jobs;
            var now = DateTime.UtcNow;
            foreach (var j in jobs)
            {
                // "3 dk önce" yazısı ilerlesin, süresi dolan kart hataya geçsin
                if (_health.GetValueOrDefault(j.Key) is { Misses: > 0 } sick && sick.Shown != sick.Stamp(now)) Tell(j.Key);
                if (_due.GetValueOrDefault(j.Key) > now || _running.ContainsKey(j.Key)) continue;
                if (Unset(j.P, j.Item, j.Args) is not null) continue;
                _due[j.Key] = now.AddSeconds(Math.Max(2, j.Item.Seconds));
                _running[j.Key] = true;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var turn = _keyTurn;
                        var old = _values.GetValueOrDefault(j.Key);
                        var run = await ReadOnce(j.P, j.Item, j.Args, _history.GetOrAdd(j.Key, _ => new()), old?.Rich);
                        if (turn != _keyTurn && j.Item.Fields.Any(f => f.Secret)) { _due[j.Key] = DateTime.MinValue; return; }
                        if (!run.Ok) { Missed(j.Key, j.Item, run.Kind!, run.Why); return; }
                        var v = run.Value!;
                        var sick = _health.TryGetValue(j.Key, out var h) && h.Misses > 0;
                        _health[j.Key] = new PluginHealth { LastOk = DateTime.UtcNow };
                        _values[j.Key] = v;
                        _shapes.Put(j.Key, v.Rich?.Layout ?? "number");
                        if (sick || old is null || old with { At = v.At } != v) ValueChanged?.Invoke(j.Key, v);
                    }
                    catch (Exception ex) { Missed(j.Key, j.Item, "other", ex.Message); }
                    finally { _running.TryRemove(j.Key, out _); }
                });
            }
            try { await Task.Delay(500, _cts.Token); } catch (OperationCanceledException) { break; }
        }
    }

    // Son iyi değer yerinde durur; ne zaman eskidiğine kart karar verir
    void Missed(string key, PluginItem item, string kind, string why)
    {
        // Okunamayan tur grafikte boşluk olarak kalır
        if (_history.GetValueOrDefault(key) is { Any: true } past) past.Add(null);
        var now = DateTime.UtcNow;
        var h = _health.GetOrAdd(key, _ => new());
        if (h.Misses++ == 0) h.Since = now;
        (h.Kind, h.Trying) = (kind, false);
        why = why.Trim();
        h.Why = why.Length > 400 ? why[..399] + "…" : why;
        // Seyrek okunan kart bir aksama yüzünden saatlerce eski kalmasın
        _due[key] = now.AddSeconds(Math.Clamp(item.Seconds, 2, h.Misses == 1 ? 30 : 300));
        Tell(key);
    }

    /// <summary>Eklentinin kendi hata yazısı: çıktının son satırı {"error":"..."} ise.</summary>
    static string? OwnError(string output)
    {
        var line = output.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? "";
        if (!line.StartsWith('{')) return null;
        try { return OwnError(JsonNode.Parse(line)!.AsObject()); } catch { return null; }
    }

    static string? OwnError(JsonObject o) => o["error"] is JsonValue e && e.TryGetValue<string>(out var s) && s.Trim() is { Length: > 0 } text ? text : null;

    public static PluginValue Parse(string output, string dir, PluginHistory history, PluginRich? before)
    {
        var line = output.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? "";
        if (line.StartsWith("{"))
            try
            {
                var o = JsonNode.Parse(line)!.AsObject();
                if (OwnError(o) is { } said) return new PluginValue("—", said, "#FF3D5A", null, DateTime.Now) { Error = "own" };
                var rich = PluginRich.Parse(o, dir, history, before);
                var plain = rich?.Plain() ?? ("", null);
                if (rich is null && o["layout"] is not null && o["value"] is null) plain = ("—", T("This tile needs a newer MyDeck"));
                double? pct = null;
                JsonNode? Get(string en, string old) => o[en] ?? o[old];
                if (Get("percent", "yuzde") is JsonValue pv && pv.TryGetValue<double>(out var d)) pct = Math.Clamp(d, 0, 1);
                return new PluginValue(Get("value", "deger")?.ToString() ?? plain.Item1, Get("sub", "alt")?.ToString() ?? plain.Item2, Get("color", "renk")?.ToString(), pct, DateTime.Now,
                    o["on"] is JsonValue ov && ov.TryGetValue<bool>(out var on) ? on : null, rich);
            }
            catch (InvalidDataException ex) { return new PluginValue("—", ex.Message, "#FF3D5A", null, DateTime.Now) { Error = "broken" }; }
            // Yarım kalmış ya da bozuk cevap; kartta ham haliyle görünmesin
            catch (JsonException ex) when (line.StartsWith("{\"")) { return new PluginValue("—", ex.Message, "#FF3D5A", null, DateTime.Now) { Error = "broken" }; }
            catch { }
        return new PluginValue(line.Length > 60 ? line[..60] : line, null, null, null, DateTime.Now);
    }

    /// <summary>Kartın tablete giden bilgisi; kartın hali "m" içinde.</summary>
    public JsonObject? ValueJson(Tile t)
    {
        var (v, m) = (t.Plugin is null ? null : Value(t.Plugin), Mood(t));
        // Hali bilmeyen eski tablet uygulaması yalnız değeri görür
        if (m?.Kind == "wait") return new() { ["v"] = "…", ["m"] = m.ToJson() };
        if (m?.Kind == "fail") return new() { ["v"] = "—", ["sub"] = m.Title, ["c"] = "#FF3D5A", ["m"] = m.ToJson() };
        return v is null ? null : new()
        {
            ["v"] = v.Value, ["sub"] = v.Sub, ["c"] = v.Color, ["p"] = v.Percent, ["r"] = Rich(v, t.Plugin)?.ToJson(), ["m"] = m?.ToJson(),
        };
    }

    public void Dispose() => _cts.Cancel();
}
