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

        bool ready = _candidateCount == _stableFrames || (_candidateCount == 1 && Sentences.EndsSentence(rawText.Trim()));
        Pending = null;
        if (!ready)
        {
            // Henüz kararlı değil ama çevrilecek gibi: önden çevrilebilir (bir sonraki karede onaylanınca hemen gösterilir).
            if (_candidateCount == 1 && !TextMatch.IsSimilar(text, _sent, _similarity) && !TextMatch.IsSameSubtitle(text, _sent))
                Pending = rawText.Trim();
            return StabilizerAction.None;
        }
        if (TextMatch.IsSimilar(text, _sent, _similarity) || TextMatch.IsSameSubtitle(text, _sent)) return StabilizerAction.None;

        _sent = text;
        return StabilizerAction.Translate(rawText.Trim());
    }

    /// <summary>Son gönderileni unutur (ör. çeviri başarısız oldu); satır ekranda kaldıkça yeniden çevrilir.</summary>
    public void ForgetSent()
    {
        _sent = "";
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
