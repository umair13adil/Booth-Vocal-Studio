using Booth.Core.Audio;
using Booth.Core.Engine;
using Booth.Core.FLStudio;
using Booth.Core.Ideas;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.Tests;

/// Several clips in one FL Studio launch, with FL Studio itself played by a fake.
public sealed class IdeaClipsTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "booth-clips-" + Guid.NewGuid().ToString("N"));

    public IdeaClipsTests()
    {
        Template("Chillout", ("Drums", "FPC", ""), ("Piano", "FL Keys", ""), ("Sub 1", "3x Osc", ""), ("Pad 1", "Sytrus", ""), ("Pad 2", "Sytrus", ""), ("Strings", "Harmless", ""));
        Template("HipHop-Trap", ("Drums", "FPC", ""), ("Sub 1", "3x Osc", ""), ("Synth 1", "GMS", ""), ("Pad", "Flex", ""));
        // Close to a listed name, but not it.
        Template("Jazz Trio", ("Keyboard 1", "FL Keys", ""));
    }

    void Template(string name, params (string, string, string)[] channels)
    {
        var d = Path.Combine(dir, "Templates", "Genres", name);
        Directory.CreateDirectory(d);
        FakeFlp.Make("25.2.3.5124", channels).Save(Path.Combine(d, name + ".flp"));
    }

    public void Dispose() { try { Directory.Delete(dir, true); } catch { } }

    sealed class FakeFl : IFlRenderer
    {
        public int Folders, Singles;
        /// How many of a folder's songs come out before FL stops.
        public int Finishes = int.MaxValue;
        public bool Hangs;
        public TimeSpan? Allowed;
        public readonly List<FlpProject> Projects = [];
        public string? LastRenderNote => null;

        static string Write(string flp)
        {
            var wav = Path.ChangeExtension(flp, ".wav");
            WavFile.Write(wav, new AudioBuffer(44100, [Enumerable.Repeat(0.25f, 44100 * 20).ToArray(), Enumerable.Repeat(0.25f, 44100 * 20).ToArray()]), 24);
            return wav;
        }

        public Task<string> RenderAsync(string flp, string format = "wav", TimeSpan? timeout = null, CancellationToken ct = default) { Singles++; return Task.FromResult(Write(flp)); }

        public Task<IReadOnlyList<string>> RenderFolderAsync(string folder, Action<int>? ready = null, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            Folders++;
            Allowed = timeout;
            Projects.AddRange(Directory.GetFiles(folder, "*.flp").Select(FlpProject.Load));
            if (Hangs) throw new TimeoutException("FL Studio took too long.");
            var made = Directory.GetFiles(folder, "*.flp").Take(Finishes).Select(Write).ToList();
            ready?.Invoke(made.Count);
            return Task.FromResult<IReadOnlyList<string>>(made);
        }
    }

    FlStudioEngine Engine(IFlRenderer fl, FlKit? kit = null)
    {
        var install = new FlStudioInstall { ExeOverride = Path.Combine(dir, "missing.exe") };
        install.ExtraTemplateDirs.Add(Path.Combine(dir, "Templates"));
        return new FlStudioEngine(install, kit ?? new FlKit(), fl);
    }

    Song Song()
    {
        var folder = Path.Combine(dir, "song");
        Directory.CreateDirectory(folder);
        return new Song { Vocal = new VocalSound("Plain", 0, 0, 0, 0), Title = "Clips", Folder = folder, Arrangement = Arrangement.For(Genre.Lofi, new MusicalKey(9, true), 90) };
    }

    List<ClipJob> Jobs(params int[] tempos) => tempos.Select(bpm =>
    {
        var a = Arrangement.For(Genre.Lofi, new MusicalKey(9, true), bpm);
        return new ClipJob(new SongMix
        {
            Title = "Idea", Arrangement = a,
            Lanes = [new MixLane(LaneRole.Keys, "Piano", Arranger.Keys(a), -6, false, "Chillout/Piano"), new MixLane(LaneRole.Bass, "Sub", Arranger.Bass(a), -7, false)],
        }, Path.Combine(dir, "out", $"{bpm}.wav"));
    }).ToList();

    string[] Leftovers(Song s) => Directory.GetDirectories(Path.Combine(s.Folder, "Booth previews", "clips"));

    [Fact]
    public async Task ThreeClipsTakeOneLaunchAndRepeatsTakeNone()
    {
        var fl = new FakeFl();
        var (e, song, jobs) = (Engine(fl), Song(), Jobs(80, 90, 100));
        var ready = new List<int>();
        await e.RenderClipsAsync(song, jobs, 4, 10, new StepLog(), ready.Add);
        Assert.Equal((1, 0), (fl.Folders, fl.Singles));
        Assert.All(jobs, j => Assert.Equal(10, WavFile.Read(j.OutputWav).Seconds, 2));
        Assert.Equal((0, 3), (ready[0], ready[^1]));
        Assert.Empty(Leftovers(song));

        await e.RenderClipsAsync(song, jobs, 4, 10, new StepLog());
        Assert.Equal((1, 0), (fl.Folders, fl.Singles));
        // One new clip among known ones is rendered on its own.
        await e.RenderClipsAsync(song, Jobs(80, 90, 110), 4, 10, new StepLog());
        Assert.Equal((1, 1), (fl.Folders, fl.Singles));
    }

    [Theory]
    [InlineData(1, false, 2)]   // FL stopped after the first
    [InlineData(0, false, 3)]   // FL ignored the folder
    [InlineData(0, true, 3)]    // FL never finished
    public async Task WhatTheOneLaunchMissesIsRenderedSingly(int finishes, bool hangs, int singles)
    {
        var fl = new FakeFl { Finishes = finishes, Hangs = hangs };
        var song = Song();
        var jobs = Jobs(80, 90, 100);
        await Engine(fl).RenderClipsAsync(song, jobs, 0, 8, new StepLog());
        Assert.Equal((1, singles), (fl.Folders, fl.Singles));
        Assert.All(jobs, j => Assert.True(File.Exists(j.OutputWav)));
        Assert.Empty(Leftovers(song));
    }

    [Fact]
    public void FolderCommandLineQuotesThePath() =>
        Assert.Equal("/R /Ewav /F\"C:\\My Songs\\clips\"", FlStudioInstall.FolderArguments("C:\\My Songs\\clips\\"));

    [Fact]
    public async Task OnlySoundsThisFlHasAreOffered()
    {
        var sounds = await Engine(new FakeFl()).IdeaSoundsAsync();
        var ids = sounds.Select(s => s.Id).ToList();
        Assert.Contains("Chillout/Piano", ids);
        Assert.Contains("HipHop-Trap/Synth 1", ids);
        Assert.DoesNotContain("Jazz/Keyboard 1", ids);   // "Jazz Trio" is another template
        Assert.DoesNotContain("Rock/Keyboard 1", ids);
        // The two subs are the same plugin with the same settings here, so they count once,
        // for the genres of both.
        Assert.Superset(new HashSet<Genre> { Genre.Lofi, Genre.Rnb }, Assert.Single(sounds, s => s.Id.EndsWith("Sub 1")).Suits.ToHashSet());
        Assert.Contains(IdeaSound.KitId(DrumKit.EightOhEight), ids);
    }

    [Fact]
    public async Task MeasuredLevelsWinOverTheBuiltInOnes()
    {
        var kit = new FlKit();
        kit.LevelTrims["Chillout/Piano"] = 3.5;
        var sounds = await Engine(new FakeFl(), kit).IdeaSoundsAsync();
        Assert.Equal(3.5, sounds.First(s => s.Id == "Chillout/Piano").TrimDb);
    }

    [Fact]
    public async Task ASoundThatWasSilentWhenMeasuredIsNotOffered()
    {
        var kitFile = Path.Combine(dir, "fl-kit.json");
        File.WriteAllText(Path.Combine(dir, FlKit.LevelsFile), $$"""{ "Chillout/Pad 2": {{FlKit.SilentHere}}, "Chillout/Piano": -40 }""");
        var sounds = await Engine(new FakeFl(), FlKit.LoadOrDefault(kitFile)).IdeaSoundsAsync();
        Assert.DoesNotContain(sounds, s => s.Id == "Chillout/Pad 2");
        Assert.Equal(FlSounds.LowestTrim, sounds.First(s => s.Id == "Chillout/Piano").TrimDb);
    }

    [Fact]
    public async Task ManyClipsGetMoreTimeAndAStoppedLaunchKeepsWhatWasFinished()
    {
        var fl = new FakeFl();
        await Engine(fl).RenderClipsAsync(Song(), Jobs(Enumerable.Range(70, 23).ToArray()), 0, 8, new StepLog());
        // 23 sounds took FL Studio about 4.5 minutes.
        Assert.True(fl.Allowed > TimeSpan.FromMinutes(9), $"{fl.Allowed}");

        var files = Enumerable.Range(1, 4).Select(i => Path.Combine(dir, $"{i}.wav")).ToList();
        for (var i = 0; i < 3; i++)
        {
            File.WriteAllBytes(files[i], new byte[100]);
            File.SetLastWriteTimeUtc(files[i], new DateTime(2026, 1, 1, 0, 0, i));
        }
        Assert.Equal(files[..3], FlStudioInstall.Finished(files, stopped: false));
        Assert.Equal(files[..2], FlStudioInstall.Finished(files, stopped: true));   // the third was still being written
    }

    [Fact]
    public async Task ClipProjectsCarryOnlyTheChannelsTheyPlay()
    {
        var fl = new FakeFl();
        await Engine(fl).RenderClipsAsync(Song(), Jobs(80, 90), 24, 8, new StepLog());   // past the intro, so the bass plays
        Assert.Equal(2, fl.Projects.Count);
        foreach (var p in fl.Projects)
        {
            // The template also has drums, pads and strings, which FL Studio would load for nothing.
            Assert.Equal(["Booth Keys", "Sub 1"], p.Channels().Select(c => c.Label).Order());
            Assert.Equal([0, 1], p.Channels().Select(c => c.Id));
            var bass = p.Channels().Single(c => c.Label == "Sub 1").Id;
            var patterns = p.Patterns();
            var names = p.PatternNames();
            Assert.All(patterns[names.Single(n => n.Value == "Bass").Key], n => Assert.Equal(bass, n.Channel));
            Assert.All(patterns[names.Single(n => n.Value == "Keys").Key], n => Assert.NotEqual(bass, n.Channel));
        }
    }

    /// How sounds answered on a real FL Studio (2026-12-22): loudness with no trim, and how many dB louder for each dB of trim.
    [Theory]
    [InlineData(-33.9, 2.25, 1)]      // Rock keys: 13.5 dB louder for 6
    [InlineData(-23.1, 1.8, 1)]       // Chillout piano
    [InlineData(-31.5, 2.2, 1)]       // Jazz bass
    [InlineData(-17.5, 0.7, 5)]       // 808 kit, turned down as far as it goes
    [InlineData(-16.5, 0.13, 10)]     // Dusty kit, which hardly answers at all
    public void TrimsFollowHowEachSoundAnswers(double plain, double slope, double within)
    {
        const double target = -27;
        var heard = new List<(double Trim, double Lufs)> { (0, plain) };
        for (var pass = 0; pass < 3; pass++)
        {
            var t = FlSounds.NextTrim(heard, target);
            Assert.InRange(t, FlSounds.LowestTrim, FlSounds.HighestTrim);
            heard.Add((t, plain + slope * t));
        }
        var best = FlSounds.BestTrim(heard, target);
        Assert.InRange(plain + slope * best, target - within, target + within);
    }

    [Fact]
    public void LevelsAreMatchedToTheMiddleKeyboardAndSilentSoundsMarked()
    {
        IdeaSound S(string id, LaneRole r) => new(id, id, r, [], 0.5);
        Assert.Equal(-24, FlSounds.Target([(S("a", LaneRole.Keys), -20), (S("b", LaneRole.Keys), -24), (S("c", LaneRole.Keys), -28), (S("silent", LaneRole.Keys), Loudness.Silence), (S("bass", LaneRole.Bass), -10)]));
        Assert.Null(FlSounds.Target([(S("silent", LaneRole.Keys), Loudness.Silence)]));
        Assert.Equal(FlKit.SilentHere, FlSounds.BestTrim([(0, Loudness.Silence)], -24));
        Assert.Equal(FlKit.SilentHere, FlSounds.BestTrim([(0, -66), (6, -58)], -24));
        Assert.Equal(6, FlSounds.BestTrim([(0, -45), (6, -33)], -24));   // as close as it gets
        Assert.Equal(3, FlSounds.BestTrim([(0, -34), (6, -20), (3, -26)], -24));   // the best one measured, not the last guess
    }
}
