using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using OyunCevirmen.Core.Text;

namespace OyunCevirmen.Core.Translation;

/// <summary>
/// Şifreli anahtarlı hazır yamalarda bozuk okunan satırın en yakın yama satırını bulur. Yamada İngilizce metin yoktur;
/// GameTranslator biçimli yamalar her uzun satır için harf üçlülerinden kurulmuş küçük bir parmak izi ("fuzzy" bölümü)
/// taşır. Ekrandan okunan metnin üçlüleri bu parmak izlerinde aranır; çoğu tutan ve rakibinden belirgin önde olan satır
/// seçilir. Biçim: anahtarlar sıralı; "mask" hangi satırın izi olduğunu (bit, düşük bit önce), "lengths" o satırın
/// boşluksuz sadeleştirilmiş harf sayısını, "blooms" ardışık izleri (her biri <see cref="Bits"/> bit) tutar.
/// </summary>
public sealed class PackNearIndex
{
    /// <summary>Bundan kısa satırların izi yoktur (yamada da, burada da aranmaz).</summary>
    public const int MinLength = 16;

    // Okumada birbirine karışan harfler tek biçime iner; boşluklar atılır.
    private static readonly Dictionary<int, int> Fold = new()
    {
        ['l'] = 'i', ['1'] = 'i', [0x131] = 'i', ['j'] = 'i', ['0'] = 'o', ['5'] = 's',
        [0xE6] = 'a', [0xF8] = 'o', [0x153] = 'o', [0xDF] = 's',
    };

    private readonly byte[] _lengths;    // satır başına harf sayısı (uzunluğa göre sıralı)
    private readonly ulong[] _keys;      // satır anahtarı (16 hane onaltılık → sayı)
    private readonly int[] _offsets;     // satırın izinin _words içindeki ilk sözcüğü
    private readonly ulong[] _words;
    private readonly int[] _start = new int[258]; // uzunluk → ilk satır

    private PackNearIndex(byte[] lengths, ulong[] keys, int[] offsets, ulong[] words)
    {
        _lengths = lengths;
        _keys = keys;
        _offsets = offsets;
        _words = words;
        int at = 0;
        for (int len = 0; len <= 256; len++)
        {
            while (at < _lengths.Length && _lengths[at] < len) at++;
            _start[len] = at;
        }
        _start[257] = _lengths.Length;
    }

    public int Count => _keys.Length;

    /// <summary>Uzunluğu <paramref name="length"/> olan satırın izi kaç bit (64, 128 ya da 256).</summary>
    public static int Bits(int length)
    {
        int b = 64;
        while (b < 256 && length * 3 > b) b *= 2;
        return b;
    }

    /// <summary>Sadeleştirilmiş metnin boşluksuz, karışan harfleri birleştirilmiş hali.</summary>
    public static List<Rune> Folded(string text)
    {
        var list = new List<Rune>();
        foreach (var r in TextMatch.Normalize(text).EnumerateRunes())
        {
            if (r.Value == ' ') continue;
            list.Add(Fold.TryGetValue(r.Value, out var f) ? new Rune(f) : r);
        }
        return list;
    }

    /// <summary>Ardışık harf üçlülerinin FNV-1a (64 bit) karmaları; her biri bir kez.</summary>
    public static List<ulong> Trigrams(List<Rune> runes)
    {
        var seen = new HashSet<ulong>();
        var list = new List<ulong>();
        Span<byte> buf = stackalloc byte[4];
        for (int i = 0; i + 3 <= runes.Count; i++)
        {
            ulong h = 0xcbf29ce484222325;
            for (int j = 0; j < 3; j++)
            {
                int n = runes[i + j].EncodeToUtf8(buf);
                for (int b = 0; b < n; b++) h = (h ^ buf[b]) * 0x100000001b3;
            }
            if (seen.Add(h)) list.Add(h);
        }
        return list;
    }

    /// <summary>Üçlülerden <paramref name="bits"/> bitlik iz.</summary>
    public static ulong[] Bloom(IEnumerable<ulong> trigrams, int bits)
    {
        var words = new ulong[bits / 64];
        foreach (var h in trigrams)
        {
            int at = (int)(h & (ulong)(bits - 1));
            words[at >> 6] |= 1UL << (at & 63);
        }
        return words;
    }

