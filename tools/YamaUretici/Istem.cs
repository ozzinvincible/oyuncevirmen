using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace YamaUretici;

/// <summary>
/// İstemler. Sistem istemi oyun başına sabittir (kurallar + sözlük): Claude'da önbelleğe alınır. Parçaya özgü her şey
/// (bağlam satırları, çevrilecek satırlar) kullanıcı iletisinde JSON olarak gider.
/// </summary>
internal static class Istem
{
    /// <summary>Bütün oyunlar için ortak kurallar.</summary>
    public static readonly string[] GenelKurallar =
    [
        "Doğal, akıcı, oyuncuların konuştuğu gibi Türkçe altyazı yaz; kelimesi kelimesine çeviri yapma.",
        "Anlam ekleme, çıkarma, özetleme yok. Her satır tek başına ekranda görünür: kendi içinde eksiksiz olsun.",
        "Karakter, yer, marka ve görev adlarını sözlükte aksi yazmıyorsa çevirme.",
        "Sözlükteki terimleri yalnız sözlükteki Türkçe biçimiyle yaz; Türkçe ek alabilir (Vadi → Vadi'ye).",
        "Korunacak adlar listesindeki adları harfi harfine aynen bırak; ek kesme işaretiyle eklenir (Arthur'a).",
        "Küfür ve argoyu yumuşatma; aynı sertlikte doğal Türkçe karşılık kullan (sözlükteki küfür eşlemesine uy).",
        "Noktalamayı koru: soru (?), ünlem (!) ve üç nokta (…) çeviride de olsun. Sayıları aynen yaz.",
        "{0}, %s, <b>, \\n gibi yer tutucu ve biçim etiketlerine dokunma.",
        "Hitap: sözlük kurallarında aksi yoksa karakterler birbirine 'sen' diye hitap eder; resmî ortamda 'siz'.",
        "Konuşanın kim olduğuna, sahneye ve önceki satırlara bakarak tonu ve hitabı tutarlı tut.",
    ];

    public static string CeviriSistemi(string baslik, Sozluk sozluk) =>
        $"Sen \"{baslik}\" oyununun profesyonel Türkçe altyazı çevirmenisin. Sana oyunun İngilizce diyalog satırları " +
        "JSON olarak parça parça verilecek.\n\n" +
        KurallarVeSozluk(sozluk) +
        "\nGİRDİ: {\"gorev\":\"cevir\",\"onceki\":[bağlam: önceki satırlar ve yapılmış çevirileri — ÇEVİRME],\"satirlar\":[{\"i\":sıra,\"sahne\":...,\"konusan\":...,\"en\":...}]}\n" +
        "ÇIKTI: Yalnız JSON, başka hiçbir şey yazma: {\"ceviriler\":[{\"i\":sıra,\"tr\":\"Türkçe satır\"}]}. " +
        "\"satirlar\"daki her satır için tam bir kayıt ver; sırayı ve i değerlerini koru.";

    public static string DenetimSistemi(string baslik, Sozluk sozluk) =>
        $"Sen \"{baslik}\" oyununun Türkçe altyazılarını yayından önce denetleyen kıdemli editörsün. Sana İngilizce satırlar ve " +
        "yapılmış Türkçe çevirileri verilecek. Her satırı şu ölçütlerle denetle:\n" +
        "1. Anlam: yanlış, eksik ya da fazladan anlam var mı?\n" +
        "2. Sözlük: terimler sözlükteki biçimde mi, korunacak adlar aynen mi?\n" +
        "3. Küfür/argo yumuşatılmış mı? Ton ve hitap (sen/siz) kurallara uygun mu?\n" +
        "4. Noktalama (? ! …), sayılar ve yer tutucular korunmuş mu?\n" +
        "5. Türkçe doğal ve dilbilgisi doğru mu?\n" +
        "\"kural_sorunlari\" alanı otomatik denetimin bulduklarıdır; düzeltirken bunları gider.\n\n" +
        KurallarVeSozluk(sozluk) +
        "\nGİRDİ: {\"gorev\":\"denetle\",\"satirlar\":[{\"i\":sıra,\"sahne\":...,\"konusan\":...,\"en\":...,\"tr\":...,\"kural_sorunlari\":[...]}]}\n" +
        "ÇIKTI: Yalnız JSON: {\"sonuclar\":[{\"i\":sıra,\"durum\":\"tamam|duzelt|isaretle\",\"tr\":\"düzeltilmiş satır (yalnız duzelt ise)\",\"neden\":\"kısa açıklama (tamam değilse)\"}]}. " +
        "Satır iyiyse \"tamam\"; düzeltebiliyorsan \"duzelt\" ve tam düzeltilmiş satır; emin değilsen ya da insan bakmalıysa \"isaretle\". " +
        "Üslup zevkine göre gereksiz düzeltme yapma.";

