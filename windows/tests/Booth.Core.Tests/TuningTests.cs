using Booth.Core.Agent;
using Booth.Core.Audio;
using Booth.Core.Model;
using Booth.Core.Music;
using System.Text.Json;

namespace Booth.Core.Tests;

public class TuningTests
{
    const int Rate = 44100;
    static readonly MusicalKey AMinor = new(9, true);
    static readonly Chord Am = new(0, Quality.Min), F = new(8, Quality.Maj), C = new(3, Quality.Maj), G = new(10, Quality.Maj);

    /// A sung line: pulses through two vowel formants, with vibrato. Each note is (midi, seconds); midi 0 is a rest.
    static AudioBuffer Sing((double Midi, double Seconds)[] notes, double vibrato = 0.3)
    {
        var x = new float[(int)(notes.Sum(n => n.Seconds) * Rate)];
        double phase = 0;
        var i = 0;
        foreach (var (midi, seconds) in notes)
        {
            var len = (int)(seconds * Rate);
            for (var k = 0; k < len && i < x.Length; k++, i++)
            {
                if (midi == 0) continue;
                var t = (double)k / Rate;
                var hz = Hz(midi + vibrato * Math.Sin(2 * Math.PI * 5.5 * t));
                phase += hz / Rate;
                double v = 0;
                for (var h = 1; h * hz < 5000; h++)
                    v += (Bump(h * hz, 700, 130) + 0.6 * Bump(h * hz, 1800, 200) + 0.03) * Math.Sin(2 * Math.PI * h * phase);
                x[i] = (float)(0.15 * v * Math.Min(1, Math.Min(k, len - k) / (0.01 * Rate)));
            }
        }
        return new AudioBuffer(Rate, [x]);
    }

    static double Hz(double midi) => 440 * Math.Pow(2, (midi - 69) / 12);
    static double Bump(double f, double centre, double width) => Math.Exp(-Math.Pow((f - centre) / width, 2) / 2);

    /// The middle pitch between two moments.
    static double PitchOf(float[] x, double from, double to)
    {
        var p = PitchTrack.Of(new AudioBuffer(Rate, [x])).Midi[(int)(from / PitchTrack.FrameSeconds)..(int)(to / PitchTrack.FrameSeconds)].Where(v => !float.IsNaN(v)).Order().ToArray();
        Assert.NotEmpty(p);
        return p[p.Length / 2];
    }

    static TuneContext Song(params Chord[] chords) => new(AMinor, chords.Length == 0 ? null : chords, 2, 0);

    [Theory]
    [InlineData(43)]   // a low man's voice
    [InlineData(57)]
    [InlineData(69)]
    [InlineData(79)]   // a high woman's voice
    public void HearsThePitchToAFewCents(double midi)
    {
        var p = PitchTrack.Of(Sing([(midi, 1)], vibrato: 0));
        var middle = p.Midi[40..160];
        Assert.All(middle, v => Assert.InRange(v, midi - 0.05, midi + 0.05));
    }

    [Fact]
    public void SilenceAndNoiseHaveNoNotes()
    {
        Assert.Empty(PitchTrack.Of(new AudioBuffer(Rate, [new float[Rate]])).Voiced());
        var r = new Random(1);
        var hiss = Enumerable.Range(0, Rate).Select(_ => (float)(r.NextDouble() - 0.5) * 0.2f).ToArray();
        Assert.Empty(VoiceTuner.Notes(PitchTrack.Of(new AudioBuffer(Rate, [hiss])), Song()));
        Assert.Empty(PitchTrack.Of(new AudioBuffer(Rate, [[]])).Voiced());
    }

