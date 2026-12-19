using Booth.Core.Audio;
using Booth.Core.Jam;
using Booth.Core.Music;

namespace Booth.Core.Tests;

// Same checks as Tests/BoothTests/JamTests.swift, plus the Windows band's built-in synth.
public class JamTests
{
    static readonly MusicalKey AMinor = new(9, true);
    static readonly MusicalKey CMajor = new(0, false);

    static JamSetup Keyed(MusicalKey? k = null) => new() { Key = k ?? AMinor };

    /// Feeds one bar of readings: the given MIDI notes spread over the bar at a level.
    static void Sing(JamBrain brain, double?[] notes, double rms = 0.1, int frames = 40)
    {
        for (var i = 0; i < frames; i++)
        {
            var n = notes.Length == 0 ? null : notes[i * notes.Length / frames];
            brain.Hear(new JamFrame(n, n is null ? 0.002 : rms));
        }
    }

    [Fact]
    public void FindsTheKeyFromSinging()
    {
        var brain = new JamBrain(new JamSetup { Bpm = 90 });
        brain.NextBar();
        double?[] phrase = [69, 72, 76, 74, 72, 71, 69, 64];
        for (var i = 0; i < 5; i++) { Sing(brain, phrase); brain.NextBar(); }
        Assert.True(brain.KeyLocked);
        Assert.True(brain.Key == AMinor || brain.Key == CMajor, $"heard {brain.Key?.LongName}");
        Assert.Equal(JamPhase.Playing, brain.Phase);
        Assert.NotNull(brain.Bars[^1].Chord);
    }

    [Fact]
    public void ListensBeforeTheKeyIsKnown()
    {
        var first = new JamBrain(new JamSetup()).NextBar();
        Assert.Equal(JamPhase.Listening, first.Phase);
        Assert.Null(first.Chord);
        Assert.NotEmpty(first.Notes(JamPart.Drums));
        Assert.Empty(first.Notes(JamPart.Bass));
    }

    [Fact]
    public void ChordFitsWhatWasSung()
    {
        var brain = new JamBrain(Keyed());
        brain.NextBar();
        // lean on D, F, A where the genre would play F: the band follows the voice to D minor (iv)
        Sing(brain, [62, 65, 69, 62]);
        var bar = brain.NextBar();
        Assert.Equal(2, bar.Chord!.RootIn(AMinor));
    }

    [Fact]
    public void HoldKeepsTheChord()
    {
        var brain = new JamBrain(Keyed());
        brain.NextBar();
        Sing(brain, [69, 72, 76]); var a = brain.NextBar();
        brain.Hold = true;
        Sing(brain, [65, 69, 72]); var b = brain.NextBar();
        Assert.Equal(a.Chord, b.Chord);
    }

    [Fact]
    public void LouderSingingBuildsTheBand()
    {
        var brain = new JamBrain(Keyed());
        brain.NextBar();
        for (var i = 0; i < 4; i++) { Sing(brain, [69, 72, 76, 72], 0.05); brain.NextBar(); }
        var settled = brain.Energy;
        for (var i = 0; i < 4; i++) { Sing(brain, [69, 72, 76, 72], 0.2); brain.NextBar(); }
        Assert.True(brain.Energy > settled);
        Assert.Equal(3, brain.Energy);
        Assert.NotEmpty(brain.Bars[^1].Notes(JamPart.Pad));
    }

    [Fact]
    public void DropIsImmediateAndBuildClimbs()
    {
        var brain = new JamBrain(Keyed());
        brain.Build();
        var energies = new List<int> { brain.NextBar().Energy };
        for (var i = 0; i < 2; i++) { Sing(brain, [69, 72]); energies.Add(brain.NextBar().Energy); }
        Assert.Equal([1, 2, 3], energies);
        brain.Drop();
        Sing(brain, [69, 72]);
        Assert.Equal(0, brain.NextBar().Energy);
    }

    [Fact]
    public void VampsWhenTheSingerStops()
    {
        var brain = new JamBrain(Keyed());
        brain.NextBar();
        for (var i = 0; i < 3; i++) { Sing(brain, [69, 72, 76]); brain.NextBar(); }
        for (var i = 0; i < 3; i++) { Sing(brain, []); brain.NextBar(); }
        Assert.Equal(JamPhase.Vamp, brain.Phase);
        Assert.NotNull(brain.Bars[^1].Chord);
        Sing(brain, [69, 72, 76]); brain.NextBar();
        Assert.Equal(JamPhase.Playing, brain.Phase);
    }

    [Fact]
    public void BarsStayInsideOneBar()
    {
        foreach (var g in GenreInfo.All)
            for (var e = 0; e <= 3; e++)
            {
                var parts = JamBrain.Play(new Chord(0, Quality.Min7), AMinor, e, e, 4, new JamSetup { Genre = g, Key = AMinor, Bpm = g.DefaultBpm() });
                Assert.NotEmpty(parts[JamPart.Keys]);
                foreach (var notes in parts.Values)
                    foreach (var n in notes)
                    {
                        Assert.Equal(1, n.Bar);
                        Assert.InRange(n.Beat, 1, 4.999);
                        Assert.InRange(n.Note, 0, 127);
                    }
                Assert.Equal(e == 0, !parts.TryGetValue(JamPart.Drums, out var d) || d.Count == 0);
            }
    }

