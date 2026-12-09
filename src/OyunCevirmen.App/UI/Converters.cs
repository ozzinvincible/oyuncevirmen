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

/// <summary>Hazır yama satırındaki durum: "Güncel", "Güncelleme var" ya da (depoda olmayan) "Kendi yaman".</summary>
public sealed class PackStatusConverter : IValueConverter
{
    public static Services.PackStore? Store { get; set; }

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not Core.Translation.PackEntry p || Store is null) return "";
        if (!Store.Remote.TryGetValue(p.Id, out var remote)) return Store.Remote.Count == 0 ? "" : " · kendi yaman";
        return Store.LocalSha.TryGetValue(p.Id, out var sha) && string.Equals(sha, remote.Sha256, StringComparison.OrdinalIgnoreCase)
            ? " · güncel"
            : " · güncelleme var";
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Hazır yama satırındaki oyun ikonu.</summary>
public sealed class PackIconConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is Core.Translation.PackEntry p ? Overlay.GameIcons.For(new Overlay.PackTag(p.IsPool ? p.Id[5..] : p.Id, p.GameTitle)) : null;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
