using System.Text.Json;
using System.Text.Json.Nodes;
using Booth.Core.Agent;
using Booth.Core.Audio;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.Tests;

public class BoothSheetTests
{
    const string Sample = """
        [INTRO] (0:00 – 0:15 | 8 Bars — Instrumental)
        (Cue: 2-bar count-in before Verse 1)
        [VERSE 1] (0:15 — Tone: Intimate, close to mic, conversational)
        First line starts right on the downbeat /
        Keep it soft and close to the capsule //
        Build a little chest voice on this third line /
        And let the last word fade out [—] //
        [PRE-CHORUS] (0:42 — Tone: Rising tension, step back 2 inches from mic)
        Pulling the energy up with every word /
        Getting louder right before the drop //
        HOLD THIS LAST NOTE HIGH [—] (Cut clean before beat 4)
        [CHORUS] (0:58 — Tone: Full belt, bright, high energy)
        MAIN HOOK LINE HITS HARD RIGHT HERE / (Double track this line)
        KEEP THE POWER UP THROUGH THE SECOND PHRASE //
        (Ad-lib: Yeah, right here)
        RESOLVE THE HOOK WITH STRONG VIBRATO [—] //
        [VERSE 2] (1:25 — Tone: Rhythmic, tighter phrasing)
        Back down in volume, crisp consonants /
        Watch the syncopation on the off-beat //
        """;

    const string Song4 = "[Verse]\nRain on the window\nYou on my mind\nI count the hours\nOne at a time\n\n[Chorus]\nStay a while\nStay with me tonight (ooh)";

    static Arrangement Arr(int bpm, List<Section>? form = null)
    {
        var a = Arrangement.For(Genre.Lofi, new MusicalKey(9, true), bpm);
        return form is null ? a : a with { Sections = form };
    }

    // ---------- reading ----------

    [Fact]
    public void ReadsTheSampleSheet()
    {
        Assert.True(BoothSheet.LooksLike(Sample));
        var s = BoothSheet.Read(Sample);
        Assert.Equal(["Intro", "Verse 1", "Pre-chorus", "Chorus", "Verse 2"], s.Sections.Select(x => x.Name));
        Assert.Equal((8, 0.0, "Instrumental", 2), (s.Sections[0].Bars, s.Sections[0].Start, s.Sections[0].Cue, s.Sections[0].CountIn));
        Assert.Equal((null, 15.0, "Intimate, close to mic, conversational"), (s.Sections[1].Bars, s.Sections[1].Start, s.Sections[1].Cue));
        Assert.Equal([4, 3, 3, 2], s.Sections.Skip(1).Select(x => x.Lines.Count));
        var fade = s.Sections[1].Lines[3];
        Assert.Equal(("And let the last word fade out", true, Breath.Full, Tone.Normal), (fade.Plain, fade.Hold, fade.Breath, fade.Tone));
        var high = s.Sections[2].Lines[2];
        Assert.Equal((Tone.Loud, true, Breath.None, "Cut clean before beat 4"), (high.Tone, high.Hold, high.Breath, high.Cue));
        Assert.Equal("Double track this line", s.Sections[3].Lines[0].Cue);
        Assert.Equal("Ad-lib: Yeah, right here", s.Sections[3].Lines[1].Cue);
        Assert.Equal(Breath.Quick, s.Sections[3].Lines[0].Breath);
        // Capitals are a mark, not the spelling.
        Assert.Equal("Hold this last note high", high.Plain);
    }

