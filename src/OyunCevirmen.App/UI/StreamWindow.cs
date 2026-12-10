using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OyunCevirmen.App.Services;

namespace OyunCevirmen.App.UI;

/// <summary>
/// Uygulama içine gelen PS5 görüntüsünü ayrı, boyutlandırılabilir bir pencerede gösterir. Türkçe dublajda capiche.gg bu
/// pencereyi seçer (uygulama içi görüntünün kendi penceresi yoktur). Remote Play ya da chiaki-ng açılmaz.
/// </summary>
public sealed class StreamWindow : Window
{
    public const string WindowTitle = "Oyun Çevirmen · PS5 görüntüsü";

    private static StreamWindow? _open;

    private readonly RemotePlayService _rp;
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock _waiting = new()
    {
        Text = "PS5 görüntüsü bekleniyor…\nAna sayfadan \"PS5'te başlat\"a basın.",
        Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xA3, 0xB2)),
        FontSize = 15,
        TextAlignment = TextAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };
    private readonly DispatcherTimer _timer;
    private WriteableBitmap? _bitmap;
    private long _shown = -1;

    private StreamWindow(RemotePlayService rp)
    {
        _rp = rp;
        Title = WindowTitle;
        Width = 960;
        Height = 540 + 39;
        MinWidth = 320;
        MinHeight = 200;
        Background = Brushes.Black;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.Linear);
        var grid = new Grid();
        grid.Children.Add(_image);
        grid.Children.Add(_waiting);
        Content = grid;
        // Görüntü 30 kare/sn'ye kadar yenilenir; yeni kare yoksa hiçbir şey kopyalanmaz.
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => Tick(), Dispatcher);
        Loaded += (_, _) => { Tick(); _timer.Start(); };
        Closed += (_, _) => { _timer.Stop(); if (_open == this) _open = null; };
    }

    public static bool IsOpen => _open is not null;

    /// <summary>Pencereyi açar ya da zaten açıksa öne getirir.</summary>
    public static void ShowFor(RemotePlayService rp, Window? owner = null)
    {
        if (_open is { } w)
        {
            if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
            w.Activate();
            return;
        }
        _open = new StreamWindow(rp);
        if (owner?.Icon is { } icon) _open.Icon = icon;
        _open.Show();
    }

    public static void CloseIfOpen() => _open?.Close();

    private void Tick()
    {
        long count = _rp.FrameCount;
        if (count == _shown) return;
        var frame = _rp.LatestFrame();
        if (frame is null)
        {
            _waiting.Visibility = Visibility.Visible;
            return;
        }
        _shown = count;
        _waiting.Visibility = Visibility.Collapsed;
        if (_bitmap is null || _bitmap.PixelWidth != frame.Width || _bitmap.PixelHeight != frame.Height)
        {
            _bitmap = new WriteableBitmap(frame.Width, frame.Height, 96, 96, PixelFormats.Bgr32, null);
            _image.Source = _bitmap;
        }
        _bitmap.WritePixels(new Int32Rect(0, 0, frame.Width, frame.Height), frame.Pixels, frame.Stride, 0);
    }
}
