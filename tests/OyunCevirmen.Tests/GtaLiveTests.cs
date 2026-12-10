using OyunCevirmen.Core.Pipeline;
using OyunCevirmen.Core.Settings;
using OyunCevirmen.Core.Text;
using OyunCevirmen.Core.Translation;
using Xunit;

namespace OyunCevirmen.Tests;

/// <summary>GTA 6 canlı oturumunda (PS5, 2026-12-09) görülen okumalarla.</summary>
public class GtaLiveTests
{
    [Theory]
    [InlineData("Dre'Quan: Y'all wanna be great or what?", "Dre'Quan", "Y'all wanna be great or what?")]
    [InlineData("Bae-Luxe: Higher! Go higher!", "Bae-Luxe", "Higher! Go higher!")]
    [InlineData("Lucia: Yeah, I-I think so.", "Lucia", "Yeah, I-I think so.")]
    [InlineData("ARTHUR: Let's go.", "ARTHUR", "Let's go.")]
    public void Title_case_speaker_is_split(string line, string name, string body)
    {
        var (n, b) = Speaker.Split(line);
        Assert.Equal(name, n);
        Assert.Equal(body, b);
    }

    [Theory]
    [InlineData("Objective: Photograph the Dimez.")]
    [InlineData("Note: this cannot be undone.")]
    [InlineData("Here's the thing: we're late.")]
    [InlineData("Remember: stay low.")]
    public void Ordinary_colon_lines_have_no_speaker(string line) => Assert.Null(Speaker.Split(line).Name);

    [Theory]
    [InlineData("tin m")]
    [InlineData("æ iffi")]
    [InlineData("eiäiii 111 l ar l")]
    [InlineData("Kiitäiii Eli 1")]
    [InlineData("Php!oqcaDh the")]
    public void Ocr_junk_is_recognized(string text) => Assert.True(OcrCleaner.LooksLikeJunk(text));

    [Theory]
    [InlineData("Lean!")]
    [InlineData("Photographer.")]
    [InlineData("Hmm.")]
    [InlineData("St. Denis")]
    [InlineData("HP 100")]
    [InlineData("Roxy: Okay, okay...")]
    [InlineData("A'ight.")]
    public void Real_short_text_is_not_junk(string text) => Assert.False(OcrCleaner.LooksLikeJunk(text));

    [Theory]
    [InlineData("Dre'Quan: Ve hepiniz eeeeeeeeeeeeeeeeeeeeeeeeeeee", true)]
    [InlineData("Hadi hadi hadi hadi hadi gidelim", true)]
    [InlineData("Bae-Luxe: Daha yükseğe! Daha yükseğe!", false)]
    [InlineData("Bekle...... tamam.", false)]
    [InlineData("Puan: 1000000", false)]
    public void Degenerate_output_is_caught(string text, bool expected) => Assert.Equal(expected, OutputCheck.IsDegenerate(text));

    [Fact]
    public void Garbled_rereads_of_sent_subtitle_are_not_retranslated()
    {
        var st = new SubtitleStabilizer();
        const string first = "Dre'Quan: And y'all gonna see hen th romot r get h re";
        st.Feed(first);
        Assert.Equal(StabilizerKind.Translate, st.Feed(first).Kind);
        // Sonraki karelerde aynı altyazının başka bozuk okumaları (gerçek oturumdan); her biri iki kare sürer.
        // Eskiden her biri ayrı çevrildi (6 kez). Şimdi en çok bir kez, tertemiz görünen okumaya geçilir.
        int sent = 0;
        foreach (var v in new[]
                 {
                     "Dre'Quan: And y'all gonna seey en the pr moter get ere",
                     "Dre'Quan: And y'all gonna se when theaomoter efhere",
                     "Dre'Quan: And y'all gonna ee when e promot r geihere",
                     "Dre'Quan: And y'all gonna see when e promo er getj",
                     "Dre'Quan: And y'all gonna ee when t e promot get here",
                 })
        {
            if (st.Feed(v).Kind == StabilizerKind.Translate) sent++;
            if (st.Feed(v).Kind == StabilizerKind.Translate) sent++;
        }
        Assert.True(sent <= 1, $"{sent} kez yeniden çevrildi");
    }

