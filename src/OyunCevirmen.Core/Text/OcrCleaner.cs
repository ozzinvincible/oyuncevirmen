using System.Text.RegularExpressions;

namespace OyunCevirmen.Core.Text;

/// <summary>
/// Yazı tanımanın oyun ekranında ürettiği çöpü temizler: harf-rakam-simge karışımı parçalar ("ou$3e"),
/// kumanda ipuçları ("[E] Interact" içindeki tuş), tek başına simgeler. "PS5", "R2", "2nd", "100m", "$500"
/// gibi olağan biçimler korunur.
/// </summary>
public static partial class OcrCleaner
{
    private const string Junk = "$@#%^*_=|\\~<>{}¢£¥§©®°±µ¶¤";
    private const string Bullets = "•■□▪▫●○◆◇►▶◀◄·";

    public static string CleanLine(string line)
    {
        line = FixDotlessI(line);
        var kept = new List<string>();
        foreach (var token in line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var (lead, core, trail) = SplitEdges(token);
            lead = string.Concat(lead.Where(c => !Bullets.Contains(c)));
            trail = string.Concat(trail.Where(c => !Bullets.Contains(c)));
            if (core.Length == 0)
            {
                if (lead.Length + trail.Length > 0 && (lead + trail).Any(c => c is '-' or '—' or '…' or '!' or '?')) kept.Add(lead + trail);
                continue;
            }
            var fixedCore = CleanCore(core);
            if (fixedCore is not null)
            {
                kept.Add(lead + fixedCore + trail);
            }
            else if (trail.Length > 0 && kept.Count > 0)
            {
                // Atılan çöpün ardındaki noktalama cümleye aittir.
                kept[^1] += trail;
            }
        }

        // Göstergenin sayısı satırın başına yapışır ("23m CESARE: Here!", "9? We'll lose").
        if (kept.Count >= 3 && LeadingNumber().IsMatch(kept[0]) && kept[1].Length > 0 && char.IsUpper(kept[1][0]))
            kept.RemoveAt(0);

        // Kesme işareti "l" / "1" okunmuşsa düzelt ("Welve" → "We've", "donlt" → "don't"); yalnız bilinen kökler.
        return Contraction().Replace(string.Join(' ', kept).Trim(), m => m.Groups["a"].Value + "'" + m.Groups["b"].Value);
    }

    /// <summary>
    /// Türkçe OCR dil paketi İngilizce "i"yi "ı", "I"yı "İ" okuyabilir ("fınd", "MİRA"). Satırda başka Türkçe harf
    /// (ğ, ş, ç, ö, ü) yoksa metin İngilizcedir; noktalı/noktasız harfleri düzelt.
    /// </summary>
    public static string FixDotlessI(string line)
    {
        if (line.IndexOfAny(['ı', 'İ']) < 0 || line.IndexOfAny(['ğ', 'ş', 'ç', 'ö', 'ü', 'Ğ', 'Ş', 'Ç', 'Ö', 'Ü']) >= 0) return line;
        return line.Replace('ı', 'i').Replace('İ', 'I');
    }

    /// <summary>En az iki harfli bir sözcüğü olan satır yazıdır; geri kalanı sayı, simge, gösterge.</summary>
    public static bool IsWords(string text)
    {
        if (text.Count(char.IsLetter) < 2) return false;
        return text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Any(w => w.Count(char.IsLetter) >= 2);
    }

    /// <summary>
    /// Okumadaki bozuk görünen sözcük sayısı: ünlüsüz ("xq", "php"), İngilizcede olmayan harfli ("eiäiii"), üç aynı harf
    /// arka arkaya ("iii"), "u"suz q ("oqcadh"), tek başına a/i/o dışı harf. Kısaltma ve ünlemler bozuk sayılmaz.
    /// </summary>
    public static int NoiseCount(string text) => LetterWords(text).Count(IsImplausible);

    /// <summary>
    /// Kısa (en çok beş sözcüklü) bir okumanın yarısı ya da fazlası bozuksa bu, yazı değil OCR çöpüdür
    /// ("tin m", "æ iffi", "Php!oqcaDh the"): çevrilmez.
    /// </summary>
    public static bool LooksLikeJunk(string text)
    {
        var words = LetterWords(text);
        if (words.Count == 0) return true;
        if (words.Count > 5) return false;
        return words.Count(IsImplausible) * 2 >= words.Count;
    }

    private static List<string> LetterWords(string text) =>
        WordSplit().Split(text)
            .Select(w => w.Trim('\'', '’', '-', '.'))
            .Where(w => w.Any(char.IsLetter))
            .ToList();