    [Fact]
    public void NoShiftLeavesTheTakeAlone()
    {
        var take = Sing([(57, 0.8), (0, 0.2), (60, 0.8)]);
        var same = new VoiceShifter(take.Channels[0], Rate, PitchTrack.Of(take)).Shift(_ => 0);
        for (var i = 0; i < same.Length; i++) Assert.Equal(take.Channels[0][i], same[i], 1e-3);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(-5)]
    [InlineData(8)]
    public void ShiftingMovesThePitchButKeepsTheVowel(double semitones)
    {
        var take = Sing([(55, 1.5)], vibrato: 0);
        var y = new VoiceShifter(take.Channels[0], Rate, PitchTrack.Of(take)).Shift(_ => semitones);
        Assert.InRange(PitchOf(y, 0.2, 1.3), 55 + semitones - 0.05, 55 + semitones + 0.05);
        // The vowel's two peaks stay where they were: a plain speed-up would move 1800 Hz by the same ratio.
        double Band(float[] s, double lo, double hi)
        {
            double e = 0;
            for (var f = lo; f < hi; f += 10)
            {
                double re = 0, im = 0;
                for (var i = Rate / 2; i < Rate / 2 + 8192; i++) { re += s[i] * Math.Cos(2 * Math.PI * f * i / Rate); im += s[i] * Math.Sin(2 * Math.PI * f * i / Rate); }
                e += re * re + im * im;
            }
            return e;
        }
        Assert.True(Band(y, 1500, 2100) > 3 * Band(y, 2300, 2900));
        Assert.True(Band(y, 1500, 2100) > 3 * Band(y, 1050, 1400));
    }

    [Fact]
    public void NaturalTuningPullsNotesInAndTightLandsThem()
    {
        // A, C, E, D, each a different amount off.
        var take = Sing([(57.35, 0.8), (59.7, 0.8), (64.25, 0.8), (61.75, 0.8)]);
        var pitch = PitchTrack.Of(take);
        int[] right = [57, 60, 64, 62];
        double Off(float[] x) => Enumerable.Range(0, 4).Average(i => Math.Abs(PitchOf(x, i * 0.8 + 0.2, i * 0.8 + 0.7) - right[i]));
        var before = Off(take.Channels[0]);
        var natural = Off(VoiceTuner.Process(take, pitch, new VocalTuning(VocalTuning.Natural), Song()).Lead);
        var tight = Off(VoiceTuner.Process(take, pitch, new VocalTuning(1), Song()).Lead);
        Assert.InRange(natural, 0.05, before * 0.55);
        Assert.True(tight < 0.04, $"tight is {tight * 100:0} cents off");
    }

    [Fact]
    public void NaturalTuningKeepsVibrato()
    {
        var take = Sing([(57.3, 1.6)], vibrato: 0.4);
        double Depth(float[] x) { var m = PitchTrack.Of(new AudioBuffer(Rate, [x])).Midi[60..260]; return m.Max() - m.Min(); }
        var y = VoiceTuner.Process(take, PitchTrack.Of(take), new VocalTuning(VocalTuning.Natural), Song()).Lead;
        Assert.InRange(Depth(y), 0.8 * Depth(take.Channels[0]), 1.1 * Depth(take.Channels[0]));
    }

    [Fact]
    public void ATakeSungEvenlyFlatGoesUpNotDown()
    {
        // About 40 cents flat throughout. The C, at 59.45, is nearer to B; on its own it would be tuned to the wrong note.
        var take = Sing([(56.6, 0.7), (59.45, 0.7), (63.6, 0.7), (61.6, 0.7), (58.6, 0.7), (56.6, 0.7)], vibrato: 0.1);
        Assert.Equal([57, 60, 64, 62, 59, 57], VoiceTuner.Notes(PitchTrack.Of(take), Song()).Where(n => n.Seconds > 0.3).Select(n => n.Target));
    }

    [Fact]
    public void AHeldNoteOutsideTheScaleIsLeftOnItsPitch()
    {
        var notes = VoiceTuner.Notes(PitchTrack.Of(Sing([(57, 0.8), (56.1, 0.8), (57, 0.8)], 0.1)), Song());   // a raised 7th
        Assert.Contains(notes, n => n.Target == 56);
    }

    static SungNote Note(double from, double to, int midi) =>
        new((int)(from / PitchTrack.FrameSeconds), (int)(to / PitchTrack.FrameSeconds), midi, midi, 1);

