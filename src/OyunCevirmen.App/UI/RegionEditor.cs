using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

using TextBox = OyunCevirmen.Core.Text.TextBox;

namespace OyunCevirmen.App.UI;

/// <summary>
/// Oyunun canlı görüntüsünü uygulamanın içinde gösterir; okunacak alan görüntünün üstünde bir kutudur. Kutu köşelerinden
/// ya da kenarlarından çekilerek boyutlanır, ortasından tutulup taşınır, boş bir yere sürüklenerek yeniden çizilir.
/// Oyun tam ekran olsa bile (chiaki-ng, PS Remote Play) bölgeyi oyuna geçmeden buradan ayarlamak için.
/// </summary>
public sealed class RegionEditor : Border
{
    private enum Drag { None, Move, Draw, L, T, R, B, LT, RT, LB, RB }

    private static readonly Color Accent = Color.FromRgb(0x2F, 0xD3, 0xA8);
    private const double MinSize = 0.02;
    private const double Grip = 9;

    private readonly Canvas _canvas = new() { ClipToBounds = true, Background = Brushes.Transparent };
    private readonly Image _image = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    private readonly Rectangle _shadeTop = Shade(), _shadeBottom = Shade(), _shadeLeft = Shade(), _shadeRight = Shade();
    private readonly Border _box;
    private readonly Border _label;
    private readonly Rectangle[] _handles = new Rectangle[4];
    private readonly StackPanel _empty;
    private readonly TextBlock _emptyTitle;
    private readonly TextBlock _emptyText;

    private TextBox _region = new(0.15, 0.72, 0.85, 0.96);
    private Rect _img;
    private double _aspect = 16.0 / 9.0;
    private Drag _drag;
    private Point _dragStart;
    private TextBox _dragFrom;

    /// <summary>Kutu sürüklenirken (her harekette).</summary>
    public event Action<TextBox>? RegionChanging;
    /// <summary>Fare bırakıldı: yeni bölge kaydedilebilir.</summary>
    public event Action<TextBox>? RegionCommitted;