    [Fact]
    public void ReadsAFullFileWithHeaderLegendAndLog()
    {
        var file = "# Rain\n- **Track Title:** Rain\n- **Vocalist:** ________\n\n## Vocalist Formatting Legend\n" + BoothSheet.Legend + "\n\n## Booth Lyric & Cue Sheet\n\n" +
            "**[VERSE 1]** *(Tone: Intimate, 3 inches from mic, warm chest tone)*\n*Rain on the window* /\nyou on my mind [—] //\n\n---\n\n### [CHORUS] *(Tone: Belt)*\nSTAY A WHILE (Double L/R) //\n\n" +
            "## Engineer's Vocal Comping & Take Log\n| Section | Lead Take 1 |\n| --- | --- |\n| [VERSE 1] | |\n";
        var s = BoothSheet.Read(file);
        Assert.Equal(["Verse 1", "Chorus"], s.Sections.Select(x => x.Name));
        Assert.Equal("Intimate, 3 inches from mic, warm chest tone", s.Sections[0].Cue);
        Assert.Equal([Tone.Soft, Tone.Normal, Tone.Loud], s.Lines.Select(l => l.Tone));
        Assert.Equal(("Double L/R", Breath.Full), (s.Sections[1].Lines[0].Cue, s.Sections[1].Lines[0].Breath));
    }

    [Fact]
    public void PlainLyricsAndChordSheetsAreNotVocalSheets()
    {
        Assert.False(BoothSheet.LooksLike(Song4));
        Assert.False(BoothSheet.LooksLike("Rain on the window\nand/or you"));
        Assert.False(BoothSheet.LooksLike("[Verse — 8 Bars]\n| Dm | Bb | Gm | A7 |\n| % | / | Gm | A7 | (x2)"));
        Assert.Throws<SheetException>(() => SongSheet.Parse(Sample));
    }

    [Theory]
    [InlineData("Stay with ME tonight /")]
    [InlineData("*Rain on* the WINDOW [—] // *you on my mind* / (ooh)")]
    [InlineData("*soft* [—] *again* //")]
    [InlineData("**دل** نادان /")]
    public void LinesWriteBackTheSame(string line) => Assert.Equal(line, BoothSheet.Write(BoothSheet.ReadLine(line)));

    [Fact]
    public void SheetsWriteBackTheSame()
    {
        foreach (var sheet in new[] { BoothSheet.Read(Sample), BoothSheet.Simple(Song4), BoothSheet.Simple("[Hook / Matla]\nDil-e-nadaan, tujhe hua kya hai") })
        {
            var again = BoothSheet.Read(sheet.Body);
            Assert.Equal(sheet.Body, again.Body);
            Assert.Equal(sheet.Sections.Select(s => (s.Name, s.Cue, s.Bars, s.Start)), again.Sections.Select(s => (s.Name, s.Cue, s.Bars, s.Start)));
        }
    }

    // ---------- marks without AI ----------

    [Fact]
    public void SimpleMarksKeepTheWords()
    {
        var s = BoothSheet.Simple(Song4);
        Assert.True(s.Fits(Song4));
        Assert.Equal([Breath.Quick, Breath.Full, Breath.Quick, Breath.Full, Breath.Quick, Breath.Full], s.Lines.Select(l => l.Breath));
        Assert.All(s.Sections[1].Lines, l => Assert.Equal(Tone.Loud, l.Tone));
        Assert.Equal("ooh", s.Lines.Last().Cue);
        Assert.Equal(2, s.Sections[0].CountIn);
        // The capitals of the lyrics survive being kept as a sheet.
        var back = BoothSheet.Read(s.Body, Song4);
        Assert.Equal("Stay with me tonight", back.Lines.Last().Plain);
        Assert.Equal("I count the hours", back.Lines.ElementAt(2).With(Tone.Loud).With(Tone.Normal).Plain);
        Assert.False(s.Fits(Song4.Replace("window", "roof")));
    }

    [Fact]
    public void FindsPartsWithoutHeadings()
    {
        var parts = BoothSheet.Lyrics("one two\nthree\n\nstay now\n\nfour five\n\nStay now!");
        Assert.Equal(["Verse 1", "Chorus", "Verse 2", "Chorus 2"], parts.Select(p => p.Name));
    }

