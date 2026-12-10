using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace YamaUretici;

/// <summary>Döküm satırı (topla aşamasının çıktısı). <see cref="K"/> = uygulamanın yama anahtarı (PackLibrary.HashKey).</summary>
internal sealed record Satir(
    [property: JsonPropertyName("k")] string K,
    [property: JsonPropertyName("sira")] int Sira,
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("sahne")] string Sahne,
    [property: JsonPropertyName("konusan")] string Konusan,
    [property: JsonPropertyName("en")] string En);

/// <summary>Çeviri kaydı (ceviriler.jsonl; aynı anahtarın son kaydı geçerlidir).</summary>
internal sealed record CeviriKaydi(
    [property: JsonPropertyName("k")] string K,
    [property: JsonPropertyName("tr")] string Tr,
    [property: JsonPropertyName("motor")] string Motor);

/// <summary>Denetim kaydı (denetim.jsonl). Durum: tamam | duzeltildi | isaretli.</summary>
internal sealed record DenetimKaydi(
    [property: JsonPropertyName("k")] string K,
    [property: JsonPropertyName("durum")] string Durum,
    [property: JsonPropertyName("eski")] string Eski,
    [property: JsonPropertyName("tr")] string Tr,
    [property: JsonPropertyName("sorunlar")] List<string> Sorunlar,
    [property: JsonPropertyName("neden")] string? Neden,
    [property: JsonPropertyName("motor")] string Motor);

/// <summary>
/// Bir oyunun çalışma klasörü. Dosyalar:
///  satirlar.jsonl  — topla çıktısı (anahtara göre tekilleştirilmiş, döküm sırasıyla)
///  ceviriler.jsonl — cevir çıktısı (yalnız sona eklenir; yarıda kesilirse kaldığı yerden sürer)
///  denetim.jsonl   — denetle çıktısı (yalnız sona eklenir)
///  ilerleme.json   — son çalışan aşamanın durumu
///  denetim-raporu.md
/// </summary>
internal sealed class Calisma
{
    public static readonly JsonSerializerOptions Json = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static readonly JsonSerializerOptions JsonGirintili = new(Json) { WriteIndented = true };

    public string Klasor { get; }

    public Calisma(string klasor)
    {
        Klasor = Path.GetFullPath(klasor);
        Directory.CreateDirectory(Klasor);
    }

    public string SatirYolu => Path.Combine(Klasor, "satirlar.jsonl");
    public string CeviriYolu => Path.Combine(Klasor, "ceviriler.jsonl");
    public string DenetimYolu => Path.Combine(Klasor, "denetim.jsonl");
    public string IlerlemeYolu => Path.Combine(Klasor, "ilerleme.json");
    public string RaporYolu => Path.Combine(Klasor, "denetim-raporu.md");

    public List<Satir> SatirlariOku()
    {
        if (!File.Exists(SatirYolu))
            throw new KullaniciHatasi($"Çalışma dosyası yok: {SatirYolu}. Önce 'topla' çalıştırın.");
        return Oku<Satir>(SatirYolu).OrderBy(s => s.Sira).ToList();
    }

    public void SatirlariYaz(IEnumerable<Satir> satirlar)
    {
        var gecici = SatirYolu + ".yaziliyor";
        using (var w = new StreamWriter(gecici, false, new UTF8Encoding(false)))
            foreach (var s in satirlar) w.Write(JsonSerializer.Serialize(s, Json) + "\n");
        File.Move(gecici, SatirYolu, overwrite: true);
    }

    /// <summary>Anahtar → son çeviri.</summary>
    public Dictionary<string, string> CevirileriOku()
    {
        var d = new Dictionary<string, string>();
        foreach (var c in Oku<CeviriKaydi>(CeviriYolu))
            if (!string.IsNullOrWhiteSpace(c.Tr)) d[c.K] = c.Tr;
        return d;
    }

    public void CevirileriEkle(IEnumerable<CeviriKaydi> kayitlar) => Ekle(CeviriYolu, kayitlar);

    /// <summary>Anahtar → son denetim kaydı.</summary>
    public Dictionary<string, DenetimKaydi> DenetimleriOku()
    {
        var d = new Dictionary<string, DenetimKaydi>();
        foreach (var c in Oku<DenetimKaydi>(DenetimYolu)) d[c.K] = c;
        return d;
    }

    public void DenetimleriEkle(IEnumerable<DenetimKaydi> kayitlar) => Ekle(DenetimYolu, kayitlar);

    /// <summary>
    /// Yamaya girecek son Türkçe: denetim kaydı çevirinin kendisi için yapıldıysa onun metni (düzeltilmiş olabilir),
    /// yoksa çeviri. Denetimden sonra satır yeniden çevrildiyse yeni çeviri geçerlidir.
    /// </summary>
    public Dictionary<string, string> SonCeviriler()
    {
        var ceviri = CevirileriOku();
        var denetim = DenetimleriOku();
        var son = new Dictionary<string, string>(ceviri);
        foreach (var (k, d) in denetim)
            if (ceviri.TryGetValue(k, out var tr) && (tr == d.Eski || tr == d.Tr) && !string.IsNullOrWhiteSpace(d.Tr))
                son[k] = d.Tr;
        return son;
    }

    public void IlerlemeYaz(object ilerleme)
    {
        var gecici = IlerlemeYolu + ".yaziliyor";
        File.WriteAllText(gecici, JsonSerializer.Serialize(ilerleme, JsonGirintili), new UTF8Encoding(false));
        File.Move(gecici, IlerlemeYolu, overwrite: true);
    }

    /// <summary>JSONL okur; bozuk satırları (ör. yarıda kesilmiş son satır) atlar.</summary>
    private static IEnumerable<T> Oku<T>(string yol)
    {
        if (!File.Exists(yol)) yield break;
        foreach (var satir in File.ReadLines(yol, Encoding.UTF8))
        {
            if (string.IsNullOrWhiteSpace(satir)) continue;
            T? deger;
            try { deger = JsonSerializer.Deserialize<T>(satir, Json); }
            catch (JsonException) { continue; }
            if (deger is not null) yield return deger;
        }
    }

    /// <summary>Kayıtları dosyanın sonuna ekler; dosya yarım satırla bitiyorsa önce satırı kapatır.</summary>
    private static void Ekle<T>(string yol, IEnumerable<T> kayitlar)
    {
        bool satirKapat = false;
        if (File.Exists(yol))
        {
            using var fs = File.OpenRead(yol);
            if (fs.Length > 0)
            {
                fs.Seek(-1, SeekOrigin.End);
                satirKapat = fs.ReadByte() != '\n';
            }
        }
        using var w = new StreamWriter(yol, append: true, new UTF8Encoding(false));
        if (satirKapat) w.Write("\n");
        foreach (var k in kayitlar) w.Write(JsonSerializer.Serialize(k, Json) + "\n");
        w.Flush();
    }
}

/// <summary>Kullanıcıya yığın izi olmadan gösterilecek hata.</summary>
internal sealed class KullaniciHatasi(string mesaj) : Exception(mesaj);
