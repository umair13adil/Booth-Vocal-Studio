using Booth.Core.Audio;
using Booth.Core.Music;

namespace Booth.Core.Jam;

// Live jamming: the band's ears and decisions (pure logic, unit-tested; same rules as the Mac app).
//
// The singer leads. Every bar the brain looks at what was sung in the bar that is ending and decides the next bar:
// which chord, how hard the band plays, and which parts play. Decisions only ever land on a bar line, so the band
// always sounds in time even though it is reacting.

public enum JamPart { Drums, Bass, Keys, Pad }

public static class JamPartInfo
{
    public static readonly JamPart[] All = Enum.GetValues<JamPart>();
    public static string Title(this JamPart p) => p switch
    {
        JamPart.Drums => "Drums", JamPart.Bass => "Bass", JamPart.Keys => "Keys", _ => "Pad",
    };
    public static Booth.Core.Model.LaneRole Role(this JamPart p) => p switch
    {
        JamPart.Drums => Booth.Core.Model.LaneRole.Drums, JamPart.Bass => Booth.Core.Model.LaneRole.Bass,
        JamPart.Keys => Booth.Core.Model.LaneRole.Keys, _ => Booth.Core.Model.LaneRole.Pad,
    };
}

/// One pitch reading from the mic (about every 20–40 ms). Midi is null when not singing.
public readonly record struct JamFrame(double? Midi, double Rms);

public enum JamPhase { Listening, Playing, Vamp }

/// What the singer did in one bar.
public sealed record JamBarStats
{
    public double Voiced { get; init; }      // 0..1, share of readings with a pitch
    public double Level { get; init; }       // mean RMS of the voiced readings
    public double InKey { get; init; }       // 0..1, share of voiced readings on the key's scale
    public double[] PitchClasses { get; init; } = new double[12];
}

/// One bar the band played. Notes have bar = 1 (bar-relative beats).
public sealed class JamBar
{
    public int Bar { get; init; }
    public Chord? Chord { get; init; }
    public MusicalKey? Key { get; init; }
    public int Energy { get; init; }
    public JamPhase Phase { get; init; }
    public Dictionary<JamPart, List<NoteEvent>> Events { get; init; } = [];
    public JamBarStats Sung { get; set; } = new();

    public IReadOnlyList<NoteEvent> Notes(JamPart p) => Events.TryGetValue(p, out var n) ? n : [];
}

/// What the singer picks before the jam.
public sealed record JamSetup
{
    public Genre Genre { get; init; } = Genre.Lofi;
    public int Bpm { get; init; } = Genre.Lofi.DefaultBpm();
    public MusicalKey? Key { get; init; }       // null = Auto (Booth listens for it)
    public DrumStyle DrumStyle => Genre.DefaultDrums();
    public DrumKit Kit => Genre.DefaultKit();
    public double BarSeconds => 240.0 / Math.Max(Bpm, 30);
}

/// Finds the singer's key from a pitch-class histogram.
public sealed class KeyListener
{
    readonly double[] weights = new double[12];
    public int VoicedFrames { get; private set; }
    public IReadOnlyList<double> Weights => weights;

    public void Add(double midi, double weight = 1)
    {
        weights[(((int)Math.Round(midi)) % 12 + 12) % 12] += weight;
        VoicedFrames++;
    }

    /// Best guess and how far ahead of the runner-up it is (correlation units).
    public (MusicalKey Key, double Margin)? Guess
    {
        get
        {
            var g = VocalAnalyzer.KeyGuesses(weights);
            if (g.Count == 0) return null;
            var first = g[0];
            // A relative major/minor pair shares every note: only count a different tonic as a rival.
            var rival = g.Skip(1).FirstOrDefault(k => k.Key.Root != first.Key.Root && !JamBrain.Relative(k.Key, first.Key));
            return (first.Key, first.Score - (rival?.Score ?? 0));
        }
    }

    /// The note the singer keeps coming back to (for the drone before the key is known).
    public int? TonicGuess => VoicedFrames == 0 ? null : Guess?.Key.Root ?? Array.IndexOf(weights, weights.Max());
}

/// The band's decision maker. Not thread-safe: the live band calls it under a lock.
public sealed class JamBrain
{
    public JamSetup Setup { get; }
    public MusicalKey? Key { get; private set; }
    public bool KeyLocked { get; private set; }
    public JamPhase Phase { get; private set; } = JamPhase.Listening;
    public int Energy { get; private set; }
    public List<JamBar> Bars { get; } = [];

    public bool Hold { get; set; }
    (int Energy, int Bars)? forced;

    readonly KeyListener listener = new();
    readonly List<JamFrame> frames = [];
    int silentBars, voicedBars, templateStep;
    double? reference;

    public const double VoicedThreshold = 0.15;
    public const int BarsToLock = 3;

    public JamBrain(JamSetup setup)
    {
        Setup = setup;
        Key = setup.Key;
        KeyLocked = setup.Key is not null;
        if (KeyLocked) Phase = JamPhase.Playing;
    }

