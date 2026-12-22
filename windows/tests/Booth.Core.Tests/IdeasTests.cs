using System.Text.Json;
using Booth.Core.Audio;
using Booth.Core.Engine;
using Booth.Core.FLStudio;
using Booth.Core.Ideas;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.Tests;

/// Sung notes made up for tests: (MIDI note, beats, loudness); note 0 is a breath.
static class Sung
{
    public static AudioBuffer Take(IEnumerable<(int Note, double Beats, double Amp)> notes, double bpm, double lead = 1.0, int rate = 32000, double noise = 0.0005, Func<int, double>? late = null)
    {
        var beat = 60 / bpm;
        var list = notes.ToList();
        var x = new float[(int)((lead + list.Sum(n => n.Beats) * beat + 1.5) * rate)];
        var rnd = new Random(1);
        for (var i = 0; i < x.Length; i++) x[i] = (float)((rnd.NextDouble() * 2 - 1) * noise);
        double t = lead;
        for (var k = 0; k < list.Count; k++)
        {
            var (note, beats, amp) = list[k];
            var len = beats * beat;
            if (note > 0)
            {
                var hz = 440 * Math.Pow(2, (note - 69) / 12.0);
                var s0 = (int)((t + (late?.Invoke(k) ?? 0)) * rate);
                var n = (int)(len * 0.9 * rate);
                for (var i = 0; i < n && s0 + i < x.Length; i++)
                {
                    var env = Math.Min(1, i / (rate * 0.012)) * Math.Min(1, (n - i) / (rate * 0.03));
                    var ph = 2 * Math.PI * hz * i / rate;
                    x[s0 + i] += (float)(amp * env * (Math.Sin(ph) + 0.4 * Math.Sin(2 * ph) + 0.15 * Math.Sin(3 * ph)) / 1.6);
                }
            }
            t += len;
        }
        return new AudioBuffer(rate, [x]);
    }

    // Four bars each, in A minor: the verse low and soft, the chorus higher and louder.
    static readonly int[] VerseA = [57, 57, 60, 59, 57, 60, 62, 60, 59, 59, 60, 62, 60, 59, 57, 0];
    static readonly int[] VerseB = [60, 62, 64, 62, 60, 57, 55, 57, 60, 59, 57, 55, 57, 57, 57, 0];
    static readonly int[] VerseC = [62, 60, 57, 55, 60, 64, 62, 60, 57, 59, 62, 64, 59, 60, 55, 0];
    static readonly int[] VerseD = [55, 59, 62, 59, 64, 60, 57, 62, 55, 57, 64, 60, 62, 55, 57, 0];
    static readonly int[] Hook = [69, 67, 64, 67, 69, 72, 71, 69, 67, 65, 64, 65, 67, 69, 69, 0];

    static IEnumerable<(int, double, double)> Part(int[] notes, double amp) => notes.Select(n => (n, 1.0, amp));

    /// 24 sung bars: verse (8), chorus (4), verse (8), chorus (4).
    public static AudioBuffer Song(double bpm = 96) => Take(
        [.. Part(VerseA, 0.25), .. Part(VerseB, 0.25), .. Part(Hook, 0.6), .. Part(VerseC, 0.25), .. Part(VerseD, 0.25), .. Part(Hook, 0.6)], bpm);

    public static VocalAnalysis Hear(AudioBuffer b) => VocalAnalyzer.Analyze(VocalAnalyzer.ToAnalysisRate(b));
}

public class VocalTraitsTests
{
    [Fact]
    public void HearsLinesRangeAndPace()
    {
        var b = Sung.Song();
        var t = VocalTraitsAnalyzer.Measure(Sung.Hear(b), b);
        Assert.InRange(t.Phrases.Count, 5, 7);   // a breath every four bars
        Assert.InRange(t.LowNote, 54, 58);
        Assert.InRange(t.HighNote, 68, 73);
        Assert.InRange(t.NotesPerSecond, 1.2, 2.4);   // one a beat at 96 BPM
        Assert.True(t.DynamicsDb > 5, $"{t.DynamicsDb}");
        Assert.False(t.Noisy);
        Assert.False(t.FreeTime, $"beat {t.BeatStrength:0.00}");
    }

