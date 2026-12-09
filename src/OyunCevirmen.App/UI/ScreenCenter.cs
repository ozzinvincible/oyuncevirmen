using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using OyunCevirmen.App.Native;

namespace OyunCevirmen.App.UI;

/// <summary>
/// Uygulamanın pencerelerini (ana pencere, giriş, kurulum sihirbazı, rehber ve onay kutuları) her açılışta ana ekranın
/// tam ortasına koyar. Konum gerçek piksellerle hesaplanır: farklı ölçekli ekranlarda (ör. %150 4K + %100 1080p)
/// WPF'in kendi "ekranın ortası" hesabı kayıyor, kutular ekranın kenarında ya da yarısı başka ekranda açılıyordu.
/// Oyunun üstündeki katman, ayrı altyazı penceresi ve alan seçme ekranı bu kurala girmez; onların yeri ayardan gelir.
/// </summary>
public static class ScreenCenter
{
    private const uint MONITOR_DEFAULTTOPRIMARY = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor, rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    /// <summary>Ana ekranın görev çubuğu dışındaki alanı (fiziksel piksel).</summary>
    public static RECT PrimaryWorkArea()
    {
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        var mon = MonitorFromPoint(new POINT(), MONITOR_DEFAULTTOPRIMARY);
        if (mon != IntPtr.Zero && GetMonitorInfo(mon, ref mi) && !mi.rcWork.IsEmpty) return mi.rcWork;
        var wa = SystemParameters.WorkArea;
        return new RECT((int)wa.Left, (int)wa.Top, (int)wa.Right, (int)wa.Bottom);
    }

    /// <summary>Verilen boyuttaki bir dikdörtgenin çalışma alanının ortasındaki yeri; alana sığmıyorsa alana göre küçültülür.</summary>
    public static RECT CenteredIn(RECT area, int width, int height)
    {
        width = Math.Min(width, area.Width);
        height = Math.Min(height, area.Height);
        int x = area.Left + (area.Width - width) / 2;
        int y = area.Top + (area.Height - height) / 2;
        return new RECT(x, y, x + width, y + height);
    }

    /// <summary>Penceriyi ana ekranın ortasına taşır (ekrana sığmıyorsa küçültür). Tam ekran (büyütülmüş) pencereye dokunmaz.</summary>
    public static void Center(Window w)
    {
        if (w.WindowState != WindowState.Normal) return;
        var hwnd = new WindowInteropHelper(w).Handle;
        if (hwnd == IntPtr.Zero || !Win32.GetWindowRect(hwnd, out var r) || r.IsEmpty) return;
        var area = PrimaryWorkArea();
        var target = CenteredIn(area, r.Width, r.Height);
        if (target.Left == r.Left && target.Top == r.Top && target.Width == r.Width && target.Height == r.Height) return;
        Win32.SetWindowPos(hwnd, IntPtr.Zero, target.Left, target.Top, target.Width, target.Height, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
    }

    /// <summary>
    /// Pencere görününce ortalar; ekran ölçeği farklıysa Windows pencereyi taşıdıktan sonra yeniden boyutlandırır,
    /// bu yüzden o iş bitince bir kez daha ortalanır.
    /// </summary>
    public static void CenterWhenShown(Window w)
    {
        Center(w);
        w.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => Center(w));
    }

    /// <summary>Penceriyi ana ekranın tamamına (görev çubuğu hariç) yayar: arkayı karartan rehber kutusu için.</summary>
    public static void Cover(Window w)
    {
        void Apply()
        {
            var hwnd = new WindowInteropHelper(w).Handle;
            if (hwnd == IntPtr.Zero) return;
            var a = PrimaryWorkArea();
            Win32.SetWindowPos(hwnd, IntPtr.Zero, a.Left, a.Top, a.Width, a.Height, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
        }
        Apply();
        w.Dispatcher.BeginInvoke(DispatcherPriority.Background, Apply);
    }

    /// <summary>Uygulamanın kendi pencerelerinden hangileri ortalanır.</summary>
    public static bool ShouldCenter(Window w) => w is MainWindow or LoginWindow or SetupWizard or PsnLoginWindow or SplashWindow;

    /// <summary>Bütün pencereler için bir kez çağrılır (uygulama açılışında).</summary>
    public static void Register()
    {
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is Window w && ShouldCenter(w)) CenterWhenShown(w);
        }));
    }
}
