using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MyDeck.Server.Core;

public enum FeedbackKind { Bug, Idea, Other }

public enum FeedbackResult { Sent, Queued, Failed }

public sealed record FeedbackItem(FeedbackKind Kind, string Message, string? Email, Dictionary<string, string> Details, string? Log, bool Technical, string Language, DateTime Time, byte[]? Image = null);

public static class Feedback
{
    // Discord kanalının adresi, şifreli. Kod herkese açık olduğu için bu yalnız botların göz ucuyla bulmasını önler.
    const string Hook = "1UyFsc3Y5DQupRY1cNETnECsXYcFrbk7Xqy9B3HnVtB6CVP+ZBlZ3/+CvRz7+CAri+fyND9oM8nIn5uTctiQijernCP88O0vMxIUtkef7WHv9w47kNR6Ee5za6kdh7zUQ9nwR1p50YUFdooMl1iZifyknmXp6VFnK8lXcYPFw2Ne7MUahxW52R3gY+Hj3PkTXZ1Pv4s=";

    public const int MaxLength = 1500;
    const int HourlyLimit = 5;
    static readonly TimeSpan MinGap = TimeSpan.FromSeconds(30);

    const int ImageSide = 1920, ImageBytes = 7 * 1024 * 1024, MaxPending = 10;