    [Fact]
    public void TellsLongNotesFromBusyOnes()
    {
        var slow = Sung.Take(Enumerable.Range(0, 24).Select(i => (new[] { 57, 60, 64, 62 }[i % 4], 4.0, 0.5)), 90);
        var busy = Sung.Take(Enumerable.Range(0, 160).Select(i => (new[] { 57, 60, 64, 62 }[i % 4], 0.5, 0.5)), 110);
        var ts = VocalTraitsAnalyzer.Measure(Sung.Hear(slow));
        var tb = VocalTraitsAnalyzer.Measure(Sung.Hear(busy));
        Assert.True(ts.LongNotes > 0.8, $"{ts.LongNotes}");
        Assert.True(tb.LongNotes < 0.1, $"{tb.LongNotes}");
        Assert.True(tb.NotesPerSecond > 2.5 * ts.NotesPerSecond);
        Assert.Null(ts.Brightness);   // the analysis audio alone can't tell
    }

    [Fact]
    public void KnowsWhenThereIsNoBeat()
    {
        var rnd = new Random(7);
        var free = Sung.Take(Enumerable.Range(0, 60).Select(i => (new[] { 57, 60, 64, 62, 59 }[i % 5], 0.4 + rnd.NextDouble() * 2.6, 0.5)), 90);
        var human = Sung.Take(Enumerable.Range(0, 100).Select(i => (new[] { 57, 60, 64, 62, 59 }[i % 5], 1.0, 0.5)), 90, late: k => new Random(k).NextDouble() * 0.05);
        var f = VocalTraitsAnalyzer.Measure(Sung.Hear(free));
        var h = VocalTraitsAnalyzer.Measure(Sung.Hear(human));
        Assert.True(f.FreeTime, $"free {f.BeatStrength:0.00}");
        Assert.False(h.FreeTime, $"human {h.BeatStrength:0.00}");
    }

    [Fact]
    public void HearsBrightnessAndNoise()
    {
        var notes = Enumerable.Range(0, 24).Select(i => (i % 4 == 3 ? 0 : 57 + i % 3, 1.0, 0.4)).ToList();
        var clean = Sung.Take(notes, 80);
        var noisy = Sung.Take(notes, 80, noise: 0.08);
        var dark = new AudioBuffer(clean.SampleRate, [(float[])clean.Channels[0].Clone()]);
        Biquad.LowPass(clean.SampleRate, 400).Process(dark.Channels[0]);
        var c = VocalTraitsAnalyzer.Measure(Sung.Hear(clean), clean);
        Assert.True(VocalTraitsAnalyzer.Measure(Sung.Hear(noisy), noisy).Noisy);
        Assert.False(c.Noisy);
        Assert.True(VocalTraitsAnalyzer.Measure(Sung.Hear(dark), dark).Brightness <= c.Brightness);
    }

    [Fact]
    public void SilenceHasNoTraits() => Assert.Empty(VocalTraitsAnalyzer.Measure(Sung.Hear(AudioBuffer.Silence(32000, 1, 64000))).Phrases);

    [Fact]
    public void FindsTheChorusThatComesBack()
    {
        var a = Sung.Hear(Sung.Song());
        // The first note starts at 1.0 s; put it on bar 2.
        var r = VocalParts.Find(a, 2.5, 1.5, 1, 25);
        Assert.True(r.Found);
        Assert.Equal(["Intro", "Verse", "Chorus", "Verse 2", "Chorus 2", "Outro"], r.Sections.Select(s => s.Name));
        Assert.Equal([1, 2, 10, 14, 22, 26], r.Sections.Select(s => s.StartBar));

        // The audition runs from the verse into a chorus.
        var (start, length) = VocalParts.Strongest(a, r.Sections, 2.5, 1.5);
        Assert.InRange(length, 22, 26);
        Assert.Contains(r.Sections, s => s.Kind == SectionKind.Chorus && (s.StartBar - 1) * 2.5 > start && (s.StartBar - 1) * 2.5 < start + length * 0.7);
    }

