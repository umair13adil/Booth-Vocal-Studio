using Booth.Core.Music;

namespace Booth.Core.Audio;

/// The key of a finished beat, from how strong each of the twelve notes is in it. The vocal analyzer follows one voice at
/// a time, which a mix of chords, bass and drums isn't.
public static class BeatKey
{
    const int Size = 8192;

    /// `x` at VocalAnalyzer.Rate. Null when no key stands out: no answer is better than a wrong one.
    public static MusicalKey? Find(float[] x)
    {
        var notes = new double[12];
        double[] re = new double[Size], im = new double[Size];
        var mag = new double[Size / 2];
        for (var p = 0; p + Size <= x.Length; p += Size / 2)
        {
            for (var i = 0; i < Size; i++) { re[i] = x[p + i] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Size)); im[i] = 0; }
            Fourier.Transform(re, im);
            for (var k = 0; k < mag.Length; k++) mag[k] = Math.Sqrt(re[k] * re[k] + im[k] * im[k]);
            var frame = new double[12];
            int low = (int)(55 * Size / VocalAnalyzer.Rate), high = (int)(1400 * Size / VocalAnalyzer.Rate);
            for (var k = low; k < high; k++)
            {
                // Only clear peaks: notes are narrow, drums are spread out.
                if (mag[k] <= mag[k - 1] || mag[k] < mag[k + 1]) continue;
                double around = 0;
                for (var j = k - 12; j <= k + 12; j++) around += mag[j] / 25;
                if (mag[k] < 3 * around) continue;
                double a = mag[k - 1], b = mag[k], c = mag[k + 1];
                var hz = (k + 0.5 * (a - c) / (a - 2 * b + c)) * VocalAnalyzer.Rate / Size;
                var midi = 69 + 12 * Math.Log2(hz / 440);
                frame[(((int)Math.Round(midi) % 12) + 12) % 12] += Math.Sqrt(b);
            }
            var sum = frame.Sum();
            if (sum > 0) for (var i = 0; i < 12; i++) notes[i] += frame[i] / sum;
        }
        return VocalAnalyzer.KeyGuesses(notes) is [var best, var next, ..] && best.Score > 0.6 && best.Score - next.Score > 0.03 ? best.Key : null;
    }
}
