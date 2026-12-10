using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using OyunCevirmen.Core.Text;
using OyunCevirmen.Core.Translation;

namespace YamaUretici;

/// <summary>Bir çalıştırmanın jeton ve istek sayaçları (ilerleme.json'a yazılır).</summary>
internal sealed class Sayac
{
    public int Istek, HataliIstek;
    public long Girdi, Cikti, OnbellekOkunan, OnbellekYazilan;

    public void Ekle(MotorYaniti y)
    {
        Istek++;
        Girdi += y.Girdi;
        Cikti += y.Cikti;
        OnbellekOkunan += y.OnbellekOkunan;
        OnbellekYazilan += y.OnbellekYazilan;
    }
}

internal static class Asamalar
{
    public const int BaglamSatiri = 4;

    // ---------------------------------------------------------------- cevir

    public static async Task<int> CevirAsync(Calisma c, IMotor motor, Sozluk sozluk, string baslik, int parcaBoyu, int? enFazla,
        string efor, TextWriter cikti, CancellationToken ct)
    {
        var satirlar = c.SatirlariOku();
        var sira = satirlar.Select((s, i) => (s.K, i)).ToDictionary(x => x.K, x => x.i);
        var yapilmis = c.CevirileriOku();
        var bekleyen = satirlar.Where(s => !yapilmis.ContainsKey(s.K)).ToList();
        if (enFazla is { } n) bekleyen = bekleyen.Take(n).ToList();
        cikti.WriteLine($"Çeviri: {satirlar.Count} satır, {yapilmis.Count} hazır, {bekleyen.Count} çevrilecek ({motor.Ad}/{motor.Model}, parça {parcaBoyu}).");

        var sistem = Istem.CeviriSistemi(baslik, sozluk);
        var sayac = new Sayac();
        var saat = Stopwatch.StartNew();
        int yeni = 0;
        foreach (var parca in bekleyen.Chunk(parcaBoyu))
        {
            ct.ThrowIfCancellationRequested();
            int ilk = sira[parca[0].K];
            var onceki = satirlar.Skip(Math.Max(0, ilk - BaglamSatiri)).Take(Math.Min(ilk, BaglamSatiri))
                .Select(s => (s, yapilmis.TryGetValue(s.K, out var t) ? t : null)).ToList();
            var istek = Istem.CeviriIstegi(parca, onceki);

            List<CeviriKaydi>? kayitlar = null;
            for (int deneme = 1; deneme <= 3 && kayitlar is null; deneme++)
            {
                try
                {
                    var yanit = await motor.SorAsync(sistem, istek, efor, ct);
                    sayac.Ekle(yanit);
                    kayitlar = CevirileriCoz(yanit.Metin, parca, motor.Ad);
                }
                catch (MotorHatasi e)
                {
                    sayac.HataliIstek++;
                    cikti.WriteLine($"  Uyarı: parça {ilk}: {e.Message} (deneme {deneme}/3)");
                }
            }
            if (kayitlar is null) { cikti.WriteLine($"  Parça {ilk} atlandı; sonraki çalıştırmada yeniden denenecek."); continue; }

            c.CevirileriEkle(kayitlar);
            foreach (var k in kayitlar) yapilmis[k.K] = k.Tr;
            yeni += kayitlar.Count;
            if (kayitlar.Count < parca.Length)
                cikti.WriteLine($"  Uyarı: parça {ilk}: {parca.Length - kayitlar.Count} satır yanıtta yoktu; sonra yeniden denenecek.");
            IlerlemeYaz(c, "cevir", motor, satirlar.Count, yapilmis.Count, sayac, saat);
            cikti.WriteLine($"  {yapilmis.Count}/{satirlar.Count} çevrildi");
        }
        IlerlemeYaz(c, "cevir", motor, satirlar.Count, yapilmis.Count, sayac, saat);
        cikti.WriteLine($"Bitti: {yeni} yeni çeviri, {satirlar.Count - yapilmis.Count} satır eksik. Jeton: girdi {sayac.Girdi}, çıktı {sayac.Cikti}, önbellekten {sayac.OnbellekOkunan}.");
        return satirlar.Count == yapilmis.Count ? 0 : 2;
    }

