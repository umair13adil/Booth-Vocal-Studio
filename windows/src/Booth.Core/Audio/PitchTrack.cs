using System.Numerics;

namespace Booth.Core.Audio;

/// The sung pitch every 5 ms, precise enough to retune from (VocalAnalyzer's is coarser, for finding key and tempo).
/// YIN candidates per frame, then the smoothest path through them, so a breathy note doesn't jump an octave.
public sealed class PitchTrack
{
    public const double FrameSeconds = 0.005;
    const int Hop = 60, Window = 400, MinLag = 12, MaxLag = 184, Slots = 4;   // at 12 kHz: 65 Hz to 1 kHz

    /// MIDI note (fractional) per frame; NaN where there's no pitch. Frame i is centred on i * FrameSeconds.
    public float[] Midi { get; }

    PitchTrack(float[] midi) => Midi = midi;

    /// Stretches of continuous pitch as [from, to) frames.
    public List<(int From, int To)> Voiced(int minFrames = 10)
    {
        var o = new List<(int, int)>();
        for (var i = 0; i < Midi.Length;)
        {
            if (float.IsNaN(Midi[i])) { i++; continue; }
            var j = i;
            while (j < Midi.Length && !float.IsNaN(Midi[j])) j++;
            if (j - i >= minFrames) o.Add((i, j));
            i = j;
        }
        return o;
    }

    public static PitchTrack Of(AudioBuffer take)
    {
        var x = VocalAnalyzer.ToAnalysisRate(take);
        var frames = x.Length / Hop + 1;
        // Room for every window to run past the ends.
        const int pad = Window + MaxLag;
        var p = new float[x.Length + 2 * pad];
        x.CopyTo(p, pad);

        var level = new float[frames];
        for (var f = 0; f < frames; f++) level[f] = MathF.Sqrt(Dot(p, pad + f * Hop - Window / 2, pad + f * Hop - Window / 2, Window) / Window);
        var sorted = level.Order().ToArray();
        var loud = sorted.Length == 0 ? 0 : sorted[(int)((sorted.Length - 1) * 0.95)];
        var gate = Math.Max(0.0008f, loud * 0.03f);   // 30 dB under the loud parts

        var lag = new double[frames, Slots];
        var cost = new double[frames, Slots];
        Parallel.For(0, frames, f =>
        {
            for (var s = 0; s < Slots; s++) cost[f, s] = double.PositiveInfinity;
            if (level[f] > gate) Candidates(p, pad + f * Hop, f, lag, cost);
        });
        return new PitchTrack(BestPath(frames, lag, cost, level, gate));
    }

    static float Dot(float[] x, int a, int b, int n)
    {
        var sum = Vector<float>.Zero;
        var i = 0;
        for (; i <= n - Vector<float>.Count; i += Vector<float>.Count) sum += new Vector<float>(x, a + i) * new Vector<float>(x, b + i);
        var s = Vector.Sum(sum);
        for (; i < n; i++) s += x[a + i] * x[b + i];
        return s;
    }

    /// The deepest dips of YIN's normalised difference function around `centre`.
    static void Candidates(float[] x, int centre, int f, double[,] lag, double[,] cost)
    {
        Span<double> d = stackalloc double[MaxLag + 2];
        Span<double> norm = stackalloc double[MaxLag + 2];
        double sum = 0;
        norm[0] = 1;
        for (var t = 1; t <= MaxLag + 1; t++)
        {
            var a = centre - (Window + t) / 2;   // both windows straddle the centre, whatever the lag
            d[t] = Math.Max(0, (double)Dot(x, a, a, Window) + Dot(x, a + t, a + t, Window) - 2.0 * Dot(x, a, a + t, Window));
            sum += d[t];
            norm[t] = sum <= 1e-12 ? 1 : d[t] * t / sum;
        }
        for (var t = MinLag; t <= MaxLag; t++)
        {
            if (norm[t] >= 0.5 || norm[t] > norm[t - 1] || norm[t] >= norm[t + 1]) continue;
            double l = norm[t - 1], m = norm[t], r = norm[t + 1], curve = l - 2 * m + r;
            var shift = curve > 1e-12 ? Math.Clamp((l - r) / (2 * curve), -0.5, 0.5) : 0;
            // Twice the period fits just as well as the period: lean towards the shorter one.
            // The dip's true depth lies between samples; without it a bright voice loses to its own octave below.
            var depth = curve > 1e-12 ? m - (l - r) * (l - r) / (8 * curve) : m;
            var c = Math.Max(0, depth) + 0.06 * Math.Log2((double)t / MinLag);
            var worst = 0;
            for (var s = 1; s < Slots; s++) if (cost[f, s] > cost[f, worst]) worst = s;
            if (c < cost[f, worst]) { cost[f, worst] = c; lag[f, worst] = t + shift; }
        }
    }

    static float[] BestPath(int frames, double[,] lag, double[,] cost, float[] level, float gate)
    {
        const int un = Slots;            // the "no pitch" state
        const double unCost = 0.6, turn = 0.25, perOctave = 2.0;
        var midi = new float[frames];
        Array.Fill(midi, float.NaN);
        if (frames == 0) return midi;
        var back = new byte[frames, Slots + 1];
        var score = new double[Slots + 1];
        for (var f = 0; f < frames; f++)
        {
            var next = new double[Slots + 1];
            for (var s = 0; s <= un; s++)
            {
                var here = s == un ? (level[f] > gate ? unCost : 0) : cost[f, s];
                if (double.IsInfinity(here)) { next[s] = here; continue; }
                if (f == 0) { next[s] = here; continue; }
                var best = double.PositiveInfinity;
                for (var q = 0; q <= un; q++)
                {
                    if (double.IsInfinity(score[q])) continue;
                    var move = (s == un) != (q == un) ? turn : s == un ? 0 : perOctave * Math.Abs(Math.Log2(lag[f, s] / lag[f - 1, q]));
                    if (score[q] + move < best) { best = score[q] + move; back[f, s] = (byte)q; }
                }
                next[s] = best + here;
            }
            score = next;
        }
        var state = Array.IndexOf(score, score.Min());
        for (var f = frames - 1; f >= 0; f--)
        {
            if (state != un) midi[f] = (float)(69 + 12 * Math.Log2(VocalAnalyzer.Rate / lag[f, state] / 440));
            state = back[f, state];
        }
        return midi;
    }
}
