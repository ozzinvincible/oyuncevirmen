using System.Diagnostics;
using System.Runtime.InteropServices;
using OyunCevirmen.App.Native;
using OyunCevirmen.Core.Pipeline;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;

namespace OyunCevirmen.App.Capture;

/// <summary>
/// Bir pencereyi Windows.Graphics.Capture (WGC) ile GPU'dan yakalar. Pencere başka pencerelerin arkasında olsa da,
/// donanım hızlandırmalı (DirectX/Vulkan) çizse de görüntü gelir ve yalnızca o pencerenin kendisi alınır: üstündeki
/// çeviri katmanımız görüntüye girmez. Kareler GPU'da bekler; işlemciye kopya yalnızca biri istediğinde (en çok ~20/sn)
/// yapılır. Kullanılamazsa (eski Windows, küçültülmüş pencere, kare gelmedi) null döner ve eski yol (PrintWindow) çalışır.
/// </summary>
public sealed unsafe class WindowStream : IDisposable
{
    // Uygulama aynı anda tek bir pencere okur: son akış saklanır, hedef pencere değişince kapatılır.
    private static readonly object CacheGate = new();
    private static WindowStream? _cached;
    private static Task<WindowStream>? _pending;
    private static IntPtr _pendingHwnd;
    private static IntPtr _failedHwnd;
    private static long _failedAt;

    /// <summary>
    /// Pencerenin istemci alanının son karesi (BGRA). Akış yoksa arka planda kurulur (ilk seferde D3D aygıtı ve WinRT
    /// yüzünden ~1 sn sürebilir; okuma bunu beklemez). Kurulum ve ilk kare için toplam en çok
    /// <paramref name="timeoutMs"/> beklenir; olmazsa null (çağıran eski yola düşer, sonraki okumalar GPU'dan gelir).
    /// </summary>
    public static Frame? TryCapture(IntPtr hwnd, int timeoutMs = 150)
    {
        if (hwnd == IntPtr.Zero || !Win32.IsWindow(hwnd) || Win32.IsIconic(hwnd)) return null;
        var sw = Stopwatch.StartNew();
        WindowStream? stream;
        Task<WindowStream>? pending = null;
        lock (CacheGate)
        {
            if (_cached is { } c && (c.Hwnd != hwnd || c._closed))
            {
                _cached = null;
                c.Dispose();
            }
            stream = _cached;
            if (stream is null)
            {
                if (_pending is null || _pendingHwnd != hwnd)
                {
                    // Bu pencere için kurulum az önce başarısız olduysa her okumada yeniden denenmesin.
                    if (_failedHwnd == hwnd && Environment.TickCount64 - _failedAt < 10_000) return null;
                    DropPending();
                    _pendingHwnd = hwnd;
                    _pending = Task.Run(() => new WindowStream(hwnd));
                }
                pending = _pending;
            }
        }
        if (pending is not null)
        {
            try
            {
                if (!pending.Wait(timeoutMs)) return null;
            }
            catch (Exception e)
            {
                Debug.WriteLine("WGC kurulamadı: " + e.GetBaseException().Message);
                lock (CacheGate)
                {
                    if (_pending == pending) _pending = null;
                    _failedHwnd = hwnd;
                    _failedAt = Environment.TickCount64;
                }
                return null;
            }
            lock (CacheGate)
            {
                if (_pending == pending)
                {
                    _pending = null;
                    _cached?.Dispose();
                    _cached = pending.Result;
                }
                if (_cached is null || _cached.Hwnd != hwnd) return null;
                stream = _cached;
            }
        }
        try
        {
            var frame = stream!.Latest((int)Math.Max(0, timeoutMs - sw.ElapsedMilliseconds));
            // Hiç kare göndermeyen pencere (ekran dışına gizlenmiş yayın penceresi gibi) her okumayı bekletmesin:
            // 1,5 sn içinde ilk kare gelmediyse akış kapatılır ve 10 sn eski yol kullanılır.
            if (frame is null && !stream.HasFrame && Environment.TickCount64 - stream._createdAt > 1500)
            {
                lock (CacheGate)
                {
                    if (_cached == stream) _cached = null;
                    _failedHwnd = hwnd;
                    _failedAt = Environment.TickCount64;
                }
                stream.Dispose();
            }
            return frame;
        }
        catch (Exception e)
        {
            Debug.WriteLine("WGC karesi alınamadı: " + e.Message);
            lock (CacheGate)
            {
                if (_cached == stream) _cached = null;
                _failedHwnd = hwnd;
                _failedAt = Environment.TickCount64;
            }
            stream!.Dispose();
            return null;
        }
    }

