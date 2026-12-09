using OyunCevirmen.Core.Pipeline;
using OyunCevirmen.Core.Settings;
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

    [Theory]
    [InlineData("Follow the river north and fınd the ruined", "Follow the river north and find the ruined")]
    [InlineData("MİRA", "MIRA")]
    [InlineData("Görevler ışığı", "Görevler ışığı")]
    public void Fixes_turkish_ocr_dotless_i_in_english(string input, string expected) =>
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

public class GameDetectionTests
{
    [Fact]
    public void Store_folder_or_fullscreen_means_game()
    {
        Assert.True(GameDetection.IsLikelyGame("RDR2", @"D:\SteamLibrary\steamapps\common\Red Dead Redemption 2\RDR2.exe", false));
        Assert.True(GameDetection.IsLikelyGame("eldenring", null, true));
        Assert.False(GameDetection.IsLikelyGame("Notes", @"C:\Program Files\Notes\Notes.exe", false));
    }

    [Fact]
    public void Epic_install_without_space_in_folder_name_is_game()
    {
        // Kullanıcının Epic kütüphanesi D:\epicgames\ (boşluksuz): Tomb Raider oyun sayılmıyordu.
        Assert.True(GameDetection.IsLikelyGame("SOTTR", @"D:\epicgames\ShadowoftheTombRaider\SOTTR.exe", false));
    }

    [Fact]
    public void Store_marker_next_to_exe_means_game_in_any_folder()
    {
        // Mağaza klasör adı tutmasa da Epic (.egstore) ya da Steam (steam_api64.dll) işareti oyunu ele verir.
        bool Exists(string p) => p.Equals(@"E:\Oyunlarim\TR\.egstore", StringComparison.OrdinalIgnoreCase);
        Assert.True(GameDetection.IsLikelyGame("SOTTR", @"E:\Oyunlarim\TR\bin\SOTTR.exe", false, Exists));
        Assert.False(GameDetection.IsLikelyGame("Notes", @"C:\Program Files\Notes\Notes.exe", false, _ => false));
    }

    [Fact]
    public void Subtitle_guess_does_not_pick_pack_for_a_known_pc_game()
    {
        // Oyun exe'den tanındıysa altyazı tahmini başka oyunun (GTA 6) yamasını bağlamasın.
        Assert.False(GameDetection.MayGuessPackFromText(new GameProfile { Name = "Shadow of the Tomb Raider", Processes = { "SOTTR" } }));
        Assert.True(GameDetection.MayGuessPackFromText(new GameProfile { Id = GameDetection.ConsoleProfileId, Name = "PS5" }));
        Assert.True(GameDetection.MayGuessPackFromText(new GameProfile { Id = "genel", Name = "Genel" }));
    }

    [Fact]
    public void Rgb_and_hardware_tools_are_not_games_even_fullscreen()
    {
        Assert.False(GameDetection.IsLikelyGame("SignalRgb", @"C:\Users\x\AppData\Local\VortxEngine\app-2.4\SignalRgb.exe", true));
        Assert.False(GameDetection.IsLikelyGame("iCUE", null, true));
        Assert.False(GameDetection.IsLikelyGame("lghub", null, true));
        Assert.False(GameDetection.IsLikelyGame("MSIAfterburner", null, true));
        Assert.False(GameDetection.IsLikelyGame("wallpaper64", null, true));
    }

    [Fact]
    public void Browsers_and_streaming_apps_are_not_games()
    {
        Assert.False(GameDetection.IsLikelyGame("chrome", @"C:\Program Files\Google\Chrome\Application\chrome.exe", true));
        Assert.False(GameDetection.IsLikelyGame("RemotePlay", @"C:\Program Files (x86)\Sony\PS Remote Play\RemotePlay.exe", true));
        Assert.False(GameDetection.IsLikelyGame("steamwebhelper", @"C:\Program Files (x86)\Steam\bin\steamwebhelper.exe", true));
    }