    [Fact]
    public void ChangedWordsKeepTheOtherLinesMarks()
    {
        var sheet = BoothSheet.Simple(Song4);
        sheet.Sections[0].Lines[0] = sheet.Sections[0].Lines[0].With(Tone.Soft) with { Cue = "whisper" };
        var next = sheet.Follow(Song4.Replace("You on my mind", "Nobody home"));
        Assert.True(next.Fits(Song4.Replace("You on my mind", "Nobody home")));
        Assert.Equal((Tone.Soft, "whisper"), (next.Lines.First().Tone, next.Lines.First().Cue));
        Assert.Equal("Nobody home", next.Lines.ElementAt(1).Plain);
    }

    // ---------- the AI ----------

    static string Json(object[] lines, object[]? sections = null) => JsonSerializer.Serialize(new { sections = sections ?? [], lines });
    static JsonCall Answers(List<string> prompts, params string[] answers)
    {
        var q = new Queue<string>(answers);
        return (_, prompt, _, _) => { prompts.Add(prompt); return Task.FromResult((q.Dequeue(), new TokenUse(100, 50))); };
    }
    static object L(int id, string text, string cue = "") => new { id, text, cue };
    static readonly SheetAsk Ask = new(Song4, "Rain", "90 BPM / D minor", "Lo-fi");

    [Fact]
    public async Task TakesTheAiMarksOnTheSingersWords()
    {
        var prompts = new List<string>();
        var got = await SheetWriter.WriteAsync(Answers(prompts, Json(
            [L(1, "*rain on the window* /"), L(2, "You on my mind //"), L(3, "I count the hours /"), L(4, "One at a time [—] //"), L(5, "STAY A WHILE /", "Double L/R"), L(6, "STAY with me TONIGHT [—] //")],
            [new { name = "Verse", first_line = 1, tone = "Close, warm", note = "2-bar count-in before Verse" }, new { name = "Chorus", first_line = 5, tone = "Belt", note = "" }])), Ask);
        Assert.Equal((0, 1), (got.OwnMarks, got.Calls));
        Assert.True(got.Sheet.Fits(Song4));
        Assert.Equal("*Rain on the window* /", BoothSheet.Write(got.Sheet.Lines.First()));   // the singer's capital
        Assert.Equal("STAY with me TONIGHT [—] // (ooh)", BoothSheet.Write(got.Sheet.Lines.Last()));
        Assert.Equal(["Close, warm", "Belt"], got.Sheet.Sections.Select(s => s.Cue));
        Assert.Equal("Double L/R", got.Sheet.Sections[1].Lines[0].Cue);
        Assert.Contains("[Chorus]", prompts[0]);
    }

    [Fact]
    public async Task ChangedWordsAreAskedAgainThenMarkedByBooth()
    {
        var prompts = new List<string>();
        var got = await SheetWriter.WriteAsync(Answers(prompts,
            Json([L(1, "Rain on my window /"), L(2, "You on my mind //"), L(3, "I count the hours"), L(4, "One at a time //"), L(5, "Stay a while")]),
            Json([L(1, "Rain on the window //"), L(6, "Stay with me")])), Ask);
        Assert.Equal((1, 2), (got.OwnMarks, got.Calls));
        Assert.Equal(200, got.Usage.Input);
        Assert.Contains("6. Stay with me tonight", prompts[1]);
        Assert.True(got.Sheet.Fits(Song4));
        Assert.Equal(Breath.Full, got.Sheet.Lines.First().Breath);
    }

    [Fact]
    public async Task AnAnswerWithNoneOfTheWordsIsRefusedButCounted()
    {
        var bad = Json([L(1, "la la")]);
        var e = await Assert.ThrowsAsync<LyricException>(() => SheetWriter.WriteAsync(Answers([], bad, bad), Ask));
        Assert.Equal(2, e.Calls);
        await Assert.ThrowsAsync<LyricException>(() => SheetWriter.WriteAsync(Answers([], "sorry"), Ask));
    }

