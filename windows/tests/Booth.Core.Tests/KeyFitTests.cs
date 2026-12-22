using Booth.Core.Audio;
using Booth.Core.Engine;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.Tests;

public class KeyFitTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "booth-key-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }

    const int Rate = 24000;
    static readonly MusicalKey DMinor = new(2, true);

    /// A voice-like tone following `midi(t)` for `seconds`; NaN is silence.
    static AudioBuffer Voice(double seconds, Func<double, double> midi, Func<double, double>? loud = null)
    {
        var x = new float[(int)(seconds * Rate)];
        double phase = 0;
        for (var i = 0; i < x.Length; i++)
        {
            var t = (double)i / Rate;
            var m = midi(t);
            if (double.IsNaN(m)) continue;
            var hz = 440 * Math.Pow(2, (m - 69) / 12);
            phase += hz / Rate;
            double v = 0;
            for (var h = 1; h * hz < 5000; h++)
                v += (Math.Exp(-Math.Pow((h * hz - 650) / 250, 2) / 2) + 0.4 / h) * Math.Sin(2 * Math.PI * h * phase);
            x[i] = (float)(0.2 * v * (loud?.Invoke(t) ?? 1));
        }
        return new AudioBuffer(Rate, [x]);
    }

    /// Notes one after another with a short gap and vibrato.
    static AudioBuffer Sing(double vibrato, params (int Midi, double Seconds)[] notes)
    {
        var ends = new List<double>();
        foreach (var n in notes) ends.Add((ends.Count == 0 ? 0 : ends[^1]) + n.Seconds);
        return Voice(ends[^1], t =>
        {
            var i = ends.FindIndex(e => t < e);
            return i < 0 || ends[i] - t < 0.05 ? double.NaN : notes[i].Midi + vibrato * Math.Sin(2 * Math.PI * 5.5 * t);
        });
    }

    static VocalAnalysis Hear(AudioBuffer b) => VocalAnalyzer.Analyze(VocalAnalyzer.ToAnalysisRate(b));
    static SungTune TuneOf(MusicalKey key, params (int Note, double Seconds)[] notes) =>
        new(key, notes.Select(n => new RangeNote(n.Note, n.Seconds, "Chorus")).OrderBy(n => n.Note).ToList(), "test") { InKey = 100 };

    [Theory]
    [InlineData(43, 64)]   // a low man's voice
    [InlineData(48, 69)]
    [InlineData(55, 77)]   // a woman's voice
    public void ASlideGivesTheRange(int low, int high)
    {
        var r = SungNotes.Range(Hear(Voice(10, t => low + (high - low) * Math.Clamp((t - 0.5) / 9, 0, 1))));
        Assert.NotNull(r);
        Assert.InRange(r!.Low, low - 1, low + 1);
        Assert.InRange(r.High, high - 1, high + 1);
    }

    [Fact]
    public void AQuietBottomIsStillPartOfTheRange()
    {
        var r = SungNotes.Range(Hear(Voice(10, t => 45 + 2.2 * t, t => 0.25 + 0.075 * t)));
        Assert.InRange(r!.Low, 44, 46);
    }

    [Fact]
    public void SilenceOrOneNoteIsNoRange()
    {
        Assert.Null(SungNotes.Range(Hear(Voice(5, _ => double.NaN))));
        Assert.Null(SungNotes.Range(Hear(Voice(5, _ => 60))));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.4)]
    [InlineData(0.9)]   // wide vibrato must not count as the notes next door
    public void HearsTheNotesOfATune(double vibrato)
    {
        var t = SungNotes.Tune(Hear(Sing(vibrato, (62, 1), (65, 1), (69, 1), (74, 1.5), (62, 1))), DMinor, "x")!;
        Assert.Equal([62, 65, 69, 74], t.Notes.Where(n => n.Seconds > 0.3).Select(n => n.Note));
        Assert.Equal(74, t.Notes[^1].Note);
        Assert.Equal(62, t.Notes[0].Note);
        Assert.InRange(t.InKey, 90, 100);
    }

    [Fact]
    public void AScoopAboveTheNoteIsNotANote()
    {
        // Slides from 60 past 69 to a held 67.
        var t = SungNotes.Tune(Hear(Voice(4, t => t < 1.5 ? 60 : t < 1.7 ? 60 + (t - 1.5) * 45 : t < 1.75 ? 69 - (t - 1.7) * 40 : 67)), DMinor, "x")!;
        Assert.Equal(67, t.Notes[^1].Note);
    }

    [Fact]
    public void TooLittleSingingIsNoTune() => Assert.Null(SungNotes.Tune(Hear(Sing(0, (62, 0.8))), DMinor, "x"));

    [Fact]
    public void HighNotesAskForALowerKey()
    {
        var r = new VoiceRange(48, 67);
        var a = KeyFitter.Advise(TuneOf(DMinor, (57, 5), (62, 6), (65, 4), (69, 2), (70, 1)), r, DMinor);
        Assert.True(a.Move);
        Assert.Equal([69, 70], a.Now.TooHigh.Select(n => n.Note));
        Assert.True(a.Best.Fits);
        Assert.InRange(a.Best.Shift, -5, -3);
        Assert.True(a.Best.Key.Minor);
        Assert.Contains("Bb4 and A4 (mostly in Chorus) sit above your top note, G4", KeyFitter.Detail(a, r));
    }

    [Fact]
    public void LowNotesAskForAHigherKey()
    {
        var a = KeyFitter.Advise(TuneOf(DMinor, (50, 3), (57, 5), (62, 6)), new VoiceRange(55, 76), DMinor);
        Assert.InRange(a.Best.Shift, 5, 6);
        Assert.Empty(a.Now.TooHigh);
        Assert.Equal([50], a.Now.TooLow.Select(n => n.Note));
    }

    [Fact]
    public void ATuneThatFitsKeepsItsKey()
    {
        // Right up to both ends: tiring perhaps, but the singer said these notes are fine.
        var a = KeyFitter.Advise(TuneOf(DMinor, (50, 2), (62, 6), (67, 3)), new VoiceRange(50, 67), DMinor);
        Assert.False(a.Move);
        Assert.Contains("suits", KeyFitter.Title(a));
    }

    [Fact]
    public void ATuneWiderThanTheVoiceSaysSo()
    {
        var r = new VoiceRange(55, 65);
        var a = KeyFitter.Advise(TuneOf(DMinor, (52, 4), (60, 6), (68, 4)), r, DMinor);
        Assert.False(a.Best.Fits);
        Assert.False(a.Move);
        Assert.Contains("No key brings all of it inside", KeyFitter.Detail(a, r));
    }

    [Fact]
    public void ATakeFromBeforeTheMoveIsJudgedInTheSongsKeyNow()
    {
        var tune = TuneOf(DMinor, (62, 5), (69, 3));
        var r = new VoiceRange(48, 66);
        var best = KeyFitter.Advise(tune, r, DMinor).Best;
        var after = KeyFitter.Advise(tune, r, best.Key);
        Assert.Equal(best.Shift, after.Now.Shift);
        Assert.False(after.Move);
    }

    [Fact]
    public void HalfAnOctaveAwayTheSingerTakesTheEasierWay()
    {
        var tune = TuneOf(DMinor, (62, 5), (69, 3));
        var a = KeyFitter.Advise(tune, new VoiceRange(50, 64), KeyFitter.Move(DMinor, -6));
        Assert.Equal(-6, a.Now.Shift);
        Assert.True(a.Now.Fits);
    }

    // ---------- moving a song ----------

    async Task<(Producer P, Song S, FakeEngine E)> NewSong(string title = "Test")
    {
        var e = new FakeEngine();
        var p = new Producer(e, root);
        return (p, await p.StartSongAsync(title, "", Genre.Lofi, DMinor, 90), e);
    }

    Take Sung(Producer p, Song s, params (int, double)[] notes)
    {
        var f = p.NextTakeFile(s);
        WavFile.Write(f, Sing(0.3, notes.Length == 0 ? [(62, 2), (65, 2)] : notes), 16);
        return p.AddTake(s, f);
    }

    [Fact]
    public async Task ANewKeyMovesTheBandAndChangesNothingElse()
    {
        var (p, s, e) = await NewSong();
        Sung(p, s);
        await p.BuildBandAsync(s);
        p.SetLevel(s, LaneRole.Bass, -11);
        s.LaneFor(LaneRole.Keys)!.PluginId = "Chillout/Piano";
        var before = s.Arrangement;
        var lanes = s.Lanes.Select(l => (l.Role, l.Sound, l.PluginId, l.LevelDb, l.Muted)).ToList();
        var versions = s.Versions.Count;
        await p.SetKeyAsync(s, new MusicalKey(11, true));
        Assert.Equal(before with { Key = new MusicalKey(11, true) }, s.Arrangement);
        Assert.Equal(lanes, s.Lanes.Select(l => (l.Role, l.Sound, l.PluginId, l.LevelDb, l.Muted)));
        Assert.Equal(versions, s.Versions.Count);
        Assert.Equal(Arranger.Drums(before), Arranger.Drums(s.Arrangement));
        Assert.Equal(11, e.LastMix!.Lanes.First(l => l.Role == LaneRole.Bass).Notes[0].Note % 12);
        Assert.Equal("Bm7", s.Arrangement.ChordPerBar[0].NameIn(s.Arrangement.Key));
        Assert.Null(e.LastMix.VocalFile);
    }

    [Fact]
    public async Task AFailedRenderLeavesTheSongInItsKey()
    {
        var p = new Producer(new FailingEngine(), root);
        var ok = new Producer(new FakeEngine(), root);
        var s = await ok.StartSongAsync("Test", "", Genre.Lofi, DMinor, 90);
        Sung(ok, s);
        await Assert.ThrowsAsync<IOException>(() => p.SetKeyAsync(s, new MusicalKey(9, true)));
        Assert.Equal(DMinor, s.Arrangement.Key);
        Assert.Null(s.CurrentTake!.Key);
    }

    [Fact]
    public async Task TheGuideIsMadeAgainOnlyWhenTheSongMovedOn()
    {
        var (p, s, e) = await NewSong();
        Sung(p, s);
        await p.BuildBandAsync(s);
        Assert.False(p.GuideOutOfDate(s));
        // Sounds and levels don't make the singer wait.
        p.SetLevel(s, LaneRole.Keys, -9);
        s.Arrangement = s.Arrangement with { Swing = 0.1, Fills = 0.9 };
        Assert.False(p.GuideOutOfDate(s));

        var first = s.Arrangement;
        s.Arrangement = first with { ProgressionVariant = 1 };
        Assert.True(p.GuideOutOfDate(s));
        s.Arrangement = first;   // back to the version the guide was made from
        Assert.False(p.GuideOutOfDate(s));

        s.Arrangement = first with { ProgressionVariant = 1 };
        Library.Save(s);
        Assert.True(p.GuideOutOfDate(Library.Load(root)[0]));   // still known when the song is opened again
        var renders = e.Renders;
        await p.FreshGuideAsync(s);
        await p.FreshGuideAsync(s);
        Assert.Equal(renders + 1, e.Renders);
        Assert.False(p.GuideOutOfDate(Library.Load(root)[0]));
        Assert.NotNull(e.LastMix!.VocalFile);   // the DAW has the song again, not the guide
        Assert.False(ClickPlays(e.LastMix));

        // A key change makes the guide itself, so there is nothing left to do.
        await p.SetKeyAsync(s, new MusicalKey(9, true));
        Assert.False(p.GuideOutOfDate(s));
        s.GuideMade = null;   // a song from before Booth kept track
        Assert.False(p.GuideOutOfDate(s));
    }

    [Fact]
    public async Task ARefusedGuideRenderIsTriedAgainNextTime()
    {
        var (p, s, _) = await NewSong();
        Sung(p, s);
        await p.BuildBandAsync(s);
        s.Arrangement = s.Arrangement with { ProgressionVariant = 1 };
        var e = new FailingEngine();
        var closed = new Producer(e, root);
        await Assert.ThrowsAsync<IOException>(() => closed.FreshGuideAsync(s));
        Assert.True(closed.GuideOutOfDate(s));
        Assert.NotNull(e.LastMix!.VocalFile);
        Assert.False(ClickPlays(e.LastMix));
    }

    static bool ClickPlays(SongMix m) => m.Lanes.Any(l => l.Role == LaneRole.Click && !l.Muted);

    [Fact]
    public async Task AFailedMoveLeavesTheSongInTheDawNotTheGuide()
    {
        var (p, s, _) = await NewSong();
        Sung(p, s);
        await p.BuildBandAsync(s);
        var e = new FailingEngine();
        await Assert.ThrowsAsync<IOException>(() => new Producer(e, root).SetKeyAsync(s, new MusicalKey(9, true)));
        Assert.Equal(DMinor, e.LastMix!.Arrangement.Key);
        Assert.NotNull(e.LastMix.VocalFile);
        Assert.False(ClickPlays(e.LastMix));
    }

    [Fact]
    public async Task AFailedMoveBeforeAnyBandLeavesTheOldGuideInTheDaw()
    {
        var (_, s, _) = await NewSong();
        var e = new FailingEngine();
        await Assert.ThrowsAsync<IOException>(() => new Producer(e, root).SetKeyAsync(s, new MusicalKey(9, true)));
        Assert.Equal(DMinor, e.LastMix!.Arrangement.Key);
        Assert.True(ClickPlays(e.LastMix));
    }

    [Fact]
    public async Task ThereAndBackLeavesTheSongInTheDawNotTheGuide()
    {
        var (p, s, e) = await NewSong();
        Sung(p, s);
        await p.BuildBandAsync(s);
        await p.SetKeyAsync(s, new MusicalKey(9, true));
        Assert.Null(e.LastMix!.VocalFile);   // sung in the old key
        Assert.False(ClickPlays(e.LastMix));
        await p.SetKeyAsync(s, DMinor);
        Assert.Equal(DMinor, e.LastMix!.Arrangement.Key);
        Assert.NotNull(e.LastMix.VocalFile);
        Assert.False(ClickPlays(e.LastMix));
    }

    [Fact]
    public async Task AnOldTakeDoesNotFitTheNewKeyUntilSungAgain()
    {
        var (p, s, _) = await NewSong();
        Sung(p, s);
        Assert.False(Producer.TakeOutOfKey(s));
        await p.SetKeyAsync(s, new MusicalKey(9, true));
        Assert.True(Producer.TakeOutOfKey(s));
        Assert.Equal(DMinor, Library.Load(root)[0].Takes[0].Key);   // survives a restart
        Sung(p, s);
        Assert.False(Producer.TakeOutOfKey(s));
        s.ChosenTake = 1;
        Assert.True(Producer.TakeOutOfKey(s));
        await p.SetKeyAsync(s, DMinor);
        Assert.False(Producer.TakeOutOfKey(s));
        s.ChosenTake = 2;
        Assert.True(Producer.TakeOutOfKey(s));
    }

    [Fact]
    public async Task GoingBackToAVersionBringsTheTakeInItsKey()
    {
        var (p, s, _) = await NewSong();
        Sung(p, s);
        await p.BuildBandAsync(s);
        await p.SetKeyAsync(s, new MusicalKey(9, true));
        Sung(p, s);
        await p.CommitVersionAsync(s, "new key");
        await p.RestoreAsync(s, s.Versions[0]);
        Assert.Equal((DMinor, 1), (s.Arrangement.Key, s.CurrentTake!.Number));
        await p.RestoreAsync(s, s.Versions[1]);
        Assert.Equal((9, 2), (s.Arrangement.Key.Root, s.CurrentTake!.Number));
        Assert.False(Producer.TakeOutOfKey(s));
    }

    [Fact]
    public async Task ANameBoothMadeFollowsTheKey()
    {
        var (p, s, _) = await NewSong("");
        Assert.Contains("D minor", s.Title);
        await p.SetKeyAsync(s, new MusicalKey(9, true));
        Assert.Contains("A minor", s.Title);
        var (p2, own, _) = await NewSong("Song in D minor");
        await p2.SetKeyAsync(own, new MusicalKey(9, true));
        Assert.Equal("Song in D minor", own.Title);
    }

    [Fact]
    public async Task ATakeSaysWhereInTheSongANoteIs()
    {
        var (p, s, _) = await NewSong();
        var bar = s.Arrangement.BarSeconds;
        // The verse starts at bar 5 and the chorus at bar 13.
        var t = p.TuneOfTake(s, Sung(p, s, (62, 12 * bar), (74, 2 * bar)))!;
        Assert.Equal("Chorus", t.Notes.Single(n => n.Note == 74).Part);
        var file = Path.Combine(root, "try.wav");
        WavFile.Write(file, Sing(0.3, (69, 3)), 16);
        Assert.Equal("Verse", p.TuneOfTryout(s, file, 4 * bar)!.Notes[^1].Part);
    }

    sealed class FailingEngine : IStudioEngine
    {
        readonly FakeEngine inner = new();
        public SongMix? LastMix => inner.LastMix;
        public string Id => inner.Id;
        public string DisplayName => inner.DisplayName;
        public EngineFeatures Features => inner.Features;
        public Task<EngineCheck> CheckAsync(CancellationToken ct = default) => inner.CheckAsync(ct);
        public Task<string> SyncAsync(Song song, SongMix mix, IStepLog log, CancellationToken ct = default) => inner.SyncAsync(song, mix, log, ct);
        public Task<string> RenderAsync(Song song, string outputWav, IStepLog log, CancellationToken ct = default) => throw new IOException("FL Studio is open");
        public Task OpenInDawAsync(Song song, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyList<InstrumentChoice>> InstrumentsAsync(LaneRole role, CancellationToken ct = default) => inner.InstrumentsAsync(role, ct);
    }
}