    [Fact]
    public void Cleaner_reread_replaces_garbled_one()
    {
        var st = new SubtitleStabilizer();
        const string garbled = "Dre'Quan: I'm sayin' you ju tc n t ru tugréat ss";
        st.Feed(garbled);
        Assert.Equal(StabilizerKind.Translate, st.Feed(garbled).Kind);
        const string clean = "Dre'Quan: I'm sayin' you just can't rush greatness.";
        var a = st.Feed(clean);
        Assert.Equal(StabilizerKind.Translate, a.Kind);
        Assert.Equal(clean, a.Text);
        Assert.Equal(StabilizerKind.None, st.Feed(clean).Kind);
    }

    [Fact]
    public void Next_line_of_same_speaker_is_still_translated()
    {
        var st = new SubtitleStabilizer();
        st.Feed("Dre'Quan: First, the setup's gotta be right.");
        st.Feed("Dre'Quan: First, the setup's gotta be right.");
        var a = st.Feed("Dre'Quan: When the lighting's perfect, that's when we take off.");
        Assert.Equal(StabilizerKind.Translate, a.Kind);
    }

    [Fact]
    public void Mission_text_below_dialogue_is_dropped()
    {
        var lines = new List<OcrLine>
        {
            new("Dre'Quan: Roxy, show 'em how we gettin' to the bag. Hold up", new TextBox(0.2, 0.80, 0.8, 0.83)),
            new("the briefcase.", new TextBox(0.4, 0.835, 0.6, 0.865)),
            new("Photograph the Dimez.", new TextBox(0.4, 0.91, 0.6, 0.94)),
        };
        var kept = ScreenGrouper.DropStrayLines(lines);
        Assert.Equal(2, kept.Count);
        Assert.DoesNotContain(kept, l => l.Text.StartsWith("Photograph"));
    }

    [Fact]
    public void Lines_without_speaker_are_kept()
    {
        var lines = new List<OcrLine>
        {
            new("Where are you going?", new TextBox(0.2, 0.80, 0.8, 0.83)),
            new("Photograph the Dimez.", new TextBox(0.4, 0.91, 0.6, 0.94)),
        };
        Assert.Equal(2, ScreenGrouper.DropStrayLines(lines).Count);
    }

    [Fact]
    public void Console_profile_is_created_once()
    {
        var s = new AppSettings();
        var a = GameDetection.EnsureConsoleProfile(s);
        var b = GameDetection.EnsureConsoleProfile(s);
        Assert.Same(a, b);
        Assert.Equal("PS5", a.Name);
        Assert.Single(s.Profiles, p => p.Id == GameDetection.ConsoleProfileId);
        Assert.True(GameDetection.IsConsoleStreamer("chiaki-ng"));
        Assert.False(GameDetection.IsConsoleStreamer("chrome"));
    }

    [Fact]
    public void Timing_summary_comes_once_per_interval()
    {
        var t0 = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
        var t = new LiveTiming(TimeSpan.FromSeconds(60), t0);
        t.AddRead(TimeSpan.FromMilliseconds(40));
        t.AddRead(TimeSpan.FromMilliseconds(60));
        t.AddTranslation(TimeSpan.FromMilliseconds(500), fromCache: false);
        t.AddTranslation(TimeSpan.FromMilliseconds(10), fromCache: true);
        Assert.Null(t.TakeSummary(t0.AddSeconds(30)));
        var sum = t.TakeSummary(t0.AddSeconds(61));
        Assert.NotNull(sum);
        Assert.Contains("okuma 2 kez, ort. 50 ms", sum);
        Assert.Contains("2 satır çevrildi", sum);
        Assert.Contains("1 önbellekten", sum);
        Assert.Null(t.TakeSummary(t0.AddSeconds(130)));
    }
}

public class PackDetectionTests
{
    private static PackEntry Pack(string id) => new(id, id, $@"C:\yamalar\{id}.json.gz", 1000, "test");

