using System.Diagnostics;
using System.Runtime.InteropServices;
using OyunCevirmen.App.Native;
using OyunCevirmen.Core.Pipeline;
using OyunCevirmen.Core.Text;

namespace OyunCevirmen.App.Capture;

/// <summary>Yakalanmış bir kare: 32 bit BGRA, satırlar yukarıdan aşağı.</summary>
public sealed class Frame
{
    public int Width { get; }
    public int Height { get; }
    public int Stride => Width * 4;
    public byte[] Pixels { get; }

    public Frame(int width, int height, byte[] pixels)
    {
        Width = width;
        Height = height;
        Pixels = pixels;
    }

    public byte[] Signature() => FrameSignature.Compute(Pixels, Width, Height, Stride);

    /// <summary>Kareye oranla verilen bölgeyi kırpar.</summary>
    public Frame Crop(TextBox box)
    {
        int x0 = Math.Clamp((int)Math.Round(box.Left * Width), 0, Width - 1);
        int y0 = Math.Clamp((int)Math.Round(box.Top * Height), 0, Height - 1);
        int x1 = Math.Clamp((int)Math.Round(box.Right * Width), x0 + 1, Width);
        int y1 = Math.Clamp((int)Math.Round(box.Bottom * Height), y0 + 1, Height);
        int w = x1 - x0, h = y1 - y0;
        var dst = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            Buffer.BlockCopy(Pixels, ((y0 + y) * Width + x0) * 4, dst, y * w * 4, w * 4);
        return new Frame(w, h, dst);
    }

    /// <summary>Başka bir karenin (sx, sy) noktasından başlayan w × h parçasını bu karenin (dx, dy) noktasına yazar.</summary>
    public void Paste(Frame src, int sx, int sy, int dx, int dy, int w, int h)
    {
        w = Math.Min(w, Math.Min(src.Width - sx, Width - dx));
        h = Math.Min(h, Math.Min(src.Height - sy, Height - dy));
        if (w <= 0 || h <= 0 || sx < 0 || sy < 0 || dx < 0 || dy < 0) return;
        for (int y = 0; y < h; y++)
            Buffer.BlockCopy(src.Pixels, ((sy + y) * src.Width + sx) * 4, Pixels, ((dy + y) * Width + dx) * 4, w * 4);
    }

    /// <summary>İkili doğrusal ölçekleme (küçük yazıları OCR için büyütmek ya da çok büyük kareyi küçültmek).</summary>
    public Frame Scale(double factor)
    {
        int w = Math.Max(1, (int)(Width * factor)), h = Math.Max(1, (int)(Height * factor));
        var dst = new byte[w * h * 4];
        var src = Pixels;
        double sx = (double)Width / w, sy = (double)Height / h;
        Parallel.For(0, h, y =>
        {
            double fy = (y + 0.5) * sy - 0.5;
            int y0 = Math.Clamp((int)Math.Floor(fy), 0, Height - 1), y1 = Math.Min(y0 + 1, Height - 1);
            double wy = Math.Clamp(fy - y0, 0, 1);
            for (int x = 0; x < w; x++)
            {
                double fx = (x + 0.5) * sx - 0.5;
                int x0 = Math.Clamp((int)Math.Floor(fx), 0, Width - 1), x1 = Math.Min(x0 + 1, Width - 1);
                double wx = Math.Clamp(fx - x0, 0, 1);
                int a = (y0 * Width + x0) * 4, b = (y0 * Width + x1) * 4, c = (y1 * Width + x0) * 4, d = (y1 * Width + x1) * 4;
                int o = (y * w + x) * 4;
                for (int k = 0; k < 3; k++)
                {
                    double top = src[a + k] * (1 - wx) + src[b + k] * wx;
                    double bottom = src[c + k] * (1 - wx) + src[d + k] * wx;
                    dst[o + k] = (byte)(top * (1 - wy) + bottom * wy + 0.5);
                }
                dst[o + 3] = 255;
            }
        });
        return new Frame(w, h, dst);
    }
}

