namespace OyunCevirmen.Core.Text;

/// <summary>Çerçeve bulmanın sonucu: örtülecek alan (kareye oranlı), zemin rengi (0xAARRGGBB) ve gerçek bir panel bulundu mu.</summary>
public readonly record struct PanelResult(TextBox Panel, uint Background, bool Found);

/// <summary>
/// Oyunun altyazı çerçevesini bulur: yazının çevresindeki düz zemini kenarına (varsa çerçeve çizgisine) kadar
/// genişletir. Böylece Türkçe kutu yalnız İngilizce satırları değil, konuşan adıyla birlikte bütün paneli örter.
/// Zemin düz değilse (yazı doğrudan sahnenin üstünde) yazı kutusunu küçük bir payla döner.
/// </summary>
public static class PanelFinder
{
    private const int Step = 2;           // genişleme şeridinin kalınlığı (px)
    private const int ColorTolerance = 30; // zemine "yakın" sayılan renk uzaklığı
    private const double UniformShare = 0.8; // şeridin bu kadarı zemin renginde olmalı
    private const int LineSearch = 6;     // panelin hemen dışındaki kenar çizgisi için bakılan mesafe (px)
    private const int LineContrast = 40;  // kenar çizgisinin zeminden parlaklık farkı

    public static PanelResult Find(byte[] bgra, int width, int height, TextBox text, TextBox limit)
    {
        int lx0 = Px(limit.Left, width), ly0 = Px(limit.Top, height);
        int lx1 = Math.Max(lx0 + 1, Px(limit.Right, width)), ly1 = Math.Max(ly0 + 1, Px(limit.Bottom, height));
        int x0 = Math.Clamp(Px(text.Left, width), lx0, lx1 - 1), y0 = Math.Clamp(Px(text.Top, height), ly0, ly1 - 1);
        int x1 = Math.Clamp(Px(text.Right, width), x0 + 1, lx1), y1 = Math.Clamp(Px(text.Bottom, height), y0 + 1, ly1);
        int textH = y1 - y0;
        int maxH = Math.Max(textH * 3, textH + 8);
        int maxW = (int)(width * 0.95);

        var fallback = Fallback(x0, y0, x1, y1, lx0, ly0, lx1, ly1, width, height);

        // Zemin: yazı kutusunu 2–6 px dıştan saran halkanın ortanca rengi. Halka düz değilse panel yok sayılır.
        var ring = new List<uint>();
        for (int d = 2; d <= 6; d += 2)
        {
            for (int x = x0 - d; x < x1 + d; x++) { Add(ring, bgra, width, height, x, y0 - d); Add(ring, bgra, width, height, x, y1 - 1 + d); }
            for (int y = y0 - d; y < y1 + d; y++) { Add(ring, bgra, width, height, x0 - d, y); Add(ring, bgra, width, height, x1 - 1 + d, y); }
        }
        if (ring.Count == 0) return fallback;
        uint bg = Median(ring);
        if (Share(ring, bg) < UniformShare) return fallback with { Background = bg };

        int px0 = x0, py0 = y0, px1 = x1, py1 = y1;
        bool grown = false;
        bool more = true;
        while (more)
        {
            more = false;
            if (py0 - Step >= ly0 && py1 - (py0 - Step) <= maxH && Uniform(bgra, width, px0, py0 - Step, px1, py0, bg)) { py0 -= Step; more = true; }
            if (py1 + Step <= ly1 && py1 + Step - py0 <= maxH && Uniform(bgra, width, px0, py1, px1, py1 + Step, bg)) { py1 += Step; more = true; }
            if (px0 - Step >= lx0 && px1 - (px0 - Step) <= maxW && Uniform(bgra, width, px0 - Step, py0, px0, py1, bg)) { px0 -= Step; more = true; }
            if (px1 + Step <= lx1 && px1 + Step - px0 <= maxW && Uniform(bgra, width, px1, py0, px1 + Step, py1, bg)) { px1 += Step; more = true; }
            grown |= more;
        }
        if (!grown || (x0 - px0 < 4 && px1 - x1 < 4 && y0 - py0 < 4 && py1 - y1 < 4))
            return fallback with { Background = bg };

        // Panelin hemen dışında kenar çizgisi varsa (zeminden belirgin farklı, kendi içinde düz) onu da kapsa.
        int lum = Lum(bg);
        for (int k = 0; k < LineSearch / Step && py0 - Step >= ly0 && IsLine(bgra, width, px0, py0 - Step, px1, py0, lum); k++) py0 -= Step;
        for (int k = 0; k < LineSearch / Step && py1 + Step <= ly1 && IsLine(bgra, width, px0, py1, px1, py1 + Step, lum); k++) py1 += Step;
        for (int k = 0; k < LineSearch / Step && px0 - Step >= lx0 && IsLine(bgra, width, px0 - Step, py0, px0, py1, lum); k++) px0 -= Step;
        for (int k = 0; k < LineSearch / Step && px1 + Step <= lx1 && IsLine(bgra, width, px1, py0, px1 + Step, py1, lum); k++) px1 += Step;

        var panel = new TextBox(px0 / (double)width, py0 / (double)height, px1 / (double)width, py1 / (double)height);
        return new PanelResult(panel, bg, true);
    }