    /// <summary>Çeviri yanıtını doğrular: her kayıt geçerli sıra numarası ve boş olmayan Türkçe taşımalı.</summary>
    internal static List<CeviriKaydi> CevirileriCoz(string metin, IReadOnlyList<Satir> parca, string motor)
    {
        var dizi = Istem.JsonCikar(metin)["ceviriler"] as JsonArray ?? throw new MotorHatasi("Yanıtta \"ceviriler\" dizisi yok.");
        var sonuc = new Dictionary<int, CeviriKaydi>();
        foreach (var o in dizi.OfType<JsonObject>())
        {
            if (o["i"] is not JsonValue iv || !iv.TryGetValue<int>(out var i) || i < 0 || i >= parca.Count) continue;
            var tr = (o["tr"] as JsonValue)?.TryGetValue<string>(out var t) == true ? t.Trim() : "";
            if (tr.Length == 0) continue;
            sonuc[i] = new CeviriKaydi(parca[i].K, tr, motor);
        }
        if (sonuc.Count == 0) throw new MotorHatasi("Yanıtta geçerli çeviri yok.");
        return sonuc.OrderBy(x => x.Key).Select(x => x.Value).ToList();
    }

    // ---------------------------------------------------------------- denetle

    public static async Task<int> DenetleAsync(Calisma c, IMotor? motor, Sozluk sozluk, string baslik, int parcaBoyu, int? enFazla,
        string efor, bool yeniden, TextWriter cikti, CancellationToken ct)
    {
        var satirlar = c.SatirlariOku();
        var ceviriler = c.CevirileriOku();
        var denetim = c.DenetimleriOku();
        // Denetlenmemiş (ya da denetimden sonra yeniden çevrilmiş) satırlar.
        var bekleyen = satirlar
            .Where(s => ceviriler.TryGetValue(s.K, out var tr) && (yeniden || !denetim.TryGetValue(s.K, out var d) || (d.Eski != tr && d.Tr != tr)))
            .Select(s => (Satir: s, Tr: ceviriler[s.K]))
            .ToList();
        if (enFazla is { } n) bekleyen = bekleyen.Take(n).ToList();
        cikti.WriteLine($"Denetim: {ceviriler.Count} çevrilmiş satır, {bekleyen.Count} denetlenecek ({(motor is null ? "yalnız kurallar" : motor.Ad + "/" + motor.Model)}).");

        var sistem = Istem.DenetimSistemi(baslik, sozluk);
        var sayac = new Sayac();
        var saat = Stopwatch.StartNew();
        int bitti = 0;
        foreach (var parca in bekleyen.Chunk(parcaBoyu))
        {
            ct.ThrowIfCancellationRequested();
            var girdiler = parca.Select(p => (p.Satir, p.Tr, Sorunlar: KuralDenetimi.Denetle(p.Satir.En, p.Tr, sozluk))).ToList();
            Dictionary<int, (string Durum, string? Tr, string? Neden)>? sonuclar = null;
            if (motor is null) sonuclar = new();
            else
            {
                var istek = Istem.DenetimIstegi(girdiler);
                for (int deneme = 1; deneme <= 3 && sonuclar is null; deneme++)
                {
                    try
                    {
                        var yanit = await motor.SorAsync(sistem, istek, efor, ct);
                        sayac.Ekle(yanit);
                        sonuclar = DenetimiCoz(yanit.Metin, girdiler.Count);
                    }
                    catch (MotorHatasi e)
                    {
                        sayac.HataliIstek++;
                        cikti.WriteLine($"  Uyarı: denetim parçası: {e.Message} (deneme {deneme}/3)");
                    }
                }
                if (sonuclar is null) { cikti.WriteLine("  Parça atlandı; sonraki çalıştırmada yeniden denenecek."); continue; }
            }

            var kayitlar = new List<DenetimKaydi>();
            for (int i = 0; i < girdiler.Count; i++)
            {
                var (satir, tr, sorunlar) = girdiler[i];
                if (motor is not null && !sonuclar.ContainsKey(i)) continue; // yanıtta yok: sonra yeniden
                var kayit = Karar(satir, tr, sorunlar, sonuclar.TryGetValue(i, out var r) ? r : null, sozluk, motor?.Ad ?? "kural");
                kayitlar.Add(kayit);
            }
            c.DenetimleriEkle(kayitlar);
            bitti += kayitlar.Count;
            IlerlemeYaz(c, "denetle", motor, ceviriler.Count, bitti, sayac, saat);
            cikti.WriteLine($"  {bitti}/{bekleyen.Count} denetlendi");
        }
        IlerlemeYaz(c, "denetle", motor, ceviriler.Count, bitti, sayac, saat);
        Rapor.Yaz(c, sozluk, baslik);
        cikti.WriteLine($"Bitti: {bitti} satır denetlendi. Rapor: {c.RaporYolu}");
        return 0;
    }

