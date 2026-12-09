using System.Text.RegularExpressions;

namespace OyunCevirmen.Core.Translation;

/// <summary>Çeviri modelinin bozuk çıktılarını yakalar.</summary>
public static partial class OutputCheck
{
    /// <summary>
    /// Model takılmış mı: aynı harf yedi kez ya da aynı sözcük dört kez arka arkaya ("eeeeeee", "hadi hadi hadi hadi").
    /// Sayılar ve "......" gibi noktalama sayılmaz.
    /// </summary>
    public static bool IsDegenerate(string text) => RepeatedLetter().IsMatch(text) || RepeatedWord().IsMatch(text);

    [GeneratedRegex(@"(\p{L})\1{6,}")]
    private static partial Regex RepeatedLetter();

    [GeneratedRegex(@"\b(\p{L}+)\b(?:[\s,.!?…-]+\1\b){3,}", RegexOptions.IgnoreCase)]
    private static partial Regex RepeatedWord();
}
