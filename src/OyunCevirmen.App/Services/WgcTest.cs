using System.Diagnostics;
using System.IO;
using OyunCevirmen.App.Capture;

namespace OyunCevirmen.App.Services;

/// <summary>
/// Sınama: <c>OyunCevirmen.exe --wgctest &lt;hwnd ya da başlık&gt; &lt;klasör&gt;</c>. Pencereyi 3 sn GPU yoluyla
/// (WindowStream) okur, son kareyi wgc.png'ye, süreleri (ilk kare, ortalama kopya, PrintWindow karşılaştırması) wgc.txt'ye yazar.
/// </summary>
public static class WgcTest
{
    public static int Run(string[] args)
    {
        var rest = args.SkipWhile(a => a != "--wgctest").Skip(1).ToArray();
        var dir = rest.Length > 1 ? rest[1] : ".";
        Directory.CreateDirectory(dir);
        var log = new List<string>();
        try
        {
            var key = rest.FirstOrDefault() ?? "";
            IntPtr hwnd = long.TryParse(key.Replace("0x", ""), key.StartsWith("0x") ? System.Globalization.NumberStyles.HexNumber : System.Globalization.NumberStyles.Integer, null, out var n)
                ? (IntPtr)n
                : ScreenCapture.FindWindow(key)?.Handle ?? IntPtr.Zero;
            log.Add($"pencere: 0x{hwnd:X} '{Native.Win32.WindowTitle(hwnd)}'; WGC destekli: {WindowStream.IsSupported}");
            if (hwnd == IntPtr.Zero) return 2;

            var total = Stopwatch.StartNew();
            Frame? first = WindowStream.TryCapture(hwnd);
            log.Add($"ilk çağrı (kurulum + en çok 150 ms bekleme): {total.ElapsedMilliseconds} ms, kare {(first is null ? "yok" : "var")}");
            while (first is null && total.ElapsedMilliseconds < 2000) first = WindowStream.TryCapture(hwnd);
            log.Add($"ilk kare: {(first is null ? "YOK" : $"{total.ElapsedMilliseconds} ms, {first.Width}x{first.Height}")}" +
                    $" (akışa göre {WindowStream.Stats.FirstFrameMs} ms, ilk kopya {WindowStream.Stats.LastCopyMs:0.00} ms)");

            var times = new List<double>();
            Frame? last = first;
            var run = Stopwatch.StartNew();
            while (run.ElapsedMilliseconds < 3000)
            {
                var sw = Stopwatch.StartNew();
                var f = WindowStream.TryCapture(hwnd);
                times.Add(sw.Elapsed.TotalMilliseconds);
                if (f is not null) last = f;
                Thread.Sleep(30);
            }
            var st = WindowStream.Stats;
            log.Add($"GPU okuma: {times.Count} çağrı, ortalama {times.Average():0.00} ms, en çok {times.Max():0.00} ms; " +
                    $"akış ilk kare {st.FirstFrameMs} ms, {st.Copies} kopya, son kopya {st.LastCopyMs:0.00} ms");

            var pw = new List<double>();
            Frame? pf = null;
            for (int i = 0; i < 20; i++)
            {
                var sw = Stopwatch.StartNew();
                pf = ScreenCapture.TryPrintWindow(hwnd) ?? pf;
                pw.Add(sw.Elapsed.TotalMilliseconds);
            }
            log.Add($"PrintWindow: 20 çağrı, ortalama {pw.Average():0.00} ms, en çok {pw.Max():0.00} ms, boyut {pf?.Width}x{pf?.Height}");

            // İkinci kurulum: ilk karenin gecikmesi tek seferlik ısınma mı.
            WindowStream.Reset();
            var again = Stopwatch.StartNew();
            Frame? second = null;
            while (second is null && again.ElapsedMilliseconds < 2000) second = WindowStream.TryCapture(hwnd);
            log.Add($"yeniden kurulumda ilk kare: {(second is null ? "YOK" : $"{again.ElapsedMilliseconds} ms")}");

            if (last is not null) Save(last, Path.Combine(dir, "wgc.png"));
            if (pf is not null) Save(pf, Path.Combine(dir, "printwindow.png"));
            WindowStream.Reset();
            log.Add("bitti");
            return last is null ? 3 : 0;
        }
        catch (Exception e)
        {
            log.Add("HATA: " + e);
            return 1;
        }
        finally
        {
            File.WriteAllLines(Path.Combine(dir, "wgc.txt"), log);
        }
    }

    private static void Save(Frame f, string path)
    {
        using var bmp = new System.Drawing.Bitmap(f.Width, f.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, f.Width, f.Height), System.Drawing.Imaging.ImageLockMode.WriteOnly, bmp.PixelFormat);
        for (int y = 0; y < f.Height; y++)
            System.Runtime.InteropServices.Marshal.Copy(f.Pixels, y * f.Stride, data.Scan0 + y * data.Stride, f.Stride);
        bmp.UnlockBits(data);
        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }
}
