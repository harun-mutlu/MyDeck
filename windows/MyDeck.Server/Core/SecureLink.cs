using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace MyDeck.Server.Core;

// Bilgisayarın kendine özel kimliği. Tablet eşleşirken bunun parmak izini aklında tutar,
// sonraki bağlantılarda başka bir kimlikle karşılaşırsa konuşmaz.
public sealed class Identity : IDisposable
{
    readonly X509Certificate2 _cert;
    public byte[] Fingerprint { get; }
    public SslServerAuthenticationOptions Tls { get; }

    Identity(X509Certificate2 cert)
    {
        _cert = cert;
        Fingerprint = SHA256.HashData(cert.RawData);
        Tls = new SslServerAuthenticationOptions
        {
            ServerCertificateContext = SslStreamCertificateContext.Create(cert, null, offline: true),
            // Android 5.1'den bugüne bütün tabletlerin ve Windows 10'un ortak dili.
            EnabledSslProtocols = SslProtocols.Tls12,
            ClientCertificateRequired = false,
            AllowRenegotiation = false,
        };
    }

    public static Identity LoadOrCreate(string configDir, Action<string> warn)
    {
        var path = Path.Combine(configDir, "identity.bin");
        if (File.Exists(path))
        {
            try { return new Identity(Open(Dpapi.Unprotect(File.ReadAllBytes(path)))); }
            catch (CryptographicException)
            {
                // Dosya bozulmuş ya da başka bir Windows hesabından kopyalanmış; açılamaz.
                File.Move(path, path + ".old", true);
                warn(T("This computer's identity couldn't be read, so a new one was created. Tablets need to pair again."));
            }
        }
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest("CN=MyDeck", key, HashAlgorithmName.SHA256);
        using var made = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(50));
        var pfx = made.Export(X509ContentType.Pkcs12);
        var tmp = path + ".part";
        File.WriteAllBytes(tmp, Dpapi.Protect(pfx));
        File.Move(tmp, path, true);
        return new Identity(Open(pfx));
    }

    static X509Certificate2 Open(byte[] pfx) => X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.UserKeySet);

    public void Dispose() => _cert.Dispose();
}

public static class Pairing
{
    // İki ekranda görünen kod. Android'deki SecureLink.code ile aynı hesabı yapmalı.
    public static string Code(byte[] fingerprint, byte[] tabletNonce, byte[] pcNonce)
    {
        var h = SHA256.HashData([.. Encoding.ASCII.GetBytes("mydeck-pair-1"), .. fingerprint, .. tabletNonce, .. pcNonce]);
        var n = (uint)(h[0] << 24 | h[1] << 16 | h[2] << 8 | h[3]);
        return (n % 1_000_000).ToString("D6");
    }

    public static byte[]? Bytes32(string? hex)
    {
        if (hex is not { Length: 64 }) return null;
        try { return Convert.FromHexString(hex); } catch (FormatException) { return null; }
    }
}

// Eşleşmiş tabletler. Anahtarın kendisi değil, özeti saklanır.
public sealed class TabletStore(string configDir)
{
    public sealed record Entry(string Name, string Key);

    readonly string _path = Path.Combine(configDir, "tablets.json");
    readonly object _lock = new();

    Dictionary<string, Entry> Load()
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(_path)) ?? new(); }
        catch { return new(); }
    }

    static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    public bool Check(string id, string? key)
    {
        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(key)) return false;
        lock (_lock)
            return Load().TryGetValue(id, out var e)
                && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(e.Key), Encoding.ASCII.GetBytes(Hash(key)));
    }

    public string Add(string id, string name)
    {
        var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        lock (_lock)
        {
            var all = Load();
            all[id] = new Entry(name, Hash(key));
            var tmp = _path + ".part";
            File.WriteAllText(tmp, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, _path, true);
        }
        return key;
    }
}

// Satır satır okur. Sınırı aşan satırda bağlantıyı keser; yoksa ağdaki biri belleği doldurabilirdi.
public sealed class LineReader(Stream stream, int max = 256 * 1024)
{
    readonly byte[] _buf = new byte[8192];
    int _pos, _len;

    public async Task<string?> ReadLineAsync(CancellationToken ct)
    {
        using var line = new MemoryStream();
        while (true)
        {
            if (_pos == _len)
            {
                _pos = 0;
                _len = await stream.ReadAsync(_buf, ct);
                if (_len == 0) return null;
            }
            var nl = Array.IndexOf(_buf, (byte)'\n', _pos, _len - _pos);
            var end = nl < 0 ? _len : nl;
            line.Write(_buf, _pos, end - _pos);
            _pos = nl < 0 ? _len : nl + 1;
            if (line.Length > max) throw new IOException("line too long");
            if (nl >= 0) return Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)line.Length).TrimEnd('\r');
        }
    }
}
