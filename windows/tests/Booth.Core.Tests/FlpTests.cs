using System.Buffers.Binary;
using System.Text;
using Booth.Core.Audio;
using Booth.Core.Engine;
using Booth.Core.FLStudio;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.Tests;

/// Builds small .flp files shaped like the ones FL Studio saves (header, version, tempo, channels,
/// mixer marker, arrangement with a playlist and tracks), so the writer can be tested without FL.
public static class FakeFlp
{
    public static byte[] U16(int v) { var b = new byte[2]; BinaryPrimitives.WriteUInt16LittleEndian(b, (ushort)v); return b; }
    public static byte[] U32(int v) { var b = new byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(b, (uint)v); return b; }

    public static FlpProject Make(string version, params (string Name, string Plugin, string Sample)[] channels)
    {
        var header = new byte[6];
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(0), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(2), (ushort)channels.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(4), 96);
        var ev = new List<FlpEvent>
        {
            new(FlpProject.Version, Encoding.ASCII.GetBytes(version + "\0")),
            new(FlpProject.SongMode, [0]),
            new(FlpProject.Tempo, U32(140_000)),
            new(FlpProject.PatternNew, U16(1)),
            new(FlpProject.Notes, new byte[24]),
        };
        var id = 0;
        foreach (var (name, plugin, sample) in channels)
        {
            ev.Add(new FlpEvent(FlpProject.ChannelNew, U16(id++)));
            if (plugin.Length > 0) ev.Add(new FlpEvent(FlpProject.PluginInternal, FlpProject.ToUtf16(plugin)));
            ev.Add(new FlpEvent(FlpProject.ChannelName, FlpProject.ToUtf16(name)));
            if (sample.Length > 0) ev.Add(new FlpEvent(FlpProject.SamplePath, FlpProject.ToUtf16(sample)));
            ev.Add(new FlpEvent(FlpProject.RoutedTo, U32(id)));
            ev.Add(new FlpEvent(FlpProject.MixerInsert, [(byte)id]));
        }
        if (version.StartsWith("25") || version.StartsWith("26")) ev.Add(new FlpEvent(172, [1, 2, 3]));
        ev.Add(new FlpEvent(FlpProject.InsertFlags, new byte[12]));
        ev.Add(new FlpEvent(FlpProject.ChannelName, FlpProject.ToUtf16("Insert 1")));
        ev.Add(new FlpEvent(FlpProject.ArrangementNew, U16(0)));
        ev.Add(new FlpEvent(FlpProject.Playlist, []));
        for (var t = 0; t < 8; t++) ev.Add(new FlpEvent(FlpProject.TrackData, new byte[66]));
        ev.Add(new FlpEvent(FlpProject.MarkerPos, U32(384)));
        ev.Add(new FlpEvent(FlpProject.MarkerName, FlpProject.ToUtf16("End")));
        return new FlpProject(header, ev);
    }
}

public class FlpTests
{
    [Theory]
    [InlineData("20.9.2.2963", 32)]
    [InlineData("24.1.1.4234", 60)]
    [InlineData("25.2.3.5124", 80)]
    [InlineData("26.1.0.4011", 88)]
    public void RoundTripsAndWritesClipsAtTheVersionsItemSize(string version, int size)
    {
        var p = FakeFlp.Make(version, ("Kick", "", @"C:\kick.wav"), ("Piano", "FL Keys", ""));
        var bytes = p.ToBytes();
        var back = FlpProject.Parse(bytes);
        Assert.Equal(bytes, back.ToBytes());
        Assert.Equal(96, back.Ppq);
        Assert.Equal(140, back.TempoBpm);
        Assert.Equal(["Kick", "Piano"], back.Channels().Select(c => c.Label));

        back.ClearPatterns();
        back.ClearPlaylist();
        var pid = back.AddPattern([new FlpNote(0, 60, 96, 1, 100), new FlpNote(96, 64, 96, 1, 90)], "Keys");
        back.SetClips([new FlpClip(pid, 2, 0, 384), new FlpClip(pid, 2, 384, 384)]);
        Assert.Equal(size, back.ItemSize());

        var again = FlpProject.Parse(back.ToBytes());
        Assert.Equal([new FlpClip(pid, 2, 0, 384), new FlpClip(pid, 2, 384, 384)], again.Clips());
        var notes = again.Patterns()[pid];
        Assert.Equal(2, notes.Count);
        Assert.Equal(64, notes[1].Key);
        Assert.Equal(90, notes[1].Velocity);
        Assert.Equal("Keys", again.PatternNames()[pid]);
    }

