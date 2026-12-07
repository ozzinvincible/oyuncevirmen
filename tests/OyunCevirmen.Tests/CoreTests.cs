using OyunCevirmen.Core.Pipeline;
using OyunCevirmen.Core.Text;
using OyunCevirmen.Core.Translation;

namespace OyunCevirmen.Tests;

public class TextMatchTests
{
    [Fact]
    public void Normalize_lowercases_and_collapses_symbols()
    {
        Assert.Equal("hello world 42", TextMatch.Normalize("  Hello,   WORLD!! 42 "));
        Assert.Equal("", TextMatch.Normalize(null));
    }

    [Fact]
    public void Similar_tolerates_small_ocr_noise()
    {
        Assert.True(TextMatch.IsSimilar("we need to get to the wagon", "we need to get to the wagen"));
        Assert.False(TextMatch.IsSimilar("we need to get to the wagon", "press e to interact"));
    }
}

public class PackHashTests
{
    // GameTranslator paketlerinden bilinen anahtarlar (normalleştirilmiş metnin SHA-256'sının ilk 16 hanesi).
    [Theory]
    [InlineData("Brandish the Elden Ring.", "b3340e771efb8e46")]
    [InlineData("Seek the Elden Ring!", "2d723bf5b855dfa6")]
    [InlineData("Become Lord.", "d3c9b4d5e8a200e1")]
    public void HashKey_matches_gametranslator_format(string text, string expected) =>
        Assert.Equal(expected, PackLibrary.HashKey(text));

    [Fact]
    public void HashKey_is_stable_under_normalization() =>
        Assert.Equal(PackLibrary.HashKey("Become Lord."), PackLibrary.HashKey(TextMatch.Normalize("Become Lord.")));

    [Fact]
    public void Written_pack_round_trips()
    {
        var path = Path.Combine(Path.GetTempPath(), $"oc-pack-{Guid.NewGuid():N}.json");
        try
        {
            PackLibrary.Write(path, "Deneme", new[]
            {
                new KeyValuePair<string, string>("we need to get to the wagon", "Arabaya ulaşmalıyız"),
                new KeyValuePair<string, string>("Press E to interact", "Etkileşim için E'ye bas"),
            });
            var lib = new PackLibrary();
            lib.Load(path);
            Assert.Equal(2, lib.Count);
            Assert.Equal("Arabaya ulaşmalıyız", lib.Lookup("We need to get to the wagon."));
            Assert.Equal("Etkileşim için E'ye bas", lib.Lookup("PRESS E TO INTERACT"));
            Assert.Null(lib.Lookup("Something else entirely"));
        }
        finally { File.Delete(path); }
    }
}

public class OcrCleanerTests
{
    [Fact]
    public void Removes_bullets_and_junk_tokens()
    {
        Assert.Equal("Inventory", OcrCleaner.CleanLine("• Inventory"));
        Assert.Equal("Hello there!", OcrCleaner.CleanLine("Hello there! ~|"));
    }

    [Theory]
    [InlineData("Hold on, partner. Welve got company.", "Hold on, partner. We've got company.")]
    [InlineData("Ilm not going. You donlt understand.", "I'm not going. You don't understand.")]
    [InlineData("Itls over, Theylre gone.", "It's over, They're gone.")]
    // Gerçek sözcüklere dokunulmaz.
    [InlineData("He held the helm and fixed the weld.", "He held the helm and fixed the weld.")]
    [InlineData("Well, I feel ill. Solve it.", "Well, I feel ill. Solve it.")]
    public void Fixes_apostrophes_read_as_l(string input, string expected) =>
        Assert.Equal(expected, OcrCleaner.CleanLine(input));

    [Fact]
    public void Detects_words_and_button_prompts()
    {
        Assert.True(OcrCleaner.IsWords("Press E to interact"));
        Assert.False(OcrCleaner.IsWords("123 / 456"));
        Assert.True(OcrCleaner.IsButtonPrompt("[E]"));
        Assert.False(OcrCleaner.IsButtonPrompt("Find the old lighthouse keeper"));
    }
}

public class SpeakerTests
{
    [Fact]
    public void Splits_uppercase_speaker_name()
    {
        var (name, body) = Speaker.Split("ARTHUR: We need to go.");
        Assert.Equal("ARTHUR", name);
        Assert.Equal("We need to go.", body);
        Assert.Equal("ARTHUR: Gitmeliyiz.", Speaker.Join(name, "Gitmeliyiz."));
    }

    [Fact]
    public void Leaves_normal_sentences_alone()
    {
        var (name, body) = Speaker.Split("Note: this is not a speaker");
        Assert.Null(name);
        Assert.Equal("Note: this is not a speaker", body);
    }
}

public class ScreenGrouperTests
{
    private static OcrLine L(string text, double left, double top, double right, double bottom) =>
        new(text, new TextBox(left, top, right, bottom));

    [Fact]
    public void Groups_dialogue_lines_and_separates_far_text()
    {
        var reading = new OcrReading(new[]
        {
            L("ARTHUR: We need to get to the wagon before nightfall.", 0.156, 0.791, 0.669, 0.827),
            L("Stay close to me and keep your weapon ready.", 0.157, 0.846, 0.583, 0.882),
            L("Current Objective", 0.719, 0.093, 0.848, 0.120),
            L("Find the old lighthouse keeper", 0.720, 0.134, 0.916, 0.159),
        });
        var groups = ScreenGrouper.Group(reading);
        Assert.Equal(2, groups.Count);
        var dialogue = groups.Single(g => g.Box.Top > 0.5);
        Assert.Equal(2, dialogue.Paragraphs.Count);
        Assert.InRange(dialogue.Box.Bottom, 0.88, 0.89);
    }

