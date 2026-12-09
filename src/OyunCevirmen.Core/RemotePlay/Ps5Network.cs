// Kayıt ve keşif akışı chiaki-ng'nin lib/src/regist.c ve lib/src/discovery.c dosyalarından C#'a taşınmıştır.
// Copyright (C) chiaki-ng katkıcıları. Lisans: GNU AGPL 3.0 (LicenseRef-AGPL-3.0-only-OpenSSL).
// Kaynak: https://github.com/chiaki-ng/chiaki-ng

using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace OyunCevirmen.Core.RemotePlay;

/// <summary>Remote Play ile ilgili, kullanıcıya gösterilebilecek Türkçe hata.</summary>
public sealed class RemotePlayException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Ağda bulunan konsol.</summary>
public sealed record DiscoveredConsole(string Address, string Name, string Type, string Id, bool Awake, string? RunningApp, string? RunningAppId = null)
{
    public bool IsPs5 => Type.Equals("PS5", StringComparison.OrdinalIgnoreCase);
}

/// <summary>PIN ile eşleştirilmiş konsol: yayını başlatmak için gereken bilgiler.</summary>
public sealed record RegisteredConsole(string Host, string Nickname, string RegistKey, byte[] Morning, string Mac, int KeyType)
{
    /// <summary>chiaki-ng'nin --morning seçeneği base64 bekler.</summary>
    public string MorningBase64 => Convert.ToBase64String(Morning);
}

/// <summary>PS5'i yerel ağda bulur ve uyku modundan uyandırır (chiaki discovery).</summary>
public static class Ps5Discovery
{
    public const int Port = 9302;
    private const string ProtocolVersion = "00030010";

    /// <summary>Ağa "SRCH" yayını yapar, süre dolana kadar gelen yanıtları toplar.</summary>
    public static async Task<IReadOnlyList<DiscoveredConsole>> SearchAsync(TimeSpan duration, string? directHost = null, CancellationToken ct = default)
    {
        using var udp = Bind();
        udp.EnableBroadcast = true;
        var packet = Encoding.ASCII.GetBytes($"SRCH * HTTP/1.1\ndevice-discovery-protocol-version:{ProtocolVersion}\n\0");
        var targets = new List<IPAddress> { IPAddress.Broadcast };
        targets.AddRange(SubnetBroadcasts());
        if (directHost is { Length: > 0 } && IPAddress.TryParse(directHost, out var ip)) targets.Add(ip);

        var found = new Dictionary<string, DiscoveredConsole>();
        var end = DateTime.UtcNow + duration;
        var nextSend = DateTime.MinValue;
        while (DateTime.UtcNow < end)
        {
            ct.ThrowIfCancellationRequested();
            if (DateTime.UtcNow >= nextSend)
            {
                foreach (var t in targets.Distinct())
                    try { await udp.SendAsync(packet, new IPEndPoint(t, Port), ct); } catch (SocketException) { }
                nextSend = DateTime.UtcNow.AddMilliseconds(700);
            }
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
            wait.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(50, Math.Min(700, (end - DateTime.UtcNow).TotalMilliseconds))));
            try
            {
                var r = await udp.ReceiveAsync(wait.Token);
                if (Parse(r.Buffer, r.RemoteEndPoint.Address.ToString()) is { } c) found[c.Address] = c;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            catch (SocketException) { }
        }
        return found.Values.OrderByDescending(c => c.IsPs5).ThenBy(c => c.Name).ToList();
    }

    /// <summary>Konsolu uyandırır. Kayıt anahtarı 8 karakterlik onaltılı metindir.</summary>
    public static async Task WakeAsync(string host, string registKey, CancellationToken ct = default)
    {
        if (!ulong.TryParse(registKey.TrimEnd('\0'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var credential))
            throw new RemotePlayException("Kayıt anahtarı geçersiz; PS5'i yeniden eşleştirin.");
        using var udp = Bind();
        var packet = Encoding.ASCII.GetBytes(
            "WAKEUP * HTTP/1.1\nclient-type:vr\nauth-type:R\nmodel:w\napp-type:r\n" +
            $"user-credential:{credential}\ndevice-discovery-protocol-version:{ProtocolVersion}\n\0");
        await udp.SendAsync(packet, new IPEndPoint(IPAddress.Parse(host), Port), ct);
    }

    internal static DiscoveredConsole? Parse(byte[] data, string address)
    {
        var text = Encoding.UTF8.GetString(data).TrimEnd('\0');
        var lines = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0 || !lines[0].StartsWith("HTTP/", StringComparison.Ordinal)) return null;
        var status = lines[0].Split(' ', 3);
        int code = status.Length > 1 && int.TryParse(status[1], out var c) ? c : 0;
        var h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in lines.Skip(1))
        {
            int i = l.IndexOf(':');
            if (i > 0) h[l[..i].Trim()] = l[(i + 1)..].Trim();
        }
        if (!h.TryGetValue("host-type", out var type)) return null;
        return new DiscoveredConsole(address, h.GetValueOrDefault("host-name") ?? type, type,
            h.GetValueOrDefault("host-id") ?? "", code == 200, h.GetValueOrDefault("running-app-name"),
            h.GetValueOrDefault("running-app-titleid"));
    }

    private static UdpClient Bind()
    {
        // chiaki gibi önce 9303-9319 arasındaki yerel kapıları dener; doluysa rastgele.
        for (int p = 9303; p <= 9319; p++)
        {
            try { return new UdpClient(new IPEndPoint(IPAddress.Any, p)); }
            catch (SocketException) { }
        }
        return new UdpClient(new IPEndPoint(IPAddress.Any, 0));
    }

    private static IEnumerable<IPAddress> SubnetBroadcasts()
    {
        NetworkInterface[] nics;
        try { nics = NetworkInterface.GetAllNetworkInterfaces(); }
        catch (NetworkInformationException) { yield break; }
        foreach (var nic in nics)
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            foreach (var ua in nic.GetIPProperties().UnicastAddresses)
            {
                if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask is null) continue;
                var a = ua.Address.GetAddressBytes();
                var m = ua.IPv4Mask.GetAddressBytes();
                var b = new byte[4];
                for (int i = 0; i < 4; i++) b[i] = (byte)(a[i] | ~m[i]);
                yield return new IPAddress(b);
            }
        }
    }
}