    [Fact]
    public void ChannelCopiesGetNewIdsAndRoutesAndNames()
    {
        var src = FakeFlp.Make("25.2.3.5124", ("Drums", "FPC", ""));
        var dst = FakeFlp.Make("25.2.3.5124", ("Piano", "FL Keys", ""));
        var id = dst.CopyChannelFrom(src, src.Channels()[0], "Booth Drums");
        Assert.Equal(1, id);
        var parsed = FlpProject.Parse(dst.ToBytes());
        Assert.Equal(["Piano", "Booth Drums"], parsed.Channels().Select(c => c.Label));
        Assert.Equal(2, BinaryPrimitives.ReadUInt16LittleEndian(parsed.Header.AsSpan(2)));
        // Mixer insert names after the channel section are not channels.
        Assert.DoesNotContain(parsed.Channels(), c => c.Label == "Insert 1");
    }

    [Fact]
    public void ClearMarkersRemovesEndMarker()
    {
        var p = FakeFlp.Make("24.1.1.4234", ("Kick", "", @"C:\kick.wav"));
        p.ClearMarkers();
        Assert.DoesNotContain(p.Events, e => e.Id is FlpProject.MarkerPos or FlpProject.MarkerName);
    }

    [Fact]
    public void RejectsNonFlp() => Assert.Throws<FlpException>(() => FlpProject.Parse(Encoding.ASCII.GetBytes("RIFF0000WAVE")));
}

