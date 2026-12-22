using System.Numerics;

namespace Booth.Core.Audio;

/// Moves a sung note up or down while keeping the voice's own character (TD-PSOLA): the take is cut into
/// grains, one per vibration of the vocal cords, and the grains are laid out closer together or further apart.
/// Each grain keeps its shape, so vowels don't turn into a chipmunk's. Parts without pitch pass through.
public sealed class VoiceShifter
{
    readonly float[] x;
    readonly int rate;
    /// Per voiced stretch: where each vibration sits, in samples.
    readonly List<double[]> stretches = [];

    public VoiceShifter(float[] samples, int sampleRate, PitchTrack pitch)
    {
        x = samples;
        rate = sampleRate;
        var guide = (float[])samples.Clone();
        Biquad.LowPass(sampleRate, 900).Process(guide);
        var voiced = pitch.Voiced();
        var found = new double[]?[voiced.Count];
        Parallel.For(0, voiced.Count, i => found[i] = Marks(guide, pitch, voiced[i].From, voiced[i].To));
        stretches.AddRange(found.OfType<double[]>().Where(m => m.Length >= 4));
    }

    double Period(PitchTrack p, double sample, int from, int to)
    {
        var f = Math.Clamp(sample / rate / PitchTrack.FrameSeconds, from, to - 1);
        var i = (int)f;
        var j = Math.Min(i + 1, to - 1);
        var midi = p.Midi[i] + (p.Midi[j] - p.Midi[i]) * (f - i);
        return rate / (440 * Math.Pow(2, (midi - 69) / 12));
    }

    /// Finds the vibrations, starting from the strongest peak and stepping one period at a time both ways,
    /// each step landing where the wave looks most like the one before.
    double[]? Marks(float[] guide, PitchTrack p, int from, int to)
    {
        int s0 = Math.Max(0, (int)(from * PitchTrack.FrameSeconds * rate)), s1 = Math.Min(x.Length, (int)(to * PitchTrack.FrameSeconds * rate));
        if (s1 - s0 < 8) return null;
        // Voices aren't symmetrical: follow whichever side of the wave has the sharper peaks.
        float hi = 0, lo = 0;
        for (var i = s0; i < s1; i++) { hi = Math.Max(hi, guide[i]); lo = Math.Min(lo, guide[i]); }
        var sign = hi >= -lo ? 1f : -1f;
        var anchor = s0;
        for (var i = s0; i < s1; i++) if (guide[i] * sign > guide[anchor] * sign) anchor = i;

        var marks = new List<double> { anchor };
        foreach (var dir in new[] { 1, -1 })
        {
            double at = anchor;
            while (true)
            {
                var period = Period(p, at, from, to);
                var expect = at + dir * period;
                if (expect < s0 || expect >= s1) break;
                at = Step(guide, sign, at, expect, period);
                if (dir > 0) marks.Add(at); else marks.Insert(0, at);
            }
        }
        return marks.ToArray();
    }

    double Step(float[] guide, float sign, double at, double expect, double period)
    {
        int half = (int)(period * 0.6), reach = Math.Max(1, (int)(period * 0.12)), a = (int)Math.Round(at), e = (int)Math.Round(expect);
        if (a - half < 0 || a + half >= guide.Length || e - half - reach - 1 < 0 || e + half + reach + 1 >= guide.Length) return expect;
        var len = 2 * half + 1;
        var ea = Dot(guide, a - half, a - half, len);
        var top = 1e-9f;
        for (var i = e - half; i <= e + half; i++) top = Math.Max(top, guide[i] * sign);
        Span<double> score = stackalloc double[2 * reach + 1];
        var best = reach;
        for (var k = -reach; k <= reach; k++)
        {
            var c = e + k;
            var like = Dot(guide, a - half, c - half, len) / Math.Sqrt((double)ea * Dot(guide, c - half, c - half, len) + 1e-18);
            score[k + reach] = like + 0.15 * guide[c] * sign / top - 0.05 * Math.Abs(k) / reach;
            if (score[k + reach] > score[best]) best = k + reach;
        }
        var shift = 0.0;
        if (best > 0 && best < 2 * reach)
        {
            double l = score[best - 1], m = score[best], r = score[best + 1], curve = l - 2 * m + r;
            if (curve < -1e-12) shift = Math.Clamp((l - r) / (2 * curve), -0.5, 0.5);
        }
        return e + best - reach + shift;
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

    /// The take moved by `semitones(seconds)`. `through` is how much of the parts without pitch (breaths, s, t) to keep.
    public float[] Shift(Func<double, double> semitones, float through = 1)
    {
        var o = new float[x.Length];
        for (var i = 0; i < x.Length; i++) o[i] = x[i] * through;
        Parallel.ForEach(stretches, m =>
        {
            int start = Math.Max(0, (int)Math.Ceiling(m[0])), end = Math.Min(x.Length, (int)m[^1] + 1);
            var y = new float[end - start];
            var i = 0;
            for (var t = m[0]; t <= m[^1];)
            {
                while (i < m.Length - 1 && Math.Abs(m[i + 1] - t) <= Math.Abs(m[i] - t)) i++;
                double before = i > 0 ? m[i] - m[i - 1] : m[1] - m[0], after = i < m.Length - 1 ? m[i + 1] - m[i] : m[^1] - m[^2];
                var ratio = Math.Pow(2, Math.Clamp(semitones(t / rate), -14, 14) / 12);
                Grain(y, start, m[i], t, before, after, 1 / Math.Sqrt(ratio));
                t += after / ratio;
            }
            // Blend into the untouched take at both ends of the stretch.
            var fade = Math.Min((int)(rate * 0.006), y.Length / 4);
            for (var k = 0; k < y.Length; k++)
            {
                var g = Math.Min(1f, Math.Min(k + 1, y.Length - k) / (float)(fade + 1));
                o[start + k] = o[start + k] * (1 - g) + y[k] * g;
            }
        });
        return o;
    }

    void Grain(float[] y, int start, double from, double to, double before, double after, double gain)
    {
        int a = Math.Max(start, (int)Math.Ceiling(to - before)), b = Math.Min(start + y.Length - 1, (int)Math.Floor(to + after));
        for (var n = a; n <= b; n++)
        {
            var d = n - to;
            var w = 0.5 + 0.5 * Math.Cos(Math.PI * d / (d < 0 ? before : after));
            y[n - start] += (float)(gain * w * At(from + d));
        }
    }

    /// The take between samples (cubic).
    double At(double p)
    {
        var i = (int)Math.Floor(p);
        var f = p - i;
        double S(int k) => (uint)k < (uint)x.Length ? x[k] : 0;
        double a = S(i - 1), b = S(i), c = S(i + 1), d = S(i + 2);
        return b + 0.5 * f * (c - a + f * (2 * a - 5 * b + 4 * c - d + f * (3 * (b - c) + d - a)));
    }
}
