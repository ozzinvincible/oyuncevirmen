using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using OyunCevirmen.App.Capture;
using OyunCevirmen.App.Native;
using OyunCevirmen.Core.Text;

using TextBox = OyunCevirmen.Core.Text.TextBox;
using Path = System.Windows.Shapes.Path;
using Frame = OyunCevirmen.App.Capture.Frame;

namespace OyunCevirmen.App.Overlay;

/// <summary>
/// Okuma bölgesi seçici: hedefin (ekran/pencere) donmuş görüntüsünü gösterir, fareyle dikdörtgen çizilir.
/// Enter / çift tık onaylar, Esc vazgeçer. Sonuç hedefe oranla döner.
/// </summary>
public sealed class RegionSelectWindow : Window
{
    private readonly RECT _target;
    private readonly bool _hideFromCapture;
    private readonly Canvas _canvas = new();
    private readonly Rectangle _rect;
    private readonly Rectangle _fill;
    private readonly Path _shade;
    private readonly TextBlock _hint;
    private readonly Border _label;
    private readonly TextBlock _labelText;
    private Point _start;
    private bool _dragging;
    private Rect _selection;

    public TextBox? Result { get; private set; }

    /// <param name="hideFromCapture">
    /// true: ekran yakalamadan gizli (yalnız bu bilgisayarın ekranında). Parsec/OBS ile bakılıyorsa false olmalı, yoksa
    /// seçici uzaktaki görüntüde hiç görünmez.
    /// </param>
    public RegionSelectWindow(RECT target, Frame? background, TextBox current, bool hideFromCapture = true)
    {
        _target = target;
        _hideFromCapture = hideFromCapture;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Cursor = Cursors.Cross;
        Background = Brushes.Black;
        Title = "Bölge seç";

        if (background is not null)
        {
            var bmp = BitmapSource.Create(background.Width, background.Height, 96, 96, PixelFormats.Bgra32, null, background.Pixels, background.Stride);
            var img = new Image { Source = bmp, Stretch = Stretch.Fill };
            img.SetBinding(WidthProperty, new System.Windows.Data.Binding("ActualWidth") { Source = _canvas });
            img.SetBinding(HeightProperty, new System.Windows.Data.Binding("ActualHeight") { Source = _canvas });
            _canvas.Children.Add(img);
        }

        _shade = new Path { Fill = new SolidColorBrush(Color.FromArgb(160, 0, 0, 0)) };
        _canvas.Children.Add(_shade);
        // Seçilen alan: hafif sarı dolgu + kalın kesikli sarı kenar, oyunun renklerinden ayrışsın.
        _fill = new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(40, 255, 214, 10)), IsHitTestVisible = false };
        _canvas.Children.Add(_fill);
        _rect = new Rectangle
        {
            Stroke = new SolidColorBrush(Color.FromRgb(255, 214, 10)),
            StrokeThickness = 4,
            StrokeDashArray = new DoubleCollection { 3, 1.5 },
            Fill = Brushes.Transparent,
            IsHitTestVisible = false,
        };
        _canvas.Children.Add(_rect);
        _labelText = new TextBlock { Foreground = Brushes.Black, FontSize = 15, FontWeight = FontWeights.SemiBold };
        _label = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(255, 214, 10)),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 3, 8, 4),
            Child = _labelText,
            IsHitTestVisible = false,
        };
        _canvas.Children.Add(_label);
        _hint = new TextBlock
        {
            Text = "Altyazının çıktığı alanı fareyle sürükleyip çizin; bırakınca kaydedilir.   •   Esc / sağ tık: vazgeç",
            Foreground = Brushes.White,
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Padding = new Thickness(16, 8, 16, 10),
            Background = new SolidColorBrush(Color.FromArgb(220, 18, 24, 32)),
        };
        _canvas.Children.Add(_hint);
        Content = _canvas;

        Loaded += (_, _) =>
        {
            _selection = new Rect(current.Left * ActualWidth, current.Top * ActualHeight, current.Width * ActualWidth, current.Height * ActualHeight);
            Canvas.SetLeft(_hint, (ActualWidth - 900) / 2 > 0 ? (ActualWidth - 900) / 2 : 10);
            Canvas.SetTop(_hint, 24);
            Draw();
            Activate();
            Focus();
        };
        MouseLeftButtonDown += OnDown;
        MouseMove += OnMove;
        // Fare bırakılınca seçim hemen kaydedilir (Enter'a basmak gerekmez). Çok küçük çizimde (yanlışlıkla tık) bekler.
        MouseLeftButtonUp += (_, _) =>
        {
            if (!_dragging) return;
            _dragging = false;
            ReleaseMouseCapture();
            Confirm();
        };
        MouseRightButtonUp += (_, _) => { DialogResult = false; Close(); };
        KeyDown += OnKey;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (_hideFromCapture) Win32.SetWindowDisplayAffinity(hwnd, Win32.WDA_EXCLUDEFROMCAPTURE);
        Win32.SetWindowPos(hwnd, Win32.HWND_TOPMOST, _target.Left, _target.Top, _target.Width, _target.Height, Win32.SWP_SHOWWINDOW);
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            Confirm();
            return;
        }
        _start = e.GetPosition(_canvas);
        _dragging = true;
        CaptureMouse();
        _selection = new Rect(_start, _start);
        Draw();
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        _selection = new Rect(_start, e.GetPosition(_canvas));
        Draw();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { DialogResult = false; Close(); }
        else if (e.Key == Key.Enter) Confirm();
    }

    private void Confirm()
    {
        if (_selection.Width < 24 || _selection.Height < 12) return;
        double w = Math.Max(1, ActualWidth), h = Math.Max(1, ActualHeight);
        Result = new TextBox(_selection.Left / w, _selection.Top / h, _selection.Right / w, _selection.Bottom / h).Clamp();
        DialogResult = true;
        Close();
    }

    private void Draw()
    {
        Canvas.SetLeft(_rect, _selection.Left);
        Canvas.SetTop(_rect, _selection.Top);
        _rect.Width = _selection.Width;
        _rect.Height = _selection.Height;
        Canvas.SetLeft(_fill, _selection.Left);
        Canvas.SetTop(_fill, _selection.Top);
        _fill.Width = _selection.Width;
        _fill.Height = _selection.Height;

        // Etiket: seçimin hemen üstünde (yer yoksa içinde), boyut ve ne olacağı.
        bool big = _selection.Width >= 24 && _selection.Height >= 12;
        _label.Visibility = _selection.Width > 0 ? Visibility.Visible : Visibility.Collapsed;
        _labelText.Text = _dragging
            ? $"Okunacak alan  {_selection.Width:0} × {_selection.Height:0}" + (big ? "  —  bırakınca kaydedilir" : "")
            : "Şu anki okuma alanı  —  yeni alan çizin ya da Enter ile aynen kaydedin";
        _label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double ly = _selection.Top - _label.DesiredSize.Height - 6;
        if (ly < 4) ly = _selection.Top + 6;
        Canvas.SetLeft(_label, Math.Clamp(_selection.Left, 4, Math.Max(4, ActualWidth - _label.DesiredSize.Width - 4)));
        Canvas.SetTop(_label, ly);
        var outer = new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight));
        var inner = new RectangleGeometry(_selection);
        _shade.Data = new CombinedGeometry(GeometryCombineMode.Exclude, outer, inner);
    }
}
