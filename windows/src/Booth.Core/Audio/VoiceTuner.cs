using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.Audio;

/// What the song says at a moment of the take: its key, the chord playing, and whether harmonies belong there.
/// Times are seconds into the take. Chords is one per bar, or null while the song has none yet.
public sealed record TuneContext(MusicalKey Key, IReadOnlyList<Chord>? Chords, double BarSeconds, double Offset,
    IReadOnlyList<Section>? HarmonySections = null)
{
    static readonly int[] Major = [0, 2, 4, 5, 7, 9, 11], Minor = [0, 2, 3, 5, 7, 8, 10];

    public int BarAt(double t) => (int)Math.Floor((t + Offset) / BarSeconds);
    public double BarStart(int bar) => bar * BarSeconds - Offset;
    public Chord? ChordAt(double t) => Chords is { } c && BarAt(t) is var b && b >= 0 && b < c.Count ? c[b] : null;
    public bool Harmonize(double t) => HarmonySections is null || HarmonySections.Any(s => BarAt(t) + 1 >= s.StartBar && BarAt(t) + 1 < s.EndBar);

    static int Pc(int n) => ((n % 12) + 12) % 12;
    public bool InScale(int note) => (Key.Minor ? Minor : Major).Contains(Pc(note - Key.Root));
    public bool InChord(int note, Chord? c) => c is not null && c.Quality.Intervals().Contains(Pc(note - c.RootIn(Key)));
}

/// One sung note: where it is (frames), the pitch it sits at, and the note Booth takes it to be.
public sealed record SungNote(int From, int To, double Centre, int Target, double Steady)
{
    public double Start => From * PitchTrack.FrameSeconds;
    public double End => To * PitchTrack.FrameSeconds;
    public double Seconds => End - Start;
}

/// A backing voice: the singer's own take, moved. Pan is -1 (left) to 1 (right).
public sealed record HarmonyVoice(float[] Samples, double Pan);

/// Corrects the lead towards the song's notes and sings backing harmonies with the same voice.
public static class VoiceTuner
{
    /// Raise when the sound changes, so vocals Booth already processed are made again.
    public const int Revision = 1;

    public sealed record Result(float[] Lead, IReadOnlyList<HarmonyVoice> Voices, IReadOnlyList<SungNote> Notes, double? FirstHarmony);

    public static Result Process(AudioBuffer take, PitchTrack pitch, VocalTuning tuning, TuneContext ctx)
    {
        var x = take.Mono();
        var notes = Notes(pitch, ctx);
        if (notes.Count == 0 || tuning.IsOff) return new(x, [], notes, null);
        var shifter = new VoiceShifter(x, take.SampleRate, pitch);
        var lead = x;
        if (tuning.Tunes)
        {
            var curve = Correction(pitch, notes, tuning.Tune);
            lead = shifter.Shift(t => Read(curve, t));
        }
        if (!tuning.Harmonizes) return new(lead, [], notes, null);

        var gate = HarmonyGate(pitch, ctx, out var first);
        if (first is null) return new(lead, [], notes, null);
        // Backing voices are always held close to the notes: they have to lock with the band, whatever the lead does.
        var close = Correction(pitch, notes, Math.Max(tuning.Tune, 0.8));
        HarmonyVoice Voice(float[] move, double pan, double delayMs, int seed)
        {
            var y = shifter.Shift(t => Read(close, t) + Read(move, t) + Wander(t, seed), through: 0.3f);
            return new(Place(y, gate, take.SampleRate, delayMs / 1000), pan);
        }
        float[] Line(bool above) => Smooth(Expand(Harmony(notes, ctx, above), pitch.Midi.Length), 5);
        var still = new float[pitch.Midi.Length];
        List<HarmonyVoice> voices = tuning.Harmony switch
        {
            HarmonyStyle.Double => [Voice(still, -0.7, 17, 1), Voice(still, 0.7, 26, 2)],
            HarmonyStyle.High => [Voice(Line(true), 0.35, 12, 3)],
            HarmonyStyle.Low => [Voice(Line(false), -0.35, 14, 4)],
            _ => [Voice(Line(true), 0.55, 12, 3), Voice(Line(false), -0.55, 16, 4)],
        };
        return new(lead, voices, notes, first);
    }

    // ---------- the notes ----------

