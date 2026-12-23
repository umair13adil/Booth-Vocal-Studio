using System.Text.Json;
using Booth.App;
using Booth.Core.Audio;
using Booth.Core.Engine;
using Booth.Core.Memory;
using Booth.Core.Model;
using Booth.Core.Music;
using Xunit;

namespace Booth.Core.Tests;

public sealed class QuickVocalTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "booth-quick-" + Guid.NewGuid());
    readonly Producer producer;
    public QuickVocalTests() { Directory.CreateDirectory(dir); producer = new Producer(new StandaloneEngine(), Path.Combine(dir, "Songs")); }
    public void Dispose() => Directory.Delete(dir, true);

    static float[] Sine(int rate, double seconds, double hz, double amp, double from = 0, double to = double.MaxValue) =>
        Enumerable.Range(0, (int)(rate * seconds)).Select(i => i / (double)rate is var t && t >= from && t < to ? (float)(amp * Math.Sin(2 * Math.PI * hz * t)) : 0f).ToArray();

    string Wav(string name, int rate, params float[][] channels)
    {
        var f = Path.Combine(dir, name);
        WavFile.Write(f, new AudioBuffer(rate, channels), 24);
        return f;
    }

    /// Short thumps at a steady tempo.
    string Beat(double bpm, double seconds, int rate = 44100, string name = "night drive.wav")
    {
        var x = new float[(int)(rate * seconds)];
        for (var t = 0.0; t < seconds; t += 60 / bpm)
            for (int s = (int)(t * rate), i = 0; i < rate / 12 && s + i < x.Length; i++) x[s + i] = (float)(0.8 * Math.Exp(-i / (rate * 0.02)) * Math.Sin(2 * Math.PI * 110 * i / rate));
        return Wav(name, rate, x, (float[])x.Clone());
    }

    static double Rms(float[] x, double from, double to, int rate)
    {
        var part = x[(int)(from * rate)..(int)(to * rate)];
        return Math.Sqrt(part.Average(v => (double)v * v));
    }

    internal static double Onset(AudioBuffer b, float over = 0.02f) => Array.FindIndex(b.Channels[0], v => Math.Abs(v) > over) / (double)b.SampleRate;

    Song Started(double bpm = 100, double seconds = 12) { var f = Beat(bpm, seconds); return producer.StartQuick(f, f); }

    Take Sung(Song s, double from = 2, double lag = 0, double nudge = 0)
    {
        var file = producer.NextQuickRecording(s);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        WavFile.Write(file, new AudioBuffer(48000, [Sine(48000, 8, 330, 0.3, from, from + 3)]), 16);
        return producer.AddQuickTake(s, file, lag, nudge);
    }

    static SongMix MixOf(string? vocal, string? beat, double beatDb = 0, params MixLane[] lanes) => new()
    {
        Title = "x", Arrangement = Arrangement.For(Genre.Acoustic, new MusicalKey(0, false), 100), Lanes = lanes,
        VocalFile = vocal, BackingFile = beat, BackingLevelDb = beatDb,
    };

    async Task<AudioBuffer> Render(SongMix mix)
    {
        var song = Started();
        await producer.Engine.SyncAsync(song, mix, producer.Log);
        return WavFile.Read(await producer.Engine.RenderAsync(song, Path.Combine(dir, "out.wav"), producer.Log));
    }

    // ---------- the engine ----------

    [Fact]
    public async Task MixesABeatAndAVocalOfDifferentRates()
    {
        var beat = Wav("b.wav", 44100, Sine(44100, 4, 200, 0.4, 0, 2), Sine(44100, 4, 200, 0.4, 0, 2));
        var vocal = Wav("v.wav", 48000, Sine(48000, 4, 500, 0.5, 2, 3));
        var mix = await Render(MixOf(vocal, beat, beatDb: -6));
        Assert.Equal((44100, 2, 4 * 44100), (mix.SampleRate, mix.Channels.Length, mix.Length));
        Assert.Equal(0.4 * 0.501 / Math.Sqrt(2), Rms(mix.Channels[0], 0.5, 1.5, 44100), 2);
        Assert.Equal(0.5 / Math.Sqrt(2), Rms(mix.Channels[1], 2.2, 2.8, 44100), 2);
        Assert.True(Rms(mix.Channels[0], 3.2, 3.9, 44100) < 0.001);
    }

    [Fact]
    public async Task LetsTheVoiceRingOutAfterTheBeatAndKeepsRoomAboveFullScale()
    {
        var mix = await Render(MixOf(Wav("v.wav", 48000, Sine(48000, 6, 300, 0.8, 0, 3)), Wav("b.wav", 48000, Sine(48000, 2, 300, 0.8))));
        Assert.InRange(mix.Seconds, 2.99, 3.01);
        Assert.InRange(mix.Peak(), 1.55, 1.65);
    }

    [Fact]
    public async Task RefusesASongWhoseBandItCannotPlay()
    {
        var keys = new MixLane(LaneRole.Keys, "Piano", [new NoteEvent(1, 1, 60, 90, 1)], 0, false);
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => producer.Engine.SyncAsync(Started(), MixOf(null, null, 0, keys), producer.Log));
        Assert.Contains("FL Studio or Ardour", e.Message);
    }

    [Fact]
    public void ResamplingKeepsTheSoundAndAddsNoNoise()
    {
        var tone = Resampler.To(new AudioBuffer(48000, [Sine(48000, 1, 1000, 0.5)]), 44100);
        var ideal = Sine(44100, 1, 1000, 0.5);
        Assert.Equal(ideal.Length, tone.Length);
        Assert.True(Enumerable.Range(2000, 40000).Max(i => Math.Abs(ideal[i] - tone.Channels[0][i])) < 0.001);
        // Too high for 44.1 kHz: gone, not folded back into hearing.
        Assert.True(Rms(Resampler.To(new AudioBuffer(48000, [Sine(48000, 1, 23500, 0.5)]), 44100).Channels[0], 0.1, 0.9, 44100) < 0.001);
        Assert.Equal(96000, Resampler.To(new AudioBuffer(8000, [new float[8000]]), 96000).Length);
    }

    // ---------- takes ----------

    [Fact]
    public void TheLagIsTheMiddleReading()
    {
        var lag = new TakeLag();
        lag.Read(0.1, 0);   // nothing heard yet
        for (var i = 0; i < 4; i++) lag.Read(1 + i * 0.03 + 0.21, 1 + i * 0.03);
        Assert.Null(lag.Seconds);
        lag.Read(3, 1.2);   // a hiccup
        lag.Read(1.36, 1.15);
        Assert.Equal(0.21, lag.Seconds!.Value, 3);
        lag.Reset();
        Assert.Null(lag.Seconds);
    }

    [Fact]
    public async Task ATakeIsLinedUpWithTheBeatAndTheRecordingIsLeftAlone()
    {
        var s = Started();
        var take = Sung(s, from: 2.2, lag: 0.2);
        var recorded = File.ReadAllBytes(take.Recording!);
        await producer.QuickMixAsync(s);
        Assert.Equal(2.0, Onset(WavFile.Read(take.File!)), 2);
        take.Nudge = 0.05;
        await producer.QuickMixAsync(s);
        Assert.Equal(2.05, Onset(WavFile.Read(take.File!)), 2);
        take.Nudge = 0.3;   // more than the lag: silence goes in front
        await producer.QuickMixAsync(s);
        Assert.Equal(2.3, Onset(WavFile.Read(take.File!)), 2);
        Assert.Equal(recorded, File.ReadAllBytes(take.Recording!));
    }

    [Fact]
    public async Task ANudgeSavedJustBeforeBoothClosedStillCounts()
    {
        var s = Started();
        var take = Sung(s);
        await producer.QuickMixAsync(s);
        take.Nudge = -0.1;
        Library.Save(s);
        var back = Library.Load(producer.LibraryRoot).Single();
        await producer.QuickMixAsync(back);
        Assert.Equal(1.9, Onset(WavFile.Read(back.CurrentTake!.File!)), 2);
    }

    // ---------- the song ----------

    [Fact]
    public void ABeatStartsASongWithItsNameAndTempo()
    {
        var s = Started(bpm: 92, seconds: 30);
        Assert.Equal("Night Drive", s.Title);
        Assert.True(s.IsQuick);
        Assert.StartsWith(s.Folder, s.BackingFile);
        var (bpm, _) = Producer.HearBeat(s);
        Assert.InRange(bpm!.Value, 91, 93);
        producer.SetQuickTempo(s, bpm.Value);
        Assert.InRange(s.Seconds, 30, 33);
        var back = Library.Load(producer.LibraryRoot).Single();
        Assert.True(back.IsQuick);
        Assert.Contains("Quick · 0 takes", back.Subtitle);
    }

    [Theory]
    [InlineData("Night Drive (type beat).mp3", "Night Drive")]
    [InlineData("drake_type_beat_moonlight.wav", "Drake Moonlight")]
    [InlineData("beat 3.mp3", "Quick song")]
    public void ASongIsNamedAfterItsBeat(string file, string title) => Assert.Equal(title, producer.StartQuick(Beat(100, 4), file).Title);

    [Fact]
    public void AFileThatIsNoBeatMakesNoSong()
    {
        Assert.Throws<InvalidOperationException>(() => producer.StartQuick(Wav("s.wav", 44100, new float[44100 * 5]), "s.wav"));
        Assert.Throws<InvalidOperationException>(() => producer.StartQuick(Wav("t.wav", 44100, Sine(44100, 1, 200, 0.5)), "t.wav"));
        Assert.Empty(Library.Load(producer.LibraryRoot));
    }

    [Fact]
    public async Task TheExportIsTheMixThatWasHeardAtStreamingLoudness()
    {
        var s = Started();
        Sung(s);
        var heard = await producer.QuickMixAsync(s);
        var first = await producer.QuickExportAsync(s);
        Assert.Equal("Night Drive.wav", Path.GetFileName(first));
        Assert.Equal(File.ReadAllBytes(heard), File.ReadAllBytes(first));
        var song = WavFile.Read(first);
        Assert.InRange(StreamingMaster.TruePeakDb(song), -30, -0.95);
        Assert.InRange(Loudness.Integrated(song), -16, -13.5);
        Assert.Equal("Night Drive 2.wav", Path.GetFileName(await producer.QuickExportAsync(s)));
        Assert.Empty(Directory.EnumerateFiles(s.Folder, "*.flp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task ExportingASongWithASlashInItsNameWorks()
    {
        var s = Started();
        Sung(s);
        s.Title = "Me / You?";
        Assert.True(File.Exists(await producer.QuickExportAsync(s)));
    }

    [Fact]
    public async Task EveryChangeMakesANewMixAndOldOnesAreCleanedUp()
    {
        var s = Started();
        Sung(s);
        var a = await producer.QuickMixAsync(s);
        Assert.Equal(a, await producer.QuickMixAsync(s));
        producer.SetQuickBalance(s, 6);
        Assert.Equal(6, producer.QuickBalance(s));
        var b = await producer.QuickMixAsync(s);
        Assert.NotEqual(a, b);
        producer.SetVocal(s, VocalSound.Preset("Big Room"));
        var c = await producer.QuickMixAsync(s);
        Assert.Equal([c], Directory.GetFiles(Path.GetDirectoryName(c)!));
        Assert.Single(Directory.GetFiles(Path.Combine(s.Folder, "Booth", "Vocal")));
        Sung(s, from: 4);
        Assert.NotEqual(c, await producer.QuickMixAsync(s));
    }

    [Fact]
    public async Task MovingASliderWhileMixingDoesNotChangeThatMix()
    {
        var s = Started();
        Sung(s);
        var making = producer.QuickMixAsync(s);
        producer.SetVocal(s, VocalSound.Preset("Radio"));
        var before = WavFile.Read(await making);
        var radio = WavFile.Read(await producer.QuickMixAsync(s));
        s.Vocal = VocalSound.QuickPresets[0];
        var clean = WavFile.Read(await producer.QuickMixAsync(s));
        Assert.Equal(clean.Channels[0], before.Channels[0]);
        Assert.NotEqual(radio.Channels[0], before.Channels[0]);
    }

    [Fact]
    public async Task SaysWhatIsMissing()
    {
        var s = Started();
        Assert.Contains("take", (await Assert.ThrowsAsync<InvalidOperationException>(() => producer.QuickMixAsync(s))).Message);
        Sung(s);
        File.Delete(s.BackingFile!);
        Assert.Contains("beat", (await Assert.ThrowsAsync<InvalidOperationException>(() => producer.QuickMixAsync(s))).Message);
    }

    // ---------- beside the studio ----------

    [Fact]
    public void QuickSongsTeachBoothNothingAboutTheStudio()
    {
        var s = Started();
        Sung(s);
        Assert.Null(SongFacts.Of(s));
        Assert.Null(new BoothMemory().Unheard(s));
    }

    [Fact]
    public void SettingsFromBeforeQuickVocalStayInTheStudio()
    {
        var old = JsonSerializer.Deserialize<Settings>("""{"Engine":"ardour","SetupDone":true}""")!;
        Assert.Null(old.AppMode);
        Assert.Equal("ardour", old.Engine);
    }

    [Theory]
    [InlineData(@"beat.MP3", true)]
    [InlineData(@"beat.m4a", true)]
    [InlineData(@"beat.flp", false)]
    [InlineData(@"beat", false)]
    public void KnowsWhatCanBeABeat(string file, bool ok) => Assert.Equal(ok, QuickVocalViewModel.IsAudio(file));
}
