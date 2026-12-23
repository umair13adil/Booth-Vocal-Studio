using System.IO.Compression;
using Booth.Core.Audio;
using Booth.Core.Engine;
using Booth.Core.FLStudio;
using Booth.Core.Model;
using Booth.Core.Music;
using Xunit;

namespace Booth.Core.Tests;

/// Quick Vocal's sounds, mix check, loudness, stems and the way on to a music program.
public sealed class QuickSoundTests : IDisposable
{
    const int Rate = 48000;
    readonly string dir = Path.Combine(Path.GetTempPath(), "booth-quicksound-" + Guid.NewGuid());
    readonly Producer producer;
    public QuickSoundTests() { Directory.CreateDirectory(dir); producer = new Producer(new StandaloneEngine(), Path.Combine(dir, "Songs")); }
    public void Dispose() => Directory.Delete(dir, true);

    static float[] Tone(double seconds, double hz, double amp, int rate = Rate) =>
        Enumerable.Range(0, (int)(rate * seconds)).Select(i => (float)(amp * Math.Sin(2 * Math.PI * hz * i / rate))).ToArray();
    static double Db(float[] x, double from, double to, int rate = Rate)
    {
        var part = x[(int)(from * rate)..(int)(to * rate)];
        return 10 * Math.Log10(part.Average(v => (double)v * v) + 1e-20);
    }
    static float[] Noise(double seconds, double amp, int seed = 1)
    {
        var r = new Random(seed);
        return Enumerable.Range(0, (int)(Rate * seconds)).Select(_ => (float)(amp * (r.NextDouble() * 2 - 1))).ToArray();
    }
    /// Notes with overtones, a second on and half a second off.
    static float[] Voice(double seconds)
    {
        var x = new float[(int)(Rate * seconds)];
        for (var i = 0; i < x.Length; i++)
        {
            var t = i / (double)Rate;
            var at = t % 1.5;
            if (at >= 1) continue;
            var hz = 220 * Math.Pow(2, (int)(t / 1.5) % 5 / 12.0);
            var env = Math.Min(1, Math.Min(at, 1 - at) / 0.03);
            for (var h = 1; h <= 8; h++) x[i] += (float)(0.2 * env / h * Math.Sin(2 * Math.PI * hz * h * t));
        }
        return x;
    }

    Song Started(double seconds = 12, double amp = 0.5)
    {
        var f = Path.Combine(dir, "night drive.wav");
        WavFile.Write(f, new AudioBuffer(44100, [Tone(seconds, 110, amp, 44100), Tone(seconds, 110, amp, 44100)]), 24);
        return producer.StartQuick(f, f);
    }
    Take Sung(Song s, float[]? x = null)
    {
        var file = producer.NextQuickRecording(s);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        WavFile.Write(file, new AudioBuffer(Rate, [x ?? Voice(8)]), 16);
        return producer.AddQuickTake(s, file, 0, 0);
    }

    // ---------- noise cleanup ----------

    [Fact]
    public void RoomNoiseGoesDownInThePausesAndTheVoiceStays()
    {
        var voice = Voice(9);
        var room = Noise(9, 0.01);
        var noisy = voice.Zip(room, (a, b) => a + b).ToArray();
        var clean = NoiseCleanup.Process(noisy);
        Assert.Equal(noisy.Length, clean.Length);
        Assert.InRange(Db(noisy, 1.15, 1.4) - Db(clean, 1.15, 1.4), 10, 20);
        Assert.InRange(Db(clean, 0.2, 0.8) - Db(noisy, 0.2, 0.8), -0.3, 0.3);
        // What is left is the voice itself, in time, not something like it.
        var off = clean.Zip(voice, (a, b) => a - b).ToArray();
        Assert.True(Db(off, 3.2, 3.8) < Db(voice, 3.2, 3.8) - 25);
    }

    [Fact]
    public void ATakeWithNoNoiseOrNoPauseIsLeftAlone()
    {
        var clean = Voice(6);
        Assert.Equal(clean, NoiseCleanup.Process(clean));
        var steady = Tone(4, 330, 0.3);
        Assert.Equal(steady, NoiseCleanup.Process(steady));
        var hiss = Noise(4, 0.3);   // breath all the way through: nothing louder to protect
        Assert.Equal(hiss, NoiseCleanup.Process(hiss));
        Assert.Equal(100, NoiseCleanup.Process(new float[100]).Length);
        Assert.All(NoiseCleanup.Process(new float[Rate]), v => Assert.Equal(0f, v));
    }

