using System.Text.RegularExpressions;

namespace OyunCevirmen.Core.Text;

/// <summary>"ARTHUR: Let's go." gibi satırlarda konuşmacı adını ayırır; ad çevrilmez.</summary>
public static partial class Speaker
{
    public static (string? Name, string Body) Split(string line)
    {
        var m = Pattern().Match(line.Trim());
        if (!m.Success)
        {
            // "Dre'Quan: …", "Bae-Luxe: …", "Lucia: …" gibi baş harfi büyük adlar (GTA, çoğu yeni oyun).
            m = TitlePattern().Match(line.Trim());
            if (!m.Success || NotNames.Contains(m.Groups["name"].Value.Trim().TrimEnd('.'))) return (null, line.Trim());
        }
        var name = m.Groups["name"].Value.Trim();
        var body = m.Groups["body"].Value.Trim();
        // En az bir harf ve gövde olmalı; "NOTE: " gibi tek kelimeler de ad olabilir, sorun değil.
        if (body.Length == 0 || !name.Any(char.IsLetter)) return (null, line.Trim());
        return (name, body);
    }

    public static string Join(string? name, string body) => name is null ? body : $"{name}: {body}";

    // Büyük harfli 1-4 sözcük (nokta, kesme, tire olabilir), en çok 32 karakter, ardından iki nokta.
    [GeneratedRegex(@"^(?<name>[A-ZÇĞİÖŞÜ][A-ZÇĞİÖŞÜ0-9.'’\-]*(?:\s+[A-ZÇĞİÖŞÜ0-9.'’\-]+){0,3})\s*:\s+(?<body>.+)$", RegexOptions.Singleline)]
    private static partial Regex Pattern();

    // Baş harfi büyük 1-3 sözcük ("Dre'Quan", "Bae-Luxe", "Uncle Jim"), en çok 24 karakter, ardından iki nokta.
    [GeneratedRegex(@"^(?<name>(?=.{1,24}:)[A-ZÇĞİÖŞÜ][\p{L}'’\-.]*(?:\s+[A-ZÇĞİÖŞÜ][\p{L}'’\-.]*){0,2})\s*:\s+(?<body>.+)$", RegexOptions.Singleline)]
    private static partial Regex TitlePattern();

    /// <summary>Baş harfi büyük olup ad olmayan, iki noktayla biten yaygın sözcükler ("Note:", "Objective:").</summary>
    private static readonly HashSet<string> NotNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Look", "Listen", "Remember", "Note", "Warning", "Tip", "Tips", "Hint", "Objective", "Objectives", "Goal", "Mission",
        "Reward", "Rewards", "Location", "Time", "Example", "Question", "Answer", "Chapter", "Part", "Step", "Level", "Status",
        "Quest", "Update", "New", "Error", "Info", "Bonus", "Total", "Score", "Press", "Hold", "Okay", "Ok", "Yes", "No",
        "Well", "So", "Now", "Then", "Also", "Plus", "Result", "Results", "Reason", "Problem", "Solution", "Fact", "Rule",
        "Rules", "Day", "Night", "Date", "Name", "Price", "Cost", "Damage", "Health", "Armor", "Range", "Weight", "Value",
        "Type", "Rarity", "Effect", "Duration", "Cooldown", "Requires", "Requirement", "Difficulty", "Mode", "Map", "Region",
        "Area", "Zone", "Target", "Task", "Tasks", "Optional", "Main", "Side", "Tutorial", "Controls", "Summary",
        "Description", "Details", "Current", "Next", "Previous", "Unlocked", "Unlock", "Cash", "Money", "Wanted",
    };
}
