namespace OyunCevirmen.Core.Pipeline;

/// <summary>
/// Bir karenin küçük gri tonlu özeti. İki özet arasında anlamlı fark yoksa OCR yeniden çalıştırılmaz.
/// </summary>
public static class FrameSignature
{
    /// <summary>BGRA (32 bit) görüntünün belirtilen bölgesinden gridW x gridH ortalama parlaklık özeti üretir.</summary>
    public static byte[] Compute(ReadOnlySpan<byte> bgra, int width, int height, int stride, int gridW = 64, int gridH = 24)
    {
        var result = new byte[gridW * gridH];
        if (width <= 0 || height <= 0) return result;
        // Her hücreden en çok 6x6 örnek; büyük karede bile hızlı.
        for (int gy = 0; gy < gridH; gy++)
        {
            int y0 = gy * height / gridH, y1 = Math.Max(y0 + 1, (gy + 1) * height / gridH);
            int stepY = Math.Max(1, (y1 - y0) / 6);
            for (int gx = 0; gx < gridW; gx++)
            {
                int x0 = gx * width / gridW, x1 = Math.Max(x0 + 1, (gx + 1) * width / gridW);
                int stepX = Math.Max(1, (x1 - x0) / 6);
                long sum = 0; int n = 0;
                for (int y = y0; y < y1 && y < height; y += stepY)
                {
                    int row = y * stride;
                    for (int x = x0; x < x1 && x < width; x += stepX)
                    {
                        int i = row + x * 4;
                        // Yaklaşık parlaklık: (B + 2G + R) / 4
                        sum += (bgra[i] + 2 * bgra[i + 1] + bgra[i + 2]) >> 2;
                        n++;
                    }
                }
                result[gy * gridW + gx] = (byte)(n == 0 ? 0 : sum / n);
            }
        }
        return result;
    }

    /// <summary>Herhangi bir hücre eşikten fazla değiştiyse kare değişmiştir.</summary>
    public static bool Changed(byte[]? a, byte[]? b, int threshold = 12)
    {
        if (a is null || b is null || a.Length != b.Length) return true;
        for (int i = 0; i < a.Length; i++)
            if (Math.Abs(a[i] - b[i]) > threshold) return true;
        return false;
    }

    /// <summary>Kare neredeyse tamamen siyah mı (PrintWindow başarısız olduğunda böyle gelir).</summary>
    public static bool IsBlank(byte[] signature)
    {
        int bright = 0;
        foreach (var v in signature) if (v > 8) bright++;
        return bright < signature.Length / 100 + 1;
    }
}

/// <summary>Hangi karede OCR yapılacağını seçer: bölge değişmediyse son okuma tekrar kullanılır.</summary>
public sealed class ReadScheduler
{
    private readonly int _threshold;
    private readonly int _maxReuse;
    private byte[]? _previous;
    private int _reused;

    public ReadScheduler(int threshold = 12, int maxReuse = 20)
    {
        _threshold = threshold;
        _maxReuse = maxReuse;
    }

    /// <summary>true: OCR çalıştırılmalı. false: kare öncekiyle aynı.</summary>
    public bool ShouldRead(byte[] signature)
    {
        bool changed = FrameSignature.Changed(_previous, signature, _threshold);
        _previous = signature;
        if (!changed && _reused < _maxReuse)
        {
            _reused++;
            return false;
        }
        _reused = 0;
        return true;
    }

    public void Reset()
    {
        _previous = null;
        _reused = 0;
    }
}