    [Fact]
    public async Task CleanupMakesAnotherMix()
    {
        var s = Started();
        Sung(s, Voice(8).Zip(Noise(8, 0.01), (a, b) => a + b).ToArray());
        var a = await producer.QuickMixAsync(s);
        s.VocalCleanup = "clean";
        Assert.NotEqual(a, await producer.QuickMixAsync(s));
    }

    // ---------- sounds ----------

    [Fact]
    public void WarmthMovesTheLowEndAndSoundsWithoutItAreAsBefore()
    {
        var x = new AudioBuffer(Rate, [Voice(3)]);
        var old = new VocalSound("Custom", 0.7, 0.5, 0.1, 0.2);
        Assert.Equal(-4 - 4 * (1 - 0.7), old.BodyDb, 6);
        Assert.Equal(old.BodyDb, (old with { Warmth = old.WarmthNow }).BodyDb, 6);
        double Low(VocalSound v)
        {
            var y = VocalChain.Process(x, v with { Smooth = 0, Echo = 0, Space = 0 }, new(100)).Channels[0];
            Biquad.LowPass(Rate, 200).Process(y);
            return Db(y, 0.2, 0.8);
        }
        Assert.InRange(Low(old with { Warmth = 1 }) - Low(old with { Warmth = 0 }), 3, 11);
        Assert.Equal(6, VocalSound.QuickPresets.Length);
        Assert.All(VocalSound.QuickPresets, p => Assert.NotNull(p.Warmth));
        // The studio's own list is as it was.
        Assert.Equal(["Clean", "Warm", "Radio", "Big Room", "Pop shine", "Lo-fi intimate"], VocalSound.Presets.Select(p => p.Name));
        Assert.All(VocalSound.Presets, p => Assert.Null(p.Warmth));
    }

    [Fact]
    public async Task MovingOnlyWarmthMakesAnotherMixAndItIsSaved()
    {
        var s = Started();
        Sung(s);
        var a = await producer.QuickMixAsync(s);
        producer.SetVocal(s, s.Vocal with { Warmth = 0.9 });
        var b = await producer.QuickMixAsync(s);
        Assert.NotEqual(a, b);
        Library.Save(s);
        Assert.Equal(0.9, Library.Load(producer.LibraryRoot).Single().Vocal.Warmth);
    }

    // ---------- the beat's key ----------

    static float[] Chords(params int[][] chords)
    {
        const int rate = (int)VocalAnalyzer.Rate;
        var x = new float[rate * 2 * chords.Length * 2];
        for (var i = 0; i < x.Length; i++)
        {
            var t = i / (double)rate;
            foreach (var n in chords[(int)(t / 2) % chords.Length])
                for (var h = 1; h <= 4; h++) x[i] += (float)(0.1 / h * Math.Sin(2 * Math.PI * 440 * Math.Pow(2, (n - 69) / 12.0) * h * t));
        }
        return x;
    }

    [Fact]
    public void HearsTheKeyOfABeatOrSaysNothing()
    {
        // Am F C G ends up as its relative major or minor; E7 settles it.
        Assert.Equal(new MusicalKey(9, true), BeatKey.Find(Chords([45, 57, 60, 64], [50, 57, 62, 65], [40, 56, 59, 64], [45, 57, 60, 64])));
        Assert.Equal(new MusicalKey(7, false), BeatKey.Find(Chords([43, 55, 59, 62], [48, 55, 60, 64], [50, 57, 62, 66], [43, 55, 59, 62])));
        Assert.Null(BeatKey.Find(Noise(8, 0.3)));
        Assert.Null(BeatKey.Find(new float[1000]));
    }

    // ---------- loudness ----------

    [Fact]
    public void AQuietSongComesUpToStreamingLoudnessAndALoudOneGoesDown()
    {
        foreach (var amp in new[] { 0.02, 0.6 })
        {
            var b = new AudioBuffer(44100, [Tone(5, 1000, amp, 44100), Tone(5, 1000, amp, 44100)]);
            StreamingMaster.Process(b);
            Assert.Equal(-14, Loudness.Integrated(b), 1);
        }
    }

