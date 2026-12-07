using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;
using OyunCevirmen.App.Services;

namespace OyunCevirmen.App.UI;

/// <summary>
/// Açılış animasyonu: logonun iki yarısı (turkuaz "T" ve turuncu "R") ekranın iki yanından dönerek gelir, ortada
/// çarpışır (parlama, şok halkası, kıvılcımlar, sarsıntı), ardından ad belirir ve logonun üstünden ışık süzülür.
/// Sinema açılış sesiyle aynı zamanda çalar. Tıklama ya da bir tuş atlatır.
/// </summary>
public sealed class SplashWindow : Window
{
    /// <summary>İki yarının çarpıştığı an (ses dosyasındaki vuruşla aynı).</summary>
    public const double Impact = 0.72;
    public const double Length = 2.65;

    private const double LogoSize = 190;
    private readonly Grid _stage = new();
    private readonly bool _sound;
    private SoundPlayer? _player;
    private bool _closing;

    public event Action? Finished;

    public SplashWindow(bool sound)
    {
        _sound = sound;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Width = 820;
        Height = 470;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Title = "Oyun Çevirmen";
        Content = _stage;
        Build();
        MouseLeftButtonDown += (_, _) => Finish();
        KeyDown += (_, _) => Finish();
        ContentRendered += (_, _) => Start();
    }

    // Animasyon için tutulan parçalar
    private Border _backdrop = null!;
    private Grid _logo = null!;
    private TranslateTransform _leftMove = null!, _rightMove = null!, _shake = null!;
    private RotateTransform _leftTurn = null!, _rightTurn = null!;
    private Path _left = null!, _right = null!, _shine = null!;
    private ScaleTransform _punch = null!, _flashScale = null!, _ringScale = null!;
    private Ellipse _flash = null!, _ring = null!;
    private Rectangle _trailLeft = null!, _trailRight = null!, _seam = null!;
    private StackPanel _title = null!;
    private TranslateTransform _titleMove = null!;
    private BlurEffect _titleBlur = null!;
    private TextBlock _subtitle = null!;
    private Canvas _sparks = null!;
    private TranslateTransform _shineMove = null!;

    private void Build()
    {
        _shake = new TranslateTransform();
        _stage.RenderTransform = _shake;

        // Sinema perdesi: ortası hafif aydınlık koyu zemin.
        _backdrop = new Border
        {
            CornerRadius = new CornerRadius(30),
            Background = new RadialGradientBrush(Color.FromRgb(0x1A, 0x26, 0x46), Color.FromRgb(0x05, 0x08, 0x12))
            {
                RadiusX = 0.75, RadiusY = 0.85, Center = new Point(0.5, 0.42), GradientOrigin = new Point(0.5, 0.42),
            },
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            Opacity = 0,
            Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 0, Opacity = 0.6, Color = Colors.Black },
            Margin = new Thickness(24),
        };
        _stage.Children.Add(_backdrop);

        var clip = new Grid { Margin = new Thickness(24), ClipToBounds = true };
        _stage.Children.Add(clip);

        // Yarıların arkasında bıraktığı ışık izleri.
        _trailLeft = Trail(Brand.Teal1, toRight: true);
        _trailRight = Trail(Brand.Warm1, toRight: false);
        clip.Children.Add(_trailLeft);
        clip.Children.Add(_trailRight);