    static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };
    static readonly SemaphoreSlim Gate = new(1, 1);
    static readonly Queue<string> Events = new();
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    sealed class State
    {
        public string Id { get; set; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(2)).ToLowerInvariant();
        public List<DateTime> Sent { get; set; } = new();
        public List<FeedbackItem> Pending { get; set; } = new();
    }

    static string? _folder;
    static State? _state;
    static State Current => _state ??= Load();
    static string FilePath => Path.Combine(_folder ?? Path.GetTempPath(), "feedback.json");

    public static void Init(string configDir) => _folder = configDir;

    public static string OsName
    {
        get
        {
            var build = Environment.OSVersion.Version.Build;
            return $"Windows {(build >= 22000 ? 11 : 10)} ({build}, {RuntimeInformation.OSArchitecture})";
        }
    }

    public static void Note(string text)
    {
        lock (Events)
        {
            Events.Enqueue($"{DateTime.Now:HH:mm:ss} {text}");
            while (Events.Count > 12) Events.Dequeue();
        }
    }

    public static string RecentEvents()
    {
        lock (Events) return string.Join("\n", Events);
    }

    public static bool CanSend(out TimeSpan wait)
    {
        var now = DateTime.UtcNow;
        var sent = Current.Sent;
        sent.RemoveAll(t => now - t > TimeSpan.FromHours(1));
        wait = TimeSpan.Zero;
        if (sent.Count > 0 && now - sent[^1] < MinGap) wait = MinGap - (now - sent[^1]);
        else if (sent.Count >= HourlyLimit) wait = sent[0].AddHours(1) - now;
        return wait <= TimeSpan.Zero;
    }

    public static async Task<FeedbackResult> Submit(FeedbackItem item)
    {
        await Gate.WaitAsync();
        try
        {
            Current.Sent.Add(DateTime.UtcNow);
            var result = await Post(item);
            if (result == Delivery.Retry)
            {
                if (Current.Pending.Count >= MaxPending) { Save(); return FeedbackResult.Failed; }
                Current.Pending.Add(item);
                Save();
                return FeedbackResult.Queued;
            }
            Save();
            return result == Delivery.Sent ? FeedbackResult.Sent : FeedbackResult.Failed;
        }
        finally { Gate.Release(); }
    }

    public static async Task Flush()
    {
        await Gate.WaitAsync();
        try
        {
            while (Current.Pending.Count > 0)
            {
                if (await Post(Current.Pending[0]) == Delivery.Retry) break;
                Current.Pending.RemoveAt(0);
                Save();
            }
        }
        finally { Gate.Release(); }
    }

    enum Delivery { Sent, Retry, Rejected }

    static async Task<Delivery> Post(FeedbackItem item)
    {
        try
        {
            using HttpContent content = item.Image is null
                ? new StringContent(Payload(item).ToJsonString(), Encoding.UTF8, "application/json")
                : new MultipartFormDataContent { { new StringContent(Payload(item).ToJsonString(), Encoding.UTF8, "application/json"), "payload_json" }, { Picture(item.Image), "files[0]", PictureName(item.Image) } };
            // Yavaş bağlantıda resim daha uzun sürer
            using var time = new CancellationTokenSource(TimeSpan.FromSeconds(item.Image is null ? 15 : 60));
            using var response = await Http.PostAsync(Url(), content, time.Token);
            var code = (int)response.StatusCode;
            if (response.IsSuccessStatusCode) return Delivery.Sent;
            return code == 429 || code >= 500 ? Delivery.Retry : Delivery.Rejected;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return Delivery.Retry;
        }
    }

    static string Url()
    {
        if (_test is not null) return _test;
        var all = Convert.FromBase64String(Hook);
        var plain = new byte[all.Length - 28];
        using var aes = new AesGcm(SHA256.HashData(Encoding.UTF8.GetBytes("MyDeck.Server.Core.Feedback/1")), 16);
        aes.Decrypt(all.AsSpan(0, 12), all.AsSpan(28), all.AsSpan(12, 16), plain);
        return Encoding.UTF8.GetString(plain);
    }

    // Denemeler gerçek kanala düşmesin
    static string? _test = null;

    static bool IsPng(byte[] b) => b.Length > 4 && b[0] == 0x89 && b[1] == 0x50;
    static string PictureName(byte[] b) => IsPng(b) ? "resim.png" : "resim.jpg";

    static ByteArrayContent Picture(byte[] b)
    {
        var c = new ByteArrayContent(b);
        c.Headers.ContentType = new MediaTypeHeaderValue(IsPng(b) ? "image/png" : "image/jpeg");
        return c;
    }

    /// <summary>Resmi göndermeye hazırlar: küçültür ve yeniden kaydeder, böylece çekildiği yer gibi gizli bilgiler gitmez.</summary>
    public static byte[] Prepare(Image src)
    {
        // Telefon fotoğrafı yan yatmasın
        if (src.PropertyIdList.Contains(0x112) && src.GetPropertyItem(0x112)?.Value?[0] is { } turn)
            src.RotateFlip(turn switch { 3 => RotateFlipType.Rotate180FlipNone, 6 => RotateFlipType.Rotate90FlipNone, 8 => RotateFlipType.Rotate270FlipNone, _ => RotateFlipType.RotateNoneFlipNone });
        var k = Math.Min(1.0, (double)ImageSide / Math.Max(src.Width, src.Height));
        using var made = new Bitmap(Math.Max(1, (int)(src.Width * k)), Math.Max(1, (int)(src.Height * k)), PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(made))
        {
            g.Clear(Color.White);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(src, new Rectangle(0, 0, made.Width, made.Height));
        }
        using var png = new MemoryStream();
        made.Save(png, ImageFormat.Png);
        if (png.Length <= ImageBytes) return png.ToArray();
        using var jpg = new MemoryStream();
        using var prm = new EncoderParameters(1);
        prm.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 85L);
        made.Save(jpg, ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid), prm);
        return jpg.ToArray();
    }

    static JsonObject Payload(FeedbackItem item)
    {
        var (title, color) = item.Kind switch
        {
            FeedbackKind.Bug => ("🐞 Hata bildirimi", 0xF2555A),
            FeedbackKind.Idea => ("💡 Öneri", 0xF0B232),
            _ => ("💬 Diğer", 0x80848E),
        };
        var fields = new JsonArray();
        void Add(string name, string? value, bool inline = true)
        {
            if (!string.IsNullOrWhiteSpace(value))
                fields.Add(new JsonObject { ["name"] = name, ["value"] = Clip(value, 1000), ["inline"] = inline });
        }
        Add("Yanıt için", item.Email);
        foreach (var (name, value) in item.Details) Add(name, value);
        if (!string.IsNullOrWhiteSpace(item.Log)) Add("Son olaylar", $"```\n{Clip(item.Log, 900)}\n```", false);
        var footer = $"Dil: {item.Language} · Kimlik #{Current.Id}";
        if (!item.Technical) footer += " · Teknik bilgi eklenmedi";
        var embed = new JsonObject
        {
            ["title"] = title,
            ["description"] = Clip(item.Message, MaxLength),
            ["color"] = color,
            ["fields"] = fields,
            ["footer"] = new JsonObject { ["text"] = footer },
            ["timestamp"] = item.Time.ToUniversalTime().ToString("o"),
        };
        if (item.Image is { } img) embed["image"] = new JsonObject { ["url"] = "attachment://" + PictureName(img) };
        return new JsonObject
        {
            ["username"] = "MyDeck",
            ["embeds"] = new JsonArray(embed),
            ["allowed_mentions"] = new JsonObject { ["parse"] = new JsonArray() },
        };
    }

    static string Clip(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    static State Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<State>(File.ReadAllText(FilePath)) ?? new State();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return new State();
    }

    static void Save()
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(Current, Options)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DirectoryNotFoundException) { }
    }
}
