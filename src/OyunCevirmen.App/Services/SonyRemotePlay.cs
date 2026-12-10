using System.Diagnostics;
using System.IO;
using OyunCevirmen.App.Capture;

namespace OyunCevirmen.App.Services;

/// <summary>
/// Sony'nin resmî PS Remote Play uygulaması: chiaki-ng kullanmak istemeyenler için ikinci yol. Giriş ve PS5'e bağlanma
/// o uygulamanın içinde yapılır; Oyun Çevirmen yalnız penceresini bulup okur.
/// </summary>
public static class SonyRemotePlay
{
    public const string DownloadUrl = "https://remoteplay.dl.playstation.net/remoteplay/lang/tr/index.html";
    private const string ProcessName = "RemotePlay";

    /// <summary>Kurulu PS Remote Play'in yolu; kurulu değilse null.</summary>
    public static string? ExePath()
    {
        foreach (var root in new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles })
        {
            var path = Path.Combine(Environment.GetFolderPath(root), "Sony", "PS Remote Play", "RemotePlay.exe");
            if (File.Exists(path)) return path;
        }
        return null;
    }

    public static bool Installed => ExePath() is not null;

    /// <summary>Açık PS Remote Play penceresi (birden çoksa en büyüğü: görüntü penceresi); yoksa null.</summary>
    public static WindowInfo? FindWindow() =>
        ScreenCapture.ListWindows()
            .Where(w => w.Process.Equals(ProcessName, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(w => Native.Win32.ClientRectOnScreen(w.Handle) is var r ? (long)r.Width * r.Height : 0)
            .FirstOrDefault();

    /// <summary>PS Remote Play'i açar (zaten açıksa öne getirmez, yalnız çalıştığından emin olur).</summary>
    public static bool Launch()
    {
        if (Process.GetProcessesByName(ProcessName).Length > 0) return true;
        var exe = ExePath();
        if (exe is null) return false;
        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! });
        return true;
    }

    public static void OpenDownloadPage() => SystemCheck.Open(DownloadUrl);
}