    [Fact]
    public void PeaksStayUnderTheCeilingAlsoBetweenSamples()
    {
        // Quiet music with loud hits every half second, some of them between two samples (a quarter of the rate, 45 degrees off).
        var x = Tone(8, 300, 0.12, 44100);
        for (var hit = 0; hit < 15; hit++)
            for (var i = 0; i < 400; i++) x[10000 + hit * 22050 + i] += (float)(0.8 * Math.Exp(-i / 80.0) * Math.Sin(Math.PI / 2 * i + Math.PI / 4));
        var b = new AudioBuffer(44100, [x, (float[])x.Clone()]);
        var before = Loudness.Integrated(b);
        StreamingMaster.Process(b);
        Assert.InRange(StreamingMaster.TruePeakDb(b), -1.6, -0.9);
        Assert.True(Loudness.Integrated(b) > before + 3);
        // Between the hits nothing is distorted: it is still a clean tone, only louder.
        var part = b.Channels[0][(10000 + 8000)..(10000 + 8000 + 4410)];
        Assert.True(part.Max(MathF.Abs) / Math.Pow(10, Db(part, 0, 0.1, 44100) / 20) is > 1.35 and < 1.5);
    }

    [Fact]
    public void SilenceAndClipsTooShortToMeasureAreFine()
    {
        var s = AudioBuffer.Silence(44100, 2, 44100);
        StreamingMaster.Process(s);
        Assert.Equal(0, s.Peak());
        var click = new AudioBuffer(44100, [[0, 0.5f, 0]]);
        StreamingMaster.Process(click);
        Assert.InRange(click.Peak(), 0.8, 0.9);
    }

    // ---------- mix check ----------

    static float[] Through(Speakers s, float[] l, float[] r)
    {
        var x = new float[l.Length * 2];
        for (var i = 0; i < l.Length; i++) { x[2 * i] = l[i]; x[2 * i + 1] = r[i]; }
        var c = new SpeakerCheck();
        for (var at = 0; at < x.Length; at += 4800) c.Process(x, at, Math.Min(4800, x.Length - at), 2, Rate, s);
        return x.Where((_, i) => i % 2 == 0).ToArray();
    }

    [Fact]
    public void EachSpeakerSoundsLikeItself()
    {
        double Level(Speakers s, double hz) => Db(Through(s, Tone(1, hz, 0.1), Tone(1, hz, 0.1)), 0.5, 1) - Db(Tone(1, hz, 0.1), 0.5, 1);
        Assert.Equal(0, Level(Speakers.Full, 60), 6);
        Assert.True(Level(Speakers.Phone, 80) < Level(Speakers.Phone, 1000) - 35);
        Assert.True(Level(Speakers.Earbuds, 3800) > Level(Speakers.Earbuds, 500) + 3);
        Assert.True(Level(Speakers.Car, 70) > Level(Speakers.Car, 1000) + 3);
        Assert.True(Level(Speakers.Car, 10000) < Level(Speakers.Car, 1000) - 2);
        // A phone has one speaker: what is only on the right is heard on the left too.
        Assert.True(Db(Through(Speakers.Phone, new float[Rate], Tone(1, 1000, 0.1)), 0.5, 1) > -40);
        foreach (var s in Enum.GetValues<Speakers>()) Assert.True(Through(s, Tone(1, 100, 1), Tone(1, 100, 1)).Max(MathF.Abs) <= 1.0001f);
    }

    [Fact]
    public void SwitchingSpeakersDoesNotClick()
    {
        var x = Tone(1, 300, 0.4).SelectMany(v => new[] { v, v }).ToArray();
        var c = new SpeakerCheck();
        var order = new[] { Speakers.Full, Speakers.Phone, Speakers.Car, Speakers.Full, Speakers.Earbuds };
        for (var i = 0; i * 9600 < x.Length; i++) c.Process(x, i * 9600, 9600, 2, Rate, order[i % order.Length]);
        var step = Enumerable.Range(1, Rate - 1).Max(i => Math.Abs(x[2 * i] - x[2 * i - 2]));
        Assert.True(step < 0.05, $"{step}");
    }

    // ---------- compare ----------