    private static PackIndex Index(params (PackEntry Pack, string[] Lines)[] packs) =>
        new(packs.Select(p => (p.Pack, p.Lines.Select(PackIndex.Key).ToArray())));

    [Fact]
    public void Index_finds_line_with_speaker_and_ignores_short_text()
    {
        var gta = Pack("gta-6");
        var idx = Index((gta, new[] { "Oh shit, yeah, the thing. Don't worry, I'm on my way.", "Okay." }));
        Assert.Single(idx.Find("Lucia: Oh shit, yeah, the thing. Don't worry, I'm on my way."));
        // Tek cümlesi de bulunur (altyazı iki cümleden birini kaçırdıysa).
        Assert.Empty(idx.Find("Okay."));
    }

    [Fact]
    public void Detector_picks_game_after_three_distinct_hits()
    {
        var gta = Pack("gta-6");
        var rdr = Pack("red-dead-redemption-2");
        var d = new PackDetector();
        Assert.Null(d.Feed("line one is here", new[] { gta }, null));
        Assert.Null(d.Feed("line one is here", new[] { gta }, null)); // aynı satır yeniden okundu: sayılmaz
        Assert.Null(d.Feed("line two is here", new[] { gta, rdr }, null));
        Assert.Null(d.Feed("no match at all", Array.Empty<PackEntry>(), null));
        var pick = d.Feed("line three is here", new[] { gta }, null);
        Assert.Same(gta, pick);
        // Yüklendikten sonra yeniden önerilmez.
        Assert.Null(d.Feed("line four is here", new[] { gta }, gta.Path));
    }

    [Fact]
    public void Detector_does_not_pick_when_two_games_are_close()
    {
        var a = Pack("a");
        var b = Pack("b");
        var d = new PackDetector();
        PackEntry? pick = null;
        for (int i = 0; i < 6; i++) pick ??= d.Feed($"shared line {i} here", i % 2 == 0 ? new[] { a } : new[] { b }, null);
        Assert.Null(pick);
    }

    [Fact]
    public void Detector_switches_when_loaded_pack_stops_matching()
    {
        var gta = Pack("gta-6");
        var rdr = Pack("red-dead-redemption-2");
        var d = new PackDetector();
        PackEntry? pick = null;
        for (int i = 0; i < 3; i++) pick = d.Feed($"arthur line {i} here", new[] { rdr }, gta.Path);
        Assert.Same(rdr, pick);
    }

    [Fact]
    public void Keys_are_read_from_hashed_and_plain_packs()
    {
        var dir = Path.Combine(Path.GetTempPath(), "oc-packidx-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var plain = Path.Combine(dir, "duz.json");
            File.WriteAllText(plain, """{"Where are you going tonight?":"Bu gece nereye?"}""");
            var hashed = Path.Combine(dir, "hash.json");
            var k = PackLibrary.HashKey("Get in the car, now.");
            File.WriteAllText(hashed, "{\"format\":2,\"entries\":{\"" + k + "\":\"Arabaya bin, hemen.\"},\"segments\":{}}");
            Assert.Equal(new[] { PackIndex.Key("Where are you going tonight?") }, PackIndex.ReadKeys(plain));
            var cache = Path.Combine(dir, "dizin");
            Assert.Equal(new[] { PackIndex.Key("Get in the car, now.") }, PackIndex.LoadKeys(hashed, cache));
            Assert.Single(Directory.GetFiles(cache, "*.idx"));
            Assert.Equal(new[] { PackIndex.Key("Get in the car, now.") }, PackIndex.LoadKeys(hashed, cache)); // diskteki dizinden
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>Bu bilgisayarda GTA 6 yaması varsa: 2026-12-09 oturumundaki gerçek altyazılarla oyun tanınır.</summary>
    [Fact]
    public void Real_gta6_session_is_recognized_when_pack_is_present()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameTranslator", "packs");
        if (!File.Exists(Path.Combine(folder, "gta-6.json.gz"))) return;
        var packs = PackCatalog.Scan(new[] { (folder, "test") });
        var idx = PackIndex.Build(packs, Path.Combine(Path.GetTempPath(), "oc-packidx-test"));
        var d = new PackDetector();
        PackEntry? pick = null;
        foreach (var line in new[]
                 {
                     "Jason: Hey, come meet me. We should probably do that thing.",
                     "Lucia: Oh shit, yeah, the thing. Don't worry, I'm on my way.",
                     "Dre'Quan: Get a couple of shots for the social media, dog. And...",
                     "Dre'Quan: C'mon, you know what it's like.",
                     "Dre'Quan: Ay, hold up a minute.",
                 })
            pick ??= d.Feed(line, idx.Find(line), null);
        Assert.NotNull(pick);
        Assert.Equal("gta-6", pick!.Id);
    }
}

/// <summary>GTA 6 PS5 oturumu (2026-12-10): Windows OCR'ın yayın görüntüsünde bozduğu okumalar.</summary>
public class GtaPs5NoiseTests
{
    [Fact]
    public void Noisy_single_frame_waits_for_a_second_read()
    {
        var st = new SubtitleStabilizer();
        // Noktalamayla bitse de bozuk sözcüklü tek kare hemen çevrilmez (eskiden "Dayum&Vho is ThatQ" çıkıyordu).
        Assert.Equal(StabilizerKind.None, st.Feed("Lucia: Dayum, whqis that?").Kind);
        Assert.Equal(StabilizerKind.Translate, st.Feed("Lucia: Dayum, whqis that?").Kind);
    }