    private static PanelResult Fallback(int x0, int y0, int x1, int y1, int lx0, int ly0, int lx1, int ly1, int width, int height)
    {
        // Pay yazı yüksekliğiyle ölçeklenir (4K'da kenar ışıması ve harf tepeleri 10 px'i aşar), ekranla sınırlanır.
        int pad = Math.Max(2, Math.Min((y1 - y0) / 4, Math.Max(10, height / 60)));
        int padX = Math.Max(2, Math.Min(pad * 3 / 2, Math.Max(10, width / 60)));
        var box = new TextBox(
            Math.Max(lx0, x0 - padX) / (double)width, Math.Max(ly0, y0 - pad) / (double)height,
            Math.Min(lx1, x1 + padX) / (double)width, Math.Min(ly1, y1 + pad) / (double)height);
        return new PanelResult(box, 0xFF0E1218, false);
    }

    private static int Px(double v, int size) => (int)Math.Round(Math.Clamp(v, 0, 1) * size);

    private static uint At(byte[] p, int width, int x, int y)
    {
        int i = (y * width + x) * 4;
        return 0xFF000000u | (uint)p[i + 2] << 16 | (uint)p[i + 1] << 8 | p[i];
    }

    private static void Add(List<uint> list, byte[] p, int width, int height, int x, int y)
    {
        if (x >= 0 && y >= 0 && x < width && y < height) list.Add(At(p, width, x, y));
    }

    private static int Dist(uint a, uint b)
    {
        int dr = (int)((a >> 16) & 0xFF) - (int)((b >> 16) & 0xFF);
        int dg = (int)((a >> 8) & 0xFF) - (int)((b >> 8) & 0xFF);
        int db = (int)(a & 0xFF) - (int)(b & 0xFF);
        return (int)Math.Sqrt(dr * dr + dg * dg + db * db);
    }

    private static int Lum(uint c) => (int)(((c >> 16) & 0xFF) * 299 + ((c >> 8) & 0xFF) * 587 + (c & 0xFF) * 114) / 1000;

    /// <summary>Kanal kanal ortanca renk.</summary>
    private static uint Median(List<uint> colors)
    {
        int Mid(Func<uint, int> ch)
        {
            var v = colors.Select(ch).ToArray();
            Array.Sort(v);
            return v[v.Length / 2];
        }
        return 0xFF000000u | (uint)Mid(c => (int)((c >> 16) & 0xFF)) << 16 | (uint)Mid(c => (int)((c >> 8) & 0xFF)) << 8 | (uint)Mid(c => (int)(c & 0xFF));
    }

    private static double Share(List<uint> colors, uint bg) => colors.Count(c => Dist(c, bg) <= ColorTolerance) / (double)colors.Count;

    private static bool Uniform(byte[] p, int width, int x0, int y0, int x1, int y1, uint bg)
    {
        int near = 0, all = 0;
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                all++;
                if (Dist(At(p, width, x, y), bg) <= ColorTolerance) near++;
            }
        return all > 0 && near >= all * UniformShare;
    }

    private static bool IsLine(byte[] p, int width, int x0, int y0, int x1, int y1, int bgLum)
    {
        var strip = new List<uint>();
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++) strip.Add(At(p, width, x, y));
        if (strip.Count == 0) return false;
        uint m = Median(strip);
        return Math.Abs(Lum(m) - bgLum) > LineContrast && Share(strip, m) >= UniformShare;
    }
}
