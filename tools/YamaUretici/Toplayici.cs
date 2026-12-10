using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OyunCevirmen.Core.Translation;

namespace YamaUretici;

/// <summary>Ham döküm satırı (CSV ya da JSONL: id, scene, speaker, en).</summary>
internal sealed record DokumSatiri(string Id, string Sahne, string Konusan, string En);

/// <summary>topla: diyalog dökümlerini okur, anahtara göre tekilleştirir, çalışma dosyasını yazar.</summary>
internal static class Toplayici
{
    // Sütun adları (büyük/küçük harf duyarsız); Türkçe karşılıklar da kabul edilir.
    private static readonly string[] IdAdlari = ["id", "kimlik"];
    private static readonly string[] SahneAdlari = ["scene", "sahne"];
    private static readonly string[] KonusanAdlari = ["speaker", "konusan", "konuşan"];
    private static readonly string[] EnAdlari = ["en", "english", "text", "metin"];

    /// <summary>Uygulamanın yama anahtarı: PackLibrary.HashKey (TextMatch.Normalize + SHA-256 ilk 16 hane).</summary>
    public static string Anahtar(string en) => PackLibrary.HashKey(en);

    public sealed record Sonuc(List<Satir> Satirlar, int Okunan, int Bos, int Yinelenen);

    public static Sonuc Topla(IEnumerable<string> dosyalar)
    {
        var satirlar = new List<Satir>();
        var gorulen = new HashSet<string>();
        int okunan = 0, bos = 0, yinelenen = 0;
        foreach (var dosya in dosyalar)
        {
            if (!File.Exists(dosya)) throw new KullaniciHatasi($"Döküm dosyası bulunamadı: {dosya}");
            foreach (var d in Oku(dosya))
            {
                okunan++;
                var en = d.En.Trim();
                // Uygulama sadeleştirilmiş metinle eşleştirir: harf/rakam içermeyen satır yamada işe yaramaz.
                if (en.Length == 0 || OyunCevirmen.Core.Text.TextMatch.Normalize(en).Length == 0) { bos++; continue; }
                var k = Anahtar(en);
                if (!gorulen.Add(k)) { yinelenen++; continue; }
                satirlar.Add(new Satir(k, satirlar.Count, d.Id, d.Sahne.Trim(), d.Konusan.Trim(), en));
            }
        }
        return new Sonuc(satirlar, okunan, bos, yinelenen);
    }

    public static IEnumerable<DokumSatiri> Oku(string dosya)
    {
        var uzanti = Path.GetExtension(dosya).ToLowerInvariant();
        return uzanti is ".jsonl" or ".ndjson" or ".json" ? JsonlOku(dosya) : CsvOku(dosya);
    }

    private static IEnumerable<DokumSatiri> JsonlOku(string dosya)
    {
        int no = 0;
        foreach (var satir in File.ReadLines(dosya, Encoding.UTF8))
        {
            no++;
            if (string.IsNullOrWhiteSpace(satir)) continue;
            JsonObject? o;
            try { o = JsonNode.Parse(satir) as JsonObject; }
            catch (JsonException e) { throw new KullaniciHatasi($"{Path.GetFileName(dosya)}:{no}: JSON okunamadı ({e.Message})"); }
            if (o is null) continue;
            string Alan(string[] adlar)
            {
                foreach (var (ad, deger) in o)
                    if (adlar.Contains(ad, StringComparer.OrdinalIgnoreCase) && deger is not null)
                        return deger is JsonValue v && v.TryGetValue<string>(out var s) ? s : deger.ToJsonString();
                return "";
            }
            yield return new DokumSatiri(Alan(IdAdlari), Alan(SahneAdlari), Alan(KonusanAdlari), Alan(EnAdlari));
        }
    }

    private static IEnumerable<DokumSatiri> CsvOku(string dosya)
    {
        var metin = File.ReadAllText(dosya, Encoding.UTF8);
        var ilkSatir = metin.Split('\n', 2)[0];
        char ayirac = ilkSatir.Count(c => c == '\t') > ilkSatir.Count(c => c == ',') ? '\t'
                    : ilkSatir.Count(c => c == ';') > ilkSatir.Count(c => c == ',') ? ';' : ',';
        using var kayitlar = CsvKayitlari(metin, ayirac).GetEnumerator();
        if (!kayitlar.MoveNext()) yield break;
        var baslik = kayitlar.Current.Select(b => b.Trim().TrimStart('﻿')).ToList();
        int Sutun(string[] adlar) => baslik.FindIndex(b => adlar.Contains(b, StringComparer.OrdinalIgnoreCase));
        int id = Sutun(IdAdlari), sahne = Sutun(SahneAdlari), konusan = Sutun(KonusanAdlari), en = Sutun(EnAdlari);
        if (en < 0) throw new KullaniciHatasi($"{Path.GetFileName(dosya)}: başlık satırında 'en' sütunu yok (beklenen: id, scene, speaker, en).");
        while (kayitlar.MoveNext())
        {
            var r = kayitlar.Current;
            if (r.Count == 1 && r[0].Length == 0) continue;
            string Al(int i) => i >= 0 && i < r.Count ? r[i] : "";
            yield return new DokumSatiri(Al(id), Al(sahne), Al(konusan), Al(en));
        }
    }

    /// <summary>RFC 4180 CSV: tırnaklı alanlar, alan içinde "" ve satır sonu desteklenir.</summary>
    internal static IEnumerable<List<string>> CsvKayitlari(string metin, char ayirac = ',')
    {
        var alan = new StringBuilder();
        var kayit = new List<string>();
        bool tirnak = false;
        for (int i = 0; i < metin.Length; i++)
        {
            char c = metin[i];
            if (tirnak)
            {
                if (c == '"')
                {
                    if (i + 1 < metin.Length && metin[i + 1] == '"') { alan.Append('"'); i++; }
                    else tirnak = false;
                }
                else alan.Append(c);
                continue;
            }
            if (c == '"' && alan.Length == 0) tirnak = true;
            else if (c == ayirac) { kayit.Add(alan.ToString()); alan.Clear(); }
            else if (c == '\r') { }
            else if (c == '\n')
            {
                kayit.Add(alan.ToString());
                alan.Clear();
                yield return kayit;
                kayit = new List<string>();
            }
            else alan.Append(c);
        }
        if (alan.Length > 0 || kayit.Count > 0)
        {
            kayit.Add(alan.ToString());
            yield return kayit;
        }
    }
}
