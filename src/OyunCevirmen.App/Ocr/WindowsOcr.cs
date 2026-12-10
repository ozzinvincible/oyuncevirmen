using OyunCevirmen.App.Capture;
using OyunCevirmen.Core.Text;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;
using OcrLine = OyunCevirmen.Core.Text.OcrLine;

namespace OyunCevirmen.App.Ocr;

public interface IOcrEngine
{
    string Name { get; }
    Task<OcrReading> ReadAsync(Frame frame, CancellationToken ct);
}

/// <summary>
/// Windows'un yerleşik yazı tanıması (Windows.Media.Ocr). Ücretsiz, hızlı, kurulum gerektirmez. İngilizce dil
/// paketi yoksa yüklü bir Latin alfabeli dil (ör. Türkçe) kullanılır; İngilizce yazıyı da büyük ölçüde okur.
/// </summary>
public sealed class WindowsOcr : IOcrEngine
{
    private static readonly string[] LatinPreference = ["en-US", "en-GB", "en", "tr-TR", "tr", "de-DE", "fr-FR", "es-ES", "it-IT", "pt-BR", "nl-NL", "pl-PL"];

    private readonly OcrEngine _engine;

    public string Name { get; }
    public string LanguageTag { get; }

    private WindowsOcr(OcrEngine engine, string tag)
    {
        _engine = engine;
        LanguageTag = tag;
        Name = $"Windows OCR ({tag})";
    }

    public static IReadOnlyList<string> AvailableLanguages() =>
        OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag).ToList();

    public static bool HasEnglish() =>
        OcrEngine.AvailableRecognizerLanguages.Any(l => l.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase));

    /// <summary>İstenen dil yoksa en uygun Latin dilini seçer; hiç dil yoksa null.</summary>
    public static WindowsOcr? Create(string preferred)
    {
        var available = OcrEngine.AvailableRecognizerLanguages.ToList();
        if (available.Count == 0) return null;
        var order = new List<string>();
        if (!string.IsNullOrWhiteSpace(preferred)) order.Add(preferred);
        order.AddRange(LatinPreference);
        foreach (var tag in order)
        {
            var match = available.FirstOrDefault(l => l.LanguageTag.Equals(tag, StringComparison.OrdinalIgnoreCase))
                        ?? available.FirstOrDefault(l => l.LanguageTag.StartsWith(tag.Split('-')[0] + "-", StringComparison.OrdinalIgnoreCase)
                                                         || l.LanguageTag.Equals(tag.Split('-')[0], StringComparison.OrdinalIgnoreCase));
            if (match is null) continue;
            var engine = OcrEngine.TryCreateFromLanguage(new Language(match.LanguageTag));
            if (engine is not null) return new WindowsOcr(engine, match.LanguageTag);
        }
        var any = OcrEngine.TryCreateFromUserProfileLanguages();
        return any is null ? null : new WindowsOcr(any, any.RecognizerLanguage.LanguageTag);
    }

    /// <summary>Bu yükseklikten (piksel) küçük satırlar Windows OCR'da güvenilir okunmaz: bölge 2× büyütülüp yeniden okunur.</summary>
    private const double SmallLinePx = 16;

    public async Task<OcrReading> ReadAsync(Frame frame, CancellationToken ct)
    {
        uint max = OcrEngine.MaxImageDimension;
        var input = frame;
        if (frame.Width > max || frame.Height > max) input = frame.Scale(Math.Min((double)max / frame.Width, (double)max / frame.Height) * 0.99);
        var reading = await RecognizeAsync(input, ct);
        // Önce olduğu gibi okunur (büyütmek okumayı yaklaşık iki kat yavaşlatır). Küçük bölgede hiç yazı çıkmadıysa ya da
        // satırlar çok küçükse 2× büyütülüp bir kez daha okunur.
        if (frame.Height < 360 && frame.Width * 2 <= max)
        {
            double lineH = reading.Lines.Count == 0 ? 0 : reading.Lines.Average(l => (l.Box.Bottom - l.Box.Top) * input.Height);
            if (reading.Lines.Count == 0 || lineH < SmallLinePx) reading = await RecognizeAsync(frame.Scale(2.0), ct);
        }
        return reading;
    }

    private async Task<OcrReading> RecognizeAsync(Frame input, CancellationToken ct)
    {

        var buffer = CryptographicBuffer.CreateFromByteArray(input.Pixels);
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(buffer, BitmapPixelFormat.Bgra8, input.Width, input.Height, BitmapAlphaMode.Premultiplied);
        var result = await _engine.RecognizeAsync(bitmap).AsTask(ct);

        var lines = new List<OcrLine>();
        foreach (var line in result.Lines)
        {
            if (line.Words.Count == 0) continue;
            double l = double.MaxValue, t = double.MaxValue, r = 0, b = 0;
            foreach (var w in line.Words)
            {
                var rect = w.BoundingRect;
                l = Math.Min(l, rect.X);
                t = Math.Min(t, rect.Y);
                r = Math.Max(r, rect.X + rect.Width);
                b = Math.Max(b, rect.Y + rect.Height);
            }
            var box = new TextBox(l / input.Width, t / input.Height, r / input.Width, b / input.Height).Clamp();
            lines.Add(new OcrLine(line.Text, box));
        }
        return new OcrReading(lines);
    }
}
