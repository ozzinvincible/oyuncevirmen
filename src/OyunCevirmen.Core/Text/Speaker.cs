using System.Text.RegularExpressions;

namespace OyunCevirmen.Core.Text;

/// <summary>"ARTHUR: Let's go." gibi satırlarda konuşmacı adını ayırır; ad çevrilmez.</summary>
public static partial class Speaker
{
    public static (string? Name, string Body) Split(string line)
    {
        var m = Pattern().Match(line.Trim());
        if (!m.Success) return (null, line.Trim());
        var name = m.Groups["name"].Value.Trim();
        var body = m.Groups["body"].Value.Trim();
        // En az bir harf ve gövde olmalı; "NOTE: " gibi tek kelimeler de ad olabilir, sorun değil.
        if (body.Length == 0 || !name.Any(char.IsLetter)) return (null, line.Trim());
        return (name, body);
    }

    public static string Join(string? name, string body) => name is null ? body : $"{name}: {body}";

    // Büyük harfli 1-4 sözcük (nokta, kesme, tire olabilir), en çok 32 karakter, ardından iki nokta.
    [GeneratedRegex(@"^(?<name>[A-ZÇĞİÖŞÜ][A-ZÇĞİÖŞÜ0-9.'’\-]*(?:\s+[A-ZÇĞİÖŞÜ0-9.'’\-]+){0,3})\s*:\s+(?<body>.+)$", RegexOptions.Singleline)]
    private static partial Regex Pattern();
}