    public static bool Relative(MusicalKey a, MusicalKey b)
    {
        if (a.Minor == b.Minor) return false;
        var maj = a.Minor ? b : a;
        var min = a.Minor ? a : b;
        return (maj.Root + 9) % 12 == min.Root;
    }

    // ---------- input ----------

    public void Hear(JamFrame f)
    {
        frames.Add(f);
        if (f.Midi is { } m && !KeyLocked) listener.Add(m, Math.Clamp(f.Rms * 20, 0.2, 3));
    }

    public void LockKey()
    {
        if (KeyLocked) return;
        if ((listener.Guess?.Key ?? Key) is { } k) { Key = k; KeyLocked = true; }
    }

    public void Build() => forced = (3, 4);
    public void Drop() => forced = (0, 2);

    // ---------- the bar line ----------

    /// Closes the bar that is ending (scores what was sung) and decides the next one.
    public JamBar NextBar()
    {
        var stats = CloseBar();
        if (Bars.Count > 0) Bars[^1].Sung = stats;
        var sung = stats.Voiced >= VoicedThreshold;
        if (sung) { voicedBars++; silentBars = 0; } else if (Bars.Count > 0) silentBars++;

        if (!KeyLocked && listener.Guess is { } g)
        {
            Key = g.Key;
            if (voicedBars >= BarsToLock && (g.Margin > 0.04 || voicedBars >= BarsToLock + 2)) KeyLocked = true;
        }

        Phase = !KeyLocked ? JamPhase.Listening : silentBars >= 2 && voicedBars > 0 ? JamPhase.Vamp : JamPhase.Playing;

        // Energy: follow the singer one step per bar; the taps override for a few bars.
        int target;
        var tapped = forced is not null;
        if (forced is { } f)
        {
            target = f.Energy;
            forced = f.Bars > 1 ? (f.Energy, f.Bars - 1) : null;
        }
        else target = TargetEnergy(stats, reference, Phase);
        if (sung) reference = reference is { } r ? r * 0.85 + stats.Level * 0.15 : stats.Level;
        // builds climb one step a bar; a tapped Drop lands at once
        if (target > Energy) Energy++;
        else if (target < Energy) Energy = tapped ? target : Energy - 1;

        var n = Bars.Count + 1;
        JamBar bar;
        if (Phase == JamPhase.Listening)
        {
            bar = new JamBar { Bar = n, Key = Key, Energy = 0, Phase = Phase, Events = ListeningBar(listener.TonicGuess, voicedBars > 0) };
        }
        else
        {
            var k = Key!;
            var chord = ChooseChord(k, stats);
            var previous = Bars.Count > 0 ? Bars[^1].Energy : 0;
            bar = new JamBar { Bar = n, Chord = chord, Key = k, Energy = Energy, Phase = Phase, Events = Play(chord, k, Energy, previous, n, Setup) };
        }
        Bars.Add(bar);
        return bar;
    }

    JamBarStats CloseBar()
    {
        if (frames.Count == 0) return new JamBarStats();
        var voiced = frames.Where(f => f.Midi is not null).ToList();
        var pcs = new double[12];
        var inKey = 0;
        foreach (var f in voiced)
        {
            var m = f.Midi!.Value;
            pcs[(((int)Math.Round(m)) % 12 + 12) % 12] += Math.Max(0.2, f.Rms * 20);
            if (Key is { } k && PitchDetector.IsInKey(m, k)) inKey++;
        }
        var s = new JamBarStats
        {
            Voiced = (double)voiced.Count / frames.Count,
            Level = voiced.Count == 0 ? 0 : voiced.Average(f => f.Rms),
            InKey = voiced.Count == 0 ? 0 : (double)inKey / voiced.Count,
            PitchClasses = pcs,
        };
        frames.Clear();
        return s;
    }

    public static int TargetEnergy(JamBarStats s, double? reference, JamPhase phase)
    {
        if (phase == JamPhase.Vamp) return 1;
        if (s.Voiced < VoicedThreshold) return 1;
        var refLevel = Math.Max(reference ?? s.Level, 1e-4);
        var loud = s.Level / refLevel;
        // busier singing (more of the bar voiced) also lifts the band
        var drive = loud * (0.7 + 0.6 * Math.Min(1, s.Voiced));
        return drive > 1.3 ? 3 : drive > 0.95 ? 2 : drive > 0.65 ? 1 : 0;
    }

