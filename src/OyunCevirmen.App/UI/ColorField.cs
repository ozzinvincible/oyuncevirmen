using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OyunCevirmen.App.Overlay;

namespace OyunCevirmen.App.UI;

/// <summary>
/// Renk seçici: seçili rengin kutusu, renk kodu kutusu (#RRGGBB ya da "Yellow") ve tek tıkla seçilen hazır renkler.
/// Value iki yönlü bağlanır (ayar dosyasındaki renk yazısı).
/// </summary>
public sealed class ColorField : StackPanel
{
    public static readonly string[] Palette =
    [
        "#FFFFFF", "#D9D9D9", "#8A8F98", "#1B1B1B", "#000000", "#0E1218",
        "#FFE14D", "#FFD60A", "#FFA94D", "#FF6B6B", "#F783AC", "#B197FC",
        "#74C0FC", "#66D9E8", "#7CFFCB", "#8CE99A", "#14213D", "#F4EFE3",
    ];

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(string), typeof(ColorField),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((ColorField)d).Sync()));

    public string? Value
    {
        get => (string?)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    private readonly Border _current;
    private readonly System.Windows.Controls.TextBox _code;
    private bool _syncing;

    public ColorField()
    {
        Orientation = Orientation.Horizontal;
        _current = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 8, 0),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 255, 255, 255)), BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _code = new System.Windows.Controls.TextBox { Width = 96, VerticalAlignment = VerticalAlignment.Center };
        _code.TextChanged += (_, _) =>
        {
            if (_syncing) return;
            _syncing = true;
            try { SetCurrentValue(ValueProperty, _code.Text.Trim()); UpdateSwatch(); }
            finally { _syncing = false; }
        };
        Children.Add(_current);
        Children.Add(_code);

        var swatches = new WrapPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, MaxWidth = 9 * 24 };
        foreach (var hex in Palette)
        {
            var color = OverlayWindow.ParseColor(hex, Colors.White);
            var b = new Border
            {
                Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Margin = new Thickness(2),
                Background = new SolidColorBrush(color),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)), BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand, ToolTip = hex,
            };
            b.MouseLeftButtonUp += (_, _) => _code.Text = hex;
            swatches.Children.Add(b);
        }
        Children.Add(swatches);
    }

    private void Sync()
    {
        if (_syncing) return;
        _syncing = true;
        try { _code.Text = Value ?? ""; }
        finally { _syncing = false; }
        UpdateSwatch();
    }

    private void UpdateSwatch() =>
        _current.Background = new SolidColorBrush(OverlayWindow.ParseColor(Value, Colors.Transparent));
}