    /// <summary>Saklanan akışı kapatır (uygulama kapanırken ya da okuma bittiğinde).</summary>
    public static void Reset()
    {
        lock (CacheGate)
        {
            DropPending();
            _cached?.Dispose();
            _cached = null;
        }
    }

    /// <summary>Artık istenmeyen (hedefi değişmiş) yarım kurulum: bitince kapatılır.</summary>
    private static void DropPending()
    {
        _pending?.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.Dispose(); }, TaskScheduler.Default);
        _pending = null;
    }

    /// <summary>Bu Windows'ta WGC ile pencere yakalanabilir mi (Windows 10 2004 ve sonrası).</summary>
    public static bool IsSupported
    {
        get
        {
            try { return OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041) && GraphicsCaptureSession.IsSupported(); }
            catch { return false; }
        }
    }

    /// <summary>Tanılama: saklanan akışın ilk kare süresi ve son kopya süresi.</summary>
    public static (long FirstFrameMs, double LastCopyMs, int Copies) Stats
    {
        get { lock (CacheGate) return _cached is { } c ? (c.FirstFrameMs, c.LastCopyMs, c.Copies) : (-1, -1, 0); }
    }

    public IntPtr Hwnd { get; }

    /// <summary>Son işlemci kopyasının süresi (ms) ve toplam kopya sayısı.</summary>
    public double LastCopyMs { get; private set; } = -1;
    public int Copies { get; private set; }

    /// <summary>Kurulumdan ilk kareye geçen süre (ms); kare gelmediyse -1.</summary>
    public long FirstFrameMs { get; private set; } = -1;

    private const int MinCopyIntervalMs = 50; // en çok ~20 kopya/sn
    private const DirectXPixelFormat PixelFormat = DirectXPixelFormat.B8G8R8A8UIntNormalized;

    private readonly object _gate = new();
    private readonly ManualResetEventSlim _firstFrame = new(false);
    private readonly long _createdAt = Environment.TickCount64;
    /// <summary>Akış en az bir kare aldı mı.</summary>
    private bool HasFrame => _firstFrame.IsSet;
    private readonly Stopwatch _age = Stopwatch.StartNew();
    private IntPtr _d3dDevice, _d3dContext, _staging;
    private int _stagingW, _stagingH;
    private IDirect3DDevice? _device;
    private GraphicsCaptureItem? _item;
    private Direct3D11CaptureFramePool? _pool;
    private GraphicsCaptureSession? _session;
    private Direct3D11CaptureFrame? _latest;
    private SizeInt32 _poolSize;
    private long _seq, _copiedSeq = -1, _lastCopyAt = -1_000;
    private RECT _copiedClient;
    private Frame? _copied;
    private volatile bool _closed;
    private bool _disposed;

    private WindowStream(IntPtr hwnd)
    {
        if (!IsSupported) throw new PlatformNotSupportedException("Windows.Graphics.Capture bu sürümde yok.");
        Hwnd = hwnd;
        try
        {
            CreateDevice();
            _item = CreateItem(hwnd);
            _item.Closed += (_, _) => _closed = true;
            _poolSize = _item.Size;
            _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_device!, PixelFormat, 3, _poolSize);
            _pool.FrameArrived += OnFrameArrived;
            _session = _pool.CreateCaptureSession(_item);
            try { _session.IsCursorCaptureEnabled = false; } catch { /* 19041 öncesi */ }
            TryDisableBorder(_session);
            _session.StartCapture();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void OnFrameArrived(Direct3D11CaptureFramePool pool, object _)
    {
        var frame = pool.TryGetNextFrame();
        if (frame is null) return;
        Direct3D11CaptureFrame? old;
        bool resized;
        lock (_gate)
        {
            if (_disposed) { frame.Dispose(); return; }
            old = _latest;
            _latest = frame;
            _seq++;
            var size = frame.ContentSize;
            resized = size.Width != _poolSize.Width || size.Height != _poolSize.Height;
            if (resized && size.Width > 0 && size.Height > 0)
            {
                // Pencere boyutu değişti: havuz yeni boyutla kurulur (sonraki kareler tam boyutta gelir).
                _poolSize = size;
                pool.Recreate(_device!, PixelFormat, 3, size);
            }
        }
        old?.Dispose();
        if (FirstFrameMs < 0) FirstFrameMs = _age.ElapsedMilliseconds;
        _firstFrame.Set();
    }

    /// <summary>
    /// Son karenin istemci alanı. Yeni kare yoksa ya da son kopyadan 50 ms geçmediyse önceki kopya döner. Henüz kare
    /// gelmediyse en çok <paramref name="waitMs"/> beklenir (akış 2 sn'dir kare vermiyorsa hiç beklenmez).
    /// </summary>
    public Frame? Latest(int waitMs)
    {
        if (_closed || !Win32.IsWindow(Hwnd) || Win32.IsIconic(Hwnd)) return null;
        if (!_firstFrame.IsSet && (waitMs <= 0 || _age.ElapsedMilliseconds > 2000 || !_firstFrame.Wait(waitMs))) return null;
        var client = Win32.ClientRectOnScreen(Hwnd);
        if (client.Width <= 0 || client.Height <= 0) return null;
        lock (_gate)
        {
            if (_disposed || _latest is null) return null;
            long now = _age.ElapsedMilliseconds;
            bool sameClient = client.Width == _copiedClient.Width && client.Height == _copiedClient.Height;
            if (_copied is not null && sameClient && (_copiedSeq == _seq || now - _lastCopyAt < MinCopyIntervalMs))
                return _copied;
            long t0 = Stopwatch.GetTimestamp();
            var frame = CopyClient(_latest, client);
            LastCopyMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            Copies++;
            if (frame is null) return null;
            // Siyah kare (korumalı içerik ya da henüz çizilmemiş pencere): eski yol denensin.
            if (FrameSignature.IsBlank(frame.Signature())) return null;
            _copied = frame;
            _copiedSeq = _seq;
            _copiedClient = client;
            _lastCopyAt = now;
            return frame;
        }
    }

    /// <summary>Karenin pencere istemci alanına düşen kısmını GPU'da hazırlık dokusuna, oradan belleğe kopyalar.</summary>
    private Frame? CopyClient(Direct3D11CaptureFrame frame, RECT client)
    {
        var content = frame.ContentSize;
        // WGC karesi pencerenin görünen çerçevesini (DWM sınırları, gölge hariç) kapsar; istemci alanı onun içindedir.
        if (Win32.DwmGetWindowAttribute(Hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT bounds, sizeof(RECT)) != 0)
            Win32.GetWindowRect(Hwnd, out bounds);
        int x = Math.Clamp(client.Left - bounds.Left, 0, Math.Max(0, content.Width - 1));
        int y = Math.Clamp(client.Top - bounds.Top, 0, Math.Max(0, content.Height - 1));
        int w = Math.Min(client.Width, content.Width - x), h = Math.Min(client.Height, content.Height - y);
        if (w <= 0 || h <= 0) return null;

        IntPtr texture = SurfaceTexture(frame.Surface);
        try
        {
            D3D11_TEXTURE2D_DESC src;
            ((delegate* unmanaged[Stdcall]<IntPtr, D3D11_TEXTURE2D_DESC*, void>)VTable(texture, 10))(texture, &src);
            w = Math.Min(w, (int)src.Width - x);
            h = Math.Min(h, (int)src.Height - y);
            if (w <= 0 || h <= 0) return null;
            EnsureStaging(w, h);
            var box = new D3D11_BOX { left = (uint)x, top = (uint)y, front = 0, right = (uint)(x + w), bottom = (uint)(y + h), back = 1 };
            // ID3D11DeviceContext::CopySubresourceRegion (46), Map (14), Unmap (15).
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, uint, IntPtr, uint, D3D11_BOX*, void>)VTable(_d3dContext, 46))(
                _d3dContext, _staging, 0, 0, 0, 0, texture, 0, &box);
            D3D11_MAPPED_SUBRESOURCE mapped;
            int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, int, uint, D3D11_MAPPED_SUBRESOURCE*, int>)VTable(_d3dContext, 14))(
                _d3dContext, _staging, 0, D3D11_MAP_READ, 0, &mapped);
            Marshal.ThrowExceptionForHR(hr);
            try
            {
                var pixels = new byte[w * h * 4];
                fixed (byte* dst = pixels)
                {
                    for (int row = 0; row < h; row++)
                        Buffer.MemoryCopy((byte*)mapped.pData + (long)row * mapped.RowPitch, dst + (long)row * w * 4, w * 4, w * 4);
                    // Pencerenin saydam kısımları OCR'ı şaşırtmasın: alfa her yerde tam.
                    for (int i = 3; i < pixels.Length; i += 4) dst[i] = 255;
                }
                return new Frame(w, h, pixels);
            }
            finally
            {
                ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, void>)VTable(_d3dContext, 15))(_d3dContext, _staging, 0);
            }
        }
        finally
        {
            Marshal.Release(texture);
        }
    }

    private void EnsureStaging(int w, int h)
    {
        if (_staging != IntPtr.Zero && _stagingW == w && _stagingH == h) return;
        if (_staging != IntPtr.Zero) { Marshal.Release(_staging); _staging = IntPtr.Zero; }
        var desc = new D3D11_TEXTURE2D_DESC
        {
            Width = (uint)w, Height = (uint)h, MipLevels = 1, ArraySize = 1, Format = DXGI_FORMAT_B8G8R8A8_UNORM,
            SampleCount = 1, SampleQuality = 0, Usage = D3D11_USAGE_STAGING, BindFlags = 0,
            CPUAccessFlags = D3D11_CPU_ACCESS_READ, MiscFlags = 0,
        };
        IntPtr tex;
        // ID3D11Device::CreateTexture2D (5).
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, D3D11_TEXTURE2D_DESC*, IntPtr, IntPtr*, int>)VTable(_d3dDevice, 5))(
            _d3dDevice, &desc, IntPtr.Zero, &tex);
        Marshal.ThrowExceptionForHR(hr);
        _staging = tex;
        _stagingW = w;
        _stagingH = h;
    }

    private void CreateDevice()
    {
        IntPtr device, context;
        int level;
        int hr = D3D11CreateDevice(IntPtr.Zero, D3D_DRIVER_TYPE_HARDWARE, IntPtr.Zero, D3D11_CREATE_DEVICE_BGRA_SUPPORT,
            IntPtr.Zero, 0, D3D11_SDK_VERSION, out device, out level, out context);
        if (hr < 0)
            hr = D3D11CreateDevice(IntPtr.Zero, D3D_DRIVER_TYPE_WARP, IntPtr.Zero, D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                IntPtr.Zero, 0, D3D11_SDK_VERSION, out device, out level, out context);
        Marshal.ThrowExceptionForHR(hr);
        _d3dDevice = device;
        _d3dContext = context;
        var iidDxgi = IID_IDXGIDevice;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(device, in iidDxgi, out var dxgi));
        try
        {
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out var inspectable));
            try { _device = WinRT.MarshalInterface<IDirect3DDevice>.FromAbi(inspectable); }
            finally { Marshal.Release(inspectable); }
        }
        finally
        {
            Marshal.Release(dxgi);
        }
    }

    private static GraphicsCaptureItem CreateItem(IntPtr hwnd)
    {
        var factory = WinRT.ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem");
        var iidInterop = IID_IGraphicsCaptureItemInterop;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(factory.ThisPtr, in iidInterop, out var interop));
        try
        {
            var iidItem = IID_IGraphicsCaptureItem;
            IntPtr item;
            // IGraphicsCaptureItemInterop::CreateForWindow (3).
            int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, Guid*, IntPtr*, int>)VTable(interop, 3))(interop, hwnd, &iidItem, &item);
            Marshal.ThrowExceptionForHR(hr);
            try { return GraphicsCaptureItem.FromAbi(item); }
            finally { Marshal.Release(item); }
        }
        finally
        {
            Marshal.Release(interop);
        }
    }

    /// <summary>Windows 11'de pencerenin çevresine çizilen sarı yakalama çerçevesini kapatır (IGraphicsCaptureSession3).</summary>
    private static void TryDisableBorder(GraphicsCaptureSession session)
    {
        IntPtr unknown = IntPtr.Zero, s3 = IntPtr.Zero;
        try
        {
            unknown = WinRT.MarshalInspectable<GraphicsCaptureSession>.FromManaged(session);
            var iid = IID_IGraphicsCaptureSession3;
            if (Marshal.QueryInterface(unknown, in iid, out s3) != 0 || s3 == IntPtr.Zero) return;
            // IInspectable (6 yöntem) + get_IsBorderRequired (6) + put_IsBorderRequired (7).
            ((delegate* unmanaged[Stdcall]<IntPtr, byte, int>)VTable(s3, 7))(s3, 0);
        }
        catch { /* eski Windows: çerçeve kalır, yakalama yine çalışır */ }
        finally
        {
            if (s3 != IntPtr.Zero) Marshal.Release(s3);
            if (unknown != IntPtr.Zero) Marshal.Release(unknown);
        }
    }

    private static IntPtr SurfaceTexture(IDirect3DSurface surface)
    {
        IntPtr unknown = WinRT.MarshalInterface<IDirect3DSurface>.FromManaged(surface);
        try
        {
            var iidAccess = IID_IDirect3DDxgiInterfaceAccess;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, in iidAccess, out var access));
            try
            {
                var iidTex = IID_ID3D11Texture2D;
                IntPtr texture;
                // IDirect3DDxgiInterfaceAccess::GetInterface (3).
                int hr = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)VTable(access, 3))(access, &iidTex, &texture);
                Marshal.ThrowExceptionForHR(hr);
                return texture;
            }
            finally
            {
                Marshal.Release(access);
            }
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }

    private static IntPtr VTable(IntPtr com, int slot) => (*(IntPtr**)com)[slot];

    public void Dispose()
    {
        Direct3D11CaptureFrame? latest;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            latest = _latest;
            _latest = null;
            _copied = null;
        }
        try { if (_pool is not null) _pool.FrameArrived -= OnFrameArrived; } catch { }
        try { _session?.Dispose(); } catch { }
        try { _pool?.Dispose(); } catch { }
        try { latest?.Dispose(); } catch { }
        try { (_device as IDisposable)?.Dispose(); } catch { }
        if (_staging != IntPtr.Zero) { Marshal.Release(_staging); _staging = IntPtr.Zero; }
        if (_d3dContext != IntPtr.Zero) { Marshal.Release(_d3dContext); _d3dContext = IntPtr.Zero; }
        if (_d3dDevice != IntPtr.Zero) { Marshal.Release(_d3dDevice); _d3dDevice = IntPtr.Zero; }
        _session = null;
        _pool = null;
        _item = null;
        _device = null;
        _firstFrame.Dispose();
    }

    // --- D3D11 / WGC yerel tanımları ---

    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    private const int D3D_DRIVER_TYPE_HARDWARE = 1, D3D_DRIVER_TYPE_WARP = 5;
    private const uint D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20, D3D11_SDK_VERSION = 7;
    private const int DXGI_FORMAT_B8G8R8A8_UNORM = 87, D3D11_USAGE_STAGING = 3, D3D11_MAP_READ = 1;
    private const uint D3D11_CPU_ACCESS_READ = 0x20000;

    private static readonly Guid IID_IDXGIDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    private static readonly Guid IID_ID3D11Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    private static readonly Guid IID_IGraphicsCaptureItemInterop = new("3628e81b-3cac-4c60-b7f4-23ce0e0c3356");
    private static readonly Guid IID_IGraphicsCaptureItem = new("79c3f95b-31f7-4ec2-a464-632ef5d30760");
    private static readonly Guid IID_IGraphicsCaptureSession3 = new("f2cdd966-22ae-5ea1-9596-3a289344c3be");
    private static readonly Guid IID_IDirect3DDxgiInterfaceAccess = new("a9b3d012-3df2-4ee3-b8d1-8695f457d3c1");

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_TEXTURE2D_DESC
    {
        public uint Width, Height, MipLevels, ArraySize;
        public int Format;
        public uint SampleCount, SampleQuality;
        public int Usage;
        public uint BindFlags, CPUAccessFlags, MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_BOX { public uint left, top, front, right, bottom, back; }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_MAPPED_SUBRESOURCE { public void* pData; public uint RowPitch, DepthPitch; }

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags, IntPtr featureLevels,
        uint featureLevelCount, uint sdkVersion, out IntPtr device, out int featureLevel, out IntPtr context);

    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);
}