    [Fact]
    public async Task TheAiNamesPartsOnlyWhenTheLyricsDoNot()
    {
        var ask = Ask with { Lyrics = "one two\nthree four\nstay now" };
        var lines = new[] { L(1, "one two /"), L(2, "three four //"), L(3, "STAY NOW") };
        object S(string name, int first) => new { name, first_line = first, tone = "x", note = "" };
        var got = await SheetWriter.WriteAsync(Answers([], Json(lines, [S("Verse 1", 1), S("Chorus", 3)])), ask);
        Assert.Equal(["Verse 1", "Chorus"], got.Sheet.Sections.Select(s => s.Name));
        Assert.Equal([2, 1], got.Sheet.Sections.Select(s => s.Lines.Count));
        // Sections that don't start at line 1 or run backwards are not used.
        got = await SheetWriter.WriteAsync(Answers([], Json(lines, [S("Verse 1", 2), S("Chorus", 1)])), ask);
        Assert.Equal(3, got.Sheet.Lines.Count());
        Assert.True(got.Sheet.Fits(ask.Lyrics));
    }

    [Fact]
    public async Task RomanUrduKeepsItsSpelling()
    {
        const string urdu = "[Hook]\nDil-e-nadaan, tujhe hua kya hai\nAakhir is dard ki dawa kya hai?";
        var got = await SheetWriter.WriteAsync(Answers([], Json([L(1, "DIL-E-NADAAN, / tujhe hua kya hai [—] //"), L(2, "*Aakhir is dard ki dawa kya hai?* //")])), Ask with { Lyrics = urdu });
        Assert.Equal(0, got.OwnMarks);
        Assert.Equal("Dil-e-nadaan, tujhe hua kya hai", got.Sheet.Lines.First().Plain);
        Assert.Equal("DIL-E-NADAAN, / tujhe hua kya hai [—] //", BoothSheet.Write(got.Sheet.Lines.First()));
        Assert.True(BoothSheet.Read(got.Sheet.Body, urdu).Fits(urdu));
    }

    // ---------- timing ----------

    static void InOrder(SheetTimeline t)
    {
        for (var i = 0; i < t.Lines.Count; i++)
        {
            var l = t.Lines[i];
            Assert.Equal(i, l.Index);
            Assert.True(l.End > l.Start);
            if (i > 0) Assert.True(l.Start >= t.Lines[i - 1].End - 1e-6);
            Assert.Equal(l.Start, l.Words[0].Start, 6);
            Assert.True(l.Words[^1].HoldEnd <= l.End + 1e-6);
            Assert.All(l.Words.Zip(l.Words.Skip(1)), p => Assert.True(p.First.HoldEnd <= p.Second.Start + 1e-6));
        }
    }

    [Fact]
    public void ANewSongTakesItsFormFromTheSheet()
    {
        var sheet = BoothSheet.Read(Sample);
        var form = SheetTimeline.FormFor(sheet, 128);
        Assert.Equal([("Intro", 8), ("Verse 1", 14), ("Pre-chorus", 9), ("Chorus", 14), ("Verse 2", 4), ("Outro", 2)], form.Select(s => (s.Name, s.Bars)));
        Assert.Equal(1 + 8 + 14, form[2].StartBar);
        var a = Arr(128, form);
        var t = SheetTimeline.For(sheet, a);
        Assert.Empty(t.Notes);
        InOrder(t);
        Assert.Equal(12, t.Lines.Count);
        Assert.Equal(15, t.Lines[0].Start, 3);
        // Lines start on bar lines when there are bars enough.
        Assert.All(t.Lines, l => Assert.Equal(0, Math.Abs(l.Start / a.BarSeconds - Math.Round(l.Start / a.BarSeconds)), 6));
        // The held word gets what the others leave, and a breath stays free before the next line.
        var held = t.Lines[3].Words[^1];
        Assert.True(held.HoldEnd - held.End > 1);
        Assert.True(t.Lines[3].End - held.HoldEnd > 0.5);
    }