    [Fact]
    public void HeldHarmoniesAreChordTonesAndNeverCrossTheLead()
    {
        var song = Song(Am, F, C, G);
        SungNote[] notes = [Note(0, 1.9, 69), Note(2, 3.9, 69), Note(4, 5.9, 67), Note(6, 7.9, 71)];
        foreach (var above in new[] { true, false })
            foreach (var (from, to, move) in VoiceTuner.Harmony(notes, song, above))
            {
                var t = (from + to) / 2.0 * PitchTrack.FrameSeconds;
                var lead = notes.First(n => t >= n.Start && t < n.End).Target;
                Assert.InRange(above ? move : -move, 3, 9);
                Assert.True(song.InChord(lead + move, song.ChordAt(t)), $"{lead + move} over {song.ChordAt(t)}");
            }
    }

    [Fact]
    public void ANoteHeldOverAChordChangeMovesTheHarmonyOnTheBarLine()
    {
        var line = VoiceTuner.Harmony([Note(1, 3, 67)], Song(C, G), above: false);   // G held from C to G major
        Assert.Equal(2, line.Count);
        Assert.Equal(400, line[0].To);
        Assert.Equal(400, line[1].From);
        // Without known chords there's nothing to follow: one third below, in the scale.
        Assert.Single(VoiceTuner.Harmony([Note(1, 3, 67)], Song(), above: false));
    }