    /// Splits the pitch into notes and decides which note of the song each one is meant to be.
    public static List<SungNote> Notes(PitchTrack pitch, TuneContext ctx)
    {
        var raw = new List<(int From, int To, double Centre, double Steady)>();
        foreach (var (from, to) in pitch.Voiced())
        {
            var p = pitch.Midi[from..to];
            var level = Smooth(p, 15);   // wide enough to look past vibrato
            var start = 0;
            for (var i = 1; i <= level.Length; i++)
            {
                if (i < level.Length && !NewNote(level, start, i)) continue;
                raw.Add((from + start, from + i, Centre(p, start, i), Steadiness(level, start, i)));
                start = i;
            }
        }
        if (raw.Count == 0) return [];

        // Someone singing without a band can be evenly flat or sharp. Allow for it when deciding which note was meant.
        double re = 0, im = 0, total = 0;
        foreach (var n in raw)
        {
            var w = (n.To - n.From) * n.Steady;
            re += w * Math.Cos(2 * Math.PI * n.Centre);
            im += w * Math.Sin(2 * Math.PI * n.Centre);
            total += w;
        }
        var lean = total > 0 && Math.Sqrt(re * re + im * im) / total > 0.6 ? Math.Atan2(im, re) / (2 * Math.PI) : 0;
        return raw.Select(n =>
        {
            var mid = (n.From + n.To) / 2.0 * PitchTrack.FrameSeconds;
            return new SungNote(n.From, n.To, n.Centre, Target(n.Centre - lean, (n.To - n.From) * PitchTrack.FrameSeconds, ctx, ctx.ChordAt(mid)), n.Steady);
        }).ToList();
    }

    /// The pitch has left the note that began at `start`, and stays away for at least 40 ms.
    static bool NewNote(float[] level, int start, int i)
    {
        if (i - start < 12 || level.Length - i < 12) return false;
        double sum = 0;
        var n = 0;
        // The note so far, without its last 60 ms: that may already be the slide to the next one.
        for (var k = Math.Max(start, i - 80); k < Math.Max(start + 1, i - 12); k++) { sum += level[k]; n++; }
        var here = sum / n;
        var side = Math.Sign(level[i] - here);
        for (var k = i; k < i + 8; k++) if ((level[k] - here) * side < 0.45) return false;
        return true;
    }

    /// The middle pitch of a note, leaving out the slide in and the fall at the end when there's room.
    static double Centre(float[] p, int from, int to)
    {
        var trim = (to - from) / 5;
        var mid = p[(from + trim)..(to - trim)];
        Array.Sort(mid);
        return mid[mid.Length / 2];
    }

    /// 1 for a held note, falling to 0 for a slide (which has no one pitch to correct to).
    static double Steadiness(float[] level, int from, int to)
    {
        var trim = (to - from) / 5;
        var part = level.AsSpan(from + trim, Math.Max(1, to - from - 2 * trim));
        float lo = float.MaxValue, hi = float.MinValue;
        foreach (var v in part) { lo = Math.Min(lo, v); hi = Math.Max(hi, v); }
        return Math.Clamp(1.6 - (hi - lo), 0, 1);
    }

    static int Target(double centre, double seconds, TuneContext ctx, Chord? chord)
    {
        var near = (int)Math.Round(centre);
        // A held note sung squarely between the scale's notes is a choice (a blue note, a raised 7th), not a mistake.
        if (seconds >= 0.2 && Math.Abs(centre - near) < 0.3) return near;
        return Enumerable.Range(near - 2, 5).Where(n => ctx.InScale(n) || ctx.InChord(n, chord)).MinBy(n => Math.Abs(n - centre));
    }

    // ---------- correction ----------

    /// Semitones to move the take by, per frame. Gentle settings move whole notes and leave vibrato and slides
    /// alone; towards 1 it also follows the wobble inside a note.
    public static float[] Correction(PitchTrack pitch, IReadOnlyList<SungNote> notes, double tune)
    {
        tune = Math.Clamp(tune, 0, 1);
        var o = new float[pitch.Midi.Length];
        var inside = tune * tune;
        var window = (int)Math.Round(30 - 24 * tune);   // each side: 150 ms down to 30 ms
        foreach (var n in notes)
        {
            var level = Smooth(pitch.Midi[n.From..n.To], window);
            for (var i = 0; i < level.Length; i++)
            {
                var sung = n.Centre + (level[i] - n.Centre) * inside;
                o[n.From + i] = (float)(Math.Clamp(n.Target - sung, -1.5, 1.5) * tune * n.Steady);
            }
        }
        return SmoothVoiced(o, pitch, (int)Math.Round(8 - 6 * tune));
    }

    // ---------- harmony ----------

