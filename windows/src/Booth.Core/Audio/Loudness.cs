namespace Booth.Core.Audio;

/// How loud audio sounds (ITU-R BS.1770 integrated loudness, in LUFS), so clips can be compared fairly:
/// matched by peak level, a dense mix still sounds louder than a sparse one, and the louder one seems better.
public static class Loudness
{
    public const double Silence = -70;

    public static double Integrated(AudioBuffer b)
    {
        var rate = b.SampleRate;
        var block = (int)(0.4 * rate);
        var hop = block / 4;
        if (b.Length < block) return Silence;
        // K-weighting: a shelf for the head, a high-pass for the ear. The standard's shelf has its poles at 1682 Hz,
        // which is a midpoint of 1499 Hz for this filter's formula.
        var weighted = b.Channels.Select(c =>
        {
            var x = (float[])c.Clone();
            Biquad.HighShelf(rate, 1499, 4).Process(x);
            Biquad.HighPass(rate, 38.1, 0.5).Process(x);
            return x;
        }).ToArray();
        var powers = new List<double>();
        for (var p = 0; p + block <= b.Length; p += hop)
        {
            double sum = 0;
            foreach (var c in weighted)
            {
                double s = 0;
                for (var i = p; i < p + block; i++) s += c[i] * c[i];
                sum += s / block;
            }
            // One channel plays from both speakers.
            powers.Add(weighted.Length == 1 ? sum * 2 : sum);
        }
        static double Lufs(double power) => power <= 0 ? Silence : Math.Max(Silence, -0.691 + 10 * Math.Log10(power));
        var loud = powers.Where(p => Lufs(p) > Silence).ToList();
        if (loud.Count == 0) return Silence;
        var gate = Lufs(loud.Average()) - 10;
        return Lufs(loud.Where(p => Lufs(p) > gate).DefaultIfEmpty(0).Average());
    }

    /// Turns audio that goes over full scale down to -0.5 dBFS, so it doesn't crackle when played. Returns how far over
    /// it was in dB, or 0 when it was fine and nothing changed.
    public static double KeepUnder(AudioBuffer b)
    {
        var peak = b.Peak();
        if (peak <= 1) return 0;
        b.NormalizePeak(-0.5);
        return 20 * Math.Log10(peak);
    }

    /// Brings every clip to the same loudness: `target`, or as close as all of them can get without going over -1 dBFS.
    /// Returns the loudness they ended up at.
    public static double Match(IReadOnlyList<AudioBuffer> clips, double target = -14)
    {
        var measured = clips.Select(c => (Clip: c, Lufs: Integrated(c), PeakDb: 20 * Math.Log10(Math.Max(c.Peak(), 1e-6f))))
            .Where(x => x.Lufs > Silence).ToList();
        if (measured.Count == 0) return Silence;
        var reach = Math.Min(target, measured.Min(x => x.Lufs + (-1 - x.PeakDb)));
        foreach (var x in measured) x.Clip.Gain((float)Math.Pow(10, (reach - x.Lufs) / 20));
        return reach;
    }
}