    [Fact]
    public void CrashOnlyStartsABuild()
    {
        var c = new Chord(0, Quality.Min);
        var first = JamBrain.Play(c, AMinor, 3, 2, 1, Keyed());
        var second = JamBrain.Play(c, AMinor, 3, 3, 2, Keyed());
        Assert.Contains(first[JamPart.Drums], n => n.Note == 49);
        Assert.DoesNotContain(second[JamPart.Drums], n => n.Note == 49);
    }

    static List<JamBar> Bars(int n, Func<int, int> energy) =>
        Enumerable.Range(1, n).Select(b => new JamBar { Bar = b, Chord = new Chord(0, Quality.Min), Key = AMinor, Energy = energy(b), Phase = JamPhase.Playing }).ToList();

    [Fact]
    public void BestWindowAndSections()
    {
        var bars = Bars(20, b => b > 12 ? 3 : 2);
        for (var i = 8; i < 16; i++) bars[i].Sung = new JamBarStats { Voiced = 0.9, Level = 0.1, InKey = 0.9 };
        Assert.Equal(9, JamReview.BestWindow(bars, 8));
        var secs = JamReview.Sections(bars.Skip(8).Take(8).ToList());
        Assert.Equal(8, secs.Sum(s => s.Bars));
        Assert.Equal([SectionKind.Verse, SectionKind.Chorus], secs.Select(s => s.Kind));
        Assert.Equal(1, secs[0].StartBar);
    }

    [Fact]
    public void TakeRenumbersKeptBars()
    {
        var bars = Bars(6, _ => 2);
        foreach (var b in bars) b.Events[JamPart.Bass] = [new NoteEvent(1, 1, 45, 90, 1)];
        var take = new JamTake(new JamSetup(), bars, "none.wav", 0);
        Assert.Equal([1, 2], take.Events(JamPart.Bass, 3, 2).Select(e => e.Bar));
    }

    static float[] SungArpeggios(int rate, double barSeconds, int bars)
    {
        double[] notes = [57, 60, 64, 60, 57, 64, 62, 60];
        var x = new float[(int)(bars * barSeconds * rate)];
        for (var i = 0; i < x.Length; i++)
        {
            var t = (double)i / rate;
            var f = 440 * Math.Pow(2, (notes[(int)(t / (barSeconds / 2)) % notes.Length] - 69) / 12);
            x[i] = (float)(0.3 * Math.Sin(2 * Math.PI * f * t) + 0.1 * Math.Sin(4 * Math.PI * f * t));
        }
        return x;
    }

    [Fact]
    public void SimulatedJamFromASungMelody()
    {
        var setup = new JamSetup { Bpm = 90 };
        var bars = JamSimulator.Run(SungArpeggios(12000, setup.BarSeconds, 12), 12000, setup);
        Assert.True(bars.Count >= 12, $"{bars.Count} bars");
        var key = bars.Last().Key;
        Assert.True(key == AMinor || key == CMajor, $"heard {key?.LongName}");
        Assert.All(bars.TakeLast(4), b => Assert.NotNull(b.Chord));
        Assert.True(bars[5].Sung.Voiced > 0.5);
    }

    [Fact]
    public void LiveBandPlaysInTimeAndStaysClean()
    {
        var band = new JamBand(Keyed(), 48000);
        var planned = new List<JamBar>();
        band.BarPlanned += planned.Add;
        var buf = new float[480];
        var all = new List<float>();
        var seconds = 4 * band.Setup.BarSeconds + JamBand.LeadIn;
        for (var i = 0; i < seconds * 100; i++)
        {
            // the singer sings A minor notes the whole time
            band.Hear(new JamFrame(69 + (i / 50 % 3) * 3, 0.1));
            band.Render(buf, 0, buf.Length);
            all.AddRange(buf);
        }
        Assert.InRange(planned.Count, 4, 5);
        Assert.All(all, s => Assert.True(float.IsFinite(s) && Math.Abs(s) <= 1));
        // the band is audible after the lead-in, silent before it
        var lead = (int)(JamBand.LeadIn * 48000);
        Assert.True(all.Take(lead - 100).Max(MathF.Abs) < 1e-6);
        Assert.True(all.Skip(lead).Max(MathF.Abs) > 0.05);
    }

    [Fact]
    public void MutedPartsAreSilent()
    {
        var band = new JamBand(Keyed(), 48000);
        foreach (var p in JamPartInfo.All) band.SetMuted(p, true);
        var buf = new float[48000 * 3];
        band.Render(buf, 0, buf.Length);
        Assert.True(buf.Max(MathF.Abs) < 1e-6);
    }

    [Fact]
    public void KeptVocalStartsOnBarOne()
    {
        var dir = Directory.CreateTempSubdirectory("jam").FullName;
        var rate = 48000;
        var setup = new JamSetup { Bpm = 120, Key = AMinor };   // 2 s bars
        // 0.5 s of lead, then a click at the start of each bar
        var x = new float[(int)((0.5 + 4 * 2) * rate)];
        for (var b = 0; b < 4; b++) x[(int)((0.5 + b * 2) * rate)] = 0.9f;
        var src = Path.Combine(dir, "jam.wav");
        WavFile.Write(src, new AudioBuffer(rate, [x]), 24);
        var take = new JamTake(setup, Bars(4, _ => 2), src, 0.5);
        var dst = Path.Combine(dir, "kept.wav");
        take.WriteVocal(3, 2, dst);
        var kept = WavFile.Read(dst).Mono();
        Assert.Equal(2 * 2 * rate, kept.Length);
        Assert.True(kept[0] > 0.5f, "bar 3's click lands on the kept bar 1");
        Assert.True(kept[2 * rate] > 0.5f);
    }
}
