namespace OyunCevirmen.Core.Text;

/// <summary>Ekrandaki bir yazı grubu (menü, görev kutusu, altyazı...).</summary>
public sealed record TextGroup(IReadOnlyList<string> Paragraphs, TextBox Box, double LineHeight)
{
    public string Source => string.Join("\n", Paragraphs);
}

/// <summary>
/// Tam ekran okumasındaki satırları yerlerine göre gruplara toplar. Bir satır, bir grubun son satırının hemen
/// altındaysa, yatayda onunla örtüşüyorsa ve yazı boyu benziyorsa o gruba katılır. Grup içinde satırlar
/// cümle sınırlarına göre paragraflara birleştirilir (iki satıra sarılmış cümle tek parça çevrilir).
/// </summary>
public static class ScreenGrouper
{
    public const int MaxGroups = 40;

    public static IReadOnlyList<TextGroup> Group(OcrReading reading, int maxGroups = MaxGroups)
    {
        var lines = reading.Lines
            .Select(l => l with { Text = OcrCleaner.CleanLine(l.Text) })
            .Where(l => l.Box.IsValid && OcrCleaner.IsWords(l.Text) && !OcrCleaner.IsButtonPrompt(l.Text))
            .OrderBy(l => l.Box.Top)
            .ThenBy(l => l.Box.Left)
            .ToList();

        var groups = new List<List<OcrLine>>();
        foreach (var line in lines)
        {
            int target = -1;
            for (int i = groups.Count - 1; i >= 0; i--)
            {
                if (Belongs(line.Box, groups[i][^1].Box)) { target = i; break; }
            }
            if (target >= 0) groups[target].Add(line);
            else groups.Add(new List<OcrLine> { line });
        }

        // Aynı satırda yan yana duran parçalar (OCR'ın böldüğü bir satır) birleşmemiş olabilir; sorun değil,
        // ayrı kutular olarak çevrilirler.
        return groups.Take(maxGroups).Select(g =>
        {
            var heights = g.Select(l => NormalizedHeight(l)).OrderBy(h => h).ToList();
            var box = g.Skip(1).Aggregate(g[0].Box, (acc, l) => acc.Union(l.Box));
            return new TextGroup(Paragraphs(g.Select(l => l.Text)), box, heights[heights.Count / 2]);
        }).ToList();
    }

    /// <summary>
    /// OCR satır kutusu harflere sıkı oturur: alt uzantılı harf (g, j, p, q, y) yoksa kutu yazı boyundan belirgin kısadır.
    /// Böyle satırların yüksekliği, alt uzantılı bir satırınkine denk gelecek şekilde büyütülür; böylece aynı boyda
    /// yazılmış iki satır aynı yazı boyuyla çevrilir.
    /// </summary>
    public static double NormalizedHeight(OcrLine line)
    {
        bool descender = line.Text.IndexOfAny(['g', 'j', 'p', 'q', 'y', ',', ';', 'ğ', 'ş', 'ç']) >= 0;
        return descender ? line.Box.Height : line.Box.Height * 1.3;
    }

    private static bool Belongs(TextBox lower, TextBox upper)
    {
        double a = upper.Height, b = lower.Height;
        if (Math.Max(a, b) > Math.Min(a, b) * 1.6) return false;
        if (lower.Top < upper.Top) return false;
        if (lower.Top - upper.Bottom >= Math.Max(a, b) * 0.8) return false;
        double overlap = Math.Min(lower.Right, upper.Right) - Math.Max(lower.Left, upper.Left);
        double narrower = Math.Min(lower.Width, upper.Width);
        return overlap > 0 && overlap >= narrower * 0.5;
    }

    /// <summary>
    /// Önceki parça cümleyi bitirdiyse ya da kısa bir başlık/menü satırıysa (en çok üç sözcük, virgülsüz) ve yeni
    /// satır büyük harfle başlıyorsa yeni parça başlar; yoksa satır öncekinin devamıdır.
    /// </summary>
    public static IReadOnlyList<string> Paragraphs(IEnumerable<string> lines)
    {
        var result = new List<string>();
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (result.Count > 0 && !StartsNew(result[^1], line))
                result[^1] += " " + line;
            else
                result.Add(line);
        }
        return result;
    }

    private static bool StartsNew(string previous, string line)
    {
        if (Sentences.EndsSentence(previous)) return true;
        int words = previous.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        return char.IsUpper(line[0]) && words <= 3 && !previous.EndsWith(',');
    }
}

public static class Sentences
{
    private static readonly char[] Closers = ['"', '\'', '”', '’', '»', ')', ']'];

    /// <summary>Satır nokta, ünlem, soru ya da üç noktayla bitiyor mu (kapanan tırnak/parantez yok sayılır).</summary>
    public static bool EndsSentence(string text)
    {
        var t = text.TrimEnd().TrimEnd(Closers);
        if (t.Length == 0) return false;
        return t[^1] is '.' or '!' or '?' or '…';
    }

    /// <summary>Metni cümlelere böler (yama eşleştirmesi için).</summary>
    public static IReadOnlyList<string> Split(string text)
    {
        var result = new List<string>();
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is '.' or '!' or '?' or '…')
            {
                int end = i + 1;
                while (end < text.Length && (text[end] is '.' or '!' or '?' || Closers.Contains(text[end]))) end++;
                if (end >= text.Length || char.IsWhiteSpace(text[end]))
                {
                    var s = text[start..end].Trim();
                    if (s.Length > 0) result.Add(s);
                    start = end;
                    i = end - 1;
                }
            }
        }
        var rest = text[start..].Trim();
        if (rest.Length > 0) result.Add(rest);
        return result;
    }
}