    /// Picks the next chord: what fits the notes just sung, nudged toward the genre's usual next chord.
    public Chord ChooseChord(MusicalKey k, JamBarStats sung)
    {
        var template = Energy >= 3 ? Progressions.Chorus(k, 0, false, Setup.Genre) : Progressions.Verse(k, 0, Setup.Genre);
        var expected = template[templateStep % template.Length];
        var current = Bars.Count > 0 ? Bars[^1].Chord : null;
        if (Hold && current is not null) return current;
        if (Phase == JamPhase.Vamp)
        {
            // two-bar loop on the last two chords, with the V chord as a turnaround every fourth silent bar
            if (silentBars % 4 == 0) return new Chord(7, k.Minor ? Quality.Min : Quality.Dom7);
            var played = Bars.Where(b => b.Chord is not null).Select(b => b.Chord!).ToList();
            return played.Count >= 2 ? played[^2] : expected;
        }
        templateStep++;
        if (sung.PitchClasses.Sum() <= 0) return expected;
        var palette = ChordFinder.Palette(k, ChordFinder.Style.Follow);
        if (!palette.Contains(expected)) palette.Add(expected);
        double Score(Chord c)
        {
            var s = ChordFinder.Fit(sung.PitchClasses, c, k);
            if (c.RootIn(k) == expected.RootIn(k)) s += 0.3;
            if (current is not null && c.RootIn(k) == current.RootIn(k)) s -= 0.15;
            return s;
        }
        var best = palette.MaxBy(Score) ?? expected;
        // keep the genre's colour (7ths etc.) when the template chord shares the root
        return best.RootIn(k) == expected.RootIn(k) ? expected : best;
    }

    // ---------- notes for one bar ----------

    /// While listening: soft hats to keep time, and an open fifth on the note the singer keeps returning to.
    public static Dictionary<JamPart, List<NoteEvent>> ListeningBar(int? tonic, bool sung)
    {
        var o = new Dictionary<JamPart, List<NoteEvent>>
        {
            [JamPart.Drums] = Enumerable.Range(0, 4).Select(i => new NoteEvent(1, 1 + i, 42, 50, 0.1)).ToList(),
        };
        if (tonic is { } t && sung)
        {
            var root = 48 + t;
            o[JamPart.Pad] = new[] { root, root + 7, root + 12 }.Select(n => new NoteEvent(1, 1, n, 52, 3.95)).ToList();
        }
        return o;
    }

    /// One bar of the band, made by Booth's arranger on a one-bar arrangement.
    public static Dictionary<JamPart, List<NoteEvent>> Play(Chord chord, MusicalKey key, int energy, int previousEnergy, int bar, JamSetup setup)
    {
        var kind = energy >= 3 ? SectionKind.Chorus : energy == 0 ? SectionKind.Intro : SectionKind.Verse;
        var a = Arrangement.For(setup.Genre, key, setup.Bpm) with
        {
            Sections = [new Section("Jam", 1, 1, kind)],
            CustomChords = [chord],
            PlayedBars = bar - 1,
            Stripped = energy == 1,
            Fills = bar % 4 == 0 && energy >= 2 ? 0.3 : 0,   // a one-bar section always "ends": fill only every 4th bar
        };
        static List<NoteEvent> OneBar(IEnumerable<NoteEvent> e) => e.Where(x => x.Bar == 1).ToList();
        var o = new Dictionary<JamPart, List<NoteEvent>> { [JamPart.Keys] = OneBar(Arranger.Keys(a)) };
        if (energy >= 1)
        {
            o[JamPart.Bass] = OneBar(Arranger.Bass(a));
            var d = Arranger.Drums(a);
            if (previousEnergy >= 3) d = d.Where(x => x.Note != 49).ToList();   // crash only on the first bar of a build
            o[JamPart.Drums] = OneBar(d);
        }
        if (energy == 0 || energy >= 3)
        {
            var vel = energy >= 3 ? 60 : 48;
            o[JamPart.Pad] = Arranger.Voicing(chord, key, 60).Select((n, j) => new NoteEvent(1, 1, n, vel - j * 3, 3.95)).ToList();
        }
        return o;
    }
}

/// After the jam: pick the part to keep.
public static class JamReview
{
    /// How good a bar of singing was: sung, and on the key.
    public static double Score(JamBar b) => b.Sung.Voiced * (0.4 + 0.6 * b.Sung.InKey);

    /// The best run of `length` bars (1-based start), preferring stretches the singer actually sang over.
    public static int BestWindow(IReadOnlyList<JamBar> bars, int length)
    {
        if (bars.Count <= length) return 1;
        int best = 1;
        var bestScore = -1.0;
        for (var start = 1; start <= bars.Count - length + 1; start++)
        {
            var s = bars.Skip(start - 1).Take(length).Sum(Score);
            if (s > bestScore + 1e-9) { bestScore = s; best = start; }
        }
        return best;
    }

    /// Song sections for kept bars: runs of full-band bars become choruses, the rest verses (at most 8 bars each).
    public static List<Section> Sections(IReadOnlyList<JamBar> bars)
    {
        var o = new List<Section>();
        int verse = 0, chorus = 0, bar = 1, i = 0;
        while (i < bars.Count)
        {
            var isChorus = bars[i].Energy >= 3;
            var j = i;
            while (j < bars.Count && (bars[j].Energy >= 3) == isChorus && j - i < 8) j++;
            var len = j - i;
            string name;
            if (isChorus) { chorus++; name = chorus == 1 ? "Chorus" : $"Chorus {chorus}"; }
            else { verse++; name = verse == 1 ? "Verse" : $"Verse {verse}"; }
            o.Add(new Section(name, bar, len, isChorus ? SectionKind.Chorus : SectionKind.Verse));
            bar += len;
            i = j;
        }
        return o;
    }
}
