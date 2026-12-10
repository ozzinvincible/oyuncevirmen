using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace YamaUretici;

/// <summary>
/// Oyun sözlüğü (sozluk/&lt;oyun&gt;.json):
///  title — oyunun adı (yama başlığı da olur)
///  terms — {"İngilizce terim": "Türkçe karşılığı"}; EN satırda terim geçerse TR satırda bu biçim geçmeli (ek alabilir)
///  keep  — çevrilmeyecek adlar; EN satırda geçerse TR satırda aynen geçmeli (ek alabilir: "Arthur'a")
///  rules — serbest metin kurallar (sen/siz, küfür eşlemesi, ton…); istemlere aynen eklenir
/// </summary>
internal sealed class Sozluk
{
    [JsonPropertyName("title")] public string? Title { get; set; }
    [JsonPropertyName("terms")] public Dictionary<string, string> Terms { get; set; } = new();
    [JsonPropertyName("keep")] public List<string> Keep { get; set; } = new();
    [JsonPropertyName("rules")] public List<string> Rules { get; set; } = new();

    public static Sozluk Bos => new();

    public static Sozluk Yukle(string yol)
    {
        try
        {
            var s = JsonSerializer.Deserialize<Sozluk>(File.ReadAllText(yol, Encoding.UTF8),
                new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) ?? new();
            s.Terms = s.Terms.Where(t => !string.IsNullOrWhiteSpace(t.Key) && !string.IsNullOrWhiteSpace(t.Value))
                .ToDictionary(t => t.Key.Trim(), t => t.Value.Trim());
            s.Keep = s.Keep.Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k.Trim()).Distinct().ToList();
            return s;
        }
        catch (JsonException e)
        {
            throw new KullaniciHatasi($"Sözlük okunamadı ({yol}): {e.Message}");
        }
    }
}

/// <summary>Kural denetiminin bulduğu sorun. Ciddi olmayanlar (uyarı) satırı işaretlemez, yalnız rapora girer.</summary>
internal sealed record Sorun(string Tur, string Aciklama, bool Ciddi)
{
    public override string ToString() => $"{Tur}: {Aciklama}";
}

/// <summary>
/// Yapay zekâ gerektirmeyen (belirlenimci) denetim: sözlük terimleri, korunacak adlar, sayılar, noktalama, yer tutucular
/// ve küfrün yumuşatılıp yumuşatılmadığı (uyarı).
/// </summary>
internal static class KuralDenetimi
{
    public const string SozlukTuru = "sözlük";
    public const string AdTuru = "korunacak-ad";
    public const string SayiTuru = "sayı";
    public const string NoktalamaTuru = "noktalama";
    public const string YerTutucuTuru = "yer-tutucu";
    public const string KufurTuru = "küfür";
    public const string BosTuru = "boş";

    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    private static readonly Regex Sayi = new(@"\d+(?:[.,]\d+)*", RegexOptions.Compiled);
    private static readonly Regex YerTutucu = new(@"\{[^{}\s]*\}|%(?:\d+\$)?[sdif]|<[^<>\s][^<>]*>|\\n", RegexOptions.Compiled);