    /// <summary>Yamadaki "fuzzy" bölümünü okur; biçim tutmazsa null (yama yine birebir eşleşmeyle çalışır).</summary>
    public static PackNearIndex? Decode(JsonNode? node, IReadOnlyCollection<string> allKeys)
    {
        try
        {
            if (node is not JsonObject f || f["version"]?.GetValue<int>() != 1 || f["count"]?.GetValue<int>() != allKeys.Count)
                return null;
            var mask = Convert.FromBase64String(f["mask"]?.GetValue<string>() ?? "");
            var lengths = Convert.FromBase64String(f["lengths"]?.GetValue<string>() ?? "");
            var blooms = Convert.FromBase64String(f["blooms"]?.GetValue<string>() ?? "");
            if (mask.Length != (allKeys.Count + 7) / 8) return null;

            var sorted = allKeys.ToArray();
            Array.Sort(sorted, StringComparer.Ordinal);
            var rows = new List<(byte Length, ulong Key, int Offset)>(lengths.Length);
            int offset = 0;
            for (int i = 0; i < sorted.Length; i++)
            {
                if (((mask[i >> 3] >> (i & 7)) & 1) == 0) continue;
                if (rows.Count >= lengths.Length || sorted[i].Length != 16) return null;
                byte len = lengths[rows.Count];
                rows.Add((len, Convert.ToUInt64(sorted[i], 16), offset));
                offset += Bits(len) / 8;
            }
            if (rows.Count != lengths.Length || offset != blooms.Length) return null;

            rows.Sort((a, b) => a.Length != b.Length ? a.Length.CompareTo(b.Length) : a.Key.CompareTo(b.Key));
            var words = new ulong[blooms.Length / 8];
            var offsets = new int[rows.Count];
            int w = 0;
            for (int r = 0; r < rows.Count; r++)
            {
                offsets[r] = w;
                int n = Bits(rows[r].Length) / 64;
                for (int k = 0; k < n; k++) words[w++] = BitConverter.ToUInt64(blooms, rows[r].Offset + k * 8);
            }
            return new PackNearIndex(rows.Select(r => r.Length).ToArray(), rows.Select(r => r.Key).ToArray(), offsets, words);
        }
        catch (Exception e) when (e is FormatException or InvalidOperationException or OverflowException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Yamanın kendi satırlarından (İngilizce → anahtar) "fuzzy" bölümü kurar. Kendi yamalarımız ve testler için.
    /// </summary>
    public static JsonObject Build(IEnumerable<string> englishLines)
    {
        var byKey = new Dictionary<string, string>();
        foreach (var en in englishLines) byKey.TryAdd(PackLibrary.HashKey(en), en);
        var keys = byKey.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        var mask = new byte[(keys.Length + 7) / 8];
        var lengths = new List<byte>();
        var blooms = new List<byte>();
        for (int i = 0; i < keys.Length; i++)
        {
            var runes = Folded(byKey[keys[i]]);
            if (runes.Count < MinLength) continue;
            int len = Math.Min(runes.Count, 255);
            mask[i >> 3] |= (byte)(1 << (i & 7));
            lengths.Add((byte)len);
            foreach (var word in Bloom(Trigrams(runes), Bits(len))) blooms.AddRange(BitConverter.GetBytes(word));
        }
        return new JsonObject
        {
            ["version"] = 1,
            ["count"] = keys.Length,
            ["mask"] = Convert.ToBase64String(mask),
            ["lengths"] = Convert.ToBase64String(lengths.ToArray()),
            ["blooms"] = Convert.ToBase64String(blooms.ToArray()),
        };
    }

    /// <summary>
    /// Bozuk okunmuş metne en yakın satırın anahtarı (16 hane onaltılık); yeterince emin değilse null.
    /// Puan: tutan üçlü sayısının iki katı / (okunan üçlü + satır izindeki bit). En iyi aday en az 0,80 (kısa satırda
    /// 0,90) puan almalı, okunan üçlülerin %75'i tutmalı ve ikinci adaydan 0,05 önde olmalı (0,95 üstünde fark aranmaz).
    /// Bu eşikler GTA 6 PS5 oturumundaki bozuk okumalarla ve başka oyunların 500 satırıyla ayarlandı.
    /// </summary>
    public string? Nearest(string text)
    {
        // Türkçe harfli metin (arayüz yazısı, zaten çevrilmiş satır) İngilizce yama satırı değildir.
        if (text.Count(c => c is 'ç' or 'ğ' or 'ş' or 'ı' or 'İ' or 'Ç' or 'Ğ' or 'Ş') >= 2) return null;
        var runes = Folded(text);
        int n = runes.Count;
        if (n < MinLength) return null;
        var query = Trigrams(runes);
        if (query.Count == 0) return null;

        int lo = Math.Max(MinLength, (int)(n * 0.8) - 1);
        int hi = Math.Min(256, (int)(n * 1.25) + 2);
        double best = 0, second = 0, bestCover = 0;
        int bestRow = -1;
        for (int r = _start[lo]; r < _start[hi + 1]; r++)
        {
            int bits = Bits(_lengths[r]);
            int words = bits / 64;
            int off = _offsets[r];
            ulong m = (ulong)(bits - 1);
            int hit = 0;
            foreach (var h in query)
            {
                int at = (int)(h & m);
                if ((_words[off + (at >> 6)] >> (at & 63) & 1) != 0) hit++;
            }
            int ones = 0;
            for (int k = 0; k < words; k++) ones += BitOperations.PopCount(_words[off + k]);
            double score = 2.0 * hit / (query.Count + ones);
            if (score > best)
            {
                second = best;
                best = score;
                bestCover = (double)hit / query.Count;
                bestRow = r;
            }
            else if (score > second) second = score;
        }
        if (bestRow < 0) return null;
        double floor = n < 24 ? 0.90 : 0.80;
        if (best < floor || bestCover < 0.75) return null;
        if (best < 0.95 && best - second < 0.05) return null;
        return _keys[bestRow].ToString("x16");
    }
}
