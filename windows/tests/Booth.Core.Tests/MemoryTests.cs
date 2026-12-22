using Booth.Core.Agent;
using Booth.Core.Audio;
using Booth.Core.Ideas;
using Booth.Core.Memory;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.Tests;

public class MemoryTests : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("booth-memory").FullName;
    public void Dispose() => Directory.Delete(root, true);
    int made;

    static readonly VocalSound Mine = new("Custom · Warm", 0.3, 0.7, 0.1, 0.3);
    static readonly MusicalKey Dm = new(2, true);

    /// A finished band song; later ones are newer.
    Song Band(Genre genre = Genre.Rnb, int bpm = 74, MusicalKey? key = null, VocalSound? vocal = null, DrumKit? kit = null, DrumStyle? style = null, string vibe = "", bool mastered = false)
    {
        var a = Arrangement.For(genre, key ?? Dm, bpm);
        a = a with { Kit = kit ?? a.Kit, DrumStyle = style ?? a.DrumStyle };
        var s = new Song
        {
            Arrangement = a, Vocal = vocal ?? Mine, Vibe = vibe, StartedAs = "band", BandBuilt = true, Created = new DateTime(2026, 1, 1).AddDays(made++), Folder = Path.Combine(root, $"s{made}"),
            Mastered = mastered, MasterStyle = mastered ? "loud" : null,
            Lanes = [new Lane { Role = LaneRole.Keys }, new Lane { Role = LaneRole.Drums }],
            Takes = [new Take { Number = 1 }],
        };
        s.Versions.Add(new SongVersion { Number = 1, Arrangement = a, Vocal = s.Vocal });
        return s;
    }

    /// A finished guided song with these answers.
    Song Guided(string cleanup = "level", string band = "g:Rnb", string mix = "tucked", string chords = "c:2:1:rich", double bpm = 74, GuideSource source = GuideSource.Raw)
    {
        var s = Band(bpm: (int)bpm);
        s.StartedAs = source == GuideSource.OverSong ? "overSong" : "raw";
        s.Guide = new GuideState { Source = source, Finished = true };
        foreach (var st in GuideStepInfo.All) s.Guide.Marks[st] = GuideMark.Accepted;
        foreach (var (st, o) in new[] { (GuideStep.Cleanup, cleanup), (GuideStep.Sound, "Warm"), (GuideStep.Tempo, "t:74"), (GuideStep.Chords, chords), (GuideStep.Band, band), (GuideStep.Mix, mix) })
        {
            s.Guide.Applied[st] = o;
            if (o == "skip") s.Guide.Marks[st] = GuideMark.Skipped;
        }
        return s;
    }

    static BoothMemory Know(params Song[] songs)
    {
        var m = new BoothMemory();
        m.Learn(songs);
        return m;
    }

    Producer Booth(BoothMemory? m, FakeEngine? engine = null) => new(engine ?? new FakeEngine(), Path.Combine(root, "library")) { Memory = m };

    // ---------- learning ----------

    [Fact]
    public void OneSongIsNotAHabit()
    {
        Assert.Empty(Know(Band()).TasteFor().Lines());
        Assert.NotNull(Know(Band(), Band()).TasteFor().Genre);
    }

    [Fact]
    public void AbandonedStartsTeachNothing()
    {
        var empty = Band();
        empty.Takes.Clear();
        empty.Versions.Clear();
        Assert.Null(SongFacts.Of(empty));
    }

    [Fact]
    public void LearnsGenreTempoKeyDrumsAndVocal()
    {
        var t = Know(Band(bpm: 72, style: DrumStyle.Lazy), Band(bpm: 74, style: DrumStyle.Lazy, key: new(3, true)), Band(bpm: 76, style: DrumStyle.Lazy), Band(Genre.Afrobeats, 108, new(7, false))).TasteFor();
        Assert.Equal(Genre.Rnb, t.Genre!.Value);
        Assert.Equal("3 of your last 4 songs", t.Genre.Why);
        Assert.InRange(t.Bpm(Genre.Rnb)!.Value, 72, 76);
        Assert.Null(t.Bpm(Genre.Afrobeats));   // one song
        Assert.Equal(Dm, t.Key!.Value);        // E flat minor next door counts towards it
        Assert.Equal(3, t.Key.Songs);
        Assert.Equal(DrumStyle.Lazy, t.Drums(Genre.Rnb)!.Value.Style);
        Assert.Equal(Mine with { Name = Taste.UsualVocal }, t.Vocal(Genre.Rnb)!.Value);
    }

    [Fact]
    public void NewerHabitsWinOverOlderOnes()
    {
        var songs = Enumerable.Range(0, 5).Select(_ => Band(Genre.Lofi)).Concat(Enumerable.Range(0, 5).Select(_ => Band(Genre.Ballad))).ToArray();
        Assert.Equal(Genre.Ballad, Know(songs).TasteFor().Genre!.Value);
    }

    [Fact]
    public void ScatteredSongsGiveNoHabit()
    {
        var t = Know(Band(bpm: 60, key: new(0, false)), Band(bpm: 80, key: new(6, true)), Band(bpm: 100, key: new(9, true)), Band(bpm: 130, key: new(3, false))).TasteFor();
        Assert.Null(t.Key);
        Assert.Null(t.Bpm(Genre.Rnb));
    }

    [Fact]
    public void ABackingTrackOrASheetDoesntSetTheSingersTempoAndKey()
    {
        var over = Guided(source: GuideSource.OverSong);
        var sheet = Band();
        sheet.Sheet = "Key: D minor";
        foreach (var f in new[] { SongFacts.Of(over)!, SongFacts.Of(sheet)! }) { Assert.Null(f.Key); Assert.Null(f.Bpm); }
        Assert.Null(SongFacts.Of(over)!.Genre);
    }

    [Theory]
    [InlineData("A sad song about a broken heart", Mood.Sad)]
    [InlineData("mellow and soft for a rainy night", Mood.Calm)]
    [InlineData("upbeat party track", Mood.Energetic)]
    [InlineData("glove compartment", null)]
    [InlineData("sad but happy", null)]
    public void ReadsTheMoodInTheVibe(string vibe, Mood? mood) => Assert.Equal(mood, SongFacts.MoodIn(vibe));

    // ---------- a new song starts from it ----------

    [Fact]
    public async Task ANewSongStartsWithTheSingersSoundTuningAndDrums()
    {
        var past = Enumerable.Range(0, 3).Select(_ => Band(kit: DrumKit.Brushed, style: DrumStyle.Lazy)).ToArray();
        foreach (var p in past) p.Tuning = new VocalTuning(0.6, HarmonyStyle.High);
        var song = await Booth(Know(past)).StartSongAsync("New", "", Genre.Rnb, Dm, 74);
        Assert.Equal((Mine.Tone, Mine.Space, Taste.UsualVocal), (song.Vocal.Tone, song.Vocal.Space, song.Vocal.Name));
        Assert.Equal(HarmonyStyle.High, song.Tuning.Harmony);
        Assert.Equal((DrumKit.Brushed, DrumStyle.Lazy), (song.Arrangement.Kit, song.Arrangement.DrumStyle));
        // Another genre keeps its own drums.
        Assert.Equal(DrumStyle.Afro, (await Booth(Know(past)).StartSongAsync("Other", "", Genre.Afrobeats, Dm, 104)).Arrangement.DrumStyle);
    }

    [Fact]
    public async Task AFreshStartOrNoMemoryIsBoothsOwn()
    {
        var m = Know(Band(), Band(), Band());
        var fresh = await Booth(m).StartSongAsync("Fresh", "", Genre.Rnb, Dm, 74, fresh: true);
        Assert.Equal(VocalSound.Preset("Clean"), fresh.Vocal);
        Assert.Equal(0, m.TasteFor(fresh).Songs);
        m.On = false;
        Assert.Equal(VocalSound.Preset("Clean"), (await Booth(m).StartSongAsync("Off", "", Genre.Rnb, Dm, 74)).Vocal);
        Assert.Equal(VocalSound.Preset("Clean"), (await Booth(null).StartSongAsync("None", "", Genre.Rnb, Dm, 74)).Vocal);
    }

    [Fact]
    public async Task DryIsASoundToo()
    {
        var past = new[] { Band(), Band() };
        foreach (var p in past) p.VocalEffects = false;
        var song = await Booth(Know(past)).StartSongAsync("Dry", "", Genre.Rnb, Dm, 74);
        Assert.False(song.VocalEffects);
    }

    // ---------- guided steps ----------

    async Task<Song> Captured(Producer p, double bpm = 74)
    {
        var s = p.StartGuided("Take", "", Genre.Rnb, GuideSource.Raw);
        var f = p.NextTakeFile(s);
        WavFile.Write(f, GuideTests.Melody(bpm), 16);
        p.AddTake(s, f);
        await p.FinishCaptureAsync(s);
        return s;
    }

    [Fact]
    public async Task GuidedPicksFollowTheSinger()
    {
        var p = Booth(Know(Guided(), Guided(), Guided()));
        var s = await Captured(p);
        var cleanup = Assert.Single(p.GuideOptions(s, GuideStep.Cleanup), o => o.Pick);
        Assert.Equal("level", cleanup.Id);
        Assert.True(cleanup.Usual);
        Assert.Contains("your last 3 songs", cleanup.Detail);
        Assert.Equal("tucked", Assert.Single(p.GuideOptions(s, GuideStep.Mix), o => o.Pick).Id);
        var sound = Assert.Single(p.GuideOptions(s, GuideStep.Sound), o => o.Pick);
        p.GuideApply(s, GuideStep.Sound, sound.Id);
        Assert.Equal(Mine.Tone, s.Vocal.Tone, 3);
        // Still listed when Booth no longer remembers it.
        p.Memory = null;
        Assert.Contains(p.GuideOptions(s, GuideStep.Sound), o => o.Id == sound.Id);
    }

    [Fact]
    public async Task DoesTheUsualStepsWithoutRenderingAndStopsBeforeMastering()
    {
        var engine = new FakeEngine();
        var p = Booth(Know(Guided(), Guided(), Guided()), engine);
        var s = await Captured(p);
        var plan = p.UsualSteps(s);
        Assert.Equal([GuideStep.Cleanup, GuideStep.Sound, GuideStep.Tempo, GuideStep.Chords, GuideStep.Band, GuideStep.Mix], plan.Select(x => x.Step));
        Assert.True(await p.DoUsualAsync(s));
        Assert.Equal(0, engine.Renders);
        Assert.Equal(GuideStep.Master, s.Guide!.Step);
        Assert.False(s.Guide.Finished);
        Assert.Equal("level", s.VocalCleanup);
        Assert.EndsWith(":rich", s.Guide.Applied[GuideStep.Chords]);
        Assert.Equal(Genre.Rnb, s.Arrangement.Genre);
        Assert.All(new[] { GuideStep.Cleanup, GuideStep.Sound, GuideStep.Tempo, GuideStep.Chords, GuideStep.Band, GuideStep.Mix }, st => Assert.Equal(GuideMark.Accepted, s.Guide.Mark(st)));
        Assert.Empty(p.UsualSteps(s));   // nothing left to do
        await p.GuideAcceptAsync(s, "gentle");
        Assert.True(s.Guide.Finished);
    }

    [Fact]
    public async Task SkipsWhatTheSingerSkips()
    {
        var p = Booth(Know(Guided(cleanup: "skip"), Guided(cleanup: "skip")));
        var s = await Captured(p);
        await p.DoUsualAsync(s);
        Assert.Equal(GuideMark.Skipped, s.Guide!.Mark(GuideStep.Cleanup));
        Assert.Equal(GuideMark.Accepted, s.Guide.Mark(GuideStep.Mix));
    }

    [Fact]
    public async Task OffersNoShortcutWithoutHabits()
    {
        var p = Booth(new BoothMemory());
        Assert.Empty(p.UsualSteps(await Captured(p)));
        // Knows the vocal sound but not the band: it stops there and the singer goes on.
        var q = Booth(Know(Band(), Band()));
        Assert.Equal(GuideStep.Chords, q.UsualSteps(await Captured(q))[^1].Step);
    }

    [Fact]
    public void PastTemposSettleHalfOrDoubleTime()
    {
        var slow = Know(Band(bpm: 72), Band(bpm: 75), Band(bpm: 78)).TasteFor();
        Assert.Equal(76, slow.SettleTempo([152, 76]));
        Assert.Null(slow.SettleTempo([76, 152]));    // already the first choice
        Assert.Null(slow.SettleTempo([100, 66]));    // not half or double: what Booth heard stands
        Assert.Null(slow.SettleTempo([200, 100]));   // neither is close
        Assert.Null(Know(Band(bpm: 75), Band(bpm: 75)).TasteFor().SettleTempo([150, 75]));
    }

    [Fact]
    public async Task AFinishedGuidedSongIsRemembered()
    {
        var p = Booth(null);
        var s = await Captured(p);
        while (!s.Guide!.Finished) await p.GuideAcceptAsync(s, p.GuideOptions(s, s.Guide.Step).First(o => o.Pick).Id);
        var f = SongFacts.Of(Library.Load(p.LibraryRoot).Single())!;
        Assert.Equal(("raw", Genre.Rnb, 3.0), (f.Mode, f.Genre, f.Weight));
        Assert.Equal("follow", f.Answers[GuideStep.Chords]);
        Assert.Equal("forward", f.Answers[GuideStep.Mix]);
        Assert.NotNull(f.Key);
    }

    // ---------- the three ideas ----------

    static IdeaInput Input(IdeaTaste? taste)
    {
        var a = Arrangement.For(Genre.Lofi, new MusicalKey(9, true), 92);
        var chords = Enum.GetValues<ChordFinder.Style>().ToDictionary(s => s, s => Enumerable.Repeat(new Chord((int)s, Quality.Min), a.TotalBars).ToList());
        var traits = new VocalTraits { LowNote = 55, MidNote = 60, HighNote = 69, NotesPerSecond = 2, LongNotes = 0.3, DynamicsDb = 8, BeatStrength = 0.5 };
        return new IdeaInput(traits, a, chords, chords.ToDictionary(c => c.Key, _ => 0.8), [], false, taste);
    }

    [Fact]
    public void PastSongsMoveTheClosestIdeaButNotAnAnswer()
    {
        var before = IdeaRecommender.Three(Input(null), new IdeaChoices());
        const Genre other = Genre.Rnb;   // suits this tempo as well as what Booth picks without a memory
        Assert.NotEqual(other, before[0].Spec.Genre);
        var taste = Know(Enumerable.Range(0, 6).Select(_ => Band(other)).ToArray()).TasteFor().ForIdeas();
        var after = IdeaRecommender.Three(Input(taste), new IdeaChoices());
        Assert.Equal(other, after[0].Spec.Genre);
        Assert.Contains("Like your past songs", after[0].Why);
        // A habit doesn't push a vocal into a genre its tempo doesn't suit.
        var ballads = Know(Enumerable.Range(0, 6).Select(_ => Band(Genre.Ballad)).ToArray()).TasteFor().ForIdeas();
        Assert.Equal(before[0].Spec.Genre, IdeaRecommender.Three(Input(ballads), new IdeaChoices())[0].Spec.Genre);
        Assert.NotEqual(other, after[2].Spec.Genre);   // the surprise stays one
        Assert.Equal(Genre.Afrobeats, IdeaRecommender.Three(Input(taste), new IdeaChoices { Genre = Genre.Afrobeats })[0].Spec.Genre);
    }

    [Fact]
    public void IdeasStartFromTheUsualAnswersUnlocked()
    {
        var p = Booth(Know(Enumerable.Range(0, 4).Select(_ => Band(vibe: "sad and lonely")).ToArray()));
        var s = p.StartIdeas("");
        Assert.Equal((Mood.Sad, Genre.Rnb), (s.Ideas!.Choices.Mood, s.Ideas.Choices.Genre));
        Assert.Empty(s.Ideas.Choices.Locked);
        var why = IdeaRecommender.Three(Input(p.TasteFor(s).ForIdeas(s.Ideas.Usual)), s.Ideas.Choices)[0].Why;
        Assert.Contains("Like your past songs: sad", why);
        Assert.DoesNotContain("What you asked for", why);
        Assert.Null(p.StartIdeas("", fresh: true).Ideas!.Usual);
    }

    // ---------- the voice ----------

    [Fact]
    public async Task RemembersTheRangeOverThreeSongs()
    {
        var p = Booth(null);
        var heard = await Captured(p);
        var v = Producer.HearVoice(heard, heard.CurrentTake!.File!)!;
        Assert.InRange(v.Low, 55, 59);
        Assert.InRange(v.High, 62, 66);
        var songs = new[] { Band(), Band(), Band() };
        var m = new BoothMemory();
        m.Voices[songs[0].Id] = v;
        m.Voices[songs[1].Id] = v with { Low = 53 };
        m.Learn(songs);
        Assert.Null(m.TasteFor().Range);
        m.Voices[songs[2].Id] = v with { High = 70 };
        m.Learn(songs);
        Assert.Equal(new VoiceRange(53, 70), m.TasteFor().Range!.Value);
    }

    // ---------- privacy ----------

    [Fact]
    public void ACloudAiOnlyGetsHabitsWhenAllowedAndNeverTheVoice()
    {
        var songs = new[] { Band(), Band(), Band() };
        var m = new BoothMemory();
        foreach (var s in songs) m.Voices[s.Id] = new VoiceFacts("Take 1.wav", 50, 70, 2, 0.7, 8, 0.8);
        m.Learn(songs);
        var p = Booth(m);
        var song = Band();
        Assert.Null(p.HabitsFor(song, cloud: true));
        Assert.Contains("a bright tone", p.HabitsFor(song, cloud: false));
        var (low, _) = BoothAgent.Estimate(p, song, "warmer please");
        m.ShareWithCloud = true;
        var notes = p.HabitsFor(song, cloud: true)!;
        Assert.Contains("usual genre: R&B", notes);
        Assert.DoesNotContain("tone,", notes);
        Assert.DoesNotContain("voice:", notes);
        Assert.True(notes.Length < 700, notes);
        Assert.True(BoothAgent.Estimate(p, song, "warmer please").Low > low);   // the budget sees it
        Assert.Contains("<singer_habits", BoothAgent.FirstMessage(song, "warmer", notes));
        Assert.DoesNotContain("singer_habits", BoothAgent.FirstMessage(song, "warmer"));
    }

    [Fact]
    public void SwitchesForgettingAndSavingWork()
    {
        var file = Path.Combine(root, "memory.json");
        var songs = new[] { Band(), Band(), Band() };
        var m = BoothMemory.Load(file);
        m.Off.Add(TasteField.Key);
        m.Voices[songs[0].Id] = new VoiceFacts("Take 1.wav", 50, 70, 2, 0.7, 8, null);
        m.Save();
        m = BoothMemory.Load(file);
        m.Learn(songs);
        Assert.Null(m.TasteFor().Key);
        Assert.NotNull(m.Everything.Key);   // the page still shows it, switched off
        Assert.NotNull(m.TasteFor().Genre);
        Assert.Single(m.Voices);

        m.SetIgnored(songs[0], true);
        m.SetIgnored(songs[1], true);
        m.Learn(songs);
        Assert.Null(m.TasteFor().Genre);
        m.SetIgnored(songs[1], false);
        m.Learn(songs);
        Assert.NotNull(m.TasteFor().Genre);

        m.Forget(songs);
        m = BoothMemory.Load(file);
        m.Learn([.. songs, Band()]);
        Assert.Single(m.Facts);
        Assert.Empty(m.Voices);

        File.WriteAllText(file, "{ not json");
        Assert.False(BoothMemory.Load(file).On);   // damaged: stays quiet
    }

    [Fact]
    public void ASongIsNotItsOwnEvidence()
    {
        var a = Band();
        var b = Band();
        var m = Know(a, b);
        Assert.NotNull(m.TasteFor().Genre);
        Assert.Null(m.TasteFor(a).Genre);
    }
}