    public RegionEditor()
    {
        Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x0F, 0x15));
        BorderBrush = new SolidColorBrush(Color.FromRgb(0x2A, 0x33, 0x42));
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(10);
        ClipToBounds = true;
        Cursor = Cursors.Cross;

        _box = new Border
        {
            BorderBrush = new SolidColorBrush(Accent),
            BorderThickness = new Thickness(2),
            Background = new SolidColorBrush(Color.FromArgb(0x26, Accent.R, Accent.G, Accent.B)),
            IsHitTestVisible = false,
        };
        _label = new Border
        {
            Background = new SolidColorBrush(Accent),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 1, 6, 2),
            IsHitTestVisible = false,
            Child = new TextBlock { Text = "OKUNACAK ALAN", FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(0x06, 0x1A, 0x14)) },
        };
        for (int i = 0; i < 4; i++)
            _handles[i] = new Rectangle { Width = Grip, Height = Grip, Fill = Brushes.White, Stroke = new SolidColorBrush(Accent), StrokeThickness = 2, IsHitTestVisible = false };
        // Çerçeve, etiket ve tutamaçlar temanın vurgu rengini izler (tema yüklüyse).
        _box.SetResourceReference(Border.BorderBrushProperty, "ThemeAccent");
        _box.SetResourceReference(Border.BackgroundProperty, "ThemeAccent26");
        _label.SetResourceReference(Border.BackgroundProperty, "ThemeAccent");
        ((TextBlock)_label.Child).SetResourceReference(TextBlock.ForegroundProperty, "ThemeOnAccent");
        foreach (var h in _handles) h.SetResourceReference(Shape.StrokeProperty, "ThemeAccent");

        _emptyTitle = new TextBlock { Text = "Görüntü yok", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0xD3, 0xE0)), HorizontalAlignment = HorizontalAlignment.Center };
        _emptyText = new TextBlock { FontSize = 12.5, Foreground = new SolidColorBrush(Color.FromRgb(0x8A, 0x96, 0xA8)), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 420, Margin = new Thickness(0, 4, 0, 0) };
        _empty = new StackPanel { IsHitTestVisible = false, Children = { new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 26, Foreground = new SolidColorBrush(Color.FromRgb(0x6B, 0x78, 0x8C)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) }, _emptyTitle, _emptyText } };

        _canvas.Children.Add(_image);
        _canvas.Children.Add(_empty);
        foreach (var r in new[] { _shadeTop, _shadeBottom, _shadeLeft, _shadeRight }) _canvas.Children.Add(r);
        _canvas.Children.Add(_box);
        foreach (var h in _handles) _canvas.Children.Add(h);
        _canvas.Children.Add(_label);
        Child = _canvas;

        SizeChanged += (_, _) => Layout();
        _canvas.MouseLeftButtonDown += OnDown;
        _canvas.MouseMove += OnMove;
        _canvas.MouseLeftButtonUp += OnUp;
        _canvas.LostMouseCapture += (_, _) => { if (_drag != Drag.None) Finish(); };
        SetEmpty("Görüntü bekleniyor…", "");
    }

    /// <summary>Yükseklik görüntünün oranına göre: genişliğin tamamı kullanılır, yanlarda boşluk kalmaz.</summary>
    protected override Size MeasureOverride(Size constraint)
    {
        base.MeasureOverride(constraint);
        double width = double.IsInfinity(constraint.Width) ? 760 : constraint.Width;
        double height = Math.Clamp(width / _aspect, 220, 560);
        if (!double.IsInfinity(constraint.Height)) height = Math.Min(height, constraint.Height);
        return new Size(width, height);
    }

    private static Rectangle Shade() => new() { Fill = new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0)), IsHitTestVisible = false };

    public TextBox Region
    {
        get => _region;
        set
        {
            if (_drag != Drag.None) return; // kullanıcı sürüklerken dışarıdan gelen değer kutuyu oynatmasın
            _region = value;
            Layout();
        }
    }

    public bool HasFrame => _image.Source is not null;

    private bool _readOnly;

    /// <summary>
    /// Yalnız gösterim (ana sayfa önizlemesi): alan çizilmez, taşınmaz; tutamaçlar gizli, etiket "Okunan alan" olur.
    /// </summary>
    public bool ReadOnly
    {
        get => _readOnly;
        set
        {
            _readOnly = value;
            Cursor = value ? Cursors.Arrow : Cursors.Cross;
            foreach (var h in _handles) h.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            ((TextBlock)_label.Child).Text = value ? "Okunan alan" : "OKUNACAK ALAN";
        }
    }

    /// <summary>Yeni kare. Boyut oranı değişirse yerleşim yenilenir.</summary>
    public void SetFrame(BitmapSource frame)
    {
        _image.Source = frame;
        _empty.Visibility = Visibility.Collapsed;
        double aspect = frame.PixelWidth / (double)Math.Max(1, frame.PixelHeight);
        if (Math.Abs(aspect - _aspect) > 0.001)
        {
            _aspect = aspect;
            InvalidateMeasure();
            Layout();
        }
    }

    /// <summary>Görüntü yokken ortada gösterilecek yazı (kutu yine düzenlenebilir).</summary>
    public void SetEmpty(string title, string text)
    {
        _image.Source = null;
        _emptyTitle.Text = title;
        _emptyText.Text = text;
        _emptyText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        _empty.Visibility = Visibility.Visible;
        Layout();
    }

    private void Layout()
    {
        double w = _canvas.ActualWidth, h = _canvas.ActualHeight;
        if (w <= 0 || h <= 0) return;
        // Görüntü oranı korunarak ortalanır (kenarlarda boşluk kalabilir).
        double iw = w, ih = w / _aspect;
        if (ih > h) { ih = h; iw = h * _aspect; }
        _img = new Rect((w - iw) / 2, (h - ih) / 2, iw, ih);
        Place(_image, _img);

        _empty.Measure(new Size(w, h));
        Canvas.SetLeft(_empty, (w - _empty.DesiredSize.Width) / 2);
        Canvas.SetTop(_empty, Math.Max(8, _img.Top + _img.Height * 0.22 - _empty.DesiredSize.Height / 2));

        var b = BoxRect();
        Place(_box, b);
        Place(_shadeTop, new Rect(_img.Left, _img.Top, _img.Width, Math.Max(0, b.Top - _img.Top)));
        Place(_shadeBottom, new Rect(_img.Left, b.Bottom, _img.Width, Math.Max(0, _img.Bottom - b.Bottom)));
        Place(_shadeLeft, new Rect(_img.Left, b.Top, Math.Max(0, b.Left - _img.Left), b.Height));
        Place(_shadeRight, new Rect(b.Right, b.Top, Math.Max(0, _img.Right - b.Right), b.Height));
        var corners = new[] { b.TopLeft, b.TopRight, b.BottomLeft, b.BottomRight };
        for (int i = 0; i < 4; i++)
        {
            Canvas.SetLeft(_handles[i], corners[i].X - Grip / 2);
            Canvas.SetTop(_handles[i], corners[i].Y - Grip / 2);
        }
        _label.Measure(new Size(w, h));
        double ly = b.Top - _label.DesiredSize.Height - 4;
        if (ly < 2) ly = b.Top + 4;
        Canvas.SetLeft(_label, Math.Clamp(b.Left, 2, Math.Max(2, w - _label.DesiredSize.Width - 2)));
        Canvas.SetTop(_label, ly);
    }

    private static void Place(FrameworkElement e, Rect r)
    {
        Canvas.SetLeft(e, r.Left);
        Canvas.SetTop(e, r.Top);
        e.Width = Math.Max(0, r.Width);
        e.Height = Math.Max(0, r.Height);
    }

    private Rect BoxRect() => new(
        _img.Left + _region.Left * _img.Width, _img.Top + _region.Top * _img.Height,
        Math.Max(1, _region.Width * _img.Width), Math.Max(1, _region.Height * _img.Height));

    private Drag HitTest(Point p)
    {
        var b = BoxRect();
        double t = Grip;
        bool nearL = Math.Abs(p.X - b.Left) <= t, nearR = Math.Abs(p.X - b.Right) <= t;
        bool nearT = Math.Abs(p.Y - b.Top) <= t, nearB = Math.Abs(p.Y - b.Bottom) <= t;
        bool inX = p.X > b.Left - t && p.X < b.Right + t, inY = p.Y > b.Top - t && p.Y < b.Bottom + t;
        if (nearL && nearT) return Drag.LT;
        if (nearR && nearT) return Drag.RT;
        if (nearL && nearB) return Drag.LB;
        if (nearR && nearB) return Drag.RB;
        if (nearL && inY) return Drag.L;
        if (nearR && inY) return Drag.R;
        if (nearT && inX) return Drag.T;
        if (nearB && inX) return Drag.B;
        if (b.Contains(p)) return Drag.Move;
        return Drag.Draw;
    }

    private static Cursor CursorFor(Drag d) => d switch
    {
        Drag.Move => Cursors.SizeAll,
        Drag.L or Drag.R => Cursors.SizeWE,
        Drag.T or Drag.B => Cursors.SizeNS,
        Drag.LT or Drag.RB => Cursors.SizeNWSE,
        Drag.RT or Drag.LB => Cursors.SizeNESW,
        _ => Cursors.Cross,
    };

    private Point ToNorm(Point p) => new(
        Math.Clamp((p.X - _img.Left) / Math.Max(1, _img.Width), 0, 1),
        Math.Clamp((p.Y - _img.Top) / Math.Max(1, _img.Height), 0, 1));

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (_readOnly) return;
        var p = e.GetPosition(_canvas);
        _drag = HitTest(p);
        _dragStart = p;
        _dragFrom = _region;
        if (_drag == Drag.Draw)
        {
            var n = ToNorm(p);
            _region = new TextBox(n.X, n.Y, Math.Min(1, n.X + 0.001), Math.Min(1, n.Y + 0.001));
            Layout();
        }
        _canvas.CaptureMouse();
        e.Handled = true;
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (_readOnly) return;
        var p = e.GetPosition(_canvas);
        if (_drag == Drag.None)
        {
            _canvas.Cursor = CursorFor(HitTest(p));
            return;
        }
        double dx = (p.X - _dragStart.X) / Math.Max(1, _img.Width);
        double dy = (p.Y - _dragStart.Y) / Math.Max(1, _img.Height);
        var f = _dragFrom;
        double l = f.Left, t = f.Top, r = f.Right, b = f.Bottom;
        switch (_drag)
        {
            case Drag.Move:
                dx = Math.Clamp(dx, -l, 1 - r);
                dy = Math.Clamp(dy, -t, 1 - b);
                l += dx; r += dx; t += dy; b += dy;
                break;
            case Drag.Draw:
                var a = ToNorm(_dragStart);
                var c = ToNorm(p);
                l = Math.Min(a.X, c.X); r = Math.Max(a.X, c.X);
                t = Math.Min(a.Y, c.Y); b = Math.Max(a.Y, c.Y);
                break;
            default:
                if (_drag is Drag.L or Drag.LT or Drag.LB) l = Math.Clamp(l + dx, 0, r - MinSize);
                if (_drag is Drag.R or Drag.RT or Drag.RB) r = Math.Clamp(r + dx, l + MinSize, 1);
                if (_drag is Drag.T or Drag.LT or Drag.RT) t = Math.Clamp(t + dy, 0, b - MinSize);
                if (_drag is Drag.B or Drag.LB or Drag.RB) b = Math.Clamp(b + dy, t + MinSize, 1);
                break;
        }
        _region = new TextBox(l, t, r, b);
        Layout();
        RegionChanging?.Invoke(_region);
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (_drag == Drag.None) return;
        _canvas.ReleaseMouseCapture();
        Finish();
    }

    private void Finish()
    {
        var wasDraw = _drag == Drag.Draw;
        _drag = Drag.None;
        // Yanlışlıkla tıklama: çok küçük kutu çizildiyse eski bölgeye dön.
        if (wasDraw && (_region.Width < MinSize || _region.Height < MinSize))
        {
            _region = _dragFrom;
            Layout();
            return;
        }
        RegionCommitted?.Invoke(_region);
    }
}
