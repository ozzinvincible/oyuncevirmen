using System.Globalization;
using System.Text;

namespace OyunCevirmen.Core.Text;

/// <summary>OCR çıktılarını karşılaştırmak için sadeleştirme ve gürültüye dayanıklı benzerlik.</summary>
public static class TextMatch
{
    /// <summary>Küçük harf; yalnız harf, rakam ve tek boşluk kalır.</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length);
        bool space = false;
        foreach (var ch in text.ToLowerInvariant())
        {
            if (IsWordChar(ch))
            {
                if (space && sb.Length > 0) sb.Append(' ');
                sb.Append(ch);
                space = false;
            }
            else
            {
                space = true;
            }
        }
        return sb.ToString();
    }

    private static bool IsWordChar(char ch)
    {
        if (char.IsLetterOrDigit(ch)) return true;
        var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
        return cat is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;
    }

    /// <summary>Levenshtein'e dayalı benzerlik oranı (0..1). Boş metin hiçbir şeye benzemez.</summary>
    public static double Similarity(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return 0;
        if (a == b) return 1;
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) previous[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(previous[j] + 1, current[j - 1] + 1), previous[j - 1] + cost);
            }
            (previous, current) = (current, previous);
        }
        return 1.0 - (double)previous[b.Length] / Math.Max(a.Length, b.Length);
    }

    public static bool IsSimilar(string a, string b, double threshold = 0.85) => Similarity(a, b) >= threshold;

    /// <summary>
    /// Yeni okuma, daha önce gönderilmiş altyazının gürültülü bir yeniden okuması mı? (İkisi de sadeleştirilmiş.)
    /// Karakter benzerliği düşse bile sözcüklerin büyük kısmı ortaksa aynı altyazıdır. Metin belirgin uzadıysa
    /// (daktilo efekti, yeni satır eklendi) yeni altyazı sayılır.
    /// </summary>
    public static bool IsSameSubtitle(string reread, string sent)
    {
        if (reread.Length == 0 || sent.Length == 0) return false;
        if (IsSimilar(reread, sent)) return true;
        var newWords = MeaningfulWords(reread);
        var oldWords = MeaningfulWords(sent);
        if (newWords.Count == 0 || oldWords.Count == 0) return false;

        var pool = new Dictionary<string, int>();
        foreach (var w in oldWords) pool[w] = pool.GetValueOrDefault(w) + 1;
        int shared = 0;
        foreach (var w in newWords)
        {
            if (pool.TryGetValue(w, out var n) && n > 0)
            {
                pool[w] = n - 1;
                shared++;
            }
        }

        // OCR bir satırı kaçırdı: yeni okumanın sözcüklerinin neredeyse hepsi eskisinde var.
        if (newWords.Count >= 4 && newWords.Count <= oldWords.Count && shared >= newWords.Count * 0.85) return true;

        int longer = Math.Max(newWords.Count, oldWords.Count);
        int shorter = Math.Min(newWords.Count, oldWords.Count);
        // Kısa satırlarda tek sözcük anlamı değiştirir; orada yalnız karakter benzerliği geçerli.
        if (shorter < 6 || (double)shorter / longer < 0.75) return false;
        return (double)shared / longer >= 0.75;
    }

    private static List<string> MeaningfulWords(string normalized) =>
        normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length > 1 && !w.Any(char.IsDigit))
            .ToList();
}