    [Fact]
    public void Profile_matches_by_process_name_and_text_round_trips()
    {
        var p = new GameProfile { Name = "Elden Ring", ProcessesText = "eldenring.exe, EldenRing ;start_protected_game" };
        Assert.Equal(new[] { "eldenring", "start_protected_game" }, p.Processes);
        Assert.Same(p, GameDetection.MatchProfile(new[] { new GameProfile(), p }, "ELDENRING"));
        Assert.Null(GameDetection.MatchProfile(new[] { p }, "chrome"));
    }

    [Fact]
    public void Friendly_name_prefers_product_name()
    {
        Assert.Equal("Red Dead Redemption 2", GameDetection.FriendlyName("RDR2", "Red Dead Redemption 2", "Red Dead Redemption 2 - Vulkan"));
        Assert.Equal("Hades II", GameDetection.FriendlyName("Hades2", "Unity", "Hades II"));
        Assert.Equal("game", GameDetection.FriendlyName("game", null, ""));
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

public class StoryFilterTests
{
    private static TextGroup G(params string[] paragraphs) => new(paragraphs, new TextBox(0.1, 0.1, 0.5, 0.2), 0.03);

    [Theory]
    [InlineData("ARTHUR: We need to get to the wagon.")]
    [InlineData("Lucia: Hey.")]
    [InlineData("Follow the river north and find the ruined watchtower before dawn.")]
    [InlineData("Photograph the Dimez.")]
    [InlineData("Find Lucia")]
    [InlineData("Go to the bar.")]
    [InlineData("Current Objective")]
    [InlineData("A rusty key that opens the old cellar door.")]
    public void Keeps_dialogue_quests_and_descriptions(string text) => Assert.True(StoryFilter.IsStory(G(text)));

    [Theory]
    [InlineData("Inventory|Map|Quests|Journal")]
    [InlineData("Settings")]
    [InlineData("Health 100")]
    [InlineData("New Game|Load Game|Options|Quit")]
    [InlineData("Ammo 30 / 120")]
    [InlineData("Vinewood Hills")]
    public void Drops_menus_labels_and_hud(string paragraphs) => Assert.False(StoryFilter.IsStory(G(paragraphs.Split('|'))));

    [Fact]
    public void Filter_keeps_order_and_only_story_groups()
    {
        var list = new[] { G("Inventory", "Map"), G("Lucia: Get in the car."), G("Settings"), G("Find the safehouse") };
        var kept = StoryFilter.Apply(list);
        Assert.Equal(2, kept.Count);
        Assert.StartsWith("Lucia", kept[0].Source);
        Assert.Equal("Find the safehouse", kept[1].Source);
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
    public void Lines_without_descenders_get_same_size_as_lines_with_them()
    {
        // Aynı yazı boyu: alt uzantısız satırın OCR kutusu daha kısadır.
        var withDesc = new OcrLine("keep your weapon ready", new TextBox(0, 0.10, 0.4, 0.135));
        var withoutDesc = new OcrLine("watchtower before dawn.", new TextBox(0, 0.20, 0.4, 0.227));
        Assert.InRange(ScreenGrouper.NormalizedHeight(withoutDesc) / ScreenGrouper.NormalizedHeight(withDesc), 0.9, 1.1);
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

    [Fact]
    public void Offers_new_unstable_subtitle_for_translating_ahead()
    {
        var st = new SubtitleStabilizer();
        // Noktalamasız yeni satır: henüz çevrilmez ama önden çevrilmek üzere bekleyen olarak verilir.
        Assert.Equal(StabilizerKind.None, st.Feed("Stay close to me").Kind);
        Assert.Equal("Stay close to me", st.Pending);
        // İkinci karede onaylanır; bekleyen kalmaz.
        var confirmed = st.Feed("Stay close to me");
        Assert.Equal(StabilizerKind.Translate, confirmed.Kind);
        Assert.Null(st.Pending);
        // Zaten çevrilmiş satır yeniden önerilmez.
        st.Feed("Stay close to me");
        Assert.Null(st.Pending);
        st.Feed("");
        Assert.Null(st.Pending);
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
    public void Gemini_picks_replacement_when_model_is_retired()
    {
        var available = new[] { "gemini-3.5-flash", "gemini-3.5-flash-lite", "gemini-3.6-flash-preview", "gemini-3.5-flash-image", "gemini-3.5-pro", "gemini-2.5-flash" };
        var err = """{"error":{"code":404,"message":"This model models/gemini-2.5-flash is no longer available to new users. Please update your code to use models/gemini-3.5-flash-lite instead."}}""";
        Assert.True(GeminiTranslator.IsModelGone(404, err));
        Assert.Equal("gemini-3.5-flash-lite", GeminiTranslator.PickReplacement(available, "gemini-2.5-flash", err));
        // Mesaj öneri içermiyorsa: kararlı, en yeni, "lite" flash modeli.
        Assert.Equal("gemini-3.5-flash-lite", GeminiTranslator.PickReplacement(available, "gemini-2.5-flash", "{}"));
        Assert.False(GeminiTranslator.IsModelGone(429, "quota"));
    }

    [Fact]
    public void PackCatalog_matches_games_to_packs()
    {
        PackEntry P(string id, string title) => new(id, title, @"C:\p\" + id + ".json.gz", 1000, "test");
        var packs = new[]
        {
            P("red-dead-redemption-2", "Red Dead Redemption 2"), P("pool-rdr-2", "Red Dead Redemption 2 (ek satırlar)"),
            P("elden-ring", "Elden Ring + Shadow of the Erdtree"), P("death-stranding-2", "Death Stranding 2: On the Beach"),
            P("death-stranding-directors-cut", "Death Stranding Director's Cut"), P("pool-gta-5", "Grand Theft Auto V (ek satırlar)"),
            P("marvels-spider-man-2", "Marvel's Spider-Man 2"),
        };
        Assert.Equal("red-dead-redemption-2", PackCatalog.Match(packs, "Red Dead Redemption 2", "RDR2")?.Id);
        Assert.Equal("red-dead-redemption-2", PackCatalog.Match(packs, "Some Launcher Name", "RDR2")?.Id);
        Assert.Equal("elden-ring", PackCatalog.Match(packs, "ELDEN RING™", "eldenring_x")?.Id);
        Assert.Equal("death-stranding-2", PackCatalog.Match(packs, "DEATH STRANDING 2", null)?.Id);
        Assert.Equal("death-stranding-directors-cut", PackCatalog.Match(packs, "Death Stranding", null)?.Id);
        Assert.Equal("pool-gta-5", PackCatalog.Match(packs, "Grand Theft Auto V", "GTA5")?.Id);
        Assert.Equal("marvels-spider-man-2", PackCatalog.Match(packs, "Spider-Man 2", null)?.Id);
        Assert.Null(PackCatalog.Match(packs, "Path of Exile 2", "PathOfExileSteam"));
        var pools = PackCatalog.PoolsFor(packs, packs[0]);
        Assert.Equal("pool-rdr-2", Assert.Single(pools).Id);
    }

    [Fact]
    public void PackCatalog_reads_header_without_full_parse()
    {
        var dir = Path.Combine(Path.GetTempPath(), "oc-pack-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "deneme.json.gz");
            using (var fs = File.Create(file))
            using (var gz = new System.IO.Compression.GZipStream(fs, System.IO.Compression.CompressionLevel.Fastest))
            using (var w = new StreamWriter(gz))
                w.Write("""{"format":2,"id":"deneme","title":"Deneme Çevirisi","entries":{"abc":"x","title":"y"}}""");
            var e = Assert.Single(PackCatalog.Scan([(dir, "test")]));
            Assert.Equal("deneme", e.Id);
            Assert.Equal("Deneme Çevirisi", e.Title);
        }
        finally { Directory.Delete(dir, true); }
    }

    private sealed class StubEngine(EngineKind kind, bool works) : ITranslator
    {
        public EngineKind Kind => kind;
        public string DisplayName => kind.ToString();
        public bool IsConfigured => true;
        public Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> texts, TranslationContext context, CancellationToken ct) =>
            works ? Task.FromResult<IReadOnlyList<string>>(texts.Select(t => "TR:" + t).ToList())
                  : throw new TranslatorException(TranslatorFailure.Quota, kind + " çalışmıyor");
    }

    [Fact]
    public async Task Hybrid_mode_falls_back_to_local_when_both_engines_fail()
    {
        // Kullanıcının durumu: ana motor Gemini (anahtar yok), hızlı motor MyMemory (kota dolu), yerel model hazır.
        var settings = new AppSettings { MainEngine = EngineKind.Gemini, FastEngine = EngineKind.MyMemory, HybridEnabled = true, UsePacks = false };
        var engines = new ITranslator[] { new StubEngine(EngineKind.Gemini, false), new StubEngine(EngineKind.MyMemory, false), new StubEngine(EngineKind.LocalGpu, true) };
        using var cache = new TranslationCache(Path.Combine(Path.GetTempPath(), "oc-test-" + Guid.NewGuid().ToString("N")), persist: false);
        var service = new TranslationService(() => settings, engines, cache, new PackLibrary());
        var results = await service.TranslateAsync(["Follow the river north."], null, CancellationToken.None);
        Assert.Equal("TR:Follow the river north.", Assert.Single(results).Translation);
    }

    [Fact]
    public async Task Default_setup_uses_local_model_first_and_free_online_as_backup()
    {
        // Varsayılan (sihirbazın kurduğu) düzen: ana motor yerel model, o hata verirse ücretsiz internet çevirisi (MyMemory); melez mod kapalı.
        var settings = new AppSettings { UsePacks = false };
        Assert.Equal(EngineKind.LocalGpu, settings.MainEngine);
        Assert.Equal(EngineKind.MyMemory, settings.FastEngine);
        Assert.False(settings.HybridEnabled);

        var local = new CountingEngine(EngineKind.LocalGpu, "YEREL:");
        var online = new CountingEngine(EngineKind.MyMemory, "MM:");
        using var cache = new TranslationCache(Path.Combine(Path.GetTempPath(), "oc-test-" + Guid.NewGuid().ToString("N")), persist: false);
        var service = new TranslationService(() => settings, new ITranslator[] { local, online }, cache, new PackLibrary());
        var r = await service.TranslateAsync(["Follow the river north."], null, CancellationToken.None);
        Assert.Equal("YEREL:Follow the river north.", Assert.Single(r).Translation);
        Assert.Equal(0, online.Calls);

        // Yerel model çalışmıyorsa yedek devreye girer.
        var broken = new ITranslator[] { new StubEngine(EngineKind.LocalGpu, false), new StubEngine(EngineKind.MyMemory, true) };
        using var cache2 = new TranslationCache(Path.Combine(Path.GetTempPath(), "oc-test-" + Guid.NewGuid().ToString("N")), persist: false);
        var service2 = new TranslationService(() => settings, broken, cache2, new PackLibrary());
        var r2 = await service2.TranslateAsync(["Talk to the blacksmith."], null, CancellationToken.None);
        Assert.Equal("TR:Talk to the blacksmith.", Assert.Single(r2).Translation);
    }

    /// <summary>Çağrıları sayan motor: hangi yolun hangi motoru kullandığını doğrulamak için.</summary>
    private sealed class CountingEngine(EngineKind kind, string prefix) : ITranslator
    {
        public int Calls;
        public List<int> BatchSizes { get; } = new();
        public EngineKind Kind => kind;
        public string DisplayName => kind.ToString();
        public bool IsConfigured => true;
        public Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> texts, TranslationContext context, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            lock (BatchSizes) BatchSizes.Add(texts.Count);
            return Task.FromResult<IReadOnlyList<string>>(texts.Select(t => prefix + t).ToList());
        }
    }

    [Fact]
    public async Task Fast_only_mode_skips_quality_engine_and_quality_only_upgrades()
    {
        // Sürekli tam ekran: önce yalnız hızlı motor (ekran beklemez), ekran durunca yalnız kaliteli motor.
        var settings = new AppSettings { MainEngine = EngineKind.Gemini, FastEngine = EngineKind.LocalGpu, HybridEnabled = true, UsePacks = false };
        var quality = new CountingEngine(EngineKind.Gemini, "Q:");
        var fast = new CountingEngine(EngineKind.LocalGpu, "F:");
        using var cache = new TranslationCache(Path.Combine(Path.GetTempPath(), "oc-test-" + Guid.NewGuid().ToString("N")), persist: false);
        var service = new TranslationService(() => settings, new ITranslator[] { quality, fast }, cache, new PackLibrary());
        var texts = Enumerable.Range(1, 14).Select(i => $"Open the inventory number {i} now.").ToList();
        texts.Add("World map");

        var first = await service.TranslateAsync(texts, null, TranslateMode.FastOnly, CancellationToken.None);
        Assert.Equal(0, quality.Calls);
        Assert.All(first, r => Assert.StartsWith("F:", r.Translation));
        Assert.All(fast.BatchSizes, n => Assert.True(n <= 6)); // küçük parçalar: ilk satırlar hemen gelir

        // İkinci kez: önbellekten, motor çağrılmadan.
        int fastCalls = fast.Calls;
        await service.TranslateAsync(texts, null, TranslateMode.FastOnly, CancellationToken.None);
        Assert.Equal(fastCalls, fast.Calls);

        var better = await service.TranslateAsync(texts, null, TranslateMode.QualityOnly, CancellationToken.None);
        Assert.True(quality.Calls > 0);
        Assert.Equal(fastCalls, fast.Calls);
        Assert.All(better, r => Assert.StartsWith("Q:", r.Translation));
    }

    [Fact]
    public async Task Names_that_stay_the_same_are_not_drawn_even_from_cache()
    {
        // "Finn" gibi isimler çeviride aynı kalır; önbellekten gelince de üstüne kutu çizilmemeli (kayan çift yazı olur).
        var settings = new AppSettings { MainEngine = EngineKind.LocalGpu, HybridEnabled = false, UsePacks = false };
        var echo = new EchoEngine();
        using var cache = new TranslationCache(Path.Combine(Path.GetTempPath(), "oc-test-" + Guid.NewGuid().ToString("N")), persist: false);
        var service = new TranslationService(() => settings, new ITranslator[] { echo }, cache, new PackLibrary());
        for (int round = 0; round < 2; round++)
        {
            var drawn = new List<TranslationUpdate>();
            await service.TranslateAsync(["Finn"], drawn.Add, TranslateMode.FastOnly, CancellationToken.None);
            Assert.Empty(drawn);
        }
    }

    [Fact]
    public async Task Turkish_text_on_screen_is_left_alone()
    {
        var settings = new AppSettings { MainEngine = EngineKind.LocalGpu, HybridEnabled = false, UsePacks = false };
        var engine = new CountingEngine(EngineKind.LocalGpu, "TR:");
        using var cache = new TranslationCache(Path.Combine(Path.GetTempPath(), "oc-test-" + Guid.NewGuid().ToString("N")), persist: false);
        var service = new TranslationService(() => settings, new ITranslator[] { engine }, cache, new PackLibrary());
        var r = await service.TranslateAsync(["Ayarlar ekranına bir seçim kutusu ekliyorum", "Buy or Sell items"], null, CancellationToken.None);
        Assert.Equal("Ayarlar ekranına bir seçim kutusu ekliyorum", r[0].Translation);
        Assert.Equal("TR:Buy or Sell items", r[1].Translation);
    }

    private sealed class EchoEngine : ITranslator
    {
        public EngineKind Kind => EngineKind.LocalGpu;
        public string DisplayName => "echo";
        public bool IsConfigured => true;
        public Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> texts, TranslationContext context, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<string>>(texts.Select(t => t.ToUpperInvariant()).ToList());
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
    [Fact]
    public void Cache_finds_translation_when_ocr_reads_text_slightly_differently()
    {
        using var cache = new TranslationCache(Path.Combine(Path.GetTempPath(), "oc-test-" + Guid.NewGuid().ToString("N")), persist: false);
        cache.Put("p", "Open the inventory to equip your new weapon.", "tr", "Yeni silahını kuşanmak için envanteri aç.", 1);
        cache.Put("p", "You have 1250 gold coins in your stash.", "tr", "Zulanda 1250 altın var.", 1);
        cache.Put("p", "Stash", "tr", "Zula", 1);

        // OCR "O" yerine "0", "l" yerine "I" okudu: aynı yazı sayılır, hafızadan gelir.
        Assert.True(cache.TryGet("p", "0pen the inventory to equip your new weapon", "tr", out var t, out var q));
        Assert.Equal("Yeni silahını kuşanmak için envanteri aç.", t);
        Assert.Equal(1, q);
        Assert.True(cache.TryGet("p", "Open the inventory to equip your new weap0n.", "tr", out _, out _));

        // Sayısı farklı yazı başka bir yazıdır; kısa yazılarda benzerlik kullanılmaz.
        Assert.False(cache.TryGet("p", "You have 1260 gold coins in your stash.", "tr", out _, out _));
        Assert.False(cache.TryGet("p", "Stats", "tr", out _, out _));
        Assert.False(cache.TryGet("p", "Open the map to find your way home.", "tr", out _, out _));
    }
    [Theory]
    [InlineData("Ayarlar")]
    [InlineData("Kapat")]
    [InlineData("Oyna")]
    [InlineData("Devam et")]
    [InlineData("Yeni oyun")]
    [InlineData("Ana Sayfa")]
    [InlineData("Kaydet ve cik")]
    [InlineData("Ses ayarlari")]
    [InlineData("Envanteri acmak icin bir tusa basin")]
    [InlineData("Oyuncular sunucuya baglaniyor")]
    [InlineData("Çıkış")]
    [InlineData("Görevler")]
    [InlineData("Sürekli tam ekran çevirisi açık")]
    [InlineData("Bu eşyayı satın almak istiyor musunuz?")]
    public void Turkish_screen_text_is_recognised(string text) => Assert.True(LanguageGuess.LooksTurkish(text), text);

    [Theory]
    [InlineData("Settings")]
    [InlineData("Close")]
    [InlineData("Continue")]
    [InlineData("New Game")]
    [InlineData("Stash")]
    [InlineData("Inventory")]
    [InlineData("Press any key to start")]
    [InlineData("Open the inventory to equip your new weapon.")]
    [InlineData("Dangerous Ground")]
    [InlineData("The Mayor wants to see you")]
    [InlineData("Return to the Ziggurat Encampment")]
    [InlineData("PS Remote Play")]
    [InlineData("Finn")]
    [InlineData("Damage: 125")]
    [InlineData("Style")]
    [InlineData("Garden of Eden")]
    public void English_screen_text_is_translated(string text) => Assert.False(LanguageGuess.LooksTurkish(text), text);
    [Fact]
    public void Subtitle_preset_changes_look_but_keeps_size_and_position()
    {
        var st = new SubtitleStyle { Scale = 1.6, OffsetPercent = 12, MaxWidthPercent = 60, Align = SubtitleAlign.Left };
        var sinema = SubtitleStyle.Presets.Single(p => p.Name == "Sinema").Style;
        st.ApplyLook(sinema);
        Assert.Equal(0, st.BackgroundOpacity);
        Assert.Equal(3, st.Outline);
        Assert.Equal(SubtitleWeight.Bold, st.Weight);
        Assert.Equal(1.6, st.Scale);
        Assert.Equal(12, st.OffsetPercent);
        Assert.Equal(60, st.MaxWidthPercent);
        Assert.Equal(SubtitleAlign.Left, st.Align);
        // Hazır stilin kendisi değişmemeli.
        Assert.Equal(1.0, sinema.Scale);
    }

    [Fact]
    public void Old_settings_file_without_subtitle_style_loads_defaults()
    {
        var path = Path.Combine(Path.GetTempPath(), "oc-ayar-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, """{ "TextColor": "#FFFFFF", "Subtitle": null }""");
        try
        {
            var s = SettingsStore.Load(path);
            Assert.NotNull(s.Subtitle);
            Assert.Equal(1.0, s.Subtitle.Scale);
            Assert.Equal("Ctrl+Shift+PageUp", s.HotkeySubtitleBigger);
        }
        finally { File.Delete(path); }

        var json = System.Text.Json.JsonSerializer.Serialize(new AppSettings { Subtitle = { Outline = 2.5, Weight = SubtitleWeight.Black } }, SettingsStore.Json);
        var back = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json, SettingsStore.Json)!;
        Assert.Equal(2.5, back.Subtitle.Outline);
        Assert.Equal(SubtitleWeight.Black, back.Subtitle.Weight);
        Assert.Contains("\"Black\"", json);
    }

    [Fact]
    public void Subtitle_window_settings_survive_old_files_and_round_trip()
    {
        var path = Path.Combine(Path.GetTempPath(), "oc-ayar-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            // Eski ayar dosyasında alan yok ya da null: varsayılan (kapalı) pencere ayarı gelmeli.
            File.WriteAllText(path, """{ "Version": 2, "SubtitleWindow": null }""");
            var s = SettingsStore.Load(path);
            Assert.NotNull(s.SubtitleWindow);
            Assert.False(s.SubtitleWindow.Enabled);

            s.SubtitleWindow = new SubtitleWindowSettings { Enabled = true, X = 1020, Y = 2160, Width = 1920, Height = 480, FontSize = 70, ShowSource = true };
            s.InstallId = "0123456789abcdef0123456789abcdef";
            SettingsStore.Save(s, path);
            var back = SettingsStore.Load(path);
            Assert.True(back.SubtitleWindow.Enabled);
            Assert.Equal((1020, 2160, 1920, 480), (back.SubtitleWindow.X, back.SubtitleWindow.Y, back.SubtitleWindow.Width, back.SubtitleWindow.Height));
            Assert.Equal(70, back.SubtitleWindow.FontSize);
            Assert.True(back.SubtitleWindow.ShowSource);
            Assert.Equal(s.InstallId, back.InstallId);
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".bak");
        }
    }

    [Fact]
    public void Subtitle_hub_notifies_listeners_on_publish_and_clear()
    {
        var hub = new OyunCevirmen.Core.Server.SubtitleHub();
        int calls = 0;
        hub.Changed += () => calls++;
        hub.Publish("altyazi", new[] { new OyunCevirmen.Core.Server.SharedItem("Hi.", "Selam.", null, 0.03) });
        Assert.Equal(1, calls);
        Assert.Equal("altyazi", hub.Snapshot().Mode);
        hub.Clear();
        Assert.Equal(2, calls);
        Assert.Equal("bos", hub.Snapshot().Mode);
        Assert.Equal("Selam.", Assert.Single(hub.Snapshot().History).Translation);
    }

    [Fact]
    public void Old_settings_get_new_screen_interval_unless_user_changed_it()
    {
        var path = Path.Combine(Path.GetTempPath(), "oc-ayar-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, """{ "Version": 1, "LiveScreenIntervalMs": 1200 }""");
            var s = SettingsStore.Load(path);
            Assert.Equal(600, s.LiveScreenIntervalMs);
            Assert.Equal(AppSettings.CurrentVersion, s.Version);

            File.WriteAllText(path, """{ "Version": 1, "LiveScreenIntervalMs": 2000 }""");
            Assert.Equal(2000, SettingsStore.Load(path).LiveScreenIntervalMs);

            // Yeni sürümde kullanıcı 1200 seçtiyse dokunulmaz.
            File.WriteAllText(path, $$"""{ "Version": {{AppSettings.CurrentVersion}}, "LiveScreenIntervalMs": 1200 }""");
            Assert.Equal(1200, SettingsStore.Load(path).LiveScreenIntervalMs);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Migration_turns_off_previous_line_once()
    {
        var path = Path.Combine(Path.GetTempPath(), "oc-ayar-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, """{ "Version": 2, "SubtitleWindow": { "ShowPrevious": true } }""");
            Assert.False(SettingsStore.Load(path).SubtitleWindow.ShowPrevious);
            Assert.False(new AppSettings().SubtitleWindow.ShowPrevious);

            // Kullanıcı yeni sürümde açtıysa açık kalır.
            File.WriteAllText(path, $$"""{ "Version": {{AppSettings.CurrentVersion}}, "SubtitleWindow": { "ShowPrevious": true } }""");
            Assert.True(SettingsStore.Load(path).SubtitleWindow.ShowPrevious);
        }
        finally { File.Delete(path); }
    }
}
