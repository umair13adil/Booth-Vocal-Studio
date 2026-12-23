namespace Booth.Core.Audio;

/// The last step before a song goes online: as loud as streaming services play songs, with no peak over the ceiling, also
/// between samples, where an MP3 or a phone would otherwise crackle.
public static class StreamingMaster
{
    public const double Target = -14, Ceiling = -1;
    /// The most the limiter may take off a peak, in dB. A song that would need more stays a little quieter instead of sounding squashed.
    const double MostLimiting = 6;

    public static void Process(AudioBuffer b, double target = Target, double ceiling = Ceiling)
    {
        var lufs = Loudness.Integrated(b);
        if (lufs <= Loudness.Silence) { if (b.Peak() > 0) b.NormalizePeak(ceiling); return; }
        var peaks = Peaks(b);
        var peak = 20 * Math.Log10(Math.Max(peaks.Max(), 1e-6f));
        var gain = Math.Min(target - lufs, ceiling - peak + MostLimiting);
        if (peak + gain <= ceiling) { b.Gain((float)Math.Pow(10, gain / 20)); return; }
        var source = b.Channels.Select(c => (float[])c.Clone()).ToArray();
        for (var pass = 0; ; pass++)
        {
            Limit(source, b.Channels, peaks, (float)Math.Pow(10, gain / 20), (float)Math.Pow(10, ceiling / 20), b.SampleRate);
            if (pass == 2) return;
            // Limiting costs a little loudness: make up for it, as far as the most limiting allows.
            var more = Math.Min(gain + target - Loudness.Integrated(b), ceiling - peak + MostLimiting);
            if (more - gain < 0.1) return;
            gain = more;
        }
    }

    /// The highest point between and on samples, in dB.
    public static double TruePeakDb(AudioBuffer b) => 20 * Math.Log10(Math.Max(b.Length == 0 ? 0 : Peaks(b).Max(), 1e-6f));

    const int Taps = 16;
    static readonly float[][] Between = new[] { 0.25, 0.5, 0.75 }.Select(at =>
    {
        var f = Enumerable.Range(0, Taps).Select(k =>
        {
            var d = k - Taps / 2 + 1 - at;
            return Math.Sin(Math.PI * d) / (Math.PI * d) * (0.5 + 0.5 * Math.Cos(Math.PI * d / (Taps / 2 + 0.5)));
        }).ToArray();
        return f.Select(v => (float)(v / f.Sum())).ToArray();
    }).ToArray();

    /// For every sample the loudest point at it or right beside it, over all channels.
    static float[] Peaks(AudioBuffer b)
    {
        var each = b.Channels.AsParallel().Select(x =>
        {
            var o = new float[x.Length];
            for (var i = 0; i < x.Length; i++) o[i] = MathF.Abs(x[i]);
            for (var i = Taps / 2 - 1; i + Taps / 2 < x.Length; i++)
            {
                if (Math.Max(MathF.Abs(x[i]), MathF.Abs(x[i + 1])) < 0.05f) continue;   // too quiet to matter
                foreach (var f in Between)
                {
                    var v = 0f;
                    for (var k = 0; k < Taps; k++) v += x[i - Taps / 2 + 1 + k] * f[k];
                    v = MathF.Abs(v);
                    if (v > o[i]) o[i] = v;
                    if (v > o[i + 1]) o[i + 1] = v;
                }
            }
            return o;
        }).ToList();
        var peaks = each[0];
        foreach (var o in each.Skip(1)) for (var i = 0; i < peaks.Length; i++) peaks[i] = Math.Max(peaks[i], o[i]);
        return peaks;
    }

    /// Turns down smoothly just before each peak and lets go slowly after it.
    static void Limit(float[][] from, float[][] to, float[] peaks, float gain, float ceiling, int rate)
    {
        var n = peaks.Length;
        var ahead = Math.Max(1, rate / 200);   // 5 ms
        var release = 1 - Math.Exp(-1.0 / (rate * 0.08));
        // The least gain needed within reach of each sample...
        var need = new float[n];
        var queue = new int[n];
        int head = 0, tail = 0;
        for (var i = 0; i < n + ahead; i++)
        {
            if (i < n)
            {
                while (tail > head && peaks[queue[tail - 1]] <= peaks[i]) tail--;
                queue[tail++] = i;
            }
            if (i < ahead) continue;
            while (queue[head] < i - 2 * ahead) head++;
            need[i - ahead] = Math.Min(1, ceiling / Math.Max(peaks[queue[head]] * gain, 1e-9f));
        }
        // ...let go of slowly, then averaged over the same reach, so it is all the way down when the peak comes.
        var held = 1.0;
        for (var i = 0; i < n; i++) { held = need[i] < held ? need[i] : held + (need[i] - held) * release; need[i] = (float)held; }
        double sum = 0;
        var width = 2 * ahead + 1;
        float At(int i) => need[Math.Clamp(i, 0, n - 1)];
        for (var i = -ahead; i <= ahead; i++) sum += At(i);
        for (var i = 0; i < n; i++)
        {
            var g = (float)(sum / width) * gain;
            for (var c = 0; c < to.Length; c++) to[c][i] = from[c][i] * g;
            sum += At(i + ahead + 1) - At(i - ahead);
        }
    }
}