    [Fact]
    public void WithoutARepeatedTuneFallsBackToBlocks()
    {
        var rnd = new Random(3);
        var a = Sung.Hear(Sung.Take(Enumerable.Range(0, 96).Select(_ => (55 + rnd.Next(15), 1.0, 0.4)), 96));
        var r = VocalParts.Find(a, 2.5, 1.5, 1, 25);
        Assert.False(r.Found);
        Assert.Equal(VocalForm.Sections(1, 25), r.Sections);
    }
}

public class LoudnessTests
{
    static AudioBuffer Tone(double hz, double peakDb, int channels = 2)
    {
        var x = Enumerable.Range(0, 48000 * 4).Select(i => (float)(Math.Pow(10, peakDb / 20) * Math.Sin(2 * Math.PI * hz * i / 48000))).ToArray();
        return new AudioBuffer(48000, Enumerable.Range(0, channels).Select(_ => (float[])x.Clone()).ToArray());
    }

    /// The reference signals of EBU Tech 3341: a stereo 1 kHz tone at -23 dBFS measures -23 LUFS.
    [Theory]
    [InlineData(-23)]
    [InlineData(-33)]
    public void MeasuresTheReferenceTone(double db) => Assert.Equal(db, Loudness.Integrated(Tone(1000, db)), 0.15);

    [Fact]
    public void MatchesClipsWithoutClipping()
    {
        var clips = new[] { Tone(200, -20), Tone(1000, -6), Tone(3000, -12) };
        clips[0].Channels[0][5000] = 0.5f;   // one loud peak limits how far this clip can go
        var at = Loudness.Match(clips);
        Assert.All(clips, c => Assert.Equal(at, Loudness.Integrated(c), 0.2));
        Assert.All(clips, c => Assert.True(c.Peak() <= 0.892f, $"{c.Peak()}"));
    }

    [Fact]
    public void SilenceIsLeftAlone()
    {
        var s = AudioBuffer.Silence(48000, 2, 96000);
        Assert.Equal(Loudness.Silence, Loudness.Match([s]));
        Assert.Equal(0, s.Peak());
    }
}

public class IdeaRecommenderTests
{
    static readonly MusicalKey Am = new(9, true);

    static IdeaInput Input(bool freeTime = false, double bpm = 92, bool sounds = true, VocalTraits? traits = null)
    {
        var a = Sung.Hear(Sung.Song());
        var song = Arrangement.For(Genre.Lofi, Am, (int)bpm) with { Tempo = bpm, Sections = VocalForm.Sections(1, 25) };
        var profiles = ChordFinder.BarProfiles(a, song.TotalBars, i => i * 2.5 - 1.5, 2.5);
        var chords = Enum.GetValues<ChordFinder.Style>().ToDictionary(s => s, s => ChordFinder.Chords(profiles, Am, s));
        var fit = chords.ToDictionary(c => c.Key, c => profiles.Zip(c.Value).Where(x => x.First.Sum() > 0).Average(x => ChordFinder.Fit(x.First, x.Second, Am)));
        return new IdeaInput(traits ?? VocalTraitsAnalyzer.Measure(a), song, chords, fit, sounds ? FlSounds.All : [], freeTime);
    }

    static readonly Lazy<IdeaInput> Shared = new(() => Input());

    static IEnumerable<IdeaChoices> EveryChoice()
    {
        foreach (var m in Enum.GetValues<Mood>())
            foreach (var t in Enum.GetValues<Production>())
                foreach (var f in Enum.GetValues<Feel>())
                    foreach (var g in GenreInfo.All)
                        yield return new IdeaChoices { Mood = m, Type = t, Style = f, Genre = g, Ambience = Ambience.WarmRoom };
    }

