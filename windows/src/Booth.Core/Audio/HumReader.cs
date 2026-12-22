namespace Booth.Core.Audio;

/// One sung syllable of a hum ("da"), in seconds of the recording. Held notes want a strong word with an open vowel.
public sealed record HumNote(double Start, double Seconds, double Midi, bool Held)
{
    public double End => Start + Seconds;
}

/// One line of the tune: the notes between two breaths.
public sealed record HumLine(IReadOnlyList<HumNote> Notes)
{
    public double Start => Notes[0].Start;
    public double End => Notes[^1].End;
    /// The rhythm as dots, with a dash for held notes: "• • — • —".
    public string Rhythm => string.Join(" ", Notes.Select(n => n.Held ? "—" : "•"));
    /// Which syllables are held, counted from 1.
    public IReadOnlyList<int> HeldAt => Notes.Select((n, i) => (n, i)).Where(x => x.n.Held).Select(x => x.i + 1).ToList();
}

/// Hears where the syllables of a hummed tune are, and where its lines end. It works from the sound alone, on this computer.
/// A syllable starts where the voice opens again after a dip ("da da da"), or, when someone hums without opening their mouth,
/// where the note changes.
public static class HumReader
{
    const double Step = 60 / VocalAnalyzer.Rate;   // 5 ms
    const int Window = 240;                        // 20 ms
    const double FarBelow = 25;                    // dB under the singing: silence
    const double Shortest = 0.07;                  // a blip, not a syllable
    /// Lines longer than this are cut at their longest note: nobody sings 15 syllables without a place to rest.
    public const int LongestLine = 14;

    public static List<HumLine> Read(string wavPath) => Read(VocalAnalyzer.ToAnalysisRate(WavFile.Read(wavPath)));

    /// `x` is mono at VocalAnalyzer.Rate.
    public static List<HumLine> Read(float[] x)
    {
        var a = VocalAnalyzer.Analyze(x);
        var level = Loudness(x);
        var pitchAt = PitchPerStep(a, level.Length);
        var sung = Enumerable.Range(0, level.Length).Where(i => !double.IsNaN(pitchAt[i])).Select(i => level[i]).Order().ToList();
        if (sung.Count * Step < 0.3) return [];
        var floor = sung[(int)(sung.Count * 0.9)] - FarBelow;
        for (var i = 0; i < level.Length; i++)
            if (double.IsNaN(pitchAt[i]) || level[i] < floor) { level[i] = floor - 10; pitchAt[i] = double.NaN; }

        var byVoice = ByVoice(level, pitchAt, floor);
        var byNote = byVoice.SelectMany(s => ByNote(s, pitchAt)).ToList();
        // "da da da": one opening per syllable, so a slide inside one "da" stays one syllable.
        // "mmm": few openings and many notes, so each note is a syllable.
        var closed = byNote.Count - byVoice.Count > 0.5 * byVoice.Count;
        var spans = closed ? byNote : byVoice;
        return Lines(spans.Select(s => (s.From * Step, (s.To - s.From) * Step, Median(pitchAt, s.From, s.To))).ToList());
    }

    readonly record struct Span(int From, int To);

    /// Loudness in dB every 5 ms, lightly smoothed.
    static double[] Loudness(float[] x)
    {
        const int hop = (int)(Step * VocalAnalyzer.Rate + 0.5);
        var n = Math.Max(0, (x.Length - Window) / hop);
        var raw = new double[n];
        for (var i = 0; i < n; i++)
        {
            double s = 0;
            for (var k = 0; k < Window; k++) s += x[i * hop + k] * x[i * hop + k];
            raw[i] = s / Window;
        }
        var o = new double[n];
        for (var i = 0; i < n; i++)
        {
            double s = 0; var c = 0;
            for (var k = Math.Max(0, i - 2); k <= Math.Min(n - 1, i + 2); k++) { s += raw[k]; c++; }
            o[i] = 10 * Math.Log10(Math.Max(s / c, 1e-9));
        }
        return o;
    }

    /// The analyzer's pitch, resampled to 5 ms steps and averaged over about one vibrato cycle.
    static double[] PitchPerStep(VocalAnalysis a, int n)
    {
        var smooth = new double[a.Pitch.Length];
        for (var i = 0; i < smooth.Length; i++)
        {
            smooth[i] = double.NaN;
            if (float.IsNaN(a.Pitch[i])) continue;
            double s = 0; var c = 0;
            for (var k = Math.Max(0, i - 4); k <= Math.Min(smooth.Length - 1, i + 4); k++)
                // Only frames of the same note, or a neighbour would drag the average along.
                if (!float.IsNaN(a.Pitch[k]) && Math.Abs(a.Pitch[k] - a.Pitch[i]) < 1.5) { s += a.Pitch[k]; c++; }
            smooth[i] = s / c;
        }
        var o = new double[n];
        // A frame looks at 85 ms, so it still hears a voice that starts or stops inside it.
        var centre = 1024 / 2.0 / VocalAnalyzer.Rate;
        for (var i = 0; i < n; i++)
        {
            var f = (int)Math.Round((i * Step + Window / 2.0 / VocalAnalyzer.Rate - centre) / a.FrameSeconds);
            o[i] = double.NaN;
            foreach (var near in (int[])[f, f - 1, f + 1, f - 2, f + 2])
                if (near >= 0 && near < smooth.Length && !double.IsNaN(smooth[near])) { o[i] = smooth[near]; break; }
        }
        return o;
    }

