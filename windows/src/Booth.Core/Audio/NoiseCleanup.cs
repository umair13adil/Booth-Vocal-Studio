namespace Booth.Core.Audio;

/// Turns down the steady noise of a room or a cheap mic (hiss, fans, hum) under a voice. It learns the noise from the
/// take's own pauses, so there is nothing to set. A take with no pause to learn from is left as it is.
public static class NoiseCleanup
{
    const int Size = 2048, Hop = Size / 2, Bins = Size / 2 + 1;
    /// How far the noise goes down (-14 dB). Taking it out altogether leaves a watery sound.
    const float Floor = 0.2f;

    public static float[] Process(float[] x)
    {
        var frames = x.Length / Hop + 2;
        if (x.Length < Size) return x;
        var window = Enumerable.Range(0, Size).Select(i => Math.Sin(Math.PI * (i + 0.5) / Size)).ToArray();

        void Spectrum(int f, double[] re, double[] im)
        {
            var at = (f - 1) * Hop;
            for (var i = 0; i < Size; i++)
            {
                var j = at + i;
                re[i] = j >= 0 && j < x.Length ? x[j] * window[i] : 0;
                im[i] = 0;
            }
            Fourier.Transform(re, im);
        }

        // How loud every frequency is over time, and which moments are only noise.
        var power = new float[frames][];
        var level = new double[frames];
        var noisy = new bool[frames];
        InBlocks(frames, (from, to) =>
        {
            double[] re = new double[Size], im = new double[Size];
            for (var f = from; f < to; f++)
            {
                Spectrum(f, re, im);
                var p = new float[Bins];
                for (var k = 0; k < Bins; k++) p[k] = (float)(re[k] * re[k] + im[k] * im[k]);
                power[f] = p;
                level[f] = 10 * Math.Log10(p.Average() / Size + 1e-20);
                noisy[f] = level[f] > -100 && Flatness(p) > 0.35;
            }
        });
        var pauses = Enumerable.Range(0, frames).Where(f => noisy[f]).OrderBy(f => level[f]).ToList();
        pauses = pauses.Take(Math.Max(8, Math.Min(pauses.Count / 2, frames / 10))).ToList();
        if (pauses.Count < 8) return x;
        // As loud as the singing: that's a breathy voice or a noisy instrument, not a pause.
        var loud = level.Order().ElementAt((int)(frames * 0.95));
        if (loud - level[pauses[pauses.Count / 2]] < 12) return x;
        var noise = new double[Bins];
        foreach (var f in pauses) for (var k = 0; k < Bins; k++) noise[k] += power[f][k] / pauses.Count;

        // How much of each frequency to keep. `power` is reused for it.
        var before = new float[Bins];
        var keep = new float[Bins];
        for (var f = 0; f < frames; f++)
        {
            var p = power[f];
            for (var k = 0; k < Bins; k++) keep[k] = Math.Max(Floor, MathF.Sqrt(MathF.Max(0, 1 - (float)(4 * noise[k] / (p[k] + 1e-20)))));
            for (var k = 0; k < Bins; k++)
            {
                // Smoothed over neighbours, or single frequencies flicker like little bells.
                float sum = 0; var n = 0;
                for (var j = Math.Max(0, k - 2); j <= Math.Min(Bins - 1, k + 2); j++) { sum += keep[j]; n++; }
                // Opens at once and closes slowly, so the ends of words stay.
                p[k] = before[k] = Math.Max(sum / n, Math.Max(Floor, before[k] * 0.75f));
            }
        }

        var y = new float[x.Length];
        var gate = new object();
        InBlocks(frames, (from, to) =>
        {
            double[] re = new double[Size], im = new double[Size];
            var part = new float[(to - from) * Hop + Hop];
            for (var f = from; f < to; f++)
            {
                Spectrum(f, re, im);
                // Open a moment early, so the start of a word isn't softened.
                var g = power[f];
                var next = power[Math.Min(frames - 1, f + 1)];
                for (var k = 0; k < Size; k++)
                {
                    var b = k < Bins ? k : Size - k;
                    var keepIt = Math.Max(g[b], next[b]);
                    re[k] *= keepIt;
                    im[k] *= -keepIt;
                }
                Fourier.Transform(re, im);   // of the conjugate: the way back
                for (var i = 0; i < Size; i++) part[(f - from) * Hop + i] += (float)(re[i] * window[i] / Size);
            }
            lock (gate)
                for (var i = 0; i < part.Length; i++)
                    if ((from - 1) * Hop + i is var j && j >= 0 && j < y.Length) y[j] += part[i];
        });
        return y;
    }

    static void InBlocks(int frames, Action<int, int> work) =>
        Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0, frames, 256), r => work(r.Item1, r.Item2));

    /// 1 for even noise, near 0 for a sung note, measured in small groups of frequencies so the noise's colour doesn't matter.
    static double Flatness(float[] p)
    {
        const int group = 16;
        double sum = 0; var n = 0;
        for (var k = 8; k + group <= 200; k += group, n++)
        {
            double log = 0, mean = 0;
            for (var i = k; i < k + group; i++) { log += Math.Log(p[i] + 1e-20); mean += p[i]; }
            sum += Math.Exp(log / group) / (mean / group + 1e-20);
        }
        return sum / n;
    }
}