    [Fact]
    public void Clean_single_frame_is_still_translated_at_once()
    {
        var st = new SubtitleStabilizer();
        Assert.Equal(StabilizerKind.Translate, st.Feed("Lucia: Dayum, who is that?").Kind);
    }

    [Fact]
    public void Noisy_first_frame_is_not_prefetched()
    {
        var st = new SubtitleStabilizer();
        st.Feed("Lucia: lldt go n on arou d here");
        Assert.Null(st.Pending);
        // Temiz okunan yeni satır önden çevrilmeye devam eder.
        var clean = new SubtitleStabilizer();
        clean.Feed("Lucia: Lot goin' on around here");
        Assert.NotNull(clean.Pending);
    }

    [Theory]
    [InlineData("Their locatíons are not disclosed.")]
    [InlineData("Andy: Thëy're like our little helpers.")]
    [InlineData("Lucía: Their locations are not disclosed.")]
    public void Accented_misreads_still_hit_hashed_pack(string read)
    {
        var path = Path.Combine(Path.GetTempPath(), $"oc-pack-{Guid.NewGuid():N}.json");
        try
        {
            var entries = new System.Text.Json.Nodes.JsonObject
            {
                [PackLibrary.HashKey("Their locations are not disclosed.")] = "Yerleri açıklanmıyor.",
                [PackLibrary.HashKey("They're like our little helpers.")] = "Küçük yardımcılarımız gibiler.",
            };
            File.WriteAllText(path, new System.Text.Json.Nodes.JsonObject { ["format"] = 2, ["entries"] = entries }.ToJsonString());
            var lib = new PackLibrary();
            lib.Load(path);
            var tr = lib.Lookup(read);
            Assert.NotNull(tr);
            Assert.True(tr!.Contains("Yerleri") || tr.Contains("yardımcılarımız"), tr);
        }
        finally { File.Delete(path); }
    }
}

/// <summary>Şifreli yamada bozuk okumanın en yakın satırını bulma (harf üçlüsü izleri).</summary>
public class PackNearIndexTests
{
    private static readonly (string En, string Tr)[] Lines =
    [
        ("They're like our little helpers. They're all super hot.", "Küçük yardımcılarımız gibiler. Hepsi çok seksi."),
        ("So we just call them Tenders.", "Biz de onlara Tenders diyoruz."),
        ("Their locations are not disclosed. Fancy.", "Yerleri açıklanmıyor. Ne şık."),
        ("Would you escort her to the mansion, please?", "Onu malikaneye kadar götürür müsün lütfen?"),
        ("We gotta get out of here right now.", "Hemen buradan çıkmamız lazım."),
        ("I didn't know none of this shit was gonna happen.", "Bu bokların olacağını bilmiyordum."),
        ("Move.", "Yürü."),
    ];

