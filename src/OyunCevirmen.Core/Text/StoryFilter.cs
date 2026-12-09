namespace OyunCevirmen.Core.Text;

/// <summary>
/// Tam ekran çevirisinde yalnızca oyuncunun okuması gereken yazıları seçer: konuşmalar, görevler ve açıklama/öğretici
/// metinleri. Menü düğmeleri, sekme adları, HUD etiketleri, sayılar ve yer adları gibi kısa yazılar çevrilmez; ekran
/// kalabalıklaşmaz ve çeviri daha az iş yapar.
/// </summary>
public static class StoryFilter
{
    /// <summary>Görev yazılarının başında sık geçen emir fiilleri ("Find Lucia", "Photograph the Dimez").</summary>
    private static readonly HashSet<string> QuestVerbs = new(StringComparer.OrdinalIgnoreCase)
    {
        "go", "find", "talk", "speak", "meet", "follow", "kill", "defeat", "collect", "reach", "return", "escape", "get",
        "take", "deliver", "search", "investigate", "steal", "protect", "defend", "destroy", "survive", "wait", "enter",
        "leave", "head", "drive", "photograph", "locate", "eliminate", "rescue", "use", "open", "climb", "lose", "evade",
        "chase", "catch", "save", "help", "bring", "buy", "sell", "pick", "grab", "hide", "sneak", "board", "park",
        "fly", "ride", "swim", "craft", "equip", "explore", "inspect", "examine", "interact", "call", "answer", "visit",
        "track", "hunt", "loot", "unlock", "repair", "fix", "clear", "kidnap", "rob", "break", "hack", "shoot", "fight",
        "stop", "prevent", "stay", "keep", "head", "regroup", "assist", "join", "ask", "tell", "warn", "travel", "move",
    };

    /// <summary>Görev kutusu başlıkları: tek başına da kalırlar (altındaki görev yazısıyla birlikte okunur).</summary>
    private static readonly string[] QuestWords = ["objective", "quest", "mission", "task", "goal", "hint", "tip", "tutorial"];

    public static IReadOnlyList<TextGroup> Apply(IReadOnlyList<TextGroup> groups) => groups.Where(IsStory).ToList();

    public static bool IsStory(TextGroup group) => group.Paragraphs.Any(IsStoryText);

    public static bool IsStoryText(string paragraph)
    {
        var text = paragraph.Trim();
        if (text.Length == 0) return false;
        if (Speaker.Split(text).Name is not null) return true;

        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                        .Where(w => w.Any(char.IsLetter)).ToArray();
        if (words.Length == 0) return false;
        // Cümle ya da açıklama: beş ve üstü sözcük, ya da noktalamayla biten üç sözcük.
        if (words.Length >= 5) return true;
        if (words.Length >= 3 && Sentences.EndsSentence(text)) return true;
        // Kısa görev yazısı: emir fiiliyle başlayan en az iki sözcük.
        var first = new string(words[0].Where(char.IsLetter).ToArray());
        if (words.Length >= 2 && QuestVerbs.Contains(first)) return true;
        // Görev kutusu başlığı ("Current Objective"). Çoğul menü sekmeleri ("Quests", "Missions") başlık sayılmaz.
        return words.Any(w => QuestWords.Contains(new string(w.Where(char.IsLetter).ToArray()).ToLowerInvariant()));
    }
}