/// FL Studio engine against a fake FL install (a folder of templates).
public class FlStudioEngineTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "booth-fl-" + Guid.NewGuid().ToString("N"));

    public FlStudioEngineTests()
    {
        var t = Path.Combine(dir, "Templates");
        Directory.CreateDirectory(Path.Combine(t, "Minimal", "Basic"));
        Directory.CreateDirectory(Path.Combine(t, "Genres", "Chillout"));
        Directory.CreateDirectory(Path.Combine(t, "Genres", "HipHop-Trap"));
        FakeFlp.Make("25.2.3.5124", ("808 Kick", "", @"C:\FL\kick.wav"), ("808 Clap", "", @"C:\FL\clap.wav"),
                ("808 HiHat", "", @"C:\FL\hat.wav"), ("808 Snare", "", @"C:\FL\snare.wav"))
            .Save(Path.Combine(t, "Minimal", "Basic", "Basic.flp"));
        FakeFlp.Make("25.2.3.5124", ("Drums", "FPC", ""), ("Piano", "FL Keys", ""), ("Sub 1", "3x Osc", ""), ("Pad 1", "Sytrus", ""))
            .Save(Path.Combine(t, "Genres", "Chillout", "Chillout.flp"));
        FakeFlp.Make("25.2.3.5124", ("Kick", "", @"C:\FL\tk.wav"), ("Snare", "", @"C:\FL\ts.wav"), ("Hi-Hats", "", @"C:\FL\th.wav"), ("Sub 1", "3x Osc", ""))
            .Save(Path.Combine(t, "Genres", "HipHop-Trap", "HipHop-Trap.flp"));
    }

    public void Dispose() { try { Directory.Delete(dir, true); } catch { } }

    FlStudioEngine Engine()
    {
        var install = new FlStudioInstall { ExeOverride = Path.Combine(dir, "missing.exe") };
        install.ExtraTemplateDirs.Add(Path.Combine(dir, "Templates"));
        return new FlStudioEngine(install, new FlKit());
    }

    static SongMix Mix(Arrangement a, string? vocal = null) => new()
    {
        Title = "Rainy",
        Arrangement = a,
        VocalFile = vocal,
        Lanes =
        [
            new MixLane(LaneRole.Keys, "Felt piano", Arranger.Keys(a), -6, false),
            new MixLane(LaneRole.Bass, "Warm sub", Arranger.Bass(a), -7, false),
            new MixLane(LaneRole.Drums, "kit", Arranger.Drums(a), -5, false),
            new MixLane(LaneRole.Click, "Click", Arranger.Click(a), -8, true),
        ],
    };

    [Fact]
    public async Task KnowsWhenAnOpenFlHasTheOldProject()
    {
        var a = Arrangement.For(Genre.Lofi, new MusicalKey(9, true), 85);
        var song = new Song { Title = "Rainy", SessionName = "Rainy", Folder = dir, Arrangement = a, Vocal = VocalSound.Preset("Clean") };
        var engine = Engine();
        engine.Install.RunningPids = () => [];
        await engine.SyncAsync(song, Mix(a), new StepLog());
        engine.Install.RunningPids = () => [7];   // opened after Booth wrote the project
        Assert.False(engine.OpenFlIsBehind(song));
        await engine.SyncAsync(song, Mix(a), new StepLog());
        Assert.True(engine.OpenFlIsBehind(song));
        engine.Install.RunningPids = () => [8];   // closed and opened again
        Assert.False(engine.OpenFlIsBehind(song));
    }

    [Fact]
    public void LofiSongUsesChilloutInstrumentsAndFpc()
    {
        var a = Arrangement.For(Genre.Lofi, new MusicalKey(9, true), 85);
        var log = new StepLog();
        var p = Engine().Build(Mix(a), log, out var wiring);
        Assert.Equal("Chillout", wiring.BaseTemplate);
        Assert.NotNull(wiring.DrumFpc);
        Assert.Contains("Piano", wiring.Lanes[LaneRole.Keys]);
        Assert.Contains("Sub 1", wiring.Lanes[LaneRole.Bass]);

        var back = FlpProject.Parse(p.ToBytes());
        Assert.Equal(85, back.TempoBpm);
        Assert.Equal(3, back.Clips().Count);   // keys, bass, drums; the click is muted
        var song = a.TotalBars * 4 * back.Ppq;
        Assert.All(back.Clips(), c => Assert.Equal(song, c.Length));
        var patterns = back.Patterns();
        var keys = patterns[back.PatternNames().First(kv => kv.Value == "Keys").Key];
        Assert.Equal(Arranger.Keys(a).Count, keys.Count);
        var drums = patterns[back.PatternNames().First(kv => kv.Value == "Drums").Key];
        Assert.All(drums, n => Assert.Equal(wiring.DrumFpc, n.Channel));
        Assert.DoesNotContain(back.Events, e => e.Id == FlpProject.MarkerPos);
        Assert.Equal(1, back.Events.First(e => e.Id == FlpProject.SongMode).Data[0]);
    }

    /// The new genres on templates laid out like FL Studio 2024's, and on a machine that has none of them.
    [Theory]
    [InlineData(Genre.Jazz, "Jazz", true)]
    [InlineData(Genre.Funk, "Funk", true)]
    [InlineData(Genre.Rock, "Rock", true)]
    [InlineData(Genre.House, "EDM-House", false)]
    public void NewGenresUseTheirOwnTemplates(Genre genre, string template, bool fullKit)
    {
        var a = Arrangement.For(genre, new MusicalKey(9, true), genre.DefaultBpm());
        Engine().Build(Mix(a), new StepLog(), out var bare);
        Assert.Equal("Chillout", bare.BaseTemplate);
        Assert.Superset(new HashSet<LaneRole> { LaneRole.Keys, LaneRole.Bass, LaneRole.Drums }, bare.Lanes.Keys.ToHashSet());

        foreach (var name in new[] { "Jazz", "Funk", "Rock" }) Template(name, ("Drums", "FPC", ""), ("Bass", "DirectWave", ""), ("Keyboard 1", "DirectWave", ""), ("Strings", "DirectWave", ""));
        Template("EDM-House", ("Kick", "BassDrum", ""), ("Snare", "Drumpad", ""), ("Hi-Hats", "Drumpad", ""), ("Cymbals", "FPC", ""), ("Sub 1", "3x Osc", ""), ("Pad", "Flex", ""));
        var p = Engine().Build(Mix(a), new StepLog(), out var wiring);
        Assert.Equal(template, wiring.BaseTemplate);
        Assert.Contains(genre == Genre.House ? "Sub 1" : "Bass", wiring.Lanes[LaneRole.Bass]);
        Assert.Equal(fullKit, wiring.DrumFpc is not null);
        // House's own drums are synths Booth can't address by note, so it plays one-shots from Basic.
        Assert.StartsWith(fullKit ? template : "Basic", wiring.Lanes[LaneRole.Drums]);
        var back = FlpProject.Parse(p.ToBytes());
        Assert.Equal(genre.DefaultBpm(), back.TempoBpm);
        var drums = back.Patterns()[back.PatternNames().First(kv => kv.Value == "Drums").Key];
        Assert.Equal(Arranger.Drums(a).Count, drums.Count);   // every hit has a sound to play on
    }

    [Fact]
    public void SampledBassesAreWrittenAnOctaveUp()
    {
        Template("Rock", ("Drums", "FPC", ""), ("Bass", "DirectWave", ""), ("Keyboard 1", "DirectWave", ""));
        Template("EDM-House", ("Bass 1", "3x Osc", ""), ("Sub 1", "3x Osc", ""), ("Pad", "Autogun", ""));
        Template("Chillout", ("Drums", "FPC", ""), ("Piano", "FL Keys", ""), ("Strings", "DirectWave", ""));
        List<int> Notes(Genre g, out FlStudioEngine.Wiring wiring)
        {
            var a = Arrangement.For(g, new MusicalKey(9, true), 120) with { Strings = true };
            var mix = Mix(a);
            var p = Engine().Build(mix with { Lanes = [.. mix.Lanes.Where(l => l.Role != LaneRole.Pad), new MixLane(LaneRole.Pad, "Pad", Arranger.Pad(a), -12, false)] }, new StepLog(), out wiring);
            return p.Patterns()[p.PatternNames().Single(n => n.Value == "Bass").Key].Select(n => n.Key).ToList();
        }
        // FL's Rock bass plays an octave below what is written, and nothing under its lowest string: A minor's root was silent.
        var rock = Arrangement.For(Genre.Rock, new MusicalKey(9, true), 120);
        Assert.Equal(Arranger.Bass(rock).OrderBy(n => n.StartBeats).Select(n => n.Note + 12), Notes(Genre.Rock, out _));
        Assert.All(Notes(Genre.Rock, out _), n => Assert.True(n >= 40, $"{n}"));
        // A synth sub plays what is written; House gets the one that is in tune, and the "Soft strings" the studio names: its own pad is silent.
        Assert.Contains(33, Notes(Genre.House, out var house));
        Assert.EndsWith("Sub 1", house.Lanes[LaneRole.Bass]);
        Assert.Equal("Chillout / Strings", house.Lanes[LaneRole.Pad]);
    }

    [Fact]
    public void AChosenInstrumentPlaysThroughAnEmptyMixerInsert()
    {
        // EDM-House's sub sits on insert 8, which is the hi-hats' in Chillout.
        Template("EDM-House", ("Kick", "BassDrum", ""), ("Sub 1", "3x Osc", ""));
        var a = Arrangement.For(Genre.Lofi, new MusicalKey(9, true), 85);
        int Insert(string source)
        {
            var mix = Mix(a);
            var p = Engine().Build(mix with { Lanes = [.. mix.Lanes.Select(l => l.Role == LaneRole.Bass ? l with { Source = source } : l)] }, new StepLog(), out _);
            var bass = p.Channels().Single(c => c.Name == "Booth Bass").Id;
            return p.ChannelBlocks().Single(b => b.Id == bass).Block.Single(e => e.Id == FlpProject.MixerInsert).Data[0];
        }
        Assert.Equal(42, Insert("EDM-House/Sub 1"));
        Assert.Equal(42, Insert("Chillout/Sub 1"));   // the same sound at the same level in every genre
    }

    [Fact]
    public async Task ARenderOverFullScaleIsTurnedDown()
    {
        var folder = Path.Combine(dir, "loud");
        var song = new Song { Title = "Loud", Folder = folder, SessionName = "loud", Arrangement = Arrangement.For(Genre.Funk, new MusicalKey(9, true), 106), Vocal = VocalSound.Preset("Clean") };
        var install = new FlStudioInstall();
        install.ExtraTemplateDirs.Add(Path.Combine(dir, "Templates"));
        var loud = new LoudFl();
        var e = new FlStudioEngine(install, new FlKit(), loud);
        await e.SyncAsync(song, Mix(song.Arrangement), new StepLog());
        var output = Path.Combine(folder, "v1.wav");
        var log = new StepLog();
        await e.RenderAsync(song, output, log);
        Assert.Equal(-0.5, 20 * Math.Log10(WavFile.Read(output).Peak()), 1);
        Assert.Contains(log.Steps, s => s.Detail.Contains("+3.1 dB"));
        loud.Peak = 0.8f;
        await e.RenderAsync(song, output, log);
        Assert.Equal(0.8, (double)WavFile.Read(output).Peak(), 3);
    }

    sealed class LoudFl : IFlRenderer
    {
        public float Peak = 1.43f;
        public string? LastRenderNote => null;
        public Task<string> RenderAsync(string flp, string format = "wav", TimeSpan? timeout = null, CancellationToken ct = default)
        {
            var wav = Path.ChangeExtension(flp, ".wav");
            WavFile.Write(wav, new AudioBuffer(44100, [[0, Peak, -0.2f]]), 32);
            return Task.FromResult(wav);
        }
        public Task<IReadOnlyList<string>> RenderFolderAsync(string folder, Action<int>? ready = null, TimeSpan? timeout = null, CancellationToken ct = default) => throw new NotSupportedException();
    }

    void Template(string name, params (string, string, string)[] channels)
    {
        var d = Path.Combine(dir, "Templates", "Genres", name);
        Directory.CreateDirectory(d);
        FakeFlp.Make("25.2.3.5124", channels).Save(Path.Combine(d, name + ".flp"));
    }

    [Fact]
    public async Task InstrumentsWithTheSameNameAreAllListedUnderNamesThatDiffer()
    {
        Template("Jazz", ("Keyboard 1", "DirectWave", @"C:\FL\jazz.wav"));
        Template("Funk", ("Keyboard 1", "DirectWave", @"C:\FL\funk.wav"));
        Template("My band", ("Keyboard 1", "DirectWave", @"C:\FL\mine.wav"), ("Lead", "Sytrus", ""));
        Template("Copy of Funk", ("Keyboard 1", "DirectWave", @"C:\FL\funk.wav"));
        Template("NightBuild (autosaved at 22h06)", ("Odd one", "Sytrus", ""));
        Template("Breakbeat", ("Vocals 1", "Slicex", ""), ("FLS_SpokenWord 001", "Fruity granulizer", ""));
        var list = await Engine().InstrumentsAsync(LaneRole.Keys);

        Assert.Equal(["Funk/Keyboard 1", "Jazz/Keyboard 1", "My band/Keyboard 1"], list.Where(i => i.Id.EndsWith("Keyboard 1")).Select(i => i.Id).Order());
        Assert.Equal(["Funk keys", "Jazz keys", "Keyboard 1 (My band)"], list.Where(i => i.Id.EndsWith("Keyboard 1")).Select(i => i.Name).Order());
        Assert.DoesNotContain(list, i => i.Name is "Odd one" or "Vocals 1" or "FLS_SpokenWord 001");
        Assert.Equal(list.Count, list.Select(i => i.Name).Distinct().Count());
    }

    [Theory]
    [InlineData(LaneRole.Keys, InstrumentKind.Keys)]
    [InlineData(LaneRole.Bass, InstrumentKind.Bass)]
    [InlineData(LaneRole.Pad, InstrumentKind.Strings)]
    public async Task TheKindThatSuitsTheLaneComesFirst(LaneRole role, InstrumentKind kind)
    {
        Template("Jazz", ("Keyboard 1", "DirectWave", @"C:\FL\jazz.wav"), ("Bass", "DirectWave", @"C:\FL\bass.wav"));
        var list = await Engine().InstrumentsAsync(role);
        var groups = InstrumentKinds.Grouped(role, list);
        Assert.Equal(kind, groups[0].Kind);
        Assert.Equal(list.Count, groups.Sum(g => g.Sounds.Count));
        Assert.DoesNotContain(groups.First(g => g.Kind == InstrumentKind.Keys).Sounds, s => s.Name.Contains("bass", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("Keyboard 1", "Sytrus", InstrumentKind.Keys)]
    [InlineData("Channel 4", "FL Keys", InstrumentKind.Keys)]
    [InlineData("Sub 1", "3x Osc", InstrumentKind.Bass)]
    [InlineData("Moog Bass", "Minisynth", InstrumentKind.Bass)]
    [InlineData("808 Kick", "Sytrus", InstrumentKind.Effects)]
    [InlineData("DRUMS", "FLEX", InstrumentKind.Effects)]
    [InlineData("Woodwind", "DirectWave", InstrumentKind.Brass)]
    [InlineData("Pad 2", "Harmor", InstrumentKind.Strings)]
    [InlineData("Synth 1", "FLEX", InstrumentKind.Synth)]
    [InlineData("Key change", "FLEX", InstrumentKind.Keys)]
    [InlineData("Something", "Sytrus", InstrumentKind.Synth)]
    public void InstrumentsAreSortedByNameThenPlugin(string name, string plugin, InstrumentKind kind) =>
        Assert.Equal(kind, InstrumentKinds.Of(name, plugin));

    [Fact]
    public void KitWithoutFpcMapsPiecesToSamplers()
    {
        var a = Arrangement.For(Genre.Rnb, new MusicalKey(0, false), 78) with { Kit = DrumKit.EightOhEight };
        var p = Engine().Build(Mix(a), new StepLog(), out var wiring);
        Assert.Equal("HipHop-Trap", wiring.BaseTemplate);
        Assert.Null(wiring.DrumFpc);
        Assert.True(wiring.Drums.ContainsKey(Arranger.Kick));
        Assert.True(wiring.Drums.ContainsKey(Arranger.ClosedHat));
        // Keys are borrowed from Chillout because the trap template has no piano.
        Assert.StartsWith("Chillout", wiring.Lanes[LaneRole.Keys]);
        var back = FlpProject.Parse(p.ToBytes());
        var drums = back.Patterns()[back.PatternNames().First(kv => kv.Value == "Drums").Key];
        Assert.All(drums, n => Assert.Equal(60, n.Key));
        Assert.Contains(back.Channels(), c => c.Label == "Booth Keys");
    }

    [Fact]
    public void VocalBecomesASamplerClipOnTrackOne()
    {
        var wav = Path.Combine(dir, "vocal.wav");
        WavFile.Write(wav, AudioBuffer.Silence(48000, 2, 48000 * 3), 16);
        var a = Arrangement.For(Genre.Lofi, new MusicalKey(9, true), 120);
        var p = Engine().Build(Mix(a, wav), new StepLog(), out var wiring);
        var back = FlpProject.Parse(p.ToBytes());
        var vocal = back.Channels().Single(c => c.Label == "Booth Vocal");
        Assert.Equal(Path.GetFullPath(wav).Replace('/', '\\'), vocal.Sample);
        var clip = back.Clips().Single(c => c.Track == 1);
        var note = back.Patterns()[clip.Pattern].Single();
        Assert.Equal(60, note.Key);
        Assert.Equal(6 * back.Ppq, note.Length);   // 3 s at 120 BPM = 6 beats
    }

    [Fact]
    public void LevelsMoveVelocityRelativeToTheTemplateMix()
    {
        var a = Arrangement.For(Genre.Lofi, new MusicalKey(9, true), 85);
        var loud = Mix(a) with { Lanes = [new MixLane(LaneRole.Keys, "", Arranger.Keys(a), -6, false)] };
        var soft = Mix(a) with { Lanes = [new MixLane(LaneRole.Keys, "", Arranger.Keys(a), -12, false)] };
        int Sum(SongMix m) => FlpProject.Parse(Engine().Build(m, new StepLog(), out _).ToBytes()).Patterns().Values.SelectMany(n => n).Sum(n => n.Velocity);
        Assert.Equal(Arranger.Keys(a).Sum(e => e.Velocity), Sum(loud));
        Assert.InRange(Sum(soft), Sum(loud) * 0.45, Sum(loud) * 0.55);
    }

    [Fact]
    public void PreviewClipProjectHoldsOnlyItsBars()
    {
        var wav = Path.Combine(dir, "vocal.wav");
        WavFile.Write(wav, AudioBuffer.Silence(48000, 2, 48000 * 60), 16);   // a minute of vocal from 2 s in
        var a = Arrangement.For(Genre.Lofi, new MusicalKey(9, true), 120);   // a bar is 2 s
        var mix = Mix(a, wav) with { VocalOffsetSeconds = 2 };
        var (clip, start) = MixWindow.Cut(mix, 21, 10, Path.Combine(dir, "clips"));
        Assert.Equal(20, start);   // snapped back to the bar line
        Assert.Equal(22, clip.Beats);   // 20 s .. 31 s at 120 BPM
        Assert.Equal(0, clip.VocalOffsetSeconds);
        Assert.InRange(WavFile.DurationSeconds(clip.VocalFile!), 10.9, 11.1);   // vocal from 18 s into the take
        var back = FlpProject.Parse(Engine().Build(clip, new StepLog(), out _).ToBytes());
        Assert.All(back.Clips(), c => Assert.Equal(22 * back.Ppq, c.Length));
        var keys = back.Patterns()[back.PatternNames().First(kv => kv.Value == "Keys").Key];
        Assert.InRange(keys.Count, 1, Arranger.Keys(a).Count / 4);
        Assert.All(keys, n => Assert.InRange(n.Position, 0, 22 * back.Ppq));
        // The same part again gives the same project, byte for byte (that's how a clip is reused, not rendered again).
        var (again, _) = MixWindow.Cut(mix, 21, 10, Path.Combine(dir, "clips"));
        Assert.Equal(MixWindow.Hash(Engine().Build(clip, new StepLog(), out _).ToBytes()), MixWindow.Hash(Engine().Build(again, new StepLog(), out _).ToBytes()));
    }

    [Fact]
    public void WindowKeepsHeldNotesAndDropsDrumHitsBeforeIt()
    {
        NoteEvent[] notes = [new(1, 1, 60, 100, 8), new(3, 1, 62, 100, 1), new(5, 1, 64, 100, 1)];
        var held = MixWindow.Notes(notes, 4, 16, drums: false);
        Assert.Equal(2, held.Count);
        Assert.Equal((0.0, 4.0), (held[0].StartBeats, held[0].Length));   // bar 1's 8-beat note, trimmed to the window
        Assert.Equal(4.0, held[1].StartBeats);
        var hits = MixWindow.Notes(notes, 4, 16, drums: true);
        Assert.Single(hits);   // a hit that started before the window isn't replayed at its start
    }

    [Fact]
    public void DrumsUseTheMainKitFpcNotACymbalsOnlyFpc()
    {
        // FL 2024's EDM-House: synth kick/snare, and an FPC that only holds cymbals (silent for kick/snare notes).
        var edm = FakeFlp.Make("20.7.0.1702", ("Kick", "BassDrum", ""), ("Snare", "Drumpad", ""), ("Cymbals", "FPC", ""), ("Sub 1", "3x Osc", ""));
        Assert.Null(FlStudioEngine.MainFpc(edm));

        var trap = FakeFlp.Make("20.7.0.1702", ("Add. Drums", "FPC", ""), ("Drums", "FPC", ""), ("Sub 1", "3x Osc", ""));
        Assert.Equal("Drums", FlStudioEngine.MainFpc(trap)!.Label);

        var only = FakeFlp.Make("20.7.0.1702", ("Add. Drums", "FPC", ""));
        Assert.Equal("Add. Drums", FlStudioEngine.MainFpc(only)!.Label);
    }

    /// FL Studio 2024 stock template, if installed. Tests that need one are skipped (pass) without FL.
    static FlpProject? RealTemplate(string name) =>
        new FlStudioInstall().FindTemplate(name) is { } t ? FlpProject.Load(t.Path) : null;

    [Fact]
    public void FlKitNamesMatchTheInstalledFlStudioTemplates()
    {
        if (RealTemplate("Chillout") is not { } chill || RealTemplate("HipHop-Trap") is not { } trap) return;
        var kit = new FlKit();
        FlpChannel? Find(FlpProject p, LaneRole r) =>
            kit.ChannelNames[r].Select(n => p.Channels().FirstOrDefault(c => c.Label.Equals(n, StringComparison.OrdinalIgnoreCase)))
                .FirstOrDefault(c => c is not null);   // names in priority order, as the engine looks them up
        Assert.Equal("Piano", Find(chill, LaneRole.Keys)?.Label);
        Assert.Equal("Sub 1", Find(chill, LaneRole.Bass)?.Label);
        Assert.Equal("Strings", Find(chill, LaneRole.Pad)?.Label);
        Assert.Equal("Drums", FlStudioEngine.MainFpc(chill)?.Label);
        Assert.Equal("Drums", FlStudioEngine.MainFpc(trap)?.Label);
        Assert.Null(Find(trap, LaneRole.Keys));   // no piano in HipHop-Trap: keys are borrowed from a donor
        foreach (var names in kit.BaseTemplates.Values.Concat(kit.KitTemplates.Values))
            Assert.Contains(names, n => RealTemplate(n) is not null);
    }
}