    [Fact]
    public void Wrapped_sentence_becomes_one_paragraph()
    {
        var p = ScreenGrouper.Paragraphs(new[] { "We need to get to the wagon", "before nightfall." });
        Assert.Single(p);
        Assert.Equal("We need to get to the wagon before nightfall.", p[0]);
    }

    [Fact]
    public void Sentences_split_on_punctuation()
    {
        var s = Sentences.Split("Stay close. Keep your weapon ready! Go?");
        Assert.Equal(3, s.Count);
        Assert.True(Sentences.EndsSentence("Go now."));
        Assert.False(Sentences.EndsSentence("We need to"));
    }
}

public class SubtitleStabilizerTests
{
    [Fact]
    public void Waits_for_stable_text_then_translates_once()
    {
        var st = new SubtitleStabilizer();
        Assert.Equal(StabilizerKind.None, st.Feed("We need to get to").Kind);
        var a = st.Feed("We need to get to the wagon");
        var b = st.Feed("We need to get to the wagon");
        Assert.Equal(StabilizerKind.Translate, new[] { a, b }.Single(x => x.Kind != StabilizerKind.None).Kind);
        // Aynı satır ekranda kalırken tekrar çevrilmez.
        Assert.Equal(StabilizerKind.None, st.Feed("We need to get to the wagon").Kind);
    }

    [Fact]
    public void Clears_after_empty_frames()
    {
        var st = new SubtitleStabilizer();
        st.Feed("Hold on, partner.");
        st.Feed("Hold on, partner.");
        Assert.Equal(StabilizerKind.None, st.Feed("").Kind);
        Assert.Equal(StabilizerKind.None, st.Feed("").Kind);
        Assert.Equal(StabilizerKind.Clear, st.Feed("").Kind);
    }
}

public class FrameSignatureTests
{
    [Fact]
    public void Detects_change_and_blank_frames()
    {
        int w = 128, h = 48;
        var black = new byte[w * h * 4];
        var white = Enumerable.Repeat((byte)255, w * h * 4).ToArray();
        var s1 = FrameSignature.Compute(black, w, h, w * 4);
        var s2 = FrameSignature.Compute(white, w, h, w * 4);
        Assert.True(FrameSignature.IsBlank(s1));
        Assert.True(FrameSignature.Changed(s1, s2));
        Assert.False(FrameSignature.Changed(s1, FrameSignature.Compute(black, w, h, w * 4)));
    }
}

public class ParserTests
{
    [Fact]
    public void ParseArray_handles_fences_and_wrappers()
    {
        Assert.Equal(new[] { "Merhaba", "Dünya" }, LlmPrompt.ParseArray("```json\n[\"Merhaba\",\"Dünya\"]\n```", 2));
        Assert.Equal(new[] { "Tamam" }, LlmPrompt.ParseArray("{\"translations\":[\"Tamam\"]}", 1));
        Assert.Throws<TranslatorException>(() => LlmPrompt.ParseArray("[\"bir\"]", 2));
    }

    [Fact]
    public void Google_free_parse_joins_sentence_parts()
    {
        var json = "[[[\"Merhaba. \",\"Hello. \",null],[\"Nasılsın?\",\"How are you?\",null]],null,\"en\"]";
        Assert.Equal("Merhaba. Nasılsın?", GoogleFreeTranslator.Parse(json));
    }

    [Fact]
    public void Gemini_extract_skips_thoughts()
    {
        var json = """{"candidates":[{"content":{"parts":[{"text":"düşünce","thought":true},{"text":"[\"Selam\"]"}]},"finishReason":"STOP"}]}""";
        Assert.Equal("[\"Selam\"]", GeminiTranslator.ExtractText(json));
    }

    [Fact]
    public void Gemini_vision_boxes_are_normalized()
    {
        var reply = """[{"text":"Map","translation":"Harita","box_2d":[100,50,150,250]}]""";
        var item = Assert.Single(GeminiTranslator.ParseVision(reply));
        Assert.Equal("Harita", item.Translation);
        Assert.Equal(0.05, item.Box.Left, 3);
        Assert.Equal(0.10, item.Box.Top, 3);
        Assert.Equal(0.25, item.Box.Right, 3);
        Assert.Equal(0.15, item.Box.Bottom, 3);
    }

    [Fact]
    public void MyMemory_parse_decodes_entities_and_detects_quota()
    {
        var until = DateTime.MinValue;
        var ok = """{"responseData":{"translatedText":"Yanımda kal &amp; silahını hazır tut."},"responseStatus":200}""";
        Assert.Equal("Yanımda kal & silahını hazır tut.", MyMemoryTranslator.Parse(200, ok, ref until));
        var quota = """{"responseData":{"translatedText":"MYMEMORY WARNING"},"quotaFinished":true,"responseStatus":429}""";
        var e = Assert.Throws<TranslatorException>(() => MyMemoryTranslator.Parse(429, quota, ref until));
        Assert.Equal(TranslatorFailure.Quota, e.Failure);
        Assert.True(until > DateTime.UtcNow);
    }

    [Fact]
    public void MyMemory_chunks_long_text_under_limit()
    {
        var text = string.Join(" ", Enumerable.Repeat("This is a fairly long sentence for the chunker to split.", 20));
        var chunks = MyMemoryTranslator.Chunks(text).ToList();
        Assert.True(chunks.Count > 1);
        Assert.All(chunks, c => Assert.True(System.Text.Encoding.UTF8.GetByteCount(c) <= 480));
        Assert.Equal(TextMatch.Normalize(text), TextMatch.Normalize(string.Join(" ", chunks)));
    }
}