        // Logo (256 birimlik çizim LogoSize'a ölçeklenir).
        var canvas = new Canvas { Width = 256, Height = 256 };
        _leftMove = new TranslateTransform();
        _rightMove = new TranslateTransform();
        _leftTurn = new RotateTransform(0, 84, 128);
        _rightTurn = new RotateTransform(0, 172, 128);
        _left = new Path
        {
            Data = Brand.Half(false, true), Fill = Brand.LeftBrush(),
            RenderTransform = new TransformGroup { Children = { _leftTurn, new TranslateTransform(-3.5, Brand.BodyShiftY), _leftMove } },
            Effect = new DropShadowEffect { Color = Brand.Teal1, BlurRadius = 26, ShadowDepth = 0, Opacity = 0.55 },
        };
        _right = new Path
        {
            Data = Brand.Half(true, true), Fill = Brand.RightBrush(),
            RenderTransform = new TransformGroup { Children = { _rightTurn, new TranslateTransform(3.5, Brand.BodyShiftY), _rightMove } },
            Effect = new DropShadowEffect { Color = Brand.Warm1, BlurRadius = 26, ShadowDepth = 0, Opacity = 0.55 },
        };
        // Birleşince logonun üstünden geçen ışık.
        _shineMove = new TranslateTransform(-1.2, 0);
        var shineBrush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(1, 0.35),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.35),
                new GradientStop(Color.FromArgb(0xB0, 255, 255, 255), 0.5),
                new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.65),
            },
            RelativeTransform = _shineMove,
        };
        _shine = new Path
        {
            Data = new CombinedGeometry(GeometryCombineMode.Union, Brand.Half(false, true), Brand.Half(true, true)),
            Fill = shineBrush,
            RenderTransform = new TranslateTransform(0, Brand.BodyShiftY),
            Opacity = 0,
        };
        _seam = new Rectangle
        {
            Width = 10, Height = 96, RadiusX = 5, RadiusY = 5, Fill = Brushes.White, Opacity = 0,
            Effect = new BlurEffect { Radius = 10 },
        };
        Canvas.SetLeft(_seam, 123);
        Canvas.SetTop(_seam, 70 + Brand.BodyShiftY);
        canvas.Children.Add(_left);
        canvas.Children.Add(_right);
        canvas.Children.Add(_shine);
        canvas.Children.Add(_seam);

        _punch = new ScaleTransform(1, 1);
        _logo = new Grid
        {
            Width = LogoSize, Height = LogoSize,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 80),
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = _punch,
            Children = { new Viewbox { Child = canvas } },
        };

        // Çarpışma parlaması ve şok halkası (logonun arkasında).
        _flashScale = new ScaleTransform(0.2, 0.2);
        _flash = new Ellipse
        {
            Width = 260, Height = 260, Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = _flashScale,
            Fill = new RadialGradientBrush(Color.FromArgb(0xF0, 255, 255, 255), Color.FromArgb(0, 0x9A, 0xB4, 0xFF)),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 80),
        };
        _ringScale = new ScaleTransform(0.3, 0.3);
        _ring = new Ellipse
        {
            Width = 220, Height = 220, Opacity = 0, StrokeThickness = 3,
            Stroke = new LinearGradientBrush(Brand.Teal1, Brand.Warm2, 0),
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = _ringScale,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 80),
        };
        _sparks = new Canvas { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 80) };
        clip.Children.Add(_flash);
        clip.Children.Add(_ring);
        clip.Children.Add(_sparks);
        clip.Children.Add(_logo);

        // Ad ve alt yazı.
        var name = new TextBlock
        {
            FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"),
            FontSize = 46, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center,
        };
        name.Inlines.Add(new System.Windows.Documents.Run("Oyun ") { Foreground = new LinearGradientBrush(Color.FromRgb(0xFF, 0xFF, 0xFF), Brand.Teal1, 90) });
        name.Inlines.Add(new System.Windows.Documents.Run("Çevirmen") { Foreground = new LinearGradientBrush(Brand.Warm1, Brand.Warm2, 0) });
        _subtitle = new TextBlock
        {
            Text = "",
            Visibility = Visibility.Collapsed,
            FontSize = 17, Foreground = new SolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF)),
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0), Opacity = 0,
        };
        _titleMove = new TranslateTransform(0, 22);
        _titleBlur = new BlurEffect { Radius = 14 };
        _title = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 78),
            Opacity = 0, RenderTransform = _titleMove, Effect = _titleBlur,
            Children = { name, _subtitle },
        };
        clip.Children.Add(_title);
    }

    private static Rectangle Trail(Color c, bool toRight) => new()
    {
        Height = 6, Width = 420, RadiusX = 3, RadiusY = 3, Opacity = 0,
        HorizontalAlignment = toRight ? HorizontalAlignment.Left : HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 80),
        // Parlak uç, yarının gittiği yönde (ortaya bakan uçta) olsun.
        Fill = new LinearGradientBrush(Color.FromArgb(0, c.R, c.G, c.B), Color.FromArgb(0xD0, c.R, c.G, c.B),
            toRight ? new Point(0, 0.5) : new Point(1, 0.5), toRight ? new Point(1, 0.5) : new Point(0, 0.5)),
        Effect = new BlurEffect { Radius = 6 },
        RenderTransform = new TranslateTransform(),
    };

    private static DoubleAnimation Anim(double? from, double to, double begin, double dur, IEasingFunction? ease = null) => new()
    {
        From = from, To = to, BeginTime = TimeSpan.FromSeconds(begin), Duration = TimeSpan.FromSeconds(dur),
        EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd,
    };

    private void Start()
    {
        if (_sound)
        {
            try
            {
                var res = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/acilis.wav"));
                if (res is not null)
                {
                    _player = new SoundPlayer(res.Stream);
                    _player.Load();
                    _player.Play();
                }
            }
            catch (Exception e) { Log.Error("Açılış sesi", e); }
        }
        Play(this);
        var done = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(Length) };
        done.Tick += (_, _) => { done.Stop(); Finish(); };
        done.Start();
    }

    /// <summary>Tüm zaman çizelgesini başlatır (test, kareleri yakalamak için saati elle de sürebilir).</summary>
    private static void Play(SplashWindow w)
    {
        var flyEase = new ExponentialEase { EasingMode = EasingMode.EaseIn, Exponent = 3.2 };
        w._backdrop.BeginAnimation(OpacityProperty, Anim(0, 1, 0, 0.3));

        // Yarılar ekranın iki yanından, dönerek ve hızlanarak gelir.
        w._leftMove.BeginAnimation(TranslateTransform.XProperty, Anim(-560, 0, 0.12, Impact - 0.12, flyEase));
        w._rightMove.BeginAnimation(TranslateTransform.XProperty, Anim(560, 0, 0.12, Impact - 0.12, flyEase));
        w._leftMove.BeginAnimation(TranslateTransform.YProperty, Anim(-40, 0, 0.12, Impact - 0.12, flyEase));
        w._rightMove.BeginAnimation(TranslateTransform.YProperty, Anim(40, 0, 0.12, Impact - 0.12, flyEase));
        w._leftTurn.BeginAnimation(RotateTransform.AngleProperty, Anim(-70, 0, 0.12, Impact - 0.12, flyEase));
        w._rightTurn.BeginAnimation(RotateTransform.AngleProperty, Anim(70, 0, 0.12, Impact - 0.12, flyEase));
        w._left.BeginAnimation(OpacityProperty, Anim(0, 1, 0.12, 0.25));
        w._right.BeginAnimation(OpacityProperty, Anim(0, 1, 0.12, 0.25));

        // Işık izleri yarılarla birlikte ortaya akar, çarpışmada söner.
        foreach (var (trail, sign) in new[] { (w._trailLeft, -1.0), (w._trailRight, 1.0) })
        {
            var move = (TranslateTransform)trail.RenderTransform;
            move.BeginAnimation(TranslateTransform.XProperty, Anim(sign * 420, sign * -10, 0.12, Impact - 0.12, flyEase));
            var fade = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.Zero };
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.25))));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0.9, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(Impact - 0.05))));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(Impact + 0.2))));
            trail.BeginAnimation(OpacityProperty, fade);
        }

        // Çarpışma: parlama, şok halkası, birleşme çizgisi, yaylanma, sarsıntı, kıvılcımlar.
        w._flash.BeginAnimation(OpacityProperty, Anim(0.95, 0, Impact, 0.6, new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        w._flashScale.BeginAnimation(ScaleTransform.ScaleXProperty, Anim(0.3, 2.6, Impact, 0.6, new CubicEase { EasingMode = EasingMode.EaseOut }));
        w._flashScale.BeginAnimation(ScaleTransform.ScaleYProperty, Anim(0.3, 2.6, Impact, 0.6, new CubicEase { EasingMode = EasingMode.EaseOut }));
        w._ring.BeginAnimation(OpacityProperty, Anim(0.9, 0, Impact, 0.8, new QuadraticEase { EasingMode = EasingMode.EaseIn }));
        w._ringScale.BeginAnimation(ScaleTransform.ScaleXProperty, Anim(0.35, 3.4, Impact, 0.8, new CubicEase { EasingMode = EasingMode.EaseOut }));
        w._ringScale.BeginAnimation(ScaleTransform.ScaleYProperty, Anim(0.35, 3.4, Impact, 0.8, new CubicEase { EasingMode = EasingMode.EaseOut }));
        w._seam.BeginAnimation(OpacityProperty, Anim(1, 0, Impact, 0.45));
        var spring = new ElasticEase { EasingMode = EasingMode.EaseOut, Oscillations = 2, Springiness = 5 };
        w._punch.BeginAnimation(ScaleTransform.ScaleXProperty, Anim(1.22, 1, Impact, 0.75, spring));
        w._punch.BeginAnimation(ScaleTransform.ScaleYProperty, Anim(1.22, 1, Impact, 0.75, spring));
        var shake = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromSeconds(Impact) };
        double[] offsets = [9, -8, 6, -4, 2.5, -1, 0];
        for (int i = 0; i < offsets.Length; i++)
            shake.KeyFrames.Add(new LinearDoubleKeyFrame(offsets[i], KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.035 * (i + 1)))));
        w._shake.BeginAnimation(TranslateTransform.XProperty, shake);
        w.Sparks();

        // Ad bulanıktan netleşerek yükselir, ardından logonun üstünden ışık geçer.
        double t = Impact + 0.25;
        var soft = new CubicEase { EasingMode = EasingMode.EaseOut };
        w._title.BeginAnimation(OpacityProperty, Anim(0, 1, t, 0.5));
        w._titleMove.BeginAnimation(TranslateTransform.YProperty, Anim(22, 0, t, 0.6, soft));
        w._titleBlur.BeginAnimation(BlurEffect.RadiusProperty, Anim(14, 0, t, 0.55, soft));
        w._subtitle.BeginAnimation(OpacityProperty, Anim(0, 1, t + 0.25, 0.5));
        w._shine.BeginAnimation(OpacityProperty, Anim(1, 1, Impact + 0.55, 0.01));
        w._shineMove.BeginAnimation(TranslateTransform.XProperty, Anim(-1.2, 1.2, Impact + 0.55, 0.75, new SineEase { EasingMode = EasingMode.EaseInOut }));
    }

    private void Sparks()
    {
        var rng = new Random(7);
        Color[] colors = [Brand.Teal1, Brand.Warm1, Brand.Warm2, Colors.White, Color.FromRgb(0x9A, 0xB4, 0xFF)];
        for (int i = 0; i < 26; i++)
        {
            double size = 3 + rng.NextDouble() * 4.5;
            var dot = new Ellipse
            {
                Width = size, Height = size, Fill = new SolidColorBrush(colors[i % colors.Length]), Opacity = 0,
                Effect = new BlurEffect { Radius = 1.5 },
            };
            var move = new TranslateTransform();
            dot.RenderTransform = move;
            Canvas.SetLeft(dot, -size / 2);
            Canvas.SetTop(dot, -size / 2);
            _sparks.Children.Add(dot);
            double angle = rng.NextDouble() * Math.PI * 2, dist = 140 + rng.NextDouble() * 220;
            double dur = 0.55 + rng.NextDouble() * 0.45;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            move.BeginAnimation(TranslateTransform.XProperty, Anim(0, Math.Cos(angle) * dist, Impact, dur, ease));
            move.BeginAnimation(TranslateTransform.YProperty, Anim(0, Math.Sin(angle) * dist * 0.75, Impact, dur, ease));
            var fade = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromSeconds(Impact) };
            fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(dur))));
            dot.BeginAnimation(OpacityProperty, fade);
        }
    }

    /// <summary>Kapanış: yumuşakça büyüyüp kaybolur, sonra Finished.</summary>
    public void Finish()
    {
        if (_closing) return;
        _closing = true;
        var fade = Anim(null, 0, 0, 0.35, new QuadraticEase { EasingMode = EasingMode.EaseIn });
        fade.Completed += (_, _) =>
        {
            Finished?.Invoke();
            Close();
        };
        var grow = new ScaleTransform(1, 1, Width / 2, Height / 2);
        _stage.LayoutTransform = null;
        _backdrop.RenderTransformOrigin = new Point(0.5, 0.5);
        RenderTransformOrigin = new Point(0.5, 0.5);
        _stage.RenderTransform = new TransformGroup { Children = { _shake, grow } };
        grow.BeginAnimation(ScaleTransform.ScaleXProperty, Anim(1, 1.05, 0, 0.35));
        grow.BeginAnimation(ScaleTransform.ScaleYProperty, Anim(1, 1.05, 0, 0.35));
        BeginAnimation(OpacityProperty, fade);
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        // Ses yarıda kesilmesin: kısa ses kendi biter, oynatıcıyı bırakmak yeter.
        _player?.Dispose();
    }