    // Sert İngilizce küfürler (kelime başı) ve Türkçe karşılık kökleri (kelime başı, ek alabilir).
    private static readonly Regex EnKufur = new(@"\b(fuck\w*|motherfuck\w*|shit\w*|bitch\w*|bastard\w*|asshole\w*|cunt\w*|dick(head)?s?|goddamn\w*|son of a bitch)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly string[] TrKufurKokleri =
    [
        "sik", "amk", "amın", "amına", "orospu", "piç", "bok", "göt", "kahpe", "kaltak", "puşt", "yavşak", "şerefsiz",
        "hassiktir", "yarrak", "yarak", "pezevenk", "gavat", "kahrolası", "lanet", "siktir", "ulan", "aşağılık",
    ];

    public static List<Sorun> Denetle(string en, string tr, Sozluk sozluk)
    {
        var sorunlar = new List<Sorun>();
        if (string.IsNullOrWhiteSpace(tr))
        {
            sorunlar.Add(new Sorun(BosTuru, "çeviri boş", true));
            return sorunlar;
        }
        var trKucuk = tr.ToLower(Tr);

        // Sözlük: EN'de geçen her terimin TR'de sözlükteki biçimi geçmeli. Uzun terim önce: "Saint Denis" eşleştiyse
        // içindeki "Denis" ayrıca aranmaz.
        var kapsanan = new List<(int Bas, int Son)>();
        foreach (var (terimEn, terimTr) in sozluk.Terms.OrderByDescending(t => t.Key.Length))
        {
            var m = EnEslesme(en, terimEn);
            if (m is null) continue;
            if (kapsanan.Any(a => m.Index >= a.Bas && m.Index + m.Length <= a.Son)) continue;
            kapsanan.Add((m.Index, m.Index + m.Length));
            if (!TrIcerir(trKucuk, terimTr.ToLower(Tr)))
                sorunlar.Add(new Sorun(SozlukTuru, $"\"{terimEn}\" → \"{terimTr}\" bekleniyordu", true));
        }

        // Korunacak adlar: büyük/küçük harf dahil aynen (Türkçe ek alabilir).
        foreach (var ad in sozluk.Keep)
        {
            if (EnEslesme(en, ad, buyukKucukDuyarli: true) is null) continue;
            if (!TrIcerir(tr, ad))
                sorunlar.Add(new Sorun(AdTuru, $"\"{ad}\" aynen kalmalıydı", true));
        }

        // Sayılar: EN'deki her sayı (binlik ayırıcıdan bağımsız) TR'de de olmalı.
        // Yer tutucuların içindeki rakamlar ({0}) sayı sayılmaz.
        var trSayilar = Sayi.Matches(YerTutucu.Replace(tr, " ")).Select(m => SayiAnahtari(m.Value)).ToList();
        foreach (Match m in Sayi.Matches(YerTutucu.Replace(en, " ")))
        {
            var s = SayiAnahtari(m.Value);
            if (trSayilar.Remove(s)) continue;
            sorunlar.Add(new Sorun(SayiTuru, $"\"{m.Value}\" çeviride yok", true));
        }

        // Noktalama: soru, ünlem ve üç nokta korunmalı.
        if (en.Contains('?') && !tr.Contains('?')) sorunlar.Add(new Sorun(NoktalamaTuru, "soru işareti (?) kayıp", true));
        if (en.Contains('!') && !tr.Contains('!')) sorunlar.Add(new Sorun(NoktalamaTuru, "ünlem (!) kayıp", true));
        if (UcNokta(en) && !UcNokta(tr)) sorunlar.Add(new Sorun(NoktalamaTuru, "üç nokta (…) kayıp", true));

        // Yer tutucular ({0}, %s, <b>, \n) aynen kalmalı.
        var trTutucular = YerTutucu.Matches(tr).Select(m => m.Value).ToList();
        foreach (Match m in YerTutucu.Matches(en))
            if (!trTutucular.Remove(m.Value))
                sorunlar.Add(new Sorun(YerTutucuTuru, $"\"{m.Value}\" çeviride yok", true));

        // Küfür: EN'de sert küfür varken TR'de hiçbir küfür kökü yoksa uyarı (yumuşatılmış olabilir).
        if (EnKufur.IsMatch(en) && !TrKufurKokleri.Any(k => Regex.IsMatch(trKucuk, @"(?<![\p{L}\p{N}])" + Regex.Escape(k))))
            sorunlar.Add(new Sorun(KufurTuru, $"İngilizcede \"{EnKufur.Match(en).Value}\" var; Türkçede küfür bulunamadı (yumuşatılmış olabilir)", false));

        return sorunlar;
    }

    /// <summary>Terim EN metinde tam kelime olarak geçiyor mu (varsayılan büyük/küçük harf duyarsız).</summary>
    private static Match? EnEslesme(string en, string terim, bool buyukKucukDuyarli = false)
    {
        var secenek = RegexOptions.CultureInvariant | (buyukKucukDuyarli ? RegexOptions.None : RegexOptions.IgnoreCase);
        var m = Regex.Match(en, @"(?<![\p{L}\p{N}])" + Regex.Escape(terim) + @"(?![\p{L}\p{N}])", secenek);
        return m.Success ? m : null;
    }

    /// <summary>Biçim TR metinde kelime başında geçiyor mu (sonuna Türkçe ek gelebilir).</summary>
    private static bool TrIcerir(string tr, string bicim) =>
        Regex.IsMatch(tr, @"(?<![\p{L}\p{N}])" + Regex.Escape(bicim), RegexOptions.CultureInvariant);

    private static string SayiAnahtari(string s) => s.Replace(".", "").Replace(",", "");

    private static bool UcNokta(string s) => s.Contains('…') || s.Contains("...");
}