    [Fact]
    public void EveryChoiceGivesThreeIdeasThatDiffer()
    {
        var input = Shared.Value;
        foreach (var c in EveryChoice())
        {
            var ideas = IdeaRecommender.Three(input, c);
            Assert.Equal([IdeaRole.Closest, IdeaRole.DifferentFeel, IdeaRole.Surprise], ideas.Select(i => i.Role));
            Assert.Equal(3, ideas.Select(i => i.Title).Distinct().Count());
            // The closest match keeps everything asked for.
            var s = ideas[0].Spec;
            Assert.Equal((c.Mood, c.Type, c.Genre, c.Ambience), ((Mood?)s.Mood, (Production?)s.Type, (Genre?)s.Genre, (Ambience?)s.Ambience));
            Assert.Equal(c.Style, IdeaRules.FeelOf(s.Groove));
            // The second stays in the genre and the third leaves it.
            Assert.Equal(c.Genre, ideas[1].Spec.Genre);
            Assert.Equal(3, ideas.Select(i => IdeaRules.FeelOf(i.Spec.Groove)).Distinct().Count());
            Assert.NotEqual(c.Genre, ideas[2].Spec.Genre);
            Assert.All(ideas, i => Assert.Equal(c.Mood, i.Spec.Mood));
            for (var i = 0; i < 3; i++)
                for (var j = 0; j < i; j++)
                    Assert.True(IdeaRecommender.Differences(ideas[i].Spec, ideas[j].Spec, input).Count >= 2, $"{c}: {ideas[i].Spec.Signature} vs {ideas[j].Spec.Signature}");
        }
    }

    [Fact]
    public void LocksHoldForAllThree()
    {
        var input = Shared.Value;
        IdeaField[] all = Enum.GetValues<IdeaField>();
        foreach (var c in EveryChoice().Where((_, i) => i % 7 == 0))
            foreach (var locked in new List<IdeaField>[] { [IdeaField.Genre], [IdeaField.Style], [IdeaField.Type], [IdeaField.Genre, IdeaField.Type], [.. all] })
            {
                var ideas = IdeaRecommender.Three(input, c with { Locked = locked });
                Assert.Equal(3, ideas.Count);
                Assert.Equal(3, ideas.Select(i => i.Spec.Signature).Distinct().Count());
                foreach (var i in ideas)
                {
                    if (locked.Contains(IdeaField.Genre)) Assert.Equal(c.Genre, i.Spec.Genre);
                    if (locked.Contains(IdeaField.Type)) Assert.Equal(c.Type, i.Spec.Type);
                    if (locked.Contains(IdeaField.Style)) Assert.Equal(c.Style, IdeaRules.FeelOf(i.Spec.Groove));
                }
            }
    }

    [Fact]
    public void SameVocalAndChoicesGiveTheSameIdeas()
    {
        var c = new IdeaChoices { Mood = Mood.Sad, Genre = Genre.Ballad };
        string Json() => JsonSerializer.Serialize(IdeaRecommender.Three(Input(), c), Library.Json);
        Assert.Equal(Json(), Json());
    }

    [Fact]
    public void AskingAgainBringsNewIdeas()
    {
        var c = new IdeaChoices { Mood = Mood.Romantic, Genre = Genre.Rnb };
        var shown = new List<string>();
        for (var round = 0; round < 6; round++)
        {
            var ideas = IdeaRecommender.Three(Shared.Value, c, shown);
            Assert.All(ideas, i => Assert.DoesNotContain(i.Spec.Signature, shown));
            shown.AddRange(ideas.Select(i => i.Spec.Signature));
        }
    }

    [Fact]
    public void MoreLikeThisStaysClose()
    {
        var c = new IdeaChoices { Mood = Mood.Happy };
        var like = IdeaRecommender.Three(Shared.Value, c)[0];
        var near = IdeaRecommender.MoreLike(Shared.Value, c, like.Spec, [like.Spec.Signature]);
        Assert.Equal(3, near.Count);
        Assert.All(near, i => { Assert.Equal(like.Spec.Genre, i.Spec.Genre); Assert.Equal(IdeaRole.Variation, i.Role); });
        Assert.Equal(3, near.Select(i => i.Title).Distinct().Count());
        Assert.DoesNotContain(like.Spec.Signature, near.Select(i => i.Spec.Signature));
    }

    [Fact]
    public void FreeTimeVocalsGetNoDrums()
    {
        var input = Input(freeTime: true);
        foreach (var c in EveryChoice().Where((_, i) => i % 5 == 0))
        {
            var ideas = IdeaRecommender.Three(input, c);
            Assert.Equal(3, ideas.Count);
            Assert.All(ideas, i =>
            {
                Assert.True(i.Lanes.First(l => l.Role == LaneRole.Drums).Muted);
                Assert.True(i.Arrangement.HeldKeys);
                Assert.Contains("free time", i.Why);
            });
        }
    }