    /// <summary>Yapay zekâ kararı ile kural denetimini birleştirir.</summary>
    internal static DenetimKaydi Karar(Satir satir, string tr, List<Sorun> sorunlar, (string Durum, string? Tr, string? Neden)? yz,
        Sozluk sozluk, string motor)
    {
        var durum = yz?.Durum ?? "tamam";
        if (durum == "duzelt" && !string.IsNullOrWhiteSpace(yz!.Value.Tr) && yz.Value.Tr!.Trim() != tr)
        {
            var yeni = yz.Value.Tr!.Trim();
            var yeniSorunlar = KuralDenetimi.Denetle(satir.En, yeni, sozluk);
            // Düzeltme kuralları bozduysa (ya da gideremediyse) yine de alınır ama insan bakması için işaretlenir.
            return new DenetimKaydi(satir.K, yeniSorunlar.Any(s => s.Ciddi) ? "isaretli" : "duzeltildi", tr, yeni,
                yeniSorunlar.Select(s => s.ToString()).ToList(), yz.Value.Neden, motor);
        }
        bool isaretli = durum == "isaretle" || sorunlar.Any(s => s.Ciddi);
        return new DenetimKaydi(satir.K, isaretli ? "isaretli" : "tamam", tr, tr, sorunlar.Select(s => s.ToString()).ToList(),
            durum == "isaretle" ? yz?.Neden : null, motor);
    }

    internal static Dictionary<int, (string Durum, string? Tr, string? Neden)> DenetimiCoz(string metin, int adet)
    {
        var dizi = Istem.JsonCikar(metin)["sonuclar"] as JsonArray ?? throw new MotorHatasi("Yanıtta \"sonuclar\" dizisi yok.");
        var d = new Dictionary<int, (string, string?, string?)>();
        foreach (var o in dizi.OfType<JsonObject>())
        {
            if (o["i"] is not JsonValue iv || !iv.TryGetValue<int>(out var i) || i < 0 || i >= adet) continue;
            var durum = o["durum"]?.GetValue<string>()?.Trim().ToLowerInvariant() ?? "";
            if (durum is not ("tamam" or "duzelt" or "isaretle")) continue;
            d[i] = (durum, o["tr"]?.GetValue<string>(), o["neden"]?.GetValue<string>());
        }
        if (d.Count == 0) throw new MotorHatasi("Yanıtta geçerli denetim sonucu yok.");
        return d;
    }

    // ---------------------------------------------------------------- paketle

    public sealed record PaketSonucu(string Yol, int Satir, int Parca, int Atlanan, int Eksik);