    [Fact]
    public void SingingThatStartsTheSongGetsACountIn()
    {
        var sheet = BoothSheet.Read("[INTRO]\n*Mmm, ooh* //\n\n[CHORUS]\nCARRY ME HOME //\n\n[VERSE]\nEmpty streets /\n\n[CHORUS]\nCARRY ME HOME [—] //");
        var form = SheetTimeline.FormFor(sheet, 120);
        Assert.Equal(["Count-in", "Intro", "Chorus", "Verse", "Chorus", "Outro"], form.Select(s => s.Name));
        var t = SheetTimeline.For(sheet, Arr(120, form));
        Assert.Equal(8, t.Lines[0].Start, 3);
        Assert.Equal(["Intro", "Chorus", "Verse", "Chorus (2)"], TakeLog.Parts(t).Select(p => p.Name));
        // In a song whose own intro is sung, the first two of its bars count in.
        t = SheetTimeline.For(sheet, Arr(120, form.Skip(1).Select(s => s with { StartBar = s.StartBar - 4 }).ToList()));
        Assert.Equal(4, t.Lines[0].Start, 3);
        Assert.Equal((1, 2, 1), t.CountIn(0));
    }

    [Theory]
    [InlineData("**Track Title:** Rain\n**Vocalist:** Zara\n**BPM / Key:** 92 BPM / F# Minor\n[VERSE]\nHello / there //", "Rain", "Zara", 92, "F# minor")]
    [InlineData("**Track Title:** [Insert title]\n**Vocalist:** ________\n**BPM / Key:** 128 BPM / B\n[VERSE]\nHello / there //", null, null, 128, null)]
    [InlineData("[VERSE]\nHello / there //", null, null, null, null)]
    public void ReadsTheHeader(string text, string? title, string? vocalist, int? bpm, string? key)
    {
        var h = BoothSheet.HeaderOf(text);
        Assert.Equal((title, vocalist, bpm, key), (h.Title, h.Vocalist, h.Bpm, h.Key?.LongName));
    }

    [Fact]
    public void PartsFollowTheSong()
    {
        // Standard form: Intro 4, Verse 8, Chorus 8, Verse 2 8, Chorus 2 8, Outro 4.
        var t = SheetTimeline.For(BoothSheet.Simple(Song4), Arr(120));
        InOrder(t);
        Assert.Equal(["Intro", "Verse", "Chorus", "Verse 2", "Chorus 2", "Outro"], t.Parts.Select(p => p.Name));
        Assert.Equal([8.0, 24, 56], new[] { 0, 4, 6 }.Select(i => t.Lines[i].Start));   // the chorus written once comes back
        Assert.Equal(8, t.Lines.Count);

        // No pre-chorus in the song: it shares the verse.
        t = SheetTimeline.For(BoothSheet.Read(Sample), Arr(120));
        InOrder(t);
        Assert.Single(t.Notes, n => n.Contains("Pre-chorus") && n.Contains("Verse"));
        Assert.Equal(["Intro", "Verse 1", "Pre-chorus", "Chorus", "Verse 2", "Chorus 2", "Outro"], t.Parts.Select(p => p.Name));
        Assert.Equal(t.Parts[1].End, t.Parts[2].Start);
    }

    [Fact]
    public void ManyLinesInFewBarsStillFit()
    {
        var words = "[Verse]\n" + string.Join("\n", Enumerable.Range(1, 40).Select(i => $"line number {i}"));
        InOrder(SheetTimeline.For(BoothSheet.Simple(words), Arr(120)));
        InOrder(SheetTimeline.For(BoothSheet.Simple(words), Arr(120), beats: false, seconds: 30));
    }

