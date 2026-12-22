using System.Text.Json;
using Booth.Core;
using Booth.Core.Agent;
using Booth.Core.Audio;
using Booth.Core.Engine;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.Tests;

/// An engine that writes a placeholder project and "renders" silence of the song's length.
sealed class FakeEngine : IStudioEngine
{
    public string Id => "fake";
    public string DisplayName => "Fake DAW";
    public EngineFeatures Features { get; } = new(false, false, true, "");
    public int Syncs, Renders;
    public SongMix? LastMix;
    public Task<EngineCheck> CheckAsync(CancellationToken ct = default) => Task.FromResult(new EngineCheck(true, "ok", []));
    public Task<string> SyncAsync(Song song, SongMix mix, IStepLog log, CancellationToken ct = default)
    {
        Syncs++;
        LastMix = mix;
        var f = Path.Combine(song.Folder, "project.fake");
        File.WriteAllText(f, "x");
        return Task.FromResult(f);
    }
    public Task<string> RenderAsync(Song song, string outputWav, IStepLog log, CancellationToken ct = default)
    {
        Renders++;
        var b = AudioBuffer.Silence(44100, 2, (int)(44100 * Math.Max(1, song.Seconds)));
        b.Channels[0][100] = 0.5f;
        WavFile.Write(outputWav, b, 16);
        return Task.FromResult(outputWav);
    }
    public Task OpenInDawAsync(Song song, CancellationToken ct = default) => Task.CompletedTask;
    public Task<IReadOnlyList<InstrumentChoice>> InstrumentsAsync(LaneRole role, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<InstrumentChoice>>([new("Chillout/Piano", "Piano", "DirectWave")]);
}

/// The fake engine, but able to render just a part of the song (as FL Studio does), counted apart from full renders.
sealed class ClipEngine : IStudioEngine
{
    readonly FakeEngine inner = new();
    public int Renders => inner.Renders;
    public int Clips;
    public string Id => inner.Id;
    public string DisplayName => inner.DisplayName;
    public EngineFeatures Features => inner.Features;
    public Task<EngineCheck> CheckAsync(CancellationToken ct = default) => inner.CheckAsync(ct);
    public Task<string> SyncAsync(Song song, SongMix mix, IStepLog log, CancellationToken ct = default) => inner.SyncAsync(song, mix, log, ct);
    public Task<string> RenderAsync(Song song, string outputWav, IStepLog log, CancellationToken ct = default) => inner.RenderAsync(song, outputWav, log, ct);
    public Task<string> RenderClipAsync(Song song, SongMix mix, double startSeconds, double lengthSeconds, string outputWav, IStepLog log, CancellationToken ct = default)
    {
        Clips++;
        WavFile.Write(outputWav, AudioBuffer.Silence(44100, 2, (int)(44100 * lengthSeconds)), 16);
        return Task.FromResult(outputWav);
    }
    public Task OpenInDawAsync(Song song, CancellationToken ct = default) => Task.CompletedTask;
    public Task<IReadOnlyList<InstrumentChoice>> InstrumentsAsync(LaneRole role, CancellationToken ct = default) => inner.InstrumentsAsync(role, ct);
}

public class GuideTests
{
    /// A sung melody: one note per beat at `bpm`, notes of A minor, each note starting with a loud attack.
    public static AudioBuffer Melody(double bpm, double lead = 1.3, int beats = 48, int rate = 48000)
    {
        int[] notes = [57, 60, 64, 62, 60, 59, 57, 64];
        var beat = 60 / bpm;
        var n = (int)((lead + beats * beat + 1) * rate);
        var x = new float[n];
        for (var b = 0; b < beats; b++)
        {
            var hz = 440 * Math.Pow(2, (notes[b % notes.Length] - 69) / 12.0);
            var s0 = (int)((lead + b * beat) * rate);
            var len = (int)(beat * 0.85 * rate);
            for (var i = 0; i < len && s0 + i < n; i++)
            {
                var env = Math.Min(1, i / (rate * 0.01)) * Math.Exp(-i / (rate * 0.35));
                x[s0 + i] = (float)(0.6 * env * (Math.Sin(2 * Math.PI * hz * i / rate) + 0.3 * Math.Sin(4 * Math.PI * hz * i / rate)));
            }
        }
        return new AudioBuffer(rate, [x]);
    }

