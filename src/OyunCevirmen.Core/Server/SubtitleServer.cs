using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using OyunCevirmen.Core.Settings;
using OyunCevirmen.Core.Text;

namespace OyunCevirmen.Core.Server;

/// <summary>Ekranda gösterilen bir çeviri. Box: kareye oranla konum (tam ekran çeviride), yoksa altyazı.</summary>
public sealed record SharedItem(
    [property: JsonPropertyName("en")] string Source,
    [property: JsonPropertyName("tr")] string Translation,
    [property: JsonPropertyName("box")] SharedBox? Box,
    [property: JsonPropertyName("lh")] double LineHeight,
    [property: JsonPropertyName("yama")] string? Pack = null,
    [property: JsonPropertyName("yamaId")] string? PackId = null);

public sealed record SharedBox(
    [property: JsonPropertyName("l")] double Left,
    [property: JsonPropertyName("t")] double Top,
    [property: JsonPropertyName("r")] double Right,
    [property: JsonPropertyName("b")] double Bottom)
{
    public static SharedBox From(TextBox b) => new(Math.Round(b.Left, 4), Math.Round(b.Top, 4), Math.Round(b.Right, 4), Math.Round(b.Bottom, 4));
}

public sealed record HistoryLine(
    [property: JsonPropertyName("en")] string Source,
    [property: JsonPropertyName("tr")] string Translation,
    [property: JsonPropertyName("zaman")] long UnixMs);

public sealed record SharedState(
    [property: JsonPropertyName("v")] long Version,
    [property: JsonPropertyName("mod")] string Mode,
    [property: JsonPropertyName("items")] IReadOnlyList<SharedItem> Items,
    [property: JsonPropertyName("gecmis")] IReadOnlyList<HistoryLine> History);

/// <summary>
/// Telefon/TV sayfasının bilgisayardaki ayrı altyazı penceresiyle aynı görünmesi için altyazı stili (renkler, yazı tipi,
/// kalınlık, dış çizgi, gölge, konuşan adı rengi, hizalama) ve pencere ayarları (yazı boyutu, zemin koyuluğu, İngilizce
/// aslı, bir önceki satır).
/// </summary>
public sealed record WebLook(
    [property: JsonPropertyName("yazi")] string Text,
    [property: JsonPropertyName("zemin")] string Background,
    [property: JsonPropertyName("koyuluk")] int BackgroundOpacity,
    [property: JsonPropertyName("font")] string Font,
    [property: JsonPropertyName("kalinlik")] int Weight,
    [property: JsonPropertyName("cizgi")] double Outline,
    [property: JsonPropertyName("cizgiRenk")] string OutlineColor,
    [property: JsonPropertyName("golge")] bool Shadow,
    [property: JsonPropertyName("konusan")] bool ColorSpeaker,
    [property: JsonPropertyName("konusanRenk")] string SpeakerColor,
    [property: JsonPropertyName("hiza")] string Align,
    [property: JsonPropertyName("satir")] double LineSpacing,
    [property: JsonPropertyName("boyut")] double FontSize,
    [property: JsonPropertyName("asil")] bool ShowSource,
    [property: JsonPropertyName("onceki")] bool ShowPrevious)
{
    public static WebLook From(AppSettings s)
    {
        var st = s.Subtitle ?? new SubtitleStyle();
        var w = s.SubtitleWindow ?? new SubtitleWindowSettings();
        return new WebLook(
            st.TextColor, st.BackgroundColor, Math.Clamp(w.BackgroundOpacity, 0, 100),
            string.IsNullOrWhiteSpace(st.FontFamily) ? s.FontFamily : st.FontFamily,
            st.Weight switch { SubtitleWeight.Normal => 400, SubtitleWeight.Bold => 700, SubtitleWeight.Black => 900, _ => 600 },
            Math.Max(0, st.Outline), st.OutlineColor, st.Shadow, st.ColorSpeaker, st.SpeakerColor,
            st.Align switch { SubtitleAlign.Left => "left", SubtitleAlign.Right => "right", _ => "center" },
            Math.Clamp(st.LineSpacing, 0.8, 2.0),
            Math.Clamp(w.FontSize, SubtitleWindowSettings.MinFont, SubtitleWindowSettings.MaxFont),
            w.ShowSource, w.ShowPrevious);
    }
}

/// <summary>Gösterilen çevirilerin paylaşılan hali; ikinci ekran, OBS ve TV uygulaması buradan okur.</summary>
public sealed class SubtitleHub
{
    private readonly object _lock = new();
    private readonly LinkedList<HistoryLine> _history = new();
    private IReadOnlyList<SharedItem> _items = Array.Empty<SharedItem>();
    private string _mode = "bos";
    private long _version = 1;
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public SharedState Snapshot()
    {
        lock (_lock) return new SharedState(_version, _mode, _items, _history.ToList());
    }