/// <summary>
/// PS5'e bu bilgisayarı Remote Play aygıtı olarak kaydeder (PS5: Ayarlar &gt; Sistem &gt; Uzaktan Oynatma &gt; Aygıtı
/// Eşle ekranındaki 8 haneli kodla). Sonuçtaki kayıt anahtarı ve "morning" anahtarı yayın için saklanır.
/// </summary>
public static class Ps5Registration
{
    public const int Port = 9295;
    private const string ClientType = "dabfa2ec873de5839bee8d3f4c0239c4282c07c25c6077a2931afcf0adc0d34f";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    public static async Task<RegisteredConsole> RegisterAsync(string host, byte[] psnAccountId, uint pin, CancellationToken ct = default, Action<string>? log = null)
    {
        log ??= _ => { };
        if (psnAccountId.Length != 8) throw new ArgumentException("PSN hesap kimliği 8 bayt olmalı", nameof(psnAccountId));
        if (!IPAddress.TryParse(host, out var ip)) throw new RemotePlayException("PS5 adresi geçersiz.");

        var ambassador = RandomNumberGenerator.GetBytes(RpCrypt.KeySize);
        var (payload, crypt) = BuildPayload(ambassador, psnAccountId, pin);
        var header = BuildHeader(payload.Length);

        log($"Eşleştirme: {host} adresine arama gönderiliyor");
        var responder = await SearchAsync(ip, ct);
        log($"Eşleştirme: PS5 yanıt verdi ({responder}), istek gönderiliyor");
        await Task.Delay(100, ct); // konsol isteği hemen kabul etmiyor

        using var tcp = new TcpClient(responder.AddressFamily);
        using (var connect = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            connect.CancelAfter(Timeout);
            try { await tcp.ConnectAsync(responder, Port, connect.Token); }
            catch (Exception e) when (e is OperationCanceledException or SocketException && !ct.IsCancellationRequested)
            {
                throw new RemotePlayException("PS5'e bağlanılamadı. Bilgisayar ile PS5 aynı ağda mı?", e);
            }
        }
        var stream = tcp.GetStream();
        await stream.WriteAsync(header, ct);
        await stream.WriteAsync(payload, ct);

        var response = await ReadResponseAsync(stream, ct);
        var reason = response.Headers.GetValueOrDefault("RP-Application-Reason");
        log($"Eşleştirme: PS5 yanıtı HTTP {response.Code}{(reason is null ? "" : ", neden " + reason)}, gövde {response.Body.Length} bayt");
        if (response.Code != 200)
        {
            uint r = reason is not null && uint.TryParse(reason.Replace("0x", ""), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rr) ? rr : 0;
            throw new RemotePlayException(r switch
            {
                0x80108b09 => "PS5 kodu kabul etmedi. Ya kod yanlış/eski (yeni kodu girin) ya da uygulamada giriş yaptığınız Sony hesabı, PS5'te Aygıtı Eşle ekranını açtığınız hesap değil.",
                0x80108b02 => "PS5 bu PSN hesabını tanımadı. Uygulamada giriş yaptığınız Sony hesabı PS5'te kayıtlı kullanıcı olmalı ve Aygıtı Eşle ekranı o hesapla açılmalı.",
                0x80108b10 => "PS5'te Uzaktan Oynatma şu an başka bir aygıtta kullanılıyor.",
                _ => $"PS5 eşleştirmeyi reddetti (HTTP {response.Code}{(r != 0 ? $", neden 0x{r:x}" : "")})."
            });
        }

        var body = crypt.Decrypt(0, response.Body);
        var keys = Encoding.UTF8.GetString(body).Split((char)10).Select(l => l.Split(':', 2)[0].Trim()).Where(k => k.Length is > 0 and < 40);
        log("Eşleştirme: yanıttaki alanlar: " + string.Join(", ", keys));
        return ParseResult(host, body);
    }