/// <summary>Kareleri kendisi gönderen kaynak (uygulama içi PS5 görüntüsü).</summary>
public interface IFrameFeed
{
    /// <summary>En son kare; bölge verilirse yalnız o bölge kopyalanır (tam kareyi kopyalamaktan çok daha ucuz).</summary>
    Frame? Latest(TextBox? region);
    /// <summary>Şimdiye dek gelen kare sayısı.</summary>
    long FrameCount { get; }
    /// <summary>Sayaç <paramref name="seen"/> değerini geçene (yeni kare gelene) ya da süre dolana dek bekler.</summary>
    Task WaitNextAsync(long seen, TimeSpan max, CancellationToken ct);
}

/// <summary>Neyin yakalanacağı: bir ekran dikdörtgeni ya da bir pencere.</summary>
/// <param name="Feed">Ekran ya da pencere yerine kareleri doğrudan veren kaynak (uygulama içi PS5 görüntüsü).</param>
public sealed record CaptureTarget(string Name, RECT Bounds, IntPtr Window, IFrameFeed? Feed = null)
{
    public bool IsWindow => Window != IntPtr.Zero;
}

public sealed record WindowInfo(IntPtr Handle, string Title, string Process)
{
    public override string ToString() => string.IsNullOrEmpty(Process) ? Title : $"{Title}  —  {Process}";
}

public static class ScreenCapture
{
    /// <summary>PS5 / konsol akışı yapan bilinen pencereler (başlıkta geçen parça).</summary>
    public static readonly string[] ConsoleWindowHints =
    [
        "PS Remote Play", "Remote Play", "chiaki", "PXPlay", "Xbox", "Elgato", "4K Capture Utility", "Game Capture",
        "Windowed Projector", "Pencereli Projektör", "Projector", "OBS", "AVerMedia", "RECentral", "Streaming Center",
    ];

    /// <summary>Ekranın bir dikdörtgenini kopyalar (oyunun üstündeki her şey dahil; kendi katmanımız hariç).</summary>
    public static Frame CaptureScreen(RECT rect)
    {
        var screen = Win32.GetDC(IntPtr.Zero);
        try
        {
            return CaptureWith(screen, rect.Width, rect.Height, memDc =>
                Win32.BitBlt(memDc, 0, 0, rect.Width, rect.Height, screen, rect.Left, rect.Top, Win32.SRCCOPY));
        }
        finally
        {
            Win32.ReleaseDC(IntPtr.Zero, screen);
        }
    }

    /// <summary>
    /// Bir pencerenin istemci alanını yakalar. Önce PrintWindow (pencere başka pencerelerin arkasında olsa da çalışır),
    /// sonuç siyahsa ekrandan kopyalar.
    /// </summary>
    public static Frame CaptureWindow(IntPtr hwnd)
    {
        var client = Win32.ClientRectOnScreen(hwnd);
        // Ekranda görünmeyen pencere (ör. uygulama içi PS5 görüntüsü ekran dışına gizlenir) ekrandan kopyalanamaz:
        // o an siyah olsa da PrintWindow görüntüsü kullanılır.
        if (!IsOnScreen(client)) return TryPrintWindow(hwnd, allowBlank: true) ?? throw new InvalidOperationException("Pencere görüntüsü alınamadı.");
        return TryPrintWindow(hwnd) ?? CaptureScreen(client);
    }

    /// <summary>Dikdörtgen sanal masaüstüyle (bütün monitörler) kesişiyor mu.</summary>
    public static bool IsOnScreen(RECT r)
    {
        if (r.IsEmpty) return false;
        int x = Win32.GetSystemMetrics(76), y = Win32.GetSystemMetrics(77);
        int w = Win32.GetSystemMetrics(78), h = Win32.GetSystemMetrics(79);
        return r.Right > x && r.Left < x + w && r.Bottom > y && r.Top < y + h;
    }