    /// <summary>Yayın değişti (uygulama içindeki dinleyiciler için; çağıran iş parçacığında tetiklenir).</summary>
    public event Action? Changed;

    /// <summary>mode: "ekran" (tam ekran, kutulu), "altyazi" (bölge takibi), "bos".</summary>
    public void Publish(string mode, IReadOnlyList<SharedItem> items)
    {
        PublishCore(mode, items);
        Changed?.Invoke();
    }

    private void PublishCore(string mode, IReadOnlyList<SharedItem> items)
    {
        lock (_lock)
        {
            _mode = items.Count == 0 ? "bos" : mode;
            _items = items;
            if (mode == "altyazi")
            {
                foreach (var it in items)
                {
                    if (_history.First?.Value.Translation == it.Translation) continue;
                    _history.AddFirst(new HistoryLine(it.Source, it.Translation, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
                    while (_history.Count > 40) _history.RemoveLast();
                }
            }
            Bump();
        }
    }

    public void Clear() => Publish("bos", Array.Empty<SharedItem>());

    private void Bump()
    {
        _version++;
        var old = _changed;
        _changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        old.TrySetResult();
    }

    /// <summary>Sürüm <paramref name="known"/>'dan farklı olana ya da süre dolana kadar bekler.</summary>
    public async Task<SharedState> WaitAsync(long known, TimeSpan timeout, CancellationToken ct)
    {
        Task wait;
        lock (_lock)
        {
            if (_version != known) return Snapshot();
            wait = _changed.Task;
        }
        await Task.WhenAny(wait, Task.Delay(timeout, ct));
        return Snapshot();
    }
}

/// <summary>
/// Yerel ağdaki cihazlara çeviri sunan küçük HTTP sunucusu (URL izni/yönetici gerektirmez):
///   /ekran      telefon, tablet ya da TV tarayıcısı için büyük altyazı sayfası
///   /obs        OBS tarayıcı kaynağı için saydam katman
///   /api/durum  JSON (uzun bekleme: ?v=sürüm)
/// </summary>
public sealed class SubtitleServer : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly SubtitleHub _hub;
    private readonly Func<AppSettings>? _settings;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;

    /// <param name="settings">Altyazı görünümü (telefon sayfası bilgisayardaki altyazı penceresi gibi görünsün diye).</param>
    public SubtitleServer(SubtitleHub hub, Func<AppSettings>? settings = null)
    {
        _hub = hub;
        _settings = settings;
    }

    /// <summary>Hazır yamanın oyun ikonu (PNG): yama kimliği ve oyunun adı verilir. Uygulama doldurur.</summary>
    public Func<string, string, byte[]?>? IconProvider { get; set; }

    public int Port { get; private set; }
    public bool IsRunning => _listener is not null;
    public string LastError { get; private set; } = "";

    public bool Start(int port)
    {
        Stop();
        try
        {
            var listener = new TcpListener(IPAddress.Any, port);
            listener.Start();
            _listener = listener;
            Port = port;
            _cts = new CancellationTokenSource();
            _ = AcceptLoopAsync(listener, _cts.Token);
            LastError = "";
            return true;
        }
        catch (SocketException e)
        {
            LastError = e.SocketErrorCode == SocketError.AddressAlreadyInUse
                ? $"{port} numaralı bağlantı noktası kullanımda. Ayarlardan başka bir numara seçin."
                : e.Message;
            _listener = null;
            return false;
        }
    }

    public void Stop()
    {
        _cts?.Cancel();
        _listener?.Stop();
        _listener = null;
        _cts = null;
    }

    public void Dispose() => Stop();

    /// <summary>Bu bilgisayarın yerel ağdaki IPv4 adresleri (önce Wi-Fi/Ethernet).</summary>
    public static IReadOnlyList<string> LocalAddresses()
    {
        var list = new List<(string Ip, int Rank)>();
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            var name = (ni.Name + " " + ni.Description).ToLowerInvariant();
            bool virtualAdapter = name.Contains("virtual") || name.Contains("vmware") || name.Contains("hyper-v") || name.Contains("vethernet") || name.Contains("wsl") || name.Contains("vpn") || name.Contains("tailscale") || name.Contains("zerotier");
            var props = ni.GetIPProperties();
            bool hasGateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
            foreach (var ua in props.UnicastAddresses)
            {
                if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                var ip = ua.Address.ToString();
                if (ip.StartsWith("169.254.")) continue;
                int rank = (virtualAdapter ? 10 : 0) + (hasGateway ? 0 : 5);
                list.Add((ip, rank));
            }
        }
        return list.OrderBy(x => x.Rank).Select(x => x.Ip).Distinct().ToList();
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(ct); }
            catch { break; }
            _ = Task.Run(() => HandleAsync(client, ct), ct);
        }
    }

    private async Task HandleAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                var stream = client.GetStream();
                var (method, target) = await ReadRequestAsync(stream, ct);
                if (method is null) return;
                var path = target!;
                var query = "";
                int q = path.IndexOf('?');
                if (q >= 0) { query = path[(q + 1)..]; path = path[..q]; }

                if (method == "OPTIONS")
                {
                    await WriteAsync(stream, 204, "text/plain", Array.Empty<byte>(), ct);
                    return;
                }

                switch (path.TrimEnd('/').ToLowerInvariant())
                {
                    case "":
                    case "/index.html":
                        await WriteResourceAsync(stream, "index.html", ct);
                        break;
                    case "/ekran":
                        await WriteResourceAsync(stream, "ekran.html", ct);
                        break;
                    case "/obs":
                        await WriteResourceAsync(stream, "obs.html", ct);
                        break;
                    case "/api/durum":
                        long known = 0;
                        foreach (var part in query.Split('&'))
                            if (part.StartsWith("v=") && long.TryParse(part[2..], out var v)) known = v;
                        var state = known > 0 ? await _hub.WaitAsync(known, TimeSpan.FromSeconds(20), ct) : _hub.Snapshot();
                        await WriteAsync(stream, 200, "application/json; charset=utf-8",
                            JsonSerializer.SerializeToUtf8Bytes(state, JsonOptions), ct);
                        break;
                    case "/api/gorunum":
                        var look = WebLook.From(_settings?.Invoke() ?? new AppSettings());
                        await WriteAsync(stream, 200, "application/json; charset=utf-8", JsonSerializer.SerializeToUtf8Bytes(look, JsonOptions), ct);
                        break;
                    case "/api/ikon":
                        string id = "", title = "";
                        foreach (var part in query.Split('&'))
                        {
                            if (part.StartsWith("id=")) id = Uri.UnescapeDataString(part[3..]);
                            else if (part.StartsWith("ad=")) title = Uri.UnescapeDataString(part[3..].Replace('+', ' '));
                        }
                        byte[]? png = null;
                        if (id.Length is > 0 and < 120 && IconProvider is { } icons)
                        {
                            try { png = icons(id, title.Length > 0 ? title : id); } catch { png = null; }
                        }
                        if (png is null) await WriteAsync(stream, 404, "text/plain", Array.Empty<byte>(), ct);
                        else await WriteAsync(stream, 200, "image/png", png, ct);
                        break;
                    case "/api/ping":
                        await WriteAsync(stream, 200, "application/json", Encoding.UTF8.GetBytes("{\"uygulama\":\"OyunCevirmen\",\"surum\":1}"), ct);
                        break;
                    default:
                        await WriteAsync(stream, 404, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("Bulunamadı"), ct);
                        break;
                }
            }
            catch
            {
                // Bağlantı koptu ya da bozuk istek: sessizce kapat.
            }
        }
    }

    private static async Task<(string? Method, string? Target)> ReadRequestAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[8192];
        int total = 0;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (total < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(total), timeout.Token);
            if (n == 0) break;
            total += n;
            var text = Encoding.ASCII.GetString(buffer, 0, total);
            if (text.Contains("\r\n\r\n"))
            {
                var first = text[..text.IndexOf("\r\n", StringComparison.Ordinal)].Split(' ');
                return first.Length >= 2 ? (first[0].ToUpperInvariant(), first[1]) : (null, null);
            }
        }
        return (null, null);
    }

    private static async Task WriteResourceAsync(NetworkStream stream, string name, CancellationToken ct)
    {
        using var res = Assembly.GetExecutingAssembly().GetManifestResourceStream("web/" + name);
        if (res is null)
        {
            await WriteAsync(stream, 404, "text/plain", Encoding.UTF8.GetBytes("yok"), ct);
            return;
        }
        using var ms = new MemoryStream();
        await res.CopyToAsync(ms, ct);
        await WriteAsync(stream, 200, "text/html; charset=utf-8", ms.ToArray(), ct);
    }

    private static async Task WriteAsync(NetworkStream stream, int status, string contentType, byte[] body, CancellationToken ct)
    {
        var reason = status switch { 200 => "OK", 204 => "No Content", 404 => "Not Found", _ => "OK" };
        var header = $"HTTP/1.1 {status} {reason}\r\nContent-Type: {contentType}\r\nContent-Length: {body.Length}\r\n" +
                     "Cache-Control: no-store\r\nAccess-Control-Allow-Origin: *\r\nAccess-Control-Allow-Methods: GET, OPTIONS\r\n" +
                     "Connection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(header), ct);
        if (body.Length > 0) await stream.WriteAsync(body, ct);
        await stream.FlushAsync(ct);
    }
}
