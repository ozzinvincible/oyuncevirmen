namespace OyunCevirmen.Core.Text;

/// <summary>Bir kutunun yeri; karenin kenarlarına oranla (0..1).</summary>
public readonly record struct TextBox(double Left, double Top, double Right, double Bottom)
{
    public double Width => Right - Left;
    public double Height => Bottom - Top;
    public double CenterX => (Left + Right) / 2;
    public double CenterY => (Top + Bottom) / 2;

    public TextBox Union(TextBox other) => new(
        Math.Min(Left, other.Left), Math.Min(Top, other.Top),
        Math.Max(Right, other.Right), Math.Max(Bottom, other.Bottom));

    /// <summary>Bu kutu (bir alt bölgeye oranla) bütün kareye oranla nerede.</summary>
    public TextBox Within(TextBox outer) => new(
        outer.Left + Left * outer.Width, outer.Top + Top * outer.Height,
        outer.Left + Right * outer.Width, outer.Top + Bottom * outer.Height);

    public TextBox Clamp() => new(
        Math.Clamp(Left, 0, 1), Math.Clamp(Top, 0, 1),
        Math.Clamp(Right, 0, 1), Math.Clamp(Bottom, 0, 1));

    public bool IsValid => Width > 0.001 && Height > 0.001;

    public static TextBox Full => new(0, 0, 1, 1);
}

/// <summary>OCR'ın okuduğu bir satır.</summary>
public sealed record OcrLine(string Text, TextBox Box);

/// <summary>Bir karenin okunması: satırlar yukarıdan aşağı.</summary>
public sealed record OcrReading(IReadOnlyList<OcrLine> Lines)
{
    public static OcrReading Empty { get; } = new(Array.Empty<OcrLine>());

    public string FullText => string.Join("\n", Lines.Select(l => l.Text));

    public bool IsEmpty => Lines.Count == 0;
}
