using System.IO;
using OyunCevirmen.Core.Settings;

namespace OyunCevirmen.App.Services;

/// <summary>
/// Sınama: <c>OyunCevirmen.exe --ps5test &lt;klasör&gt;</c>. Kayıtlı eşleştirmeyle uygulama içi görüntüyü
/// (couchsubs_native.dll) açar, ilk kareyi PNG olarak kaydeder, sonucu sonuc.txt'ye yazar ve kapanır.
/// Anahtarlar yazdırılmaz.
/// </summary>
public static class Ps5NativeTest
{
    public static int Run(string dir)
    {
        Directory.CreateDirectory(dir);
        var report = Path.Combine(dir, "sonuc.txt");
        void Write(string s) { File.AppendAllText(report, $"[{DateTime.Now:HH:mm:ss}] {s}{Environment.NewLine}"); }
        try
        {
            File.WriteAllText(report, "");
            var settings = SettingsStore.Load();
            var rp = settings.RemotePlay;
            Write($"DLL: {(NativeStream.Available ? "yüklendi" : "YÜKLENEMEDİ")}; eşleşmiş: {rp.IsPaired}; PS5: {rp.Nickname} {rp.Host}");
            if (!rp.IsPaired || !NativeStream.Available) return 2;
            // Yalnız bellekte: dublaj yolu (chiaki penceresi) değil, uygulama içi görüntü sınansın; ayarlar kaydedilmez.
            rp.Dubbing = false;
            var svc = new RemotePlayService(() => settings, () => { });
            svc.Changed += () => Write("durum: " + svc.Status);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            svc.StartAsync().GetAwaiter().GetResult();
            Write($"görüntü geldi: {sw.ElapsedMilliseconds} ms");
            Thread.Sleep(1500);
            var f = svc.LatestFrame();
            if (f is null) { Write("kare yok"); svc.Dispose(); return 3; }
            using (var bmp = new System.Drawing.Bitmap(f.Width, f.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
            {
                var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, f.Width, f.Height), System.Drawing.Imaging.ImageLockMode.WriteOnly, bmp.PixelFormat);
                for (int y = 0; y < f.Height; y++)
                    System.Runtime.InteropServices.Marshal.Copy(f.Pixels, y * f.Stride, data.Scan0 + y * data.Stride, f.Stride);
                bmp.UnlockBits(data);
                bmp.Save(Path.Combine(dir, "ps5-kare.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
            Write($"kare kaydedildi: {f.Width}x{f.Height}");
            svc.Stop();
            svc.Dispose();
            Write("bitti");
            return 0;
        }
        catch (Exception e)
        {
            Write("HATA: " + e.Message);
            return 1;
        }
    }
}
