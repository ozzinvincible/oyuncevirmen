using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using OyunCevirmen.App.Native;

namespace OyunCevirmen.App.UI;

/// <summary>
/// Bilgisayara bağlı bütün ekranların küçük haritası (Windows'un ekran ayarlarındaki gibi) ve üstünde altyazı penceresini
/// temsil eden kutu. Kutu fareyle başka ekrana sürüklenip bırakılır, sağ alt köşesinden boyutlanır; bir ekrana çift
/// tıklamak altyazıyı o ekranın tamamına yayar. Koordinatlar fiziksel piksel, sanal masaüstü.
/// </summary>
public sealed class MonitorMap : FrameworkElement
{
    private enum Drag { None, Move, Resize }

    private static readonly Color Accent = Color.FromRgb(0x2F, 0xD3, 0xA8);
    private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface FaceLight = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private IReadOnlyList<(string Name, RECT Bounds)> _monitors = Array.Empty<(string, RECT)>();
    private RECT _box;
    private double _scale = 1, _ox, _oy;
    private int _vx, _vy;
    private Drag _drag;
    private Point _start;
    private RECT _from;

    /// <summary>Kutu sürüklenirken.</summary>
    public event Action<RECT>? BoxMoving;
    /// <summary>Kutu bırakıldı (ekrana oturtuldu).</summary>
    public event Action<RECT>? BoxCommitted;

    public MonitorMap()
    {
        Focusable = false;
        ClipToBounds = true;
        MinHeight = 160;
    }

    public IReadOnlyList<(string Name, RECT Bounds)> Monitors
    {
        get => _monitors;
        set { _monitors = value; InvalidateVisual(); }
    }

    public RECT Box
    {
        get => _box;
        set { if (_drag == Drag.None) { _box = value; InvalidateVisual(); } }
    }

    /// <summary>Kutu kapalıysa (altyazı penceresi kullanılmıyorsa) soluk çizilir.</summary>
    public bool BoxActive { get; set; } = true;

    private void ComputeTransform()
    {
        if (_monitors.Count == 0) return;
        int l = _monitors.Min(m => m.Bounds.Left), t = _monitors.Min(m => m.Bounds.Top);
        int r = _monitors.Max(m => m.Bounds.Right), b = _monitors.Max(m => m.Bounds.Bottom);
        _vx = l;
        _vy = t;
        double pad = 14;
        double w = Math.Max(1, ActualWidth - 2 * pad), h = Math.Max(1, ActualHeight - 2 * pad);
        _scale = Math.Min(w / Math.Max(1, r - l), h / Math.Max(1, b - t));
        _ox = pad + (w - (r - l) * _scale) / 2;
        _oy = pad + (h - (b - t) * _scale) / 2;
    }

    private Rect ToView(RECT r) => new(_ox + (r.Left - _vx) * _scale, _oy + (r.Top - _vy) * _scale, r.Width * _scale, r.Height * _scale);