    /// <summary>
    /// Pencerenin istemci alanını yalnızca PrintWindow ile alır (üstündeki pencereler, örneğin çeviri katmanı, görüntüye
    /// girmez). Pencere küçültülmüşse ya da görüntü siyah gelirse null.
    /// </summary>
    public static Frame? TryPrintWindow(IntPtr hwnd, bool allowBlank = false)
    {
        var client = Win32.ClientRectOnScreen(hwnd);
        if (client.Width <= 0 || client.Height <= 0 || Win32.IsIconic(hwnd)) return null;
        Win32.GetWindowRect(hwnd, out var full);
        if (full.Width <= 0 || full.Height <= 0) return null;
        var screen = Win32.GetDC(IntPtr.Zero);
        try
        {
            var whole = CaptureWith(screen, full.Width, full.Height, memDc => Win32.PrintWindow(hwnd, memDc, Win32.PW_RENDERFULLCONTENT));
            int offsetX = client.Left - full.Left, offsetY = client.Top - full.Top;
            var crop = offsetX == 0 && offsetY == 0 && client.Width == whole.Width && client.Height == whole.Height
                ? whole
                : whole.Crop(new TextBox(
                    (double)offsetX / whole.Width, (double)offsetY / whole.Height,
                    (double)(offsetX + client.Width) / whole.Width, (double)(offsetY + client.Height) / whole.Height));
            return !allowBlank && FrameSignature.IsBlank(crop.Signature()) ? null : crop;
        }
        catch
        {
            return null;
        }
        finally
        {
            Win32.ReleaseDC(IntPtr.Zero, screen);
        }
    }

    public static Frame Capture(CaptureTarget target) =>
        target.Feed is { } feed ? feed.Latest(null) ?? throw new InvalidOperationException("PS5 görüntüsü henüz gelmedi.")
        : target.IsWindow ? CaptureWindow(target.Window) : CaptureScreen(target.Bounds);

    private static Frame CaptureWith(IntPtr compatibleWith, int width, int height, Func<IntPtr, bool> draw)
    {
        if (width <= 0 || height <= 0) throw new InvalidOperationException("Yakalanacak alan boş.");
        var memDc = Win32.CreateCompatibleDC(compatibleWith);
        var bmi = new Win32.BITMAPINFO
        {
            bmiHeader = new Win32.BITMAPINFOHEADER
            {
                biSize = Marshal.SizeOf<Win32.BITMAPINFOHEADER>(),
                biWidth = width,
                biHeight = -height, // yukarıdan aşağı
                biPlanes = 1,
                biBitCount = 32,
            },
        };
        var dib = Win32.CreateDIBSection(memDc, ref bmi, 0, out var bits, IntPtr.Zero, 0);
        if (dib == IntPtr.Zero)
        {
            Win32.DeleteDC(memDc);
            throw new InvalidOperationException("Ekran görüntüsü için bellek ayrılamadı.");
        }
        var old = Win32.SelectObject(memDc, dib);
        try
        {
            draw(memDc);
            var pixels = new byte[width * height * 4];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            return new Frame(width, height, pixels);
        }
        finally
        {
            Win32.SelectObject(memDc, old);
            Win32.DeleteObject(dib);
            Win32.DeleteDC(memDc);
        }
    }

