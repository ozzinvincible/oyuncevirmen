using OyunCevirmen.Core.Text;

namespace OyunCevirmen.Core.Pipeline;

public enum StabilizerKind { None, Translate, Clear }

public readonly record struct StabilizerAction(StabilizerKind Kind, string Text = "")
{
    public static StabilizerAction None => new(StabilizerKind.None);
    public static StabilizerAction Clear => new(StabilizerKind.Clear);
    public static StabilizerAction Translate(string text) => new(StabilizerKind.Translate, text);
}

/// <summary>
/// Kare kare gelen OCR metnini izler. Altyazı kararlı hale gelince (iki karede aynı ya da noktalamayla bitmiş)
/// çevrilmesini, ekrandan kalkınca temizlenmesini ister. Aynı altyazıyı ikinci kez göndermez; harf harf yazılan
/// (daktilo efekti) altyazıları yarım çevirmez.
/// </summary>
public sealed class SubtitleStabilizer
{
    private readonly double _similarity;
    private readonly int _stableFrames;
    private readonly int _emptyFramesToClear;

    private string _candidate = "";
    private int _candidateCount;
    private string _sent = "";
    private int _sentNoise;
    private int _emptyCount;

    public SubtitleStabilizer(double similarity = 0.85, int stableFrames = 2, int emptyFramesToClear = 3)
    {
        _similarity = similarity;
        _stableFrames = stableFrames;
        _emptyFramesToClear = emptyFramesToClear;
    }

    public string LastSent => _sent;

    /// <summary>
    /// Son <see cref="Feed"/> sonrasında: ekranda yeni beliren ama henüz kararlı sayılmayan altyazı (yoksa null).
    /// Çağıran bunu önden çevirmeye başlayabilir; altyazı bir sonraki karede onaylanırsa çeviri beklemeden gösterilir.
    /// </summary>
    public string? Pending { get; private set; }

    public StabilizerAction Feed(string rawText)
    {
        var text = TextMatch.Normalize(rawText);
        Pending = null;
        if (text.Length < 3)
        {
            _candidate = "";
            _candidateCount = 0;
            _emptyCount++;
            if (_emptyCount == _emptyFramesToClear && _sent.Length > 0)
            {
                _sent = "";
                return StabilizerAction.Clear;
            }
            return StabilizerAction.None;
        }

        _emptyCount = 0;
        if (TextMatch.IsSimilar(text, _candidate, _similarity))
        {
            _candidateCount++;
            _candidate = text;
        }
        else
        {
            _candidate = text;
            _candidateCount = 1;
        }

        // Noktalamayla bitmiş tek kare hemen çevrilir, ama yalnız temiz okunmuşsa: yayın görüntüsünde (PS5, Parsec) OCR
        // aynı satırı her karede başka bozar; bozuk sözcüklü okuma ikinci karede doğrulanmadan ekrana çıkmaz.
        int noise = OcrCleaner.NoiseCount(rawText);
        bool ready = _candidateCount == _stableFrames || (_candidateCount == 1 && noise == 0 && Sentences.EndsSentence(rawText.Trim()));
        Pending = null;
        if (!ready)
        {
            // Henüz kararlı değil ama çevrilecek gibi: önden çevrilebilir (bir sonraki karede onaylanınca hemen gösterilir).
            // Bozuk okuma önden çevrilmez: büyük olasılıkla bir sonraki karede başka türlü okunacak.
            if (_candidateCount == 1 && noise == 0 && !IsRereadOfSent(text, rawText))
                Pending = rawText.Trim();
            return StabilizerAction.None;
        }
        if (IsRereadOfSent(text, rawText)) return StabilizerAction.None;

        _sent = text;
        _sentNoise = noise;
        return StabilizerAction.Translate(rawText.Trim());
    }

    /// <summary>
    /// Okuma, gönderilmiş altyazının yeniden okuması mı? Hareketli sahne üstündeki altyazıyı OCR her karede biraz başka
    /// bozar ("gonna see when the promoter get here" → "gonna ee when e promot r geihere"). Bunlar yeni altyazı değildir:
    /// uzunluğu yakın ve karakterce yeterince benzer okuma yeniden çevrilmez. Gönderilen okuma bozuksa ve tertemiz bir
    /// okuma gelirse o çevrilir ve eskisinin yerini alır.
    /// </summary>
    private bool IsRereadOfSent(string text, string rawText)
    {
        if (_sent.Length == 0) return false;
        bool same = TextMatch.IsSimilar(text, _sent, _similarity) || TextMatch.IsSameSubtitle(text, _sent);
        if (!same)
        {
            double ratio = (double)Math.Min(text.Length, _sent.Length) / Math.Max(text.Length, _sent.Length);
            // Kısa satırlarda tek sözcük anlamı değiştirir; belirgin uzayan satır da (daktilo efekti) yeni sayılır.
            same = Math.Min(text.Length, _sent.Length) >= 20 && ratio >= 0.8 && text.Length <= _sent.Length * 1.1
                   && TextMatch.Similarity(text, _sent) >= RereadSimilarity;
        }
        if (!same) return false;
        // Yalnız belirgin biçimde daha temiz okuma (hiç bozuk sözcüksüz, gönderilende en az iki bozuk vardı) yeniden çevrilir.
        return !(_sentNoise >= 2 && OcrCleaner.NoiseCount(rawText) == 0);
    }

    /// <summary>Gürültülü yeniden okuma sayılmak için gereken en düşük karakter benzerliği.</summary>
    public const double RereadSimilarity = 0.7;

    /// <summary>Son gönderileni unutur (ör. çeviri başarısız oldu); satır ekranda kaldıkça yeniden çevrilir.</summary>
    public void ForgetSent()
    {
        _sent = "";
        _sentNoise = 0;
        _candidate = "";
        _candidateCount = 0;
    }

    public void Reset()
    {
        _candidate = "";
        _candidateCount = 0;
        _emptyCount = 0;
        _sent = "";
    }
}