    /// Cuts the recording where the voice dips and opens again.
    static List<Span> ByVoice(double[] level, double[] pitch, double floor)
    {
        const double dip = 3.5, clearDip = 4.5;
        // Hills between valleys at least `dip` deep on both sides.
        var valleys = new List<int>();
        double top = double.MinValue, low = double.MaxValue;
        int lowAt = 0; var falling = false;
        for (var i = 0; i < level.Length; i++)
        {
            if (!falling)
            {
                if (level[i] > top) top = level[i];
                else if (level[i] < top - dip) { falling = true; low = level[i]; lowAt = i; }
            }
            else if (level[i] < low) { low = level[i]; lowAt = i; }
            else if (level[i] > low + dip) { valleys.Add(lowAt); falling = false; top = level[i]; }
        }
        var edges = new List<int> { 0 };
        edges.AddRange(valleys);
        edges.Add(level.Length);
        var spans = new List<Span>();
        for (var k = 0; k + 1 < edges.Count; k++)
        {
            int from = edges[k], to = edges[k + 1];
            while (from < to && level[from] < floor) from++;
            while (to > from && level[to - 1] < floor) to--;
            if (to > from) spans.Add(new Span(from, to));
        }
        // A shallow dip on one note is vibrato or a wobble, and a blip belongs to the note it touches.
        for (var k = 1; k < spans.Count;)
        {
            Span l = spans[k - 1], r = spans[k];
            var touching = r.From - l.To <= 1;
            double Peak(Span s) { var m = double.MinValue; for (var i = s.From; i < s.To; i++) m = Math.Max(m, level[i]); return m; }
            var depth = Math.Min(Peak(l), Peak(r)) - level[Math.Min(r.From, level.Length - 1)];
            var sameNote = Math.Abs(Median(pitch, l.From, l.To) - Median(pitch, r.From, r.To)) < 0.8;
            var blip = (l.To - l.From) * Step < Shortest || (r.To - r.From) * Step < Shortest;
            if (touching && (blip || (sameNote && depth < clearDip))) { spans[k - 1] = new Span(l.From, r.To); spans.RemoveAt(k); }
            else k++;
        }
        return spans.Where(s => (s.To - s.From) * Step >= Shortest).ToList();
    }

    /// Cuts one opening of the voice where the note changes and stays changed.
    static IEnumerable<Span> ByNote(Span s, double[] pitch)
    {
        var steady = (int)(0.1 / Step);
        var from = s.From;
        var centre = double.NaN;
        for (var i = s.From; i < s.To; i++)
        {
            if (double.IsNaN(pitch[i])) continue;
            if (double.IsNaN(centre)) { centre = pitch[i]; continue; }
            if (Math.Abs(pitch[i] - centre) < 0.8) { centre += (pitch[i] - centre) * 0.03; continue; }
            // The new note has to hold still for a moment: a slide or a scoop doesn't.
            var end = Math.Min(s.To, i + steady);
            var still = end - i == steady;
            for (var k = i; still && k < end; k++) still = Math.Abs(pitch[k] - pitch[i]) < 0.5;
            if (!still) continue;
            if ((i - from) * Step >= Shortest) { yield return new Span(from, i); from = i; }
            centre = pitch[i];
        }
        yield return new Span(from, s.To);
    }

    static double Median(double[] p, int from, int to)
    {
        var v = new List<double>();
        for (var i = from; i < to; i++) if (!double.IsNaN(p[i])) v.Add(p[i]);
        if (v.Count == 0) return double.NaN;
        v.Sort();
        return v[v.Count / 2];
    }

    // ---------- lines ----------

    static List<HumLine> Lines(List<(double Start, double Seconds, double Midi)> notes)
    {
        if (notes.Count == 0) return [];
        double Mid(IEnumerable<double> v) { var l = v.Order().ToList(); return l[l.Count / 2]; }
        var pace = notes.Count > 1 ? Mid(notes.Zip(notes.Skip(1), (p, q) => q.Start - p.Start)) : 0.5;
        var usual = Mid(notes.Select(n => n.Seconds));
        var held = Math.Max(0.4, usual * 1.6);
        // Slow, short notes have rests between them, so a breath has to be longer than those.
        var breath = Math.Clamp(pace * 0.9, 0.35, 0.8);

        var lines = new List<List<HumNote>> { new() };
        foreach (var n in notes)
        {
            var cur = lines[^1];
            if (cur.Count > 0 && n.Start - cur[^1].End > breath) lines.Add(cur = []);
            cur.Add(new HumNote(n.Start, n.Seconds, n.Midi, n.Seconds >= held));
        }
        // A lone note close to its neighbour is the line's pickup or its tail.
        for (var i = 0; i < lines.Count && lines.Count > 1; i++)
        {
            if (lines[i].Count > 1) continue;
            var before = i > 0 ? lines[i][0].Start - lines[i - 1][^1].End : double.MaxValue;
            var after = i + 1 < lines.Count ? lines[i + 1][0].Start - lines[i][0].End : double.MaxValue;
            if (Math.Min(before, after) > 1) continue;
            var to = before <= after ? i - 1 : i;
            lines[to] = [.. lines[to], .. lines[to + 1]];
            lines.RemoveAt(to + 1);
            i--;
        }
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            if (l.Count <= LongestLine) continue;
            var cut = Enumerable.Range(3, l.Count - 7).MaxBy(k => l[k + 1].Start - l[k].Start);
            lines[i] = l[..(cut + 1)];
            lines.Insert(i + 1, l[(cut + 1)..]);
            i--;
        }
        return lines.Select(l => new HumLine(l)).ToList();
    }
}
