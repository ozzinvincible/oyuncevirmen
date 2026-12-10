namespace OyunCevirmen.Core.Settings;

/// <summary>Konuşan adlarının renkleri: 8 renklik palet, karakter başına kalıcı renk.</summary>
public static class SpeakerPalette
{
    /// <summary>Sarı, turkuaz, pembe, mor, yeşil, turuncu, kırmızı, mavi: koyu arka planda da açık arka planda da okunur.</summary>
    public static IReadOnlyList<string> Colors { get; } =
        ["#F5B83D", "#3FD0C9", "#FF8FB1", "#B18CFF", "#5BD68A", "#FF8A4C", "#FF5A5F", "#5AB0FF"];

    /// <summary>Önizlemelerde kullanılan örnek konuşan adı (kaydedilmez).</summary>
    public const string SampleName = "KARAKTER";

    /// <summary>Karakterin rengi; ilk kez görülen karaktere paletten sıradaki renk verilir ve saklanır.</summary>
    public static string ColorFor(SubtitleStyle st, string name)
    {
        name = name.Trim();
        lock (st.SpeakerColors)
        {
            if (st.SpeakerColors.TryGetValue(name, out var c)) return c;
            // Önce hiçbir karakterin kullanmadığı renk; hepsi doluysa sırayla.
            c = Colors.FirstOrDefault(x => !st.SpeakerColors.Values.Contains(x, StringComparer.OrdinalIgnoreCase))
                ?? Colors[st.SpeakerColors.Count % Colors.Count];
            // Ayar önizlemelerindeki örnek ad listeye girmez; sıradaki rengi gösterir.
            if (string.Equals(name, SampleName, StringComparison.OrdinalIgnoreCase)) return c;
            st.SpeakerColors[name] = c;
            return c;
        }
    }

    public static void Set(SubtitleStyle st, string name, string color)
    {
        lock (st.SpeakerColors) st.SpeakerColors[name.Trim()] = color;
    }

    public static void Remove(SubtitleStyle st, string name)
    {
        lock (st.SpeakerColors) st.SpeakerColors.Remove(name.Trim());
    }

    /// <summary>İlk açılıştaki liste: GTA VI'da en sık konuşanlar, sabit renklerle.</summary>
    public static Dictionary<string, string> Defaults() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["Local"] = Colors[1],
        ["Driver"] = Colors[2],
        ["Tourist"] = Colors[3],
        ["Lucia"] = Colors[4],
        ["Jason"] = Colors[5],
    };

    /// <summary>Kipe göre adın rengi; ad yazıyla aynı renkteyse null.</summary>
    public static string? NameColor(SubtitleStyle st, string name) => st.SpeakerMode switch
    {
        SpeakerColorMode.Single => st.SpeakerColor,
        SpeakerColorMode.PerCharacter or SpeakerColorMode.WholeLine => ColorFor(st, name),
        _ => null,
    };
}