    [Fact]
    public void WorksWithoutAnyListedSounds()
    {
        var input = Input(sounds: false);
        foreach (var c in EveryChoice().Where((_, i) => i % 5 == 0)) Assert.Equal(3, IdeaRecommender.Three(input, c).Count);
    }

    [Fact]
    public void GenresGetDifferentKeyboards()
    {
        // The point of the sound list: without it nearly every genre plays the same piano.
        var keys = GenreInfo.All.Select(g => IdeaRecommender.Three(Shared.Value, new IdeaChoices { Genre = g })[0].Lanes.First(l => l.Role == LaneRole.Keys).PluginId).Distinct();
        Assert.True(keys.Count() >= 3, string.Join(", ", keys));
    }

    [Fact]
    public void EveryGenreHasAGrooveForEveryFeel()
    {
        foreach (var g in GenreInfo.All)
        {
            var grooves = IdeaRules.Grooves(g);
            Assert.Contains(g.DefaultDrums(), grooves);
            Assert.Equal(Enum.GetValues<Feel>().Order(), grooves.Select(d => IdeaRules.FeelOf(d)!.Value).Distinct().Order());
            Assert.NotEqual(g.DefaultKit(), IdeaRules.OtherKit(g));
            Assert.DoesNotContain(g, GenreFit.Neighbours(g));
            // Its own keyboard, bass and strings, not only borrowed ones.
            foreach (var role in new[] { LaneRole.Keys, LaneRole.Bass, LaneRole.Pad })
                Assert.Contains(FlSounds.All, s => s.Role == role && s.Suits.Contains(g));
        }
    }

    [Fact]
    public void AskingOnlyForAGenreGivesItsOwnDrums()
    {
        foreach (var g in GenreInfo.All)
            foreach (var bpm in new[] { 92, 122 })
            {
                var input = Shared.Value with { Song = Shared.Value.Song with { Bpm = bpm, Tempo = bpm } };
                Assert.Equal(g.DefaultDrums(), IdeaRecommender.Three(input, new IdeaChoices { Genre = g })[0].Spec.Groove);
            }
    }

    [Fact]
    public void TheNewGenresReachTheThirdIdea()
    {
        var thirds = EveryChoice().Select(c => IdeaRecommender.Three(Shared.Value, c)[2].Spec.Genre).ToHashSet();
        foreach (var g in new[] { Genre.Jazz, Genre.Funk, Genre.Rock, Genre.House }) Assert.Contains(g, thirds);

        // House needs a dance tempo: at 122 BPM it is an ordinary third idea for an Afrobeats singer.
        var fast = Shared.Value with { Song = Shared.Value.Song with { Bpm = 122, Tempo = 122 } };
        Assert.Contains(EveryChoice().Where(c => c.Genre == Genre.Afrobeats), c => IdeaRecommender.Three(fast, c)[2].Spec.Genre == Genre.House);
    }

    [Fact]
    public void KeysStayOutOfTheSingersRange()
    {
        foreach (var mid in Enumerable.Range(48, 28)) Assert.True(Math.Abs(IdeaRules.KeysLow(mid) + 7 - mid) >= 6);
    }

    [Fact]
    public void CinematicIdeasPlayStringsThroughout()
    {
        var idea = IdeaRecommender.Three(Shared.Value, new IdeaChoices { Type = Production.Cinematic })[0];
        var pad = Arranger.Pad(idea.Arrangement);
        Assert.Contains(pad, n => Arranger.SectionAt(n.Bar, idea.Arrangement).Kind == SectionKind.Verse);
        Assert.DoesNotContain(pad, n => Arranger.SectionAt(n.Bar, idea.Arrangement).Kind == SectionKind.Intro);
        Assert.All(Arranger.Keys(idea.Arrangement), n => Assert.True(n.Length > 3));
    }
}

