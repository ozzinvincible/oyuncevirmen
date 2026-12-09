using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QRCoder;

namespace OyunCevirmen.App.UI;

/// <summary>
/// Ana sayfadaki "Telefonda göster" / "TV'de göster" penceresi: ana pencerenin üstünü karartır, ortada QR kodu ve adresi
/// gösterir. Telefon QR kodu okutunca siyah bir tarayıcı sayfası açılır, çeviriler oraya anında düşer (ikinci ekran sunucusu).
/// </summary>
public sealed class ShowOnDeviceWindow : Window
{
    private static readonly Color Teal = Color.FromRgb(0x2F, 0xD3, 0xA8);
    private static readonly Color Muted = Color.FromRgb(0x8E, 0x99, 0xA8);
    private static readonly Color Line = Color.FromRgb(0x26, 0x30, 0x3A);
    private static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");

    /// <param name="tv">TV kipi: adres büyük yazılır (TV'ler QR okutamaz), QR telefon için yine durur.</param>
    /// <param name="urls">Bu bilgisayarın yerel ağ adresleri (ilki QR'a girer). Boşsa sunucu açılamamıştır.</param>
    /// <param name="error">Sunucu açılamadıysa nedeni.</param>
    public ShowOnDeviceWindow(Window owner, bool tv, IReadOnlyList<string> urls, string? error, Action firewall, Action openHere)
    {
        Owner = owner;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Background = new SolidColorBrush(Color.FromArgb(0xC8, 0x05, 0x07, 0x0A));
        Title = tv ? "TV'de göster" : "Telefonda göster";
        WindowStartupLocation = WindowStartupLocation.Manual;
        var wa = SystemParameters.WorkArea;
        (Left, Top, Width, Height) = (wa.Left, wa.Top, wa.Width, wa.Height);
        SourceInitialized += (_, _) => ScreenCenter.Cover(this);
        Loaded += (_, _) => ScreenCenter.Cover(this);

        var url = urls.FirstOrDefault();

        // Başlık
        var chip = new Border
        {
            Width = 46, Height = 46, CornerRadius = new CornerRadius(13), Background = new SolidColorBrush(Color.FromArgb(0x33, Teal.R, Teal.G, Teal.B)),
            Child = new TextBlock { Text = tv ? "" : "", FontFamily = Icons, FontSize = 20, Foreground = new SolidColorBrush(Teal), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        var close = new Button
        {
            Width = 34, Height = 34, Cursor = Cursors.Hand, Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x20, 0x28)), Foreground = new SolidColorBrush(Muted),
            BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Top, ToolTip = "Kapat (Esc)",
            Content = new TextBlock { Text = "", FontFamily = Icons, FontSize = 12 },
            Template = HowItWorksWindow.PillTemplate(10),
        };
        close.Click += (_, _) => Close();
        var head = new DockPanel { Margin = new Thickness(26, 22, 26, 0) };
        DockPanel.SetDock(chip, Dock.Left);
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(chip);
        head.Children.Add(close);
        head.Children.Add(new StackPanel
        {
            Margin = new Thickness(14, 0, 14, 0),
            Children =
            {
                new TextBlock { Text = tv ? "Altyazıyı TV'de göster" : "Altyazıyı telefonda göster", FontFamily = Display, FontSize = 23, FontWeight = FontWeights.Bold, Foreground = Brushes.White },
                new TextBlock { Text = "Çeviriler siyah bir tarayıcı sayfasında anında görünür. Oyun ekranın temiz kalır.", FontSize = 13.5, Foreground = new SolidColorBrush(Muted), Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap },
            },
        });

        // QR
        FrameworkElement qrBox;
        if (url is not null)
        {
            var img = new Image { Source = MakeQr(url), Width = 240, Height = 240 };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.NearestNeighbor);
            qrBox = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(16), Padding = new Thickness(14), Child = img, VerticalAlignment = VerticalAlignment.Top };
        }
        else
        {
            qrBox = new Border
            {
                Width = 268, Height = 268, CornerRadius = new CornerRadius(16), Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x20, 0x28)), VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = "Sunucu açılamadı" + (string.IsNullOrWhiteSpace(error) ? "" : ":\n" + error), Foreground = new SolidColorBrush(Muted), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(18), VerticalAlignment = VerticalAlignment.Center },
            };
        }

        // Adımlar
        var steps = new StackPanel();
        string[] lines = tv
            ? new[] { "TV ile bilgisayar aynı ağda (aynı modemde) olsun.", "TV'nin internet tarayıcısını aç ve aşağıdaki adresi yaz.", "Oyunda F10'a bas: çeviriler TV'de büyük yazıyla görünür." }
            : new[] { "Telefon bilgisayarla aynı Wi-Fi ağında olsun.", "Telefonun kamerasıyla QR kodu okut, çıkan bağlantıya dokun.", "Oyunda F10'a bas: çeviriler telefonda anında görünür." };
        for (int i = 0; i < lines.Length; i++)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
            var n = new Border
            {
                Width = 28, Height = 28, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(2), BorderBrush = new SolidColorBrush(Teal), VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = (i + 1).ToString(), FontWeight = FontWeights.Bold, FontSize = 13, Foreground = new SolidColorBrush(Teal), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            DockPanel.SetDock(n, Dock.Left);
            row.Children.Add(n);
            row.Children.Add(new TextBlock { Text = lines[i], FontSize = 14.5, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 4, 0, 0) });
            steps.Children.Add(row);
        }

        if (url is not null)
        {
            var addr = new TextBox
            {
                Text = url, IsReadOnly = true, FontSize = tv ? 26 : 18, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Teal), Background = Brushes.Transparent,
                BorderThickness = new Thickness(0), Padding = new Thickness(0), Margin = new Thickness(0, 4, 0, 0), Cursor = Cursors.IBeam,
            };
            var copy = SmallButton("", "Adresi kopyala");
            copy.Click += (_, _) => { try { Clipboard.SetText(url); } catch { } };
            var here = SmallButton("", "Bu bilgisayarda dene");
            here.Click += (_, _) => openHere();
            steps.Children.Add(new Border
            {
                Margin = new Thickness(0, 4, 0, 0), Padding = new Thickness(14, 10, 14, 12), CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(Color.FromRgb(0x0D, 0x10, 0x15)), BorderBrush = new SolidColorBrush(Line), BorderThickness = new Thickness(1),
                Child = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = "Adres", FontSize = 11.5, Foreground = new SolidColorBrush(Muted) },
                        addr,
                        new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0), Children = { copy, here } },
                    },
                },
            });
            if (urls.Count > 1)
                steps.Children.Add(new TextBlock { Text = "Açılmazsa diğer adresleri dene: " + string.Join("  ·  ", urls.Skip(1)), FontSize = 12, Foreground = new SolidColorBrush(Muted), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) });
        }

        var fw = SmallButton("", "Güvenlik duvarı izni ver");
        fw.Click += (_, _) => firewall();
        steps.Children.Add(new DockPanel
        {
            Margin = new Thickness(0, 14, 0, 0),
            Children =
            {
                fw,
                new TextBlock { Text = "Sayfa açılmıyor mu? Windows güvenlik duvarı engelliyor olabilir.", FontSize = 12, Foreground = new SolidColorBrush(Muted), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center },
            },
        });

        var body = new Grid { Margin = new Thickness(26, 22, 26, 24) };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.Children.Add(qrBox);
        Grid.SetColumn(steps, 2);
        body.Children.Add(steps);

        var dialog = new Border
        {
            Width = 780, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.FromRgb(0x12, 0x16, 0x1C)), BorderBrush = new SolidColorBrush(Line), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(22), Child = new StackPanel { Children = { head, body } },
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 60, ShadowDepth = 18, Opacity = 0.6, Color = Colors.Black },
        };
        dialog.MouseLeftButtonDown += (_, e) => e.Handled = true;
        Content = new Viewbox { Stretch = Stretch.None, StretchDirection = StretchDirection.DownOnly, Child = new Grid { Children = { dialog } } };
        MouseLeftButtonDown += (_, _) => Close();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private static Button SmallButton(string glyph, string text)
    {
        var b = new Button
        {
            Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(12, 7, 12, 7), Foreground = Brushes.White,
            Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x25, 0x2E)), BorderBrush = new SolidColorBrush(Line), BorderThickness = new Thickness(1),
            Template = HowItWorksWindow.PillTemplate(9),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 13, VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = text, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 0, 0, 0) },
                },
            },
        };
        DockPanel.SetDock(b, Dock.Right);
        return b;
    }

    internal static BitmapImage MakeQr(string text)
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(8);
        var img = new BitmapImage();
        img.BeginInit();
        img.StreamSource = new MemoryStream(png);
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.EndInit();
        img.Freeze();
        return img;
    }
}
