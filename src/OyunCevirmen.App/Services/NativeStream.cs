using System.IO;
using System.Runtime.InteropServices;
using OyunCevirmen.App.Capture;

namespace OyunCevirmen.App.Services;

/// <summary>
/// PS5 görüntüsü uygulamanın içinde: couchsubs_native.dll (libchiaki + FFmpeg; CouchSubs projesinden, AGPL-3.0)
/// PS5'e bağlanır, H.264 görüntüyü çözer ve kareleri doğrudan bize verir. Ayrı program, pencere ya da indirme yoktur.
/// Ses ve kumanda kapalıdır: oyun TV'de oynanır, bilgisayar yalnız görüntüyü okur.
/// </summary>
public sealed class NativeStream : IFrameFeed, IDisposable
{
    private const string Lib = "couchsubs_native";
    private const int EventConnected = 0, EventQuit = 1, EventLoginPin = 2;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void FrameCb(IntPtr bgra, int width, int height, int stride, IntPtr user);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void EventCb(int ev, int quitReason, IntPtr reasonText, IntPtr user);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void LogCb(int level, IntPtr message, IntPtr user);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern int cs_init();
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr cs_session_start_ex([MarshalAs(UnmanagedType.LPUTF8Str)] string host, byte[] registKey, byte[] morning,
        byte[] accountId, int maxFps, int videoHeight, FrameCb frame, EventCb ev, LogCb log, IntPtr user);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void cs_session_stop(IntPtr session);

    private static readonly List<NativeStream> Graveyard = [];
    private static bool? _available;
    private static readonly object InitLock = new();