    /// <summary>
    /// Uygulamanın hazır yama biçimini (GameTranslator format 2, .json.gz) yazar:
    /// {"format":2,"id","title","source","entries":{anahtar:tr},"segments":{anahtar:tr},"fuzzy":{...}}.
    /// Anahtar = PackLibrary.HashKey(İngilizce). "segments": çok cümleli satırların cümleleri (TR'de cümle sayısı
    /// tutuyorsa); uygulama satırın yalnız bir parçası ekrandayken de bulabilsin. "fuzzy": PackNearIndex.Build
    /// (bozuk okunan satırın yakın eşleşmesi için).
    /// </summary>
    public static PaketSonucu Paketle(Calisma c, string id, string baslik, string kaynak, string ciktiKlasoru, bool isaretlileriAlma)
    {
        var satirlar = c.SatirlariOku();
        var son = c.SonCeviriler();
        var denetim = c.DenetimleriOku();
        var entries = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var enMetin = new List<string>();
        var cumleler = new List<(string En, string Tr)>();
        int atlanan = 0, eksik = 0;
        foreach (var s in satirlar)
        {
            if (!son.TryGetValue(s.K, out var tr)) { eksik++; continue; }
            if (isaretlileriAlma && denetim.TryGetValue(s.K, out var d) && d.Durum == "isaretli" && d.Tr == tr) { atlanan++; continue; }
            entries[s.K] = tr;
            enMetin.Add(s.En);
            var enC = Sentences.Split(s.En);
            var trC = Sentences.Split(tr);
            if (enC.Count > 1 && enC.Count == trC.Count)
                for (int i = 0; i < enC.Count; i++) cumleler.Add((enC[i], trC[i]));
        }
        if (entries.Count == 0) throw new KullaniciHatasi("Pakete girecek çeviri yok. Önce 'cevir' çalıştırın.");

        // Parçalar: satır olarak zaten varsa ya da aynı cümle farklı çevrilmişse (belirsiz) alınmaz.
        var segments = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var belirsiz = new HashSet<string>();
        foreach (var (en, tr) in cumleler)
        {
            var k = PackLibrary.HashKey(en);
            if (entries.ContainsKey(k) || belirsiz.Contains(k) || TextMatch.Normalize(en).Length == 0) continue;
            if (segments.TryGetValue(k, out var onceki) && onceki != tr) { segments.Remove(k); belirsiz.Add(k); continue; }
            if (segments.TryAdd(k, tr)) enMetin.Add(en);
        }

        var kok = new JsonObject
        {
            ["format"] = 2,
            ["id"] = id,
            ["title"] = baslik,
            ["source"] = kaynak,
            ["entries"] = Nesne(entries),
        };
        if (segments.Count > 0) kok["segments"] = Nesne(segments);
        kok["fuzzy"] = PackNearIndex.Build(enMetin.Where(e => entries.ContainsKey(PackLibrary.HashKey(e)) || segments.ContainsKey(PackLibrary.HashKey(e))));

        Directory.CreateDirectory(ciktiKlasoru);
        var yol = Path.Combine(ciktiKlasoru, id + ".json.gz");
        var gecici = yol + ".yaziliyor";
        using (var fs = File.Create(gecici))
        using (var gz = new GZipStream(fs, CompressionLevel.SmallestSize))
        {
            var bayt = Encoding.UTF8.GetBytes(kok.ToJsonString(Calisma.Json));
            gz.Write(bayt);
        }
        File.Move(gecici, yol, overwrite: true);
        return new PaketSonucu(yol, entries.Count, segments.Count, atlanan, eksik);
    }

    private static JsonObject Nesne(IEnumerable<KeyValuePair<string, string>> d)
    {
        var o = new JsonObject();
        foreach (var (k, v) in d) o[k] = v;
        return o;
    }

    // ---------------------------------------------------------------- ornek

    public static void Ornek(Calisma c, int adet, int? tohum, TextWriter cikti)
    {
        var satirlar = c.SatirlariOku();
        var son = c.SonCeviriler();
        var denetim = c.DenetimleriOku();
        var havuz = satirlar.Where(s => son.ContainsKey(s.K)).ToList();
        var rnd = tohum is { } t ? new Random(t) : new Random();
        var secilen = havuz.OrderBy(_ => rnd.Next()).Take(adet).OrderBy(s => s.Sira).ToList();
        cikti.WriteLine($"# {secilen.Count} rastgele satır ({havuz.Count} çevrilmiş satırdan). Biçim: [durum] EN | TR");
        foreach (var s in secilen)
        {
            var durum = denetim.TryGetValue(s.K, out var d) && (d.Tr == son[s.K]) ? d.Durum : "denetlenmedi";
            var kim = string.IsNullOrEmpty(s.Konusan) ? "" : s.Konusan + ": ";
            cikti.WriteLine($"[{durum}] {kim}{Tek(s.En)} | {Tek(son[s.K])}");
        }
    }

    private static string Tek(string s) => s.Replace("\r", " ").Replace("\n", " ⏎ ");

    // ---------------------------------------------------------------- ortak

    private static void IlerlemeYaz(Calisma c, string asama, IMotor? motor, int toplam, int tamam, Sayac s, Stopwatch saat) =>
        c.IlerlemeYaz(new Dictionary<string, object?>
        {
            ["asama"] = asama,
            ["motor"] = motor?.Ad ?? "kural",
            ["model"] = motor?.Model,
            ["toplam"] = toplam,
            ["tamamlanan"] = tamam,
            ["kalan"] = Math.Max(0, toplam - tamam),
            ["istek"] = s.Istek,
            ["hatali_istek"] = s.HataliIstek,
            ["girdi_jeton"] = s.Girdi,
            ["cikti_jeton"] = s.Cikti,
            ["onbellek_okunan_jeton"] = s.OnbellekOkunan,
            ["onbellek_yazilan_jeton"] = s.OnbellekYazilan,
            ["sure_sn"] = (int)saat.Elapsed.TotalSeconds,
            ["guncelleme"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
        });
}
