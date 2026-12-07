using System.Globalization;
using System.Windows.Data;

namespace OyunCevirmen.App.UI;

/// <summary>Enum ↔ ComboBoxItem.Tag (dize) dönüştürücü.</summary>
public sealed class EnumStringConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value?.ToString();

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string s && targetType.IsEnum && Enum.TryParse(targetType, s, out var result)) return result;
        return Binding.DoNothing;
    }
}