    /// The harmony for each note, as semitones from the lead's note: the song's chord tones on held notes,
    /// the scale in passing, a third or so away, moving as little as it can. Notes held over a chord change
    /// are split there so the harmony can follow the chord.
    public static List<(int From, int To, int Move)> Harmony(IReadOnlyList<SungNote> notes, TuneContext ctx, bool above)
    {
        var o = new List<(int, int, int)>();
        int? last = null;
        var lastEnd = 0;
        foreach (var n in notes)
        {
            foreach (var (from, to) in SplitAtChords(n, ctx))
            {
                var chord = ctx.ChordAt((from + to) / 2.0 * PitchTrack.FrameSeconds);
                var held = Math.Clamp((to - from) * PitchTrack.FrameSeconds / 0.35, 0.2, 1);
                if (last is not null && (from - lastEnd) * PitchTrack.FrameSeconds > 1) last = null;   // a new phrase
                int best = 0;
                var bestCost = double.MaxValue;
                for (var iv = 3; iv <= 9; iv++)
                {
                    var note = n.Target + (above ? iv : -iv);
                    var inChord = ctx.InChord(note, chord);
                    if (!inChord && !ctx.InScale(note)) continue;
                    var cost = iv switch { 3 or 4 => 0, 5 => 0.3, 6 => 0.8, 7 => 0.5, _ => 0.35 };
                    if (chord is not null && !inChord)
                    {
                        cost += 1.2 * held;
                        if (ctx.InChord(note - 1, chord) || ctx.InChord(note + 1, chord)) cost += 0.4 * held;   // rubs against the band
                    }
                    if (last is { } l) cost += 0.07 * Math.Abs(note - l);
                    if (cost < bestCost) { bestCost = cost; best = note; }
                }
                o.Add((from, to, best - n.Target));
                last = best;
                lastEnd = to;
            }
        }
        return o;
    }

    static IEnumerable<(int From, int To)> SplitAtChords(SungNote n, TuneContext ctx)
    {
        const int least = 30;   // 150 ms: no flicks of a note just after the bar line
        var from = n.From;
        if (ctx.Chords is not null)
            for (var bar = ctx.BarAt(n.Start) + 1; ctx.BarStart(bar) < n.End; bar++)
            {
                var cut = (int)Math.Round(ctx.BarStart(bar) / PitchTrack.FrameSeconds);
                if (cut - from < least || n.To - cut < least || Equals(ctx.ChordAt(ctx.BarStart(bar) - 0.01), ctx.ChordAt(ctx.BarStart(bar) + 0.01))) continue;
                yield return (from, cut);
                from = cut;
            }
        yield return (from, n.To);
    }

    /// A move per frame; gaps between notes hold the nearest one, so a voice never slides through silence.
    static float[] Expand(List<(int From, int To, int Move)> line, int frames)
    {
        var o = new float[frames];
        for (var k = 0; k < line.Count; k++)
        {
            var until = k + 1 < line.Count ? line[k + 1].From : frames;
            for (var f = k == 0 ? 0 : line[k].From; f < until; f++) o[f] = line[k].Move;
        }
        return o;
    }

    /// 1 where the backing voices sing: the phrases inside the chosen parts, with a little room for consonants.
    static float[] HarmonyGate(PitchTrack pitch, TuneContext ctx, out double? first)
    {
        const int room = 24;   // 120 ms
        var o = new float[pitch.Midi.Length];
        first = null;
        foreach (var (from, to) in pitch.Voiced())
        {
            if (!ctx.Harmonize((from + to) / 2.0 * PitchTrack.FrameSeconds)) continue;
            first ??= from * PitchTrack.FrameSeconds;
            Array.Fill(o, 1f, Math.Max(0, from - room), Math.Min(o.Length, to + room) - Math.Max(0, from - room));
        }
        return Smooth(o, 4);
    }

    /// A few cents of slow drift, so a copy sounds like another take and not a machine.
    static double Wander(double t, int seed) =>
        0.05 * Math.Sin(2 * Math.PI * (0.31 + 0.07 * seed) * t + seed) + 0.03 * Math.Sin(2 * Math.PI * (0.83 + 0.05 * seed) * t + 2.4 * seed);

    static float[] Place(float[] y, float[] gate, int rate, double delay)
    {
        var o = new float[y.Length];
        var d = (int)(delay * rate);
        for (var i = d; i < y.Length; i++) o[i] = y[i - d] * Read(gate, (double)(i - d) / rate);
        return o;
    }

    // ---------- curves ----------

    static float Read(float[] curve, double seconds)
    {
        var f = Math.Clamp(seconds / PitchTrack.FrameSeconds, 0, curve.Length - 1);
        var i = (int)f;
        return curve[i] + (curve[Math.Min(i + 1, curve.Length - 1)] - curve[i]) * (float)(f - i);
    }

    /// Average over `side` frames each way (fewer at the ends).
    static float[] Smooth(float[] v, int side)
    {
        if (side <= 0) return v;
        var sum = new double[v.Length + 1];
        for (var i = 0; i < v.Length; i++) sum[i + 1] = sum[i] + v[i];
        var o = new float[v.Length];
        for (var i = 0; i < v.Length; i++)
        {
            int a = Math.Max(0, i - side), b = Math.Min(v.Length, i + side + 1);
            o[i] = (float)((sum[b] - sum[a]) / (b - a));
        }
        return o;
    }

    static float[] SmoothVoiced(float[] v, PitchTrack pitch, int side)
    {
        foreach (var (from, to) in pitch.Voiced()) Smooth(v[from..to], side).CopyTo(v, from);
        return v;
    }
}