public sealed class IdeasProducerTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "booth-ideas-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(root, true); } catch { } }

    /// Renders a tone whose level depends on the job, or fails on request.
    sealed class IdeasEngine : IStudioEngine
    {
        public string Id => "fake";
        public string DisplayName => "Fake DAW";
        public EngineFeatures Features { get; } = new(false, false, true, "");
        public List<SongMix> Clips = [];
        public int Renders;
        public bool Fail;
        public bool ClipsKeepProject => true;
        public Task<EngineCheck> CheckAsync(CancellationToken ct = default) => Task.FromResult(new EngineCheck(true, "ok", []));
        public Task<string> SyncAsync(Song song, SongMix mix, IStepLog log, CancellationToken ct = default) => Task.FromResult(Path.Combine(song.Folder, "none"));
        static void Tone(string f, double amp) =>
            WavFile.Write(f, new AudioBuffer(44100, [Enumerable.Range(0, 88200).Select(i => (float)(amp * Math.Sin(i * 0.06))).ToArray()]), 16);
        public Task<string> RenderAsync(Song song, string outputWav, IStepLog log, CancellationToken ct = default)
        {
            if (Fail) throw new InvalidOperationException("FL Studio is open.");
            Renders++;
            Tone(outputWav, 0.3);
            return Task.FromResult(outputWav);
        }
        public Task<string> RenderClipAsync(Song song, SongMix mix, double start, double length, string outputWav, IStepLog log, CancellationToken ct = default)
        {
            if (Fail) throw new InvalidOperationException("FL Studio is open.");
            Clips.Add(mix);
            Tone(outputWav, 0.1 * Clips.Count);
            return Task.FromResult(outputWav);
        }
        public Task OpenInDawAsync(Song song, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyList<InstrumentChoice>> InstrumentsAsync(LaneRole role, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<InstrumentChoice>>([]);
        public Task<IReadOnlyList<IdeaSound>> IdeaSoundsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<IdeaSound>>(FlSounds.All);
    }

    async Task<(Producer, IdeasEngine, Song)> Listened()
    {
        var engine = new IdeasEngine();
        var p = new Producer(engine, root);
        var song = p.StartIdeas("");
        var take = p.NextTakeFile(song);
        WavFile.Write(take, Sung.Song(), 16);
        p.AddTake(song, take);
        await p.ListenForIdeasAsync(song);
        return (p, engine, song);
    }

    [Fact]
    public async Task FromVocalToThreeIdeasToASong()
    {
        var (p, engine, song) = await Listened();
        var state = song.Ideas!;
        Assert.NotNull(state.Traits);
        Assert.NotNull(state.Heard);
        Assert.False(state.GridFixed);
        Assert.NotEmpty(p.IdeaTempos(song));
        p.SetIdeaTempo(song, 96);
        Assert.True(state.PartsFound);
        Assert.Equal(96, song.Arrangement.ExactBpm);
        Assert.True(File.Exists(p.IdeaClickPreview(song)));

        var before = JsonSerializer.Serialize(song.Arrangement, Library.Json);
        var lanes = song.Lanes.Count;
        var ready = new List<int>();
        await p.MakeIdeasAsync(song, new IdeaChoices { Mood = Mood.Romantic }, ready: ready.Add);
        Assert.Equal([0, 1, 2, 3], ready);
        Assert.Equal(3, state.Ideas.Count);
        Assert.Equal(3, engine.Clips.Count);
        Assert.Equal(0, engine.Renders);   // nothing rendered in full until one is kept
        // Auditioning leaves the song alone, in memory and on disk.
        Assert.Equal(before, JsonSerializer.Serialize(song.Arrangement, Library.Json));
        Assert.Equal(lanes, song.Lanes.Count);
        Assert.Equal(before, JsonSerializer.Serialize(p.LoadSongs().Single().Arrangement, Library.Json));
        // The three play at the same loudness, though the engine made them quieter and louder.
        var lufs = state.Ideas.Select(i => Loudness.Integrated(WavFile.Read(i.Clip!))).ToList();
        Assert.True(lufs.Max() - lufs.Min() < 1, string.Join(", ", lufs));

        var pick = state.Ideas[2];
        await p.UseIdeaAsync(song, pick);
        Assert.Equal(1, engine.Renders);
        Assert.Equal(pick.Arrangement, song.Arrangement);
        Assert.Equal(pick.Id, state.Chosen);
        Assert.True(song.Guide!.Finished);
        Assert.True(song.BandReady);

        // Everything survives closing Booth.
        var back = p.LoadSongs().Single();
        Assert.Equal(3, back.Ideas!.Ideas.Count);
        Assert.Equal(pick.Arrangement, back.Arrangement);
        Assert.Equal(state.Traits!.NotesPerSecond, back.Ideas.Traits!.NotesPerSecond);
        // ...and more ideas can be made after a restart, when the pitch has to be measured again.
        await new Producer(engine, root).MakeIdeasAsync(back, back.Ideas.Choices, like: back.Ideas.Ideas[0]);
        Assert.All(back.Ideas.Ideas, i => Assert.Equal(IdeaRole.Variation, i.Role));
    }

    [Fact]
    public async Task GoingBackAVersionBringsItsInstrumentsBack()
    {
        var (p, _, song) = await Listened();
        await p.MakeIdeasAsync(song, new IdeaChoices { Type = Production.Cinematic, Genre = Genre.Ballad });
        var (one, two) = (song.Ideas!.Ideas[0], song.Ideas.Ideas[2]);
        await p.UseIdeaAsync(song, one);
        await p.UseIdeaAsync(song, two);
        Assert.NotEqual(one.Lanes.First(l => l.Role == LaneRole.Keys).PluginId, song.LaneFor(LaneRole.Keys)!.PluginId);
        await p.UndoAsync(song);
        foreach (var l in one.Lanes)
        {
            var now = song.LaneFor(l.Role)!;
            Assert.Equal((l.Sound, l.PluginId, l.LevelDb, l.Muted), (now.Sound, now.PluginId, now.LevelDb, now.Muted));
        }
    }

    [Fact]
    public async Task AFailedRenderChangesNothing()
    {
        var (p, engine, song) = await Listened();
        await p.MakeIdeasAsync(song, new IdeaChoices());
        var ids = song.Ideas!.Ideas.Select(i => i.Id).ToList();
        engine.Fail = true;
        var before = JsonSerializer.Serialize(song, Library.Json);
        await Assert.ThrowsAsync<InvalidOperationException>(() => p.UseIdeaAsync(song, song.Ideas.Ideas[0]));
        Assert.Equal(before, JsonSerializer.Serialize(song, Library.Json));
        await Assert.ThrowsAsync<InvalidOperationException>(() => p.MakeIdeasAsync(song, new IdeaChoices { Mood = Mood.Dark }));
        Assert.Equal(ids, song.Ideas.Ideas.Select(i => i.Id));
        Assert.Null(song.Ideas.Choices.Mood);
    }

    [Fact]
    public async Task ASongWithABandKeepsItsTempoKeyAndParts()
    {
        var engine = new IdeasEngine();
        var p = new Producer(engine, root);
        var song = await p.StartSongAsync("Band first", "", Genre.Rnb, new MusicalKey(9, true), 96);
        var take = p.NextTakeFile(song);
        WavFile.Write(take, Sung.Song(), 16);
        p.AddTake(song, take);
        await p.BuildBandAsync(song);
        var sections = song.Arrangement.Sections;
        await p.ListenForIdeasAsync(song);
        Assert.True(song.Ideas!.GridFixed);
        Assert.Empty(p.IdeaTempos(song));
        await p.MakeIdeasAsync(song, new IdeaChoices { Genre = Genre.Lofi });
        Assert.All(song.Ideas.Ideas, i => { Assert.Equal(96, i.Arrangement.ExactBpm); Assert.Equal(sections, i.Arrangement.Sections); Assert.Equal(song.Arrangement.Key, i.Arrangement.Key); });
        await p.UseIdeaAsync(song, song.Ideas.Ideas[0]);
        Assert.Equal(2, song.Versions.Count);
        Assert.Equal(0, song.VocalOffsetSeconds);
    }

    [Fact]
    public async Task NoSingingIsSaidPlainly()
    {
        var p = new Producer(new IdeasEngine(), root);
        var song = p.StartIdeas("Quiet");
        var take = p.NextTakeFile(song);
        WavFile.Write(take, AudioBuffer.Silence(44100, 1, 44100 * 5), 16);
        p.AddTake(song, take);
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => p.ListenForIdeasAsync(song));
        Assert.Contains("couldn't hear any singing", e.Message);
    }
}
