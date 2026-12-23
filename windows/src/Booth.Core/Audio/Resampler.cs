namespace Booth.Core.Audio;

/// Changes a recording's sample rate cleanly (windowed sinc), for sound that ends up in an export: beats are often
/// 44.1 kHz while the mic records at 48 kHz.
public static class Resampler
{
    const int Half = 32;   // filter reach to each side, in samples of the slower rate

    public static AudioBuffer To(AudioBuffer b, int rate) => b.SampleRate == rate ? b
        : new AudioBuffer(rate, b.Channels.AsParallel().AsOrdered().Select(c => Convert(c, b.SampleRate, rate)).ToArray());

    static float[] Convert(float[] x, int from, int to)
    {
        var gcd = (int)System.Numerics.BigInteger.GreatestCommonDivisor(from, to);
        int up = to / gcd, down = from / gcd;
        // Going down, everything above the new rate's limit is filtered out, or it would fold back as harsh noise.
        var cutoff = Math.Min(1.0, (double)to / from) * 0.96;
        var reach = (int)Math.Ceiling(Half * Math.Max(1.0, (double)from / to));
        var taps = 2 * reach;
        // One filter for each place an output sample can fall between two input samples.
        var filters = new float[up][];
        for (var p = 0; p < up; p++)
        {
            var f = new double[taps];
            double sum = 0;
            for (var k = 0; k < taps; k++)
            {
                var d = k - reach + 1 - (double)p / up;
                var w = d / reach;
                var window = Math.Abs(w) >= 1 ? 0 : 0.42 + 0.5 * Math.Cos(Math.PI * w) + 0.08 * Math.Cos(2 * Math.PI * w);
                var s = Math.PI * cutoff * d;
                sum += f[k] = (Math.Abs(s) < 1e-9 ? 1 : Math.Sin(s) / s) * window;
            }
            filters[p] = f.Select(v => (float)(v / sum)).ToArray();
        }
        var y = new float[(int)((long)x.Length * to / from)];
        for (var i = 0; i < y.Length; i++)
        {
            var at = (long)i * down;
            var first = (int)(at / up) - reach + 1;
            var f = filters[(int)(at % up)];
            var v = 0f;
            for (int k = Math.Max(0, -first), end = Math.Min(taps, x.Length - first); k < end; k++) v += x[first + k] * f[k];
            y[i] = v;
        }
        return y;
    }
}