    private static bool IsImplausible(string word)
    {
        if (word.Any(c => char.IsLetter(c) && c > 'z')) return true;
        if (word.Any(char.IsDigit)) return true;
        var lower = word.ToLowerInvariant();
        if (lower.Length == 1) return lower is not ("a" or "i" or "o");
        if (Abbreviations.Contains(lower)) return false;
        // Kısa, tümü büyük harf: kısaltma (HP, XP, GPS, NPC).
        if (word.Length <= 5 && word.All(c => !char.IsLetter(c) || char.IsUpper(c))) return false;
        if (!lower.Any(c => "aeiouy".Contains(c))) return true;
        for (int i = 2; i < lower.Length; i++)
            if (char.IsLetter(lower[i]) && lower[i] == lower[i - 1] && lower[i] == lower[i - 2]) return true;
        for (int i = 0; i < lower.Length; i++)
            if (lower[i] == 'q' && (i + 1 >= lower.Length || lower[i + 1] != 'u')) return true;
        return false;
    }

    private static readonly HashSet<string> Abbreviations = new()
    {
        "mr", "mrs", "ms", "dr", "st", "jr", "sr", "vs", "lvl", "hp", "mp", "xp", "km", "kg", "cm", "mm", "pts", "hrs",
        "hmm", "hm", "shh", "sh", "psst", "brr", "mhm", "tsk", "pfft", "nth", "lb", "lbs", "ft", "mph", "tv", "pc", "gps",
    };

    [GeneratedRegex(@"[\s!?,;:/()\[\]""…]+")]
    private static partial Regex WordSplit();

    /// <summary>Tek başına kumanda/klavye ipucu satırı mı ("[E]", "(X) Select", "Hold F").</summary>
    public static bool IsButtonPrompt(string text)
    {
        var t = text.Trim();
        if (t.Length == 0) return true;
        if (ButtonOnly().IsMatch(t)) return true;
        return false;
    }

    private static string? CleanCore(string core)
    {
        if (core.Length == 0) return null;
        int letters = core.Count(char.IsLetter);
        int digits = core.Count(char.IsDigit);
        bool hasJunk = core.Any(c => Junk.Contains(c));
        if (letters == 0) return hasJunk && digits == 0 ? null : core;   // "24", "$500", "…"
        if (!hasJunk && digits == 0) return core;
        if (!hasJunk && IsUsualMix(core)) return core;
        // Gerçek sözcüğe yapışmış çöp: baştaki en az 3 harf korunur ("waters2aljd" → "waters").
        int n = 0;
        while (n < core.Length && (char.IsLetter(core[n]) || core[n] is '\'' or '’' or '-')) n++;
        var prefix = core[..n];
        return prefix.Count(char.IsLetter) >= 3 ? prefix : null;
    }

    private static bool IsUsualMix(string core) =>
        core.Split('-').All(part => !part.Any(char.IsDigit) || UsualMix().IsMatch(part));

    private static (string Lead, string Core, string Trail) SplitEdges(string token)
    {
        int start = 0, end = token.Length;
        while (start < end && IsEdge(token[start])) start++;
        while (end > start && IsEdge(token[end - 1])) end--;
        return (token[..start], token[start..end], token[end..]);
    }

    private static bool IsEdge(char c) =>
        !char.IsLetterOrDigit(c) && !Junk.Contains(c) && c != '$';

    [GeneratedRegex(@"^(?:[A-Za-z]{1,4}\d{1,4}|\d+(?:st|nd|rd|th|s|k|K|m|km|kg|cm|mm|p|x|fps|hp|HP|XP|xp|v|V|D|d|g|G|M)|[xX]\d{1,3}|\d+[.,]\d+[A-Za-z]{0,3}|\d{1,2}[:.]\d{2}(?:am|pm|AM|PM)?)$")]
    private static partial Regex UsualMix();

    [GeneratedRegex(@"^\d+(?:m|km|ft|yd)?[.?!:;]?$")]
    private static partial Regex LeadingNumber();

    [GeneratedRegex(@"^[\[\(<]?\s*(?:[A-Z0-9]|LB|RB|LT|RT|L1|L2|R1|R2|L3|R3|ESC|TAB|SHIFT|CTRL|ALT|SPACE|ENTER)\s*[\]\)>]?$")]
    private static partial Regex ButtonOnly();

    // Her kök yalnız anlamlı ekleriyle: "Held", "Weld", "Helm", "Ill", "Well" gibi gerçek sözcüklere dokunmaz.
    [GeneratedRegex(@"\b(?:(?<a>I)[l1](?<b>m|ve|ll|d)|(?<a>[Yy]ou|[Tt]hey)[l1](?<b>ve|ll|re|d)|(?<a>[Ww]e)[l1](?<b>ve|ll|re)|(?<a>[Hh]e|[Ss]he)[l1](?<b>ll|s)|(?<a>[Ii]t|[Tt]hat|[Tt]here|[Ww]ho|[Ww]hat|[Ww]here|[Ll]et)[l1](?<b>s|ll)|(?<a>[Dd]on|[Cc]an|[Ww]on|[Ii]sn|[Aa]ren|[Dd]idn|[Dd]oesn|[Ww]asn|[Ww]eren|[Cc]ouldn|[Ww]ouldn|[Ss]houldn|[Hh]aven|[Hh]asn)[l1](?<b>t))\b")]
    private static partial Regex Contraction();
}