    [Fact]
    public void HarmoniesSingOnlyInTheirParts()
    {
        var take = Sing([(57, 1.8), (0, 0.4), (60, 1.6), (0, 0.4), (57, 1.8)]);
        var song = Song(Am, F, C) with { HarmonySections = [new Section("Chorus", 2, 1, SectionKind.Chorus)] };
        var r = VoiceTuner.Process(take, PitchTrack.Of(take), new VocalTuning(0, HarmonyStyle.Both), song);
        Assert.Equal(2, r.Voices.Count);
        Assert.InRange(r.FirstHarmony!.Value, 2.1, 2.3);
        double Energy(float[] x, double a, double b) => x[(int)(a * Rate)..(int)(b * Rate)].Sum(v => (double)v * v);
        foreach (var v in r.Voices)
        {
            Assert.Equal(0, Energy(v.Samples, 0, 1.9));
            Assert.Equal(0, Energy(v.Samples, 4.2, 6));
            Assert.True(Energy(v.Samples, 2.4, 3.6) > 1);
        }
        Assert.InRange(PitchOf(r.Voices[0].Samples, 2.5, 3.6), 62.8, 69.2);
        Assert.InRange(PitchOf(r.Voices[1].Samples, 2.5, 3.6), 50.8, 57.2);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.5)]
    [InlineData(1)]
    public void HarmoniesSitBelowTheLeadByTheChosenAmount(double level)
    {
        var tuning = new VocalTuning(0, HarmonyStyle.Both, HarmonyWhere.Whole, level);
        var take = Sing([(57, 2)]);
        var r = VoiceTuner.Process(take, PitchTrack.Of(take), tuning, Song(Am));
        var options = new VocalChain.Options(120, Effects: false);
        var with = VocalChain.Process(take, VocalSound.Presets[0], options with { Normalize = false }, r.Voices, tuning.HarmonyDb);
        var without = VocalChain.Process(take, VocalSound.Presets[0], options with { Normalize = false });
        double lead = 0, back = 0;
        for (var c = 0; c < 2; c++)
            for (var i = Rate / 4; i < Rate * 7 / 4; i++) { lead += Math.Pow(without.Channels[c][i], 2); back += Math.Pow(with.Channels[c][i] - without.Channels[c][i], 2); }
        Assert.Equal(tuning.HarmonyDb, 10 * Math.Log10(back / lead), 1.0);
    }

    static async Task WithSong(Func<Producer, Song, Task> test)
    {
        var root = Path.Combine(Path.GetTempPath(), $"booth-tuning-{Guid.NewGuid():N}");
        try
        {
            var p = new Producer(new FakeEngine(), root);
            var song = await p.StartSongAsync("Tuned", "", Genre.Lofi, AMinor, 120);
            var file = p.NextTakeFile(song);
            // Intro 4 bars, verse 8, chorus from bar 13 (24 s at 120 BPM).
            WavFile.Write(file, Sing([(0, 8), (57.3, 1.5), (0, 14.5), (60.3, 1.5), (0, 1)]), 24);
            p.AddTake(song, file);
            await test(p, song);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public Task TuningIsKeptPerVersionAndSurvivesASave() => WithSong(async (p, song) =>
    {
        await p.BuildBandAsync(song);
        var plain = p.ProcessedVocal(song);
        Assert.DoesNotContain("tuned", plain);
        var tuning = new VocalTuning(0.6, HarmonyStyle.High);
        p.SetTuning(song, tuning);
        var v2 = await p.CommitVersionAsync(song, tuning.Summary);
        var tuned = p.ProcessedVocal(song);
        Assert.NotEqual(plain, tuned);
        Assert.Equal(tuning, p.LoadSongs().Single().Tuning);
        Assert.Equal(tuning, p.LoadSongs().Single().Versions[^1].Tuning);

        p.SetVocal(song, VocalSound.Preset("Warm"));   // another preset keeps the tuning
        Assert.Equal(tuning, song.Tuning);
        await p.RestoreAsync(song, song.Versions[0]);
        Assert.True(song.Tuning.IsOff);
        await p.RestoreAsync(song, v2);
        Assert.Equal(tuning, song.Tuning);
        Assert.Equal(tuned, p.ProcessedVocal(song));
    });

    [Fact]
    public Task NewChordsMakeNewHarmoniesAndPreviewStartsWhereTheySing() => WithSong((p, song) =>
    {
        p.SetTuning(song, new VocalTuning(0, HarmonyStyle.High));
        var before = p.ProcessedVocal(song);
        p.ApplyOneTap(song, OneTap.NewChords);
        Assert.NotEqual(before, p.ProcessedVocal(song));
        Assert.InRange(p.PreviewVocal(song, song.Vocal).Start, 23, 24);          // half a second before the chorus line
        Assert.Equal(0, p.PreviewVocal(song, song.Vocal, VocalTuning.Off).Start);
        return Task.CompletedTask;
    });

    [Fact]
    public void AGuidedSongHarmonisesInTheKeyUntilItsChordsArePicked()
    {
        var song = new Song
        {
            Arrangement = Arrangement.For(Genre.Lofi, AMinor, 120), Vocal = VocalSound.Presets[0], Guide = new GuideState(),
        };
        Assert.Null(Producer.TuneContextFor(song, VocalTuning.Off).Chords);
        song.Arrangement = song.Arrangement with { CustomChords = [Am, F] };
        Assert.NotNull(Producer.TuneContextFor(song, VocalTuning.Off).Chords);
        // No chorus to keep them for: "Choruses" means the whole song.
        song.Arrangement = song.Arrangement with { Sections = [new Section("Take", 1, 8, SectionKind.Verse)] };
        Assert.Null(Producer.TuneContextFor(song, new VocalTuning(0, HarmonyStyle.High)).HarmonySections);
    }

    [Fact]
    public void SongsSavedBeforeTuningOpenWithItOff()
    {
        var song = new Song { Arrangement = Arrangement.For(Genre.Lofi, AMinor, 85), Vocal = VocalSound.Presets[0] };
        var node = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(song, Library.Json))!.AsObject();
        Assert.True(node.Remove("tuning"));
        Assert.True(node.Deserialize<Song>(Library.Json)!.Tuning.IsOff);
    }

    [Fact]
    public void AskBoothCanTuneAndHarmonise()
    {
        var song = new Song { Arrangement = Arrangement.For(Genre.Lofi, AMinor, 85), Vocal = VocalSound.Presets[0] };
        song.Lanes.Add(new Lane { Role = LaneRole.Vocal });
        var plan = LocalPlanner.Parse("""{"steps":[{"do":"tuning","tune":0.6,"harmony":"both","harmony_level":3},{"do":"tuning","harmony":"choir"}],"reply":"ok"}""");
        Assert.Equal(1, plan.Dropped);
        var step = Assert.Single(plan.Steps);
        var tools = BoothAgent.Tools(new Producer(new FakeEngine(), Path.GetTempPath()), song, (_, _) => { });
        tools.Single(t => t.Name == step.Tool).Run(step.Input);
        Assert.Equal(new VocalTuning(0.6, HarmonyStyle.Both, HarmonyWhere.Choruses, 1), song.Tuning);
        Assert.Null(AskGuard.Local("backing vocals louder", song));   // not the lead's level
        Assert.NotNull(AskGuard.Local("vocals louder", song));
    }
}