    private static PackLibrary Load(out string path)
    {
        path = Path.Combine(Path.GetTempPath(), $"oc-near-{Guid.NewGuid():N}.json");
        var entries = new System.Text.Json.Nodes.JsonObject();
        foreach (var (en, tr) in Lines) entries[PackLibrary.HashKey(en)] = tr;
        var root = new System.Text.Json.Nodes.JsonObject
        {
            ["format"] = 2,
            ["entries"] = entries,
            ["fuzzy"] = PackNearIndex.Build(Lines.Select(l => l.En)),
        };
        File.WriteAllText(path, root.ToJsonString());
        var lib = new PackLibrary();
        lib.Load(path);
        return lib;
    }

    [Theory]
    [InlineData("they re like qr little helpers b t ey re all super hot", "Küçük yardımcılarımız")]
    [InlineData("Andy: They're like our little helper they're all super hot", "Küçük yardımcılarımız")]
    [InlineData("their loeations are not disclosed fancy", "Yerleri açıklanmıyor")]
    [InlineData("would you escort her to the mansion pleasc", "malikaneye")]
    [InlineData("i didn t know none of this shlt was gonna happen", "olacağını")]
    public void Garbled_read_finds_its_pack_line(string read, string expected)
    {
        var lib = Load(out var path);
        try
        {
            var tr = lib.Lookup(read);
            Assert.NotNull(tr);
            Assert.Contains(expected, tr);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("press ctrl o to open stream menu")]          // başka bir şey
    [InlineData("ocia that")]                                  // çok kısa
    [InlineData("we gotta call the helpers right now please")] // yalnız birkaç sözcük ortak
    [InlineData("bilgisayarın ikinci ekran çıkışını açın")]    // Türkçe
    public void Unrelated_or_short_read_is_not_forced(string read)
    {
        var lib = Load(out var path);
        try { Assert.Null(lib.Lookup(read)); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Built_index_round_trips_bits_and_lengths()
    {
        Assert.Equal(64, PackNearIndex.Bits(16));
        Assert.Equal(64, PackNearIndex.Bits(21));
        Assert.Equal(128, PackNearIndex.Bits(22));
        Assert.Equal(256, PackNearIndex.Bits(43));
        Assert.Equal(256, PackNearIndex.Bits(255));
        var fz = PackNearIndex.Build(Lines.Select(l => l.En));
        var keys = Lines.Select(l => PackLibrary.HashKey(l.En)).ToList();
        var index = PackNearIndex.Decode(fz, keys);
        Assert.NotNull(index);
        Assert.Equal(Lines.Count(l => PackNearIndex.Folded(l.En).Count >= PackNearIndex.MinLength), index!.Count);
        // Sayı tutmazsa (yama ile dizin uyuşmuyor) dizin kullanılmaz.
        Assert.Null(PackNearIndex.Decode(fz, keys.Skip(1).ToList()));
    }

    /// <summary>Geliştirici bilgisayarında indirilmiş gerçek GTA 6 yamasıyla (yoksa atlanır).</summary>
    [Fact]
    public void Real_gta6_pack_matches_session_misreads()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OyunCevirmen", "yamalar", "gta-6.json.gz");
        if (!File.Exists(path)) return;
        var lib = new PackLibrary();
        lib.Load(path);
        Assert.Contains("yardımcı", lib.Lookup("they re like qr little helpers b t ey re all super hot"));
        Assert.Contains("Tenders", lib.Lookup("no at s what we call the tenders"));
        Assert.Contains("Cecilia", lib.Lookup("please embody all ceciiia i habits"));
        Assert.Null(lib.Lookup("tis what we call ih andy n tenders"));
        Assert.Null(lib.Lookup("poe printwindow png"));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        lib.Lookup("this is such bullshit tender this way and more words here");
        Assert.True(sw.ElapsedMilliseconds < 200, $"{sw.ElapsedMilliseconds} ms");
    }
}
