using System.Text;

namespace YamaUretici;

/// <summary>denetim-raporu.md: sayılar, sorun türleri, örnek düzeltmeler ve işaretli satırlar.</summary>
internal static class Rapor
{
    public const int OrnekSayisi = 20;

    public static void Yaz(Calisma c, Sozluk sozluk, string baslik)
    {
        var satirlar = c.SatirlariOku();
        var ceviriler = c.CevirileriOku();
        var denetim = c.DenetimleriOku();
        var enler = satirlar.ToDictionary(s => s.K, s => s.En);
        // Yalnız şu anki çeviriye ait denetim kayıtları sayılır.
        var gecerli = denetim.Values.Where(d => ceviriler.TryGetValue(d.K, out var tr) && (tr == d.Eski || tr == d.Tr) && enler.ContainsKey(d.K)).ToList();
        int tamam = gecerli.Count(d => d.Durum == "tamam");
        int duzeltildi = gecerli.Count(d => d.Durum == "duzeltildi");
        int isaretli = gecerli.Count(d => d.Durum == "isaretli");
        int uyarili = gecerli.Count(d => d.Durum == "tamam" && d.Sorunlar.Count > 0);

        var sb = new StringBuilder();
        sb.AppendLine($"# Denetim raporu — {baslik}");
        sb.AppendLine();
        sb.AppendLine($"Oluşturma: {DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine();
        sb.AppendLine("| | Satır |");
        sb.AppendLine("|---|---:|");
        sb.AppendLine($"| Toplam (tekil) | {satirlar.Count} |");
        sb.AppendLine($"| Çevrilmiş | {ceviriler.Count(x => enler.ContainsKey(x.Key))} |");
        sb.AppendLine($"| Denetlenmiş | {gecerli.Count} |");
        sb.AppendLine($"| Tamam | {tamam} |");
        sb.AppendLine($"| — uyarılı (ör. küfür yumuşamış olabilir) | {uyarili} |");
        sb.AppendLine($"| Düzeltildi | {duzeltildi} |");
        sb.AppendLine($"| İşaretli (insan bakmalı) | {isaretli} |");
        sb.AppendLine();

        var turler = gecerli.SelectMany(d => d.Sorunlar.Select(s => s.Split(':', 2)[0])).GroupBy(t => t).OrderByDescending(g => g.Count()).ToList();
        sb.AppendLine("## Kural sorunları (türüne göre)");
        sb.AppendLine();
        if (turler.Count == 0) sb.AppendLine("Yok.");
        else
        {
            sb.AppendLine("| Tür | Adet |");
            sb.AppendLine("|---|---:|");
            foreach (var g in turler) sb.AppendLine($"| {g.Key} | {g.Count()} |");
        }
        sb.AppendLine();
        sb.AppendLine($"Sözlük: {sozluk.Terms.Count} terim, {sozluk.Keep.Count} korunacak ad, {sozluk.Rules.Count} kural.");
        sb.AppendLine();

        sb.AppendLine($"## Örnek düzeltmeler (en çok {OrnekSayisi})");
        sb.AppendLine();
        Tablo(sb, gecerli.Where(d => d.Durum == "duzeltildi").Take(OrnekSayisi), enler, eskiyiGoster: true);

        sb.AppendLine($"## Örnek işaretli satırlar (en çok {OrnekSayisi})");
        sb.AppendLine();
        Tablo(sb, gecerli.Where(d => d.Durum == "isaretli").Take(OrnekSayisi), enler, eskiyiGoster: false);

        sb.AppendLine($"## Örnek uyarılar (en çok {OrnekSayisi})");
        sb.AppendLine();
        Tablo(sb, gecerli.Where(d => d.Durum == "tamam" && d.Sorunlar.Count > 0).Take(OrnekSayisi), enler, eskiyiGoster: false);

        File.WriteAllText(c.RaporYolu, sb.ToString().Replace("\n", "\r\n").Replace("\r\r\n", "\r\n"), new UTF8Encoding(false));
    }

    private static void Tablo(StringBuilder sb, IEnumerable<DenetimKaydi> kayitlar, Dictionary<string, string> enler, bool eskiyiGoster)
    {
        var liste = kayitlar.ToList();
        if (liste.Count == 0) { sb.AppendLine("Yok."); sb.AppendLine(); return; }
        sb.AppendLine(eskiyiGoster ? "| EN | Eski TR | Yeni TR | Neden |" : "| EN | TR | Sorunlar / neden |");
        sb.AppendLine(eskiyiGoster ? "|---|---|---|---|" : "|---|---|---|");
        foreach (var d in liste)
        {
            var neden = string.Join("; ", d.Sorunlar.Append(d.Neden ?? "").Where(x => x.Length > 0));
            sb.AppendLine(eskiyiGoster
                ? $"| {H(enler[d.K])} | {H(d.Eski)} | {H(d.Tr)} | {H(neden)} |"
                : $"| {H(enler[d.K])} | {H(d.Tr)} | {H(neden)} |");
        }
        sb.AppendLine();
    }

    private static string H(string s) => s.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
}