    [Fact]
    public async Task ThePlainMixHasTheVoiceAsSungAndIsJustAsLoud()
    {
        var s = Started(amp: 0.002);
        Sung(s);
        producer.SetVocal(s, VocalSound.QuickPresets.Single(p => p.Name == "Big Ballad"));
        var shaped = await producer.QuickMixAsync(s);
        var plain = await producer.QuickMixAsync(s, plain: true);
        Assert.True(File.Exists(shaped));
        Assert.True(File.Exists(plain));
        AudioBuffer a = WavFile.Read(shaped), b = WavFile.Read(plain);
        Assert.InRange(Loudness.Integrated(a) - Loudness.Integrated(b), -1, 1);
        // No reverb: it stops when the singer stops.
        Assert.True(Db(b.Channels[0], 1.2, 1.4, b.SampleRate) < Db(a.Channels[0], 1.2, 1.4, a.SampleRate) - 6);
        // The export is the one with the sound, whatever was listened to last.
        Assert.Equal(File.ReadAllBytes(shaped), File.ReadAllBytes(await producer.QuickExportAsync(s)));
    }

    [Fact]
    public async Task MixesAskedForAtOnceDoNotGetInEachOthersWay()
    {
        var s = Started(6);
        var take = Sung(s);
        var one = producer.QuickMixAsync(s);
        var other = producer.QuickMixAsync(s, plain: true);
        take.Nudge = 0.2;
        var late = producer.QuickMixAsync(s);
        take.Nudge = 0;
        var back = producer.QuickMixAsync(s, plain: true);
        var files = await Task.WhenAll(one, other, late, back);
        Assert.Equal(3, files.Distinct().Count());
        Assert.Equal(0, take.LinedUp);
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => producer.QuickMixAsync(s, stop.Token));
        Assert.True(File.Exists(await producer.QuickMixAsync(s)));
    }

    // ---------- other files ----------

    [Fact]
    public async Task AnotherFormatIsMadeFromA16BitWav()
    {
        var s = Started(4);
        Sung(s, Voice(3));
        string? given = null;
        var f = await producer.QuickExportAsync(s, ext: ".mp3", convert: (wav, mp3) => { given = wav; Assert.Equal(44100, WavFile.Read(wav).SampleRate); File.WriteAllText(mp3, "mp3"); });
        Assert.Equal("Night Drive.mp3", Path.GetFileName(f));
        Assert.False(File.Exists(given));
        // When it can't be made, no half a file stays behind.
        await Assert.ThrowsAsync<InvalidOperationException>(() => producer.QuickExportAsync(s, ext: ".mp3", convert: (_, mp3) => { File.WriteAllText(mp3, "half"); throw new InvalidOperationException("no encoder"); }));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(f)!));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-12)]   // the beat as loud as it goes: past full scale on its own
    public async Task TheStemsStartTogetherAndAddUpToTheMix(double balance)
    {
        var s = Started(amp: 0.9);
        var take = Sung(s);
        take.Nudge = 0.1;
        producer.SetQuickBalance(s, balance);
        var zip = await producer.QuickStemsAsync(s);
        Assert.Equal("Night Drive stems.zip", Path.GetFileName(zip));
        var to = Path.Combine(dir, "stems");
        ZipFile.ExtractToDirectory(zip, to);
        Assert.Equal(["Night Drive - beat.wav", "Night Drive - vocal dry.wav", "Night Drive - vocal.wav", "Read me.txt"], Directory.GetFiles(to).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal));
        AudioBuffer Stem(string part) => WavFile.Read(Path.Combine(to, $"Night Drive - {part}.wav"));
        AudioBuffer beat = Stem("beat"), vocal = Stem("vocal"), dry = Stem("vocal dry");
        Assert.True(beat.Length == vocal.Length && beat.SampleRate == 44100 && dry.SampleRate == 44100);
        Assert.True(beat.Peak() < 1 && vocal.Peak() < 1);
        // Same balance as the mix.
        await producer.QuickMixAsync(s);
        var mix = producer.Mix(s);
        var (b, v) = StandaloneEngine.Parts(mix);
        Assert.Equal((double)b!.Peak() / v!.Peak(), (double)beat.Peak() / vocal.Peak(), 2);
        Assert.Equal(QuickVocalTests.Onset(WavFile.Read(take.File!)), QuickVocalTests.Onset(dry), 2);
        Assert.Contains("BPM", File.ReadAllText(Path.Combine(to, "Read me.txt")));
        Assert.Equal("Night Drive stems 2.zip", Path.GetFileName(await producer.QuickStemsAsync(s)));
    }

    // ---------- on to a music program ----------

    FlStudioEngine Fl()
    {
        var t = Path.Combine(dir, "Templates");
        Directory.CreateDirectory(t);
        FakeFlp.Make("25.2.3.5124", ("808 Kick", "", @"C:\FL\kick.wav")).Save(Path.Combine(t, "Basic.flp"));
        FakeFlp.Make("25.2.3.5124", ("Drums", "FPC", ""), ("Piano", "FL Keys", "")).Save(Path.Combine(t, "Chillout.flp"));
        var install = new FlStudioInstall { ExeOverride = Path.Combine(dir, "missing.exe") };
        install.ExtraTemplateDirs.Add(t);
        return new FlStudioEngine(install, new FlKit());
    }

    [Fact]
    public async Task AnFlProjectHasTheBeatAndTheVoiceAtTheSongsTempo()
    {
        var s = Started();
        producer.SetQuickTempo(s, 92.5);
        Sung(s);
        var file = FlStudioEngine.ProjectFile(await producer.QuickToFlAsync(s, Fl()));
        var p = FlpProject.Load(file);
        Assert.Equal(92.5, p.TempoBpm!.Value, 2);
        Assert.Contains(p.Channels(), c => c.Name == "Booth Vocal");
        Assert.Contains(p.Channels(), c => c.Name == "Booth Backing");
        var audio = Directory.GetFiles(Path.Combine(Path.GetDirectoryName(file)!, "Audio"));
        Assert.Equal(2, audio.Length);
        // Changing the quick song later doesn't take the project's sounds away, and a new project doesn't replace this one.
        var was = File.ReadAllBytes(file);
        producer.SetVocal(s, VocalSound.QuickPresets[3]);
        await producer.QuickMixAsync(s);
        var second = FlStudioEngine.ProjectFile(await producer.QuickToFlAsync(s, Fl()));
        Assert.NotEqual(file, second);
        Assert.Equal(was, File.ReadAllBytes(file));
        Assert.All(audio, f => Assert.True(File.Exists(f)));
        Assert.Equal("night drive", s.SessionName, ignoreCase: true);
    }

    [Fact]
    public async Task AQuickSongGoesOnInTheStudioAsASongOfItsOwn()
    {
        var s = Started(30);
        producer.SetQuickTempo(s, 92);
        s.BeatKey = new MusicalKey(2, true);
        var first = Sung(s);
        Sung(s);
        s.ChosenTake = first.Number;
        first.Nudge = 0.1;
        producer.SetVocal(s, VocalSound.QuickPresets[2]);
        producer.SetQuickBalance(s, 3);
        s.VocalCleanup = "clean";
        Library.Save(s);

        var studio = new Producer(Fl(), producer.LibraryRoot) { RenderPreviews = false };
        var made = await studio.FromQuickAsync(s);
        Assert.False(made.IsQuick);
        Assert.NotEqual(s.Folder, made.Folder);
        Assert.Equal((s.Title, 2, 1), (made.Title, made.Takes.Count, made.CurrentTake!.Number));
        Assert.Equal((s.Vocal, "clean", new MusicalKey(2, true)), (made.Vocal, made.VocalCleanup, made.Arrangement.Key));
        Assert.Equal(92, made.Arrangement.ExactBpm);
        Assert.Equal(-9, made.LaneFor(LaneRole.Backing)!.LevelDb);
        Assert.True(made.LaneFor(LaneRole.Click)!.Muted);
        Assert.Equal(WavFile.Read(first.File!).Channels[0], WavFile.Read(made.CurrentTake.File!).Channels[0]);
        Assert.StartsWith(made.Folder, made.BackingFile);

        // It works as any studio song: a version, one-tap changes, back to the steps, and it survives a restart.
        await studio.CommitVersionAsync(made, "mix");
        foreach (var tap in Enum.GetValues<OneTap>()) await studio.OneTapAsync(made, tap);
        Assert.True(Producer.CanVisit(made, GuideStep.Chords));
        var chords = studio.GuideOptions(made, GuideStep.Chords);
        Assert.NotEmpty(chords);
        foreach (var step in GuideStepInfo.All.Skip(1)) Assert.NotEmpty(studio.GuideOptions(made, step));
        Assert.Equal(2, Library.Load(producer.LibraryRoot).Count);

        // And the quick one is as it was.
        Library.Delete(made, producer.LibraryRoot);
        Assert.True(File.Exists(await producer.QuickMixAsync(s)));
        Assert.Equal(2, s.Takes.Count);
    }
}