    private static string KurallarVeSozluk(Sozluk sozluk)
    {
        var sb = new StringBuilder();
        sb.AppendLine("GENEL KURALLAR:");
        foreach (var k in GenelKurallar) sb.AppendLine("- " + k);
        if (sozluk.Rules.Count > 0)
        {
            sb.AppendLine("\nBU OYUNUN KURALLARI (genel kurallarla çelişirse bunlar geçerli):");
            foreach (var k in sozluk.Rules) sb.AppendLine("- " + k);
        }
        if (sozluk.Terms.Count > 0)
        {
            sb.AppendLine("\nSÖZLÜK (İngilizce → zorunlu Türkçe biçim):");
            foreach (var (en, tr) in sozluk.Terms.OrderBy(t => t.Key, StringComparer.OrdinalIgnoreCase)) sb.AppendLine($"- {en} → {tr}");
        }
        if (sozluk.Keep.Count > 0)
            sb.AppendLine("\nKORUNACAK ADLAR (aynen kalır): " + string.Join(", ", sozluk.Keep.OrderBy(k => k, StringComparer.OrdinalIgnoreCase)));
        return sb.ToString();
    }

    /// <summary>Çeviri isteği: önceki satırlar (bağlam) + çevrilecek parça.</summary>
    public static string CeviriIstegi(IReadOnlyList<Satir> parca, IEnumerable<(Satir Satir, string? Tr)> onceki)
    {
        var o = new JsonObject
        {
            ["gorev"] = "cevir",
            ["onceki"] = new JsonArray(onceki.Select(p => (JsonNode)new JsonObject
            {
                ["sahne"] = p.Satir.Sahne,
                ["konusan"] = p.Satir.Konusan,
                ["en"] = p.Satir.En,
                ["tr"] = p.Tr ?? "",
            }).ToArray()),
            ["satirlar"] = new JsonArray(parca.Select((s, i) => (JsonNode)new JsonObject
            {
                ["i"] = i,
                ["sahne"] = s.Sahne,
                ["konusan"] = s.Konusan,
                ["en"] = s.En,
            }).ToArray()),
        };
        return o.ToJsonString(Calisma.Json);
    }

    /// <summary>Denetim isteği: satırlar, çevirileri ve otomatik denetimin bulduğu sorunlar.</summary>
    public static string DenetimIstegi(IReadOnlyList<(Satir Satir, string Tr, List<Sorun> Sorunlar)> parca)
    {
        var o = new JsonObject
        {
            ["gorev"] = "denetle",
            ["satirlar"] = new JsonArray(parca.Select((p, i) => (JsonNode)new JsonObject
            {
                ["i"] = i,
                ["sahne"] = p.Satir.Sahne,
                ["konusan"] = p.Satir.Konusan,
                ["en"] = p.Satir.En,
                ["tr"] = p.Tr,
                ["kural_sorunlari"] = new JsonArray(p.Sorunlar.Select(x => (JsonNode)JsonValue.Create(x.ToString())!).ToArray()),
            }).ToArray()),
        };
        return o.ToJsonString(Calisma.Json);
    }

    /// <summary>Yanıttaki JSON nesnesini çıkarır (```json çitleri ya da önündeki/arkasındaki yazı atılır).</summary>
    public static JsonObject JsonCikar(string metin)
    {
        int bas = metin.IndexOf('{'), son = metin.LastIndexOf('}');
        if (bas < 0 || son <= bas) throw new MotorHatasi("Yanıtta JSON yok.");
        try
        {
            return JsonNode.Parse(metin[bas..(son + 1)]) as JsonObject ?? throw new MotorHatasi("Yanıt JSON nesnesi değil.");
        }
        catch (JsonException e)
        {
            throw new MotorHatasi("Yanıt JSON'u okunamadı: " + e.Message);
        }
    }
}