    private Rect HandleRect(Rect box) => new(box.Right - 12, box.Bottom - 12, 12, 12);

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x0B, 0x0F, 0x15)), new Pen(new SolidColorBrush(Color.FromRgb(0x2A, 0x33, 0x42)), 1),
            new Rect(0, 0, ActualWidth, ActualHeight), 10, 10);
        if (_monitors.Count == 0) return;
        ComputeTransform();
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        int cx = _box.Left + _box.Width / 2, cy = _box.Top + _box.Height / 2;

        for (int i = 0; i < _monitors.Count; i++)
        {
            var (_, bounds) = _monitors[i];
            var v = ToView(bounds);
            v.Inflate(-2, -2);
            bool host = BoxActive && cx >= bounds.Left && cx < bounds.Right && cy >= bounds.Top && cy < bounds.Bottom;
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x17, 0x1E, 0x29)),
                new Pen(new SolidColorBrush(host ? Accent : Color.FromRgb(0x3A, 0x46, 0x58)), host ? 2 : 1), v, 6, 6);
        }

        if (!_box.IsEmpty)
        {
            var b = ToView(_box);
            byte alpha = BoxActive ? (byte)0x70 : (byte)0x28;
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(alpha, Accent.R, Accent.G, Accent.B)),
                new Pen(new SolidColorBrush(BoxActive ? Accent : Color.FromArgb(0x90, Accent.R, Accent.G, Accent.B)), 2), b, 4, 4);
            var label = new FormattedText("TR altyazı", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 12, Brushes.White, dpi);
            if (b.Width > label.Width + 90 && b.Height > label.Height + 4)
                dc.DrawText(label, new Point(b.Right - label.Width - 18, b.Top + (b.Height - label.Height) / 2));
            else if (b.Width > label.Width + 10 && b.Height > 2 * label.Height + 8)
                dc.DrawText(label, new Point(b.Left + (b.Width - label.Width) / 2, b.Bottom - label.Height - 6));
            var h = HandleRect(b);
            dc.DrawRectangle(Brushes.White, new Pen(new SolidColorBrush(Accent), 1.5), h);
        }

        for (int i = 0; i < _monitors.Count; i++)
        {
            var (name, bounds) = _monitors[i];
            var v = ToView(bounds);
            v.Inflate(-2, -2);
            // Ekran adı: "Ekran 1 (ana)" ve çözünürlük.
            var parts = name.Split(" — ");
            var title = new FormattedText(parts[0], CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 12.5, Brushes.White, dpi);
            var size = new FormattedText(parts.Length > 1 ? parts[1].Replace('x', '×') : "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, FaceLight, 11.5,
                new SolidColorBrush(Color.FromRgb(0x8A, 0x96, 0xA8)), dpi);
            if (v.Width > title.Width + 12 && v.Height > 34)
            {
                dc.DrawText(title, new Point(v.Left + 9, v.Top + 7));
                if (v.Height > 50) dc.DrawText(size, new Point(v.Left + 9, v.Top + 24));
            }
            else if (v.Width > 22 && v.Height > 16)
            {
                var num = new FormattedText((i + 1).ToString(CultureInfo.InvariantCulture), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 12, Brushes.White, dpi);
                dc.DrawText(num, new Point(v.Left + 6, v.Top + 3));
            }
        }

    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.GetPosition(this);
        if (_drag == Drag.None)
        {
            if (_box.IsEmpty || _monitors.Count == 0) { Cursor = null; return; }
            var b = ToView(_box);
            Cursor = HandleRect(b).Contains(p) ? Cursors.SizeNWSE : b.Contains(p) ? Cursors.SizeAll : MonitorAt(p) is not null ? Cursors.Hand : null;
            return;
        }
        int dx = (int)Math.Round((p.X - _start.X) / _scale), dy = (int)Math.Round((p.Y - _start.Y) / _scale);
        _box = _drag == Drag.Move
            ? new RECT(_from.Left + dx, _from.Top + dy, _from.Right + dx, _from.Bottom + dy)
            : new RECT(_from.Left, _from.Top, _from.Left + Math.Max(240, _from.Width + dx), _from.Top + Math.Max(60, _from.Height + dy));
        InvalidateVisual();
        BoxMoving?.Invoke(_box);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_monitors.Count == 0) return;
        ComputeTransform();
        var p = e.GetPosition(this);
        var b = ToView(_box);
        if (e.ClickCount == 2 && MonitorAt(p) is { } target && !HandleRect(b).Contains(p))
        {
            // Çift tık: altyazı o ekranın tamamını kaplasın (kasa ekranı gibi küçük ekranlar için).
            _box = target;
            InvalidateVisual();
            BoxCommitted?.Invoke(_box);
            e.Handled = true;
            return;
        }
        if (_box.IsEmpty) return;
        if (HandleRect(b).Contains(p)) _drag = Drag.Resize;
        else if (b.Contains(p)) _drag = Drag.Move;
        else return;
        _start = p;
        _from = _box;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_drag == Drag.None) return;
        _drag = Drag.None;
        ReleaseMouseCapture();
        _box = SnapToMonitor(_box);
        InvalidateVisual();
        BoxCommitted?.Invoke(_box);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_drag == Drag.None) return;
        _drag = Drag.None;
        _box = SnapToMonitor(_box);
        InvalidateVisual();
        BoxCommitted?.Invoke(_box);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        InvalidateVisual();
    }

    private RECT? MonitorAt(Point p)
    {
        foreach (var (_, bounds) in _monitors)
            if (ToView(bounds).Contains(p)) return bounds;
        return null;
    }

    /// <summary>Kutuyu ortası hangi ekrandaysa o ekranın içine oturtur (taşan kısmı içeri alır, büyükse küçültür).</summary>
    public RECT SnapToMonitor(RECT box)
    {
        if (_monitors.Count == 0) return box;
        int cx = box.Left + box.Width / 2, cy = box.Top + box.Height / 2;
        var m = _monitors.Select(x => x.Bounds)
            .OrderBy(r => cx >= r.Left && cx < r.Right && cy >= r.Top && cy < r.Bottom ? 0 : 1)
            .ThenBy(r => Math.Pow(Math.Clamp(cx, r.Left, r.Right) - cx, 2) + Math.Pow(Math.Clamp(cy, r.Top, r.Bottom) - cy, 2))
            .First();
        int w = Math.Min(box.Width, m.Width), h = Math.Min(box.Height, m.Height);
        int x = Math.Clamp(box.Left, m.Left, m.Right - w), y = Math.Clamp(box.Top, m.Top, m.Bottom - h);
        return new RECT(x, y, x + w, y + h);
    }
}