    [Fact]
    public void AnalyzerFindsTempoKeyAndVoice()
    {
        var a = VocalAnalyzer.Analyze(VocalAnalyzer.ToAnalysisRate(Melody(96)));
        Assert.NotEmpty(a.Tempos);
        Assert.Contains(a.Tempos, t => Math.Abs(t.Bpm - 96) < 2 || Math.Abs(t.Bpm - 192) < 3 || Math.Abs(t.Bpm - 48) < 2);
        Assert.InRange(a.VoiceStart, 1.1, 1.6);
        Assert.NotEmpty(a.Keys);
        var top = a.Keys.Take(2).Select(k => k.Key).ToList();
        Assert.True(top.Contains(new MusicalKey(9, true)) || top.Contains(new MusicalKey(0, false)), string.Join(",", top));
        Assert.True(a.InTune > 80, $"in tune {a.InTune}");
    }

    [Fact]
    public void PitchDetectorHearsA440()
    {
        var rate = 48000;
        var x = Enumerable.Range(0, 2048).Select(i => (float)Math.Sin(2 * Math.PI * 440 * i / rate)).ToArray();
        var f = PitchDetector.Frequency(x, rate);
        Assert.NotNull(f);
        Assert.InRange(f!.Value, 430, 450);
        Assert.True(PitchDetector.IsInKey(69, new MusicalKey(9, true)));
        Assert.False(PitchDetector.IsInKey(70, new MusicalKey(9, true)));
    }

    [Fact]
    public void ChordFinderFollowsTheMelody()
    {
        var key = new MusicalKey(9, true);
        // bar 1 sings A-C-E (Am), bar 2 sings F-A-C (F)
        var p1 = new double[12]; p1[9] = 1; p1[0] = 1; p1[4] = 1;
        var p2 = new double[12]; p2[5] = 1; p2[9] = 1; p2[0] = 1;
        var chords = ChordFinder.Chords([p1, p2], key, ChordFinder.Style.Follow);
        Assert.Equal(["Am", "F"], chords.Select(c => c.NameIn(key)));
        Assert.All(ChordFinder.Palette(key, ChordFinder.Style.Rich), c => Assert.True(c.Quality is Quality.Min7 or Quality.Maj7 or Quality.Dom7));
        Assert.Equal(4, ChordFinder.Palette(key, ChordFinder.Style.Simple).Count);
    }

    [Fact]
    public void VocalFormFoldsShortTails()
    {
        var s = VocalForm.Sections(2, 20);
        Assert.Equal("Intro", s[0].Name);
        Assert.Equal(2, s[0].Bars);
        Assert.Equal(["Intro", "Verse", "Chorus", "Outro"], s.Select(x => x.Name));
        Assert.Equal(10, s[2].Bars);   // bars 11..20: the 2-bar tail folds into the chorus
        Assert.Equal(s.Sum(x => x.Bars), s[^1].StartBar + 1);
    }

    [Fact]
    public void GuideStateRoundTripsThroughBoothJson()
    {
        var g = new GuideState { Source = GuideSource.OverSong, Step = GuideStep.Chords };
        g.Marks[GuideStep.Capture] = GuideMark.Accepted;
        g.Applied[GuideStep.Tempo] = "t:96.5";
        g.Analysis = new VocalAnalysis { Duration = 10, Tempos = [new(96.5, 0.2, 1)], Keys = [new(new MusicalKey(9, true), 0.8)], InTune = 90 };
        var json = JsonSerializer.Serialize(g, Library.Json);
        Assert.Contains("\"overSong\"", json, StringComparison.OrdinalIgnoreCase);
        var back = JsonSerializer.Deserialize<GuideState>(json, Library.Json)!;
        Assert.Equal(GuideStep.Chords, back.Step);
        Assert.Equal(GuideMark.Accepted, back.Mark(GuideStep.Capture));
        Assert.Equal("t:96.5", back.Applied[GuideStep.Tempo]);
        Assert.Equal(96.5, back.Analysis!.Tempos[0].Bpm);
    }