    [Fact]
    public void ASongSheetsOwnBarsAreUsed()
    {
        var form = new List<Section> { new("Verse", 1, 8, SectionKind.Verse, new SectionCues { Lines = [new(1, "a"), new(4, "b")] }) };
        var t = SheetTimeline.For(BoothSheet.Simple("[Verse]\nfirst one\nsecond one"), Arr(120, form));
        Assert.Equal([0.0, 6], t.Lines.Select(l => l.Start));
    }

    [Fact]
    public void TapsWinAndFollowTheTempo()
    {
        var sheet = BoothSheet.Simple(Song4);
        var first = SheetTimeline.For(sheet, Arr(120));
        var taps = new LineTaps { Bpm = 120, Words = first.Words, Starts = first.Lines.Select(l => l.Start + 0.3).ToList() };
        var t = SheetTimeline.For(sheet, Arr(120), taps);
        Assert.True(t.Tapped);
        InOrder(t);
        Assert.Equal(first.Lines[2].Start + 0.3, t.Lines[2].Start, 6);
        // Other marks, same taps; slower song, later taps; other words, no taps.
        sheet.Sections[0].Lines[0] = sheet.Sections[0].Lines[0].With(Tone.Loud);
        Assert.Equal(taps.Starts[2] * 2, SheetTimeline.For(sheet, Arr(60), taps).Lines[2].Start, 6);
        Assert.False(SheetTimeline.For(BoothSheet.Simple(Song4.Replace("Rain", "Snow")), Arr(120), taps).Tapped);
    }

    [Fact]
    public void OverARecordedSongTheSheetsTimesCount()
    {
        var t = SheetTimeline.For(BoothSheet.Read(Sample), Arr(120), beats: false, seconds: 100);
        Assert.Null(t.Beat);
        Assert.Equal([0.0, 15, 42, 58, 85], t.Parts.Select(p => p.Start));
        InOrder(t);
        Assert.Null(t.CountIn(14));
        t = SheetTimeline.For(BoothSheet.Simple(Song4), Arr(120), beats: false, seconds: 100);
        InOrder(t);
        Assert.Equal(100, t.Parts[^1].End, 6);
    }

    [Fact]
    public void CountsInBeforeTheFirstLine()
    {
        var t = SheetTimeline.For(BoothSheet.Read(Sample), Arr(120));   // first line at 8 s, a bar is 2 s
        Assert.Null(t.CountIn(3.9));
        Assert.Equal((1, 2, 1), t.CountIn(4.01));
        Assert.Equal((2, 2, 4), t.CountIn(7.9));
        Assert.Null(t.CountIn(8.1));
        Assert.Equal(0, t.LineAt(0));
        // The next line shows just before it starts.
        Assert.Equal(0, t.LineAt(t.Lines[1].Start - 0.4));
        Assert.Equal(1, t.LineAt(t.Lines[1].Start - 0.2));
    }

    // ---------- clock ----------

    [Fact]
    public void HeardClockFollowsSeeksOnlyWhenTheyAreHeard()
    {
        var c = new HeardClock(1000);
        c.Wrote(5, 100); c.Wrote(5.1, 100);
        Assert.Equal(5.05, c.At(50), 6);
        c.Wrote(60, 100);   // jumped, but 150 ms of the old place is still to be heard
        Assert.Equal(5.15, c.At(150), 6);
        Assert.Equal(60.05, c.At(250), 6);
        Assert.Equal(60.1, c.At(9999), 6);
    }

    [Fact]
    public void SmoothClockEvensOutSteps()
    {
        var c = new SmoothClock();
        double last = c.Next(0, 0), most = 0;
        for (var i = 1; i < 300; i++)
        {
            var now = i / 60.0;
            var t = c.Next(Math.Floor(now / 0.05) * 0.05, now);   // a reading that moves every 50 ms
            Assert.True(t >= last);
            most = Math.Max(most, t - last);
            Assert.True(Math.Abs(t - now) < 0.06);
            last = t;
        }
        Assert.True(most < 0.03);
        Assert.Equal(40, c.Next(40, 300 / 60.0), 6);
    }