#if DEBUG
    /// <summary>Geliştirme: --splashtest klasör → animasyonun belirli anlarından kareler (ses çalmaz).</summary>
    public static int Test(string[] args)
    {
        var dir = args.SkipWhile(a => a != "--splashtest").Skip(1).FirstOrDefault() ?? "acilis";
        Directory.CreateDirectory(dir);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += (_, _) =>
        {
            var w = new SplashWindow(sound: false) { Left = -4000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
            w.Finished += () => app.Shutdown();
            var started = DateTime.UtcNow;
            double[] marks = [0.3, 0.55, 0.68, 0.76, 0.85, 1.05, 1.4, 1.75, 2.4];
            int next = 0;
            CompositionTarget.Rendering += (_, _) =>
            {
                if (next >= marks.Length) return;
                double now = (DateTime.UtcNow - started).TotalSeconds;
                if (now < marks[next]) return;
                var rtb = new RenderTargetBitmap((int)w.ActualWidth, (int)w.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(w._stage);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                using var fs = File.Create(System.IO.Path.Combine(dir, $"kare-{marks[next]:0.00}.png".Replace(',', '.')));
                enc.Save(fs);
                next++;
            };
            w.ContentRendered += (_, _) => started = DateTime.UtcNow;
            w.Show();
        };
        return app.Run();
    }
#else
    public static int Test(string[] args) => 0;
#endif
}