    internal static (byte[] Payload, RpCrypt Crypt) BuildPayload(byte[] ambassador, byte[] psnAccountId, uint pin)
    {
        const int innerOff = 0x1e0;
        var buf = new byte[innerOff];
        Array.Fill(buf, (byte)'A'); // rastgele de olabilir
        int key0Off = buf[0x18D] & 0x1F;
        int key1Off = buf[0] >> 3;
        var crypt = RpCrypt.ForRegistPs5(ambassador, key0Off, pin);
        var aeropause = RpCrypt.AeropausePs5(key1Off, crypt.Ambassador);
        Array.Copy(aeropause, 8, buf, 0xc7, 8);
        Array.Copy(aeropause, 0, buf, 0x191, 8);
        var inner = Encoding.ASCII.GetBytes($"Client-Type: {ClientType}\r\nNp-AccountId: {Convert.ToBase64String(psnAccountId)}\r\n");
        var enc = crypt.Encrypt(0, inner);
        return ([.. buf, .. enc], crypt);
    }

    internal static byte[] BuildHeader(int payloadSize) => Encoding.ASCII.GetBytes(
        "POST /sie/ps5/rp/sess/rgst HTTP/1.1\r\n HTTP/1.1\r\n" +
        "HOST: 10.0.2.15\r\n" +
        "User-Agent: remoteplay Windows\r\n" +
        "Connection: close\r\n" +
        $"Content-Length: {payloadSize}\r\n" +
        "RP-Version: 1.0\r\n\r\n");