    [Fact]
    public async Task GuidedSessionRunsFromRawTakeToFinishedTrack()
    {
        var root = Path.Combine(Path.GetTempPath(), "booth-guide-" + Guid.NewGuid().ToString("N"));
        try
        {
            var engine = new FakeEngine();
            var p = new Producer(engine, root) { RenderPreviews = false };
            var song = p.StartGuided("Raw idea", "", Genre.Lofi, GuideSource.Raw);
            Assert.Equal(GuideStep.Capture, song.Guide!.Step);
            var take = p.NextTakeFile(song);
            WavFile.Write(take, Melody(96), 16);
            p.AddTake(song, take);

            await p.FinishCaptureAsync(song);
            Assert.Equal(GuideStep.Cleanup, song.Guide.Step);
            Assert.NotNull(song.Guide.Finding);

            // Vocal-only previews are mixed by Booth, without the engine.
            var cleanup = p.GuideOptions(song, GuideStep.Cleanup);
            var prev = await p.GuidePreviewAsync(song, cleanup.First(o => o.Pick).Id);
            Assert.True(File.Exists(prev));
            Assert.Equal(0, engine.Renders);
            await p.GuideAcceptAsync(song, cleanup.First(o => o.Pick).Id);
            Assert.Equal(GuideStep.Sound, song.Guide.Step);

            await p.GuideAcceptAsync(song, p.GuideOptions(song, GuideStep.Sound).First(o => o.Pick).Id);
            var tempo = p.GuideOptions(song, GuideStep.Tempo);
            Assert.NotEmpty(tempo);
            await p.GuidePreviewAsync(song, tempo[0].Id);
            await p.GuideAcceptAsync(song, tempo[0].Id);
            Assert.True(song.Arrangement.Tempo > 40);
            Assert.Equal("Intro", song.Arrangement.Sections[0].Name);
            Assert.True(song.VocalOffsetSeconds >= 0);
            Assert.True(song.LaneFor(LaneRole.Click)!.Muted);

            var chords = p.GuideOptions(song, GuideStep.Chords);
            Assert.True(chords.Count >= 3);
            Assert.Contains(" · ", chords[0].Detail);
            Assert.NotEmpty(p.SuggestedChords(song, new MusicalKey(9, true), ChordFinder.Style.Follow));
            await p.GuidePreviewAsync(song, chords[0].Id);   // keys need the engine
            Assert.Equal(1, engine.Renders);
            await p.GuideAcceptAsync(song, chords[0].Id);
            Assert.NotNull(song.Arrangement.CustomChords);

            await p.GuideAcceptAsync(song, p.GuideOptions(song, GuideStep.Band).First(o => o.Pick).Id);
            Assert.True(song.BandBuilt);
            Assert.Empty(song.Versions);   // no full-song render while trying things
            Assert.NotNull(song.LaneFor(LaneRole.Drums));

            await p.GuideAcceptAsync(song, "forward");
            await p.GuideAcceptAsync(song, "gentle");
            Assert.True(song.Guide.Finished);
            Assert.True(song.Mastered);
            Assert.Single(song.Versions);
            Assert.Single(Directory.GetFiles(Path.Combine(song.Folder, "Exports")));
            Assert.Equal(song.VocalOffsetSeconds, engine.LastMix!.VocalOffsetSeconds);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task StepsCanBeRedoneInAnyOrderAndOnlyTheEndRendersTheWholeSong()
    {
        var root = Path.Combine(Path.GetTempPath(), "booth-guide-" + Guid.NewGuid().ToString("N"));
        try
        {
            var engine = new ClipEngine();
            var p = new Producer(engine, root) { RenderPreviews = true };
            var song = p.StartGuided("Back and forth", "", Genre.Lofi, GuideSource.File);
            var take = p.NextTakeFile(song);
            WavFile.Write(take, Melody(96), 16);
            p.AddTake(song, take, "memo.wav");
            Assert.False(Producer.CanVisit(song, GuideStep.Sound));   // nothing before the take is in
            await p.FinishCaptureAsync(song);
            Assert.False(Producer.CanVisit(song, GuideStep.Chords));   // chords need a tempo
            await p.GuideAcceptAsync(song, "rumble");
            await p.GuideAcceptAsync(song, "Warm");
            var tempo = p.GuideOptions(song, GuideStep.Tempo);
            await p.GuideAcceptAsync(song, tempo[0].Id);
            var chords = p.GuideOptions(song, GuideStep.Chords);
            await p.GuideAcceptAsync(song, chords[0].Id);
            await p.GuidePreviewAsync(song, "g:Lofi");
            await p.GuidePreviewAsync(song, "g:Lofi");
            Assert.Equal(2, engine.Clips);
            Assert.Equal(0, engine.Renders);   // previews only render their few bars
            await p.GuideAcceptAsync(song, "g:Lofi");
            Assert.Equal(GuideStep.Mix, song.Guide!.Step);

            // Back to the vocal sound, after the band: keeping it goes on to the step still to do (mix), not to tempo.
            Assert.True(p.GuideGoTo(song, GuideStep.Sound));
            await p.GuideAcceptAsync(song, "Radio");
            Assert.Equal("Radio", song.Vocal.Name);
            Assert.Equal(GuideStep.Mix, song.Guide.Step);
            await p.GuideAcceptAsync(song, "balanced");
            Assert.Equal(GuideStep.Master, song.Guide.Step);

            // Back to the tempo once everything is done: the chords are picked again on the new grid, then on to master.
            Assert.True(p.GuideGoTo(song, GuideStep.Tempo));
            var other = p.GuideOptions(song, GuideStep.Tempo).Last().Id;
            await p.GuideAcceptAsync(song, other);
            Assert.Equal(other, song.Guide.Applied[GuideStep.Tempo]);
            Assert.Equal(chords[0].Id, song.Guide.Applied[GuideStep.Chords]);
            Assert.Equal(p.SuggestedChords(song, song.Arrangement.Key, ChordFinder.Style.Follow), song.Arrangement.CustomChords);
            Assert.Equal(GuideStep.Master, song.Guide.Step);
            Assert.False(song.Guide.Finished);
            Assert.Equal(0, engine.Renders);

            await p.GuideAcceptAsync(song, "gentle");
            Assert.True(song.Guide.Finished);
            Assert.Equal(1, engine.Renders);   // one whole-song render, used for both the version and the master
            Assert.Single(Directory.GetFiles(Path.Combine(song.Folder, "Exports")));

            // A finished song can still go back: redoing a step leads to master again, which renders again.
            Assert.True(p.GuideGoTo(song, GuideStep.Mix));
            await p.GuideAcceptAsync(song, "tucked");
            Assert.Equal(GuideStep.Master, song.Guide.Step);
            Assert.Equal(1, engine.Renders);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task FindingATempoLaterBringsBackChordsAndBand()
    {
        var root = Path.Combine(Path.GetTempPath(), "booth-guide-" + Guid.NewGuid().ToString("N"));
        try
        {
            var p = new Producer(new FakeEngine(), root) { RenderPreviews = false };
            var song = p.StartGuided("Free then not", "", Genre.Ballad, GuideSource.File);
            var take = p.NextTakeFile(song);
            WavFile.Write(take, Melody(90, beats: 24), 16);
            p.AddTake(song, take, "memo.wav");
            await p.FinishCaptureAsync(song);
            await p.GuideSkipAsync(song);   // cleanup
            await p.GuideSkipAsync(song);   // sound
            await p.GuideSkipAsync(song);   // tempo → chords, band, mix skipped
            Assert.Equal(GuideStep.Master, song.Guide!.Step);
            Assert.True(p.GuideGoTo(song, GuideStep.Tempo));
            await p.GuideAcceptAsync(song, p.GuideOptions(song, GuideStep.Tempo)[0].Id);
            Assert.Equal(GuideStep.Chords, song.Guide.Step);
            Assert.Equal(GuideMark.Todo, song.Guide.Mark(GuideStep.Band));
            Assert.Equal(GuideMark.Skipped, song.Guide.Mark(GuideStep.Sound));   // the singer's own skip stays
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public void DeletingASongRemovesOnlyItsOwnFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), "booth-lib-" + Guid.NewGuid().ToString("N"));
        try
        {
            var p = new Producer(new FakeEngine(), root);
            var keep = p.StartGuided("Keep me", "", Genre.Lofi, GuideSource.Raw);
            var gone = p.StartGuided("Delete me", "", Genre.Lofi, GuideSource.Raw);
            File.WriteAllText(Path.Combine(gone.Folder, "take.wav"), "x");
            Library.Delete(gone, root);
            Assert.False(Directory.Exists(gone.Folder));
            Assert.Equal(["Keep me"], p.LoadSongs().Select(s => s.Title));

            var outside = keep.Clone();
            outside.Folder = Path.GetTempPath();
            Assert.Throws<InvalidOperationException>(() => Library.Delete(outside, root));
            var notASong = keep.Clone();
            notASong.Folder = Path.Combine(root, "Some folder");
            Directory.CreateDirectory(notASong.Folder);
            Assert.Throws<InvalidOperationException>(() => Library.Delete(notASong, root));
            Assert.True(Directory.Exists(notASong.Folder));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task SkippingTempoLeavesAVocalOnlyTrack()
    {
        var root = Path.Combine(Path.GetTempPath(), "booth-guide-" + Guid.NewGuid().ToString("N"));
        try
        {
            var p = new Producer(new FakeEngine(), root) { RenderPreviews = false };
            var song = p.StartGuided("Free", "", Genre.Ballad, GuideSource.File);
            var take = p.NextTakeFile(song);
            WavFile.Write(take, Melody(80, beats: 16), 16);
            p.AddTake(song, take, "memo.wav");
            await p.FinishCaptureAsync(song);
            await p.GuideSkipAsync(song);   // cleanup
            await p.GuideSkipAsync(song);   // sound
            await p.GuideSkipAsync(song);   // tempo → chords, band and mix skipped too
            Assert.Equal(GuideStep.Master, song.Guide!.Step);
            Assert.False(song.VocalEffects);
            await p.GuideSkipAsync(song);   // master → export without mastering
            Assert.True(song.Guide.Finished);
            Assert.Equal("Take", song.Arrangement.Sections.Single().Name);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public void OpenAiRequestCarriesBoothToolsAsFunctions()
    {
        var song = new Song
        {
            Title = "T", Folder = Path.GetTempPath(), Arrangement = Arrangement.For(Genre.Lofi, new MusicalKey(9, true), 85),
            Vocal = VocalSound.Presets[0],
        };
        var tools = BoothAgent.Tools(new Producer(new FakeEngine(), Path.GetTempPath()), song, (_, _) => { });
        var req = OpenAiCompatible.Request("gpt-x", [], tools);
        var fns = req["tools"]!.AsArray();
        Assert.Equal(tools.Count, fns.Count);
        Assert.Equal("function", fns[0]!["type"]!.GetValue<string>());
        Assert.Equal("object", fns[0]!["function"]!["parameters"]!["type"]!.GetValue<string>());
        var setLevel = tools.First(t => t.Name == "booth_set_level");
        song.Lanes.Add(new Lane { Role = LaneRole.Keys, LevelDb = -6 });
        setLevel.Run(OpenAiCompatible.ParseArgs("{\"lane\":\"keys\",\"db\":-10}"));
        Assert.Equal(-10, song.LaneFor(LaneRole.Keys)!.LevelDb);
        Assert.Equal("hi", OpenAiCompatible.Text(System.Text.Json.Nodes.JsonNode.Parse("[{\"type\":\"text\",\"text\":\"hi\"}]")));
        Assert.True(new AgentSettings(LlmProvider.Find("openai"), "key", "gpt").Ready);
        // Ollama moved out of the cloud list: models on this computer go through LocalAI.
        Assert.Equal("anthropic", LlmProvider.Find("ollama").Id);
        Assert.False(new AgentSettings(LlmProvider.Find("openai"), null, "gpt").Ready);
    }

    [Fact]
    public void AChangeNoVersionHoldsNeedsARender()
    {
        var song = new Song { Title = "T", Arrangement = Arrangement.For(Genre.Lofi, new MusicalKey(9, true), 85), Vocal = VocalSound.Presets[0] };
        song.Lanes.Add(new Lane { Role = LaneRole.Drums });
        Assert.True(song.NeedsRender);   // no version yet
        song.Versions.Add(new SongVersion { Number = 1, Arrangement = song.Arrangement, Vocal = song.Vocal });
        song.CurrentVersion = 1;
        Assert.False(song.NeedsRender);
        song.Unrendered = true;
        Assert.True(song.Clone().NeedsRender);   // still known when the song is opened again

        var p = new Producer(new FakeEngine(), Path.GetTempPath());
        var before = song.SoundKey();
        song.Title = "Another name";
        Assert.Equal(before, song.SoundKey());
        foreach (var change in Enum.GetValues<OneTap>())
        {
            before = song.SoundKey();
            p.ApplyOneTap(song, change);
            Assert.NotEqual(before, song.SoundKey());
        }
    }
}