    // ---------- take log and saving ----------

    static Song NewSong() => new() { Title = "Rain", Lyrics = Song4, Arrangement = Arr(120), Vocal = VocalSound.Preset("Clean"), BoothSheet = BoothSheet.Simple(Song4).Body };

    [Fact]
    public void LogsWhichTakeCoveredWhat()
    {
        var s = NewSong();
        var time = SheetTimeline.For(BoothSheet.Read(s.BoothSheet!, s.Lyrics), s.Arrangement);
        s.Takes.Add(new Take { Number = 1, Seconds = 25, Lyrics = Song4 });
        s.Takes.Add(new Take { Number = 2, Seconds = 80, Lyrics = Song4 });
        s.Takes.Add(new Take { Number = 3, Seconds = 80, Lyrics = "other" });
        for (var i = 0; i < 4; i++) TakeLog.Mark(s.Takes[1], i, LineMark.Good);
        TakeLog.Mark(s.Takes[0], 0, LineMark.Good);
        TakeLog.Mark(s.Takes[0], 1, LineMark.Redo);
        Assert.Equal(["1 good, 1 to redo", "Part of it", "", ""], new[] { 1, 2, 4, 0 }.Select(p => TakeLog.Cell(s, time, p, s.Takes[0])));
        Assert.Equal(["All good", "Sung"], new[] { 1, 2 }.Select(p => TakeLog.Cell(s, time, p, s.Takes[1])));
        Assert.Equal("", TakeLog.Cell(s, time, 1, s.Takes[2]));
        Assert.Equal(2, TakeLog.Pick(s, time, 1)?.Number);
        Assert.Null(TakeLog.Pick(s, time, 2));

        TakeLog.Row(s, "Verse").Notes = "breathy | keep";
        var md = TakeLog.Markdown(s, BoothSheet.Read(s.BoothSheet!, s.Lyrics), time);
        Assert.Contains("| Section | Lead Take 1 | Lead Take 2 | Lead Take 3 | Double (L/R) | Harmonies / Ad-libs | Notes / Comp Picks |", md);
        Assert.Contains("| Verse | 1 good, 1 to redo | All good |  |  |  | Take 2. breathy / keep |", md);
        Assert.Contains("[CHORUS] *(Tone:", md);
        Assert.Contains("- `[—]` : Hold note", md);
        Assert.Contains("120 BPM / A minor", md);
        Assert.True(BoothSheet.Read(md, s.Lyrics).Fits(s.Lyrics));   // the file can be opened again
        var copy = s.Clone();
        Assert.Equal((LineMark.Good, 25.0), (TakeLog.MarkOf(copy.Takes[0], 0), copy.Takes[0].Seconds));
    }

    [Fact]
    public void ASheetGoesWithSavedLyrics()
    {
        var root = Directory.CreateTempSubdirectory("booth-sheet").FullName;
        try
        {
            var s = NewSong();
            var saved = LyricBook.AddFrom(root, s);
            Assert.Equal(s.BoothSheet, LyricBook.Load(root).Single().BoothSheet);
            var other = NewSong();
            other.Lyrics = "la"; other.BoothSheet = null;
            LyricBook.UseIn(other, saved);
            Assert.Equal(s.BoothSheet, other.BoothSheet);
            LyricBook.Save(root, saved, saved.Title, Song4.Replace("window", "roof"));
            Assert.True(BoothSheet.Read(saved.BoothSheet!).Fits(saved.Text));
            Assert.Contains("window", other.BoothSheet);   // the song's own copy stays
            LyricBook.Save(root, saved, saved.Title, "");
            Assert.Null(saved.BoothSheet);
        }
        finally { Directory.Delete(root, true); }
    }
}