    /// <summary>DLL uygulamanın yanında ve yüklenebiliyor mu.</summary>
    public static bool Available
    {
        get
        {
            lock (InitLock)
            {
                if (_available is { } a) return a;
                try
                {
                    _available = File.Exists(Path.Combine(AppContext.BaseDirectory, Lib + ".dll")) && cs_init() == 0;
                }
                catch (Exception e) when (e is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
                {
                    Log.Error("couchsubs_native yüklenemedi", e);
                    _available = false;
                }
                return _available.Value;
            }
        }
    }

    // Geri çağrılar yerel iş parçacığında gelir; temsilciler oturum boyunca canlı tutulur.
    private readonly FrameCb _frameCb;
    private readonly EventCb _eventCb;
    private readonly LogCb _logCb;
    private IntPtr _session;
    private readonly object _frameLock = new();
    private byte[]? _buffer;
    private int _w, _h;
    private long _frames;
    private string? _lastLog;
    // Yeni kare gelince tamamlanır; okuma döngüsü sabit süre beklemek yerine bunu bekler.
    private TaskCompletionSource _next = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Bağlantı kuruldu (CONNECTED olayı).</summary>
    public bool Connected { get; private set; }
    /// <summary>Oturum kapandı; neden metni.</summary>
    public string? QuitReason { get; private set; }
    public bool Quit => QuitReason is not null;
    public long FrameCount => Interlocked.Read(ref _frames);
    /// <summary>Bağlantı kapandığında (kullanıcı durdurmadıysa) çağrılır.</summary>
    public event Action<string>? Closed;

    private NativeStream()
    {
        _frameCb = OnFrame;
        _eventCb = OnEvent;
        _logCb = OnLog;
    }

    /// <summary>Oturumu açar. Bağlantı ve görüntü arka planda gelir (<see cref="FrameCount"/>).</summary>
    public static NativeStream Start(string host, string registKeyText, byte[] morning, byte[] accountId, int maxFps = 12)
    {
        if (!Available) throw new Core.RemotePlay.RemotePlayException("PS5 görüntü kütüphanesi (couchsubs_native.dll) yüklenemedi.");
        var regist = new byte[16];
        var rk = System.Text.Encoding.ASCII.GetBytes(registKeyText);
        Array.Copy(rk, regist, Math.Min(rk.Length, 16));
        var m = new byte[16];
        Array.Copy(morning, m, Math.Min(morning.Length, 16));
        if (accountId.Length != 8) throw new Core.RemotePlay.RemotePlayException("PSN hesap kimliği okunamadı; Sony hesabıyla yeniden giriş yapın.");
        var s = new NativeStream();
        s._session = cs_session_start_ex(host, regist, m, accountId, maxFps, 1080, s._frameCb, s._eventCb, s._logCb, IntPtr.Zero);
        if (s._session == IntPtr.Zero)
            throw new Core.RemotePlay.RemotePlayException("PS5'e bağlanılamadı" + (s._lastLog is { } l ? ": " + l : "."));
        return s;
    }

    private void OnFrame(IntPtr bgra, int width, int height, int stride, IntPtr user)
    {
        if (width <= 0 || height <= 0) return;
        // Okuyucu o an son kareden bölge kopyalıyorsa bu kare atlanır: çözücü iş parçacığı hiç beklemez, sıradaki kare
        // birkaç on milisaniye içinde gelir.
        if (!Monitor.TryEnter(_frameLock)) return;
        try
        {
            int row = width * 4;
            if (_buffer is null || _buffer.Length != row * height) _buffer = new byte[row * height];
            if (stride == row) Marshal.Copy(bgra, _buffer, 0, row * height);
            else for (int y = 0; y < height; y++) Marshal.Copy(bgra + y * stride, _buffer, y * row, row);
            _w = width;
            _h = height;
        }
        finally { Monitor.Exit(_frameLock); }
        Interlocked.Increment(ref _frames);
        Interlocked.Exchange(ref _next, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
    }

    private void OnEvent(int ev, int quitReason, IntPtr reasonText, IntPtr user)
    {
        if (ev == EventConnected) { Connected = true; return; }
        if (ev == EventLoginPin)
        {
            QuitReason = "PS5 bu hesap için giriş şifresi istiyor. PS5'te ikinci hesabın giriş şifresini kapatın (Ayarlar › Kullanıcılar ve Hesaplar › Giriş Ayarları).";
            Closed?.Invoke(QuitReason);
            return;
        }
        if (ev != EventQuit) return;
        var text = reasonText == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(reasonText);
        QuitReason = quitReason switch
        {
            0 => "Görüntü aktarımı durduruldu.",
            1 => "PS5'te Uzaktan Oynatma başka bir cihazda kullanılıyor (ör. PS Remote Play uygulaması). Onu kapatıp yeniden deneyin.",
            2 => "PS5 bağlantıyı kabul etmedi (yeni açılıyor olabilir). Birkaç saniye sonra yeniden deneyin.",
            3 => "PS5 bağlantısı koptu (ağ).",
            5 => "PS5'teki Uzaktan Oynatma kapandı. Yeniden deneyin.",
            6 => "PS5 eşleştirmeyi reddetti; PS5'i yeniden eşleştirin.",
            7 => "PS5 aktarımı kapattı" + (text is { Length: > 0 } ? $" ({text})." : "."),
            _ => "PS5 bağlantısı kapandı" + (text is { Length: > 0 } ? $": {text}" : "."),
        };
        Log.Info("PS5 (uygulama içi): " + QuitReason);
        Closed?.Invoke(QuitReason);
    }

    private void OnLog(int level, IntPtr message, IntPtr user)
    {
        if (level > 0 || message == IntPtr.Zero) return;
        _lastLog = Marshal.PtrToStringUTF8(message);
        Log.Info("libchiaki: " + _lastLog);
    }

    /// <summary>En son çözülen kare (kopya); henüz kare yoksa null.</summary>
    public Frame? Latest() => Latest(null);

    /// <summary>En son kare ya da yalnız istenen bölgesi (kopya). Altyazı şeridi tam karenin onda biri kadardır.</summary>
    public Frame? Latest(Core.Text.TextBox? region)
    {
        lock (_frameLock)
        {
            if (_buffer is null) return null;
            var full = new Frame(_w, _h, _buffer);
            return region is { } r ? full.Crop(r) : new Frame(_w, _h, (byte[])_buffer.Clone());
        }
    }

    public async Task WaitNextAsync(long seen, TimeSpan max, CancellationToken ct)
    {
        var next = Volatile.Read(ref _next).Task;
        if (FrameCount > seen) return;
        await Task.WhenAny(next, Task.Delay(max, ct)).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
    }

    public void Dispose()
    {
        var s = _session;
        _session = IntPtr.Zero;
        Closed = null;
        // Geri çağrı temsilcileri yerel oturum gerçekten kapanana kadar canlı kalmalı.
        lock (Graveyard) Graveyard.Add(this);
        if (s != IntPtr.Zero) Task.Run(() => cs_session_stop(s)).Wait(TimeSpan.FromSeconds(5));
        GC.KeepAlive(_frameCb);
        GC.KeepAlive(_eventCb);
        GC.KeepAlive(_logCb);
    }
}