    /// <summary>"SRC3" gönderip "RES3" bekler; konsol eşleştirme ekranında değilse yanıt gelmez.</summary>
    private static async Task<IPAddress> SearchAsync(IPAddress ip, CancellationToken ct)
    {
        using var udp = new UdpClient(ip.AddressFamily);
        udp.Connect(ip, Port);
        await udp.SendAsync(Encoding.ASCII.GetBytes("SRC3\0"), ct);
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
        wait.CancelAfter(Timeout);
        try
        {
            while (true)
            {
                var r = await udp.ReceiveAsync(wait.Token);
                if (r.Buffer.Length >= 4 && Encoding.ASCII.GetString(r.Buffer, 0, 4) == "RES3") return r.RemoteEndPoint.Address;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new RemotePlayException("PS5 yanıt vermedi. PS5'te Ayarlar > Sistem > Uzaktan Oynatma > Aygıtı Eşle ekranı açık kalmalı.");
        }
        catch (SocketException e)
        {
            throw new RemotePlayException("PS5 eşleştirme isteğini reddetti. Aygıtı Eşle ekranını (kodun göründüğü ekran) açık tutun.", e);
        }
    }

    private sealed record HttpResult(int Code, Dictionary<string, string> Headers, byte[] Body);

    private static async Task<HttpResult> ReadResponseAsync(NetworkStream stream, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        var buf = new List<byte>(1500);
        var chunk = new byte[1500];
        int headerEnd = -1;
        try
        {
            while (headerEnd < 0)
            {
                int n = await stream.ReadAsync(chunk, timeout.Token);
                if (n <= 0) throw new RemotePlayException("PS5 bağlantıyı yanıt vermeden kapattı.");
                buf.AddRange(chunk.AsSpan(0, n));
                headerEnd = IndexOf(buf, "\r\n\r\n"u8);
            }
            var headerText = Encoding.ASCII.GetString(buf.GetRange(0, headerEnd).ToArray());
            var lines = headerText.Split("\r\n");
            var parts = lines[0].Split(' ', 3);
            int code = parts.Length > 1 && int.TryParse(parts[1], out var c) ? c : 0;
            var headers = ParseHeaders(lines.Skip(1));
            int bodyStart = headerEnd + 4;
            int length = headers.TryGetValue("Content-Length", out var cl) && int.TryParse(cl, out var l) ? l : 0;
            if (code == 200 && length <= 0) throw new RemotePlayException("PS5'in yanıtı eksik geldi.");
            while (buf.Count - bodyStart < length)
            {
                int n = await stream.ReadAsync(chunk, timeout.Token);
                if (n <= 0) break;
                buf.AddRange(chunk.AsSpan(0, n));
            }
            var body = buf.Skip(bodyStart).Take(length).ToArray();
            return new HttpResult(code, headers, body);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new RemotePlayException("PS5'ten yanıt gelmedi (zaman aşımı).");
        }
    }

    internal static RegisteredConsole ParseResult(string host, byte[] body)
    {
        var text = Encoding.UTF8.GetString(body);
        var h = ParseHeaders(text.Split("\r\n"));
        if (!h.TryGetValue("PS5-RegistKey", out var registHex) || !TryHex(registHex, out var registBytes))
            throw new RemotePlayException("PS5'in yanıtında kayıt anahtarı yok.");
        if (!h.TryGetValue("RP-Key", out var keyHex) || !TryHex(keyHex, out var morning) || morning.Length != 16)
            throw new RemotePlayException("PS5'in yanıtında oturum anahtarı yok.");
        if (!h.TryGetValue("PS5-Mac", out var mac) || !TryHex(mac, out var macBytes) || macBytes.Length != 6)
            throw new RemotePlayException("PS5'in yanıtında MAC adresi yok.");
        int keyType = h.TryGetValue("RP-KeyType", out var kt) && int.TryParse(kt, out var k) ? k : 0;
        var registKey = Encoding.ASCII.GetString(registBytes).TrimEnd('\0');
        return new RegisteredConsole(host, h.GetValueOrDefault("PS5-Nickname") ?? "PS5", registKey, morning, Convert.ToHexString(macBytes), keyType);
    }

    private static Dictionary<string, string> ParseHeaders(IEnumerable<string> lines)
    {
        var h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in lines)
        {
            int i = l.IndexOf(':');
            if (i > 0) h[l[..i].Trim()] = l[(i + 1)..].Trim().TrimEnd('\0');
        }
        return h;
    }

    private static bool TryHex(string s, out byte[] bytes)
    {
        try { bytes = Convert.FromHexString(s.Trim()); return true; }
        catch (FormatException) { bytes = []; return false; }
    }

    private static int IndexOf(List<byte> buf, ReadOnlySpan<byte> pattern)
    {
        for (int i = 0; i + pattern.Length <= buf.Count; i++)
        {
            bool ok = true;
            for (int j = 0; j < pattern.Length && ok; j++) ok = buf[i + j] == pattern[j];
            if (ok) return i;
        }
        return -1;
    }
}