    /// <summary>
    /// Ekranın verilen alanında en üstte duran pencere (kendi pencerelerimiz, saydam ve araç pencereleri - görev çubuğu,
    /// ekran kaplamaları - hariç). Yoksa IntPtr.Zero.
    /// </summary>
    public static IntPtr TopWindowAt(RECT area)
    {
        var own = Environment.ProcessId;
        IntPtr found = IntPtr.Zero;
        Win32.EnumWindows((hwnd, _) =>
        {
            if (!Win32.IsWindowVisible(hwnd) || Win32.IsIconic(hwnd) || Win32.IsCloaked(hwnd)) return true;
            Win32.GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == own) return true;
            long ex = (long)Win32.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE);
            if ((ex & (Win32.WS_EX_TRANSPARENT | Win32.WS_EX_TOOLWINDOW)) != 0) return true;
            if (!Win32.GetWindowRect(hwnd, out var r) || r.Width < 50 || r.Height < 50 || !r.Intersects(area)) return true;
            found = hwnd;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>Görünür, başlıklı üst düzey pencereler (kendi pencerelerimiz hariç).</summary>
    public static IReadOnlyList<WindowInfo> ListWindows()
    {
        var own = Environment.ProcessId;
        var list = new List<WindowInfo>();
        var names = new Dictionary<uint, string>();
        Win32.EnumWindows((hwnd, _) =>
        {
            if (!Win32.IsWindowVisible(hwnd) || Win32.IsCloaked(hwnd)) return true;
            var title = Win32.WindowTitle(hwnd);
            if (string.IsNullOrWhiteSpace(title)) return true;
            Win32.GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == own) return true;
            if (!Win32.GetWindowRect(hwnd, out var r) || r.Width < 160 || r.Height < 120) return true;
            if (!names.TryGetValue(pid, out var proc))
            {
                try { proc = Process.GetProcessById((int)pid).ProcessName; } catch { proc = ""; }
                names[pid] = proc;
            }
            if (proc is "TextInputHost" or "ApplicationFrameHost" or "SystemSettings" && title is "Microsoft Text Input Application") return true;
            list.Add(new WindowInfo(hwnd, title, proc));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>Başlığında verilen parça geçen ilk görünür pencere.</summary>
    public static WindowInfo? FindWindow(string titlePart)
    {
        if (string.IsNullOrWhiteSpace(titlePart)) return null;
        // Tarayıcı sekmesi başlığında "chiaki-ng" ya da "Remote Play" geçebilir (ör. GitHub sayfası): o pencere konsol değildir.
        var all = ListWindows().Where(x => !Browsers.Contains(x.Process)).ToList();
        return all.FirstOrDefault(w => w.Title.Equals(titlePart, StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(w => w.Title.Contains(titlePart, StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(w => w.Process.Equals(titlePart, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>PS5 Remote Play, chiaki-ng ya da yakalama kartı penceresi bul.</summary>
    private static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "opera", "opera_gx", "brave", "vivaldi", "arc", "iexplore", "explorer", "Code", "devenv",
        "Discord", "OyunCevirmen",
    };

    public static WindowInfo? FindConsoleWindow()
    {
        // Tarayıcı sekmesi başlığında "chiaki-ng" ya da "Remote Play" geçebilir (ör. GitHub sayfası): o pencere konsol değildir.
        var all = ListWindows().Where(x => !Browsers.Contains(x.Process)).ToList();
        foreach (var hint in ConsoleWindowHints)
        {
            // Aynı programın birden çok penceresi olabilir (ör. chiaki-ng'de konsol listesi + yayın penceresi):
            // oyun görüntüsü genelde en büyüğüdür.
            var w = all.Where(x => x.Title.Contains(hint, StringComparison.OrdinalIgnoreCase)
                                   || x.Process.Contains(hint.Replace(" ", ""), StringComparison.OrdinalIgnoreCase))
                       .OrderByDescending(x => Win32.ClientRectOnScreen(x.Handle) is var r ? (long)r.Width * r.Height : 0)
                       .FirstOrDefault();
            if (w is not null) return w;
        }
        return null;
    }

    /// <summary>Monitörler: (ad, sınırlar). İlk sıradaki birincil monitördür.</summary>
    public static IReadOnlyList<(string Name, RECT Bounds)> Monitors()
    {
        return System.Windows.Forms.Screen.AllScreens
            .OrderByDescending(s => s.Primary)
            .Select((s, i) => ($"Ekran {i + 1}{(s.Primary ? " (ana)" : "")} — {s.Bounds.Width}x{s.Bounds.Height}",
                new RECT(s.Bounds.Left, s.Bounds.Top, s.Bounds.Right, s.Bounds.Bottom)))
            .ToList();
    }
}
