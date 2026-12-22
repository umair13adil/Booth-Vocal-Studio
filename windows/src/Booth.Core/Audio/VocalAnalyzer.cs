using Booth.Core.Music;

namespace Booth.Core.Audio;

public sealed record TempoGuess(double Bpm, double FirstBeat, double Confidence);
public sealed record KeyGuess(MusicalKey Key, double Score);

/// What Booth heard in a take: when the singing starts and stops, likely tempos with their beat grid,
/// likely keys, and the sung pitch over time (used to suggest chords per bar). Port of VocalAnalyzer.swift.
public sealed record VocalAnalysis
{
    public double Duration { get; init; }
    /// Seconds into the file where singing starts and stops.
    public double VoiceStart { get; init; }
    public double VoiceEnd { get; init; }
    /// 0...1 sample peak.
    public double Peak { get; init; }
    public List<TempoGuess> Tempos { get; init; } = [];
    public List<KeyGuess> Keys { get; init; } = [];
    /// % of sung frames within 50 cents of a note of the best key.
    public int InTune { get; init; }
    public double FrameSeconds { get; init; }
    /// Sung pitch (MIDI note, fractional) per frame; NaN when unvoiced. Kept in memory only.
    [System.Text.Json.Serialization.JsonIgnore] public float[] Pitch { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore] public float[] Energy { get; init; } = [];
    /// How strongly a note starts in each frame (loudness rises and note changes); the beat is found from this.
    [System.Text.Json.Serialization.JsonIgnore] public float[] Onset { get; init; } = [];

    public string Summary
    {
        get
        {
            var t = Tempos.Count > 0 ? $"about {Math.Round(Tempos[0].Bpm)} BPM" : "no steady beat";
            var k = Keys.Count > 0 ? Keys[0].Key.LongName : "no clear key";
            return $"{TimeText(VoiceEnd - VoiceStart)} of singing, {t}, in {k}.";
        }
    }

    public static string TimeText(double s)
    {
        var t = Math.Max(0, (int)Math.Floor(s));
        return $"{t / 60}:{t % 60:00}";
    }
}

public static class VocalAnalyzer
{
    public const double Rate = 12_000.0;
    public const int Hop = 256;
    const int Win = 1024;

    /// Mono at 12 kHz (low-passed, then linearly resampled).
    public static float[] ToAnalysisRate(AudioBuffer buf)
    {
        var mono = buf.Mono();
        if (buf.SampleRate == (int)Rate) return mono;
        var lp1 = Biquad.LowPass(buf.SampleRate, 5000);
        var lp2 = Biquad.LowPass(buf.SampleRate, 5000);
        lp1.Process(mono);
        lp2.Process(mono);
        var step = buf.SampleRate / Rate;
        var n = (int)(mono.Length / step);
        var o = new float[n];
        for (var i = 0; i < n; i++)
        {
            var x = i * step;
            var i0 = (int)x;
            var f = (float)(x - i0);
            var a = mono[Math.Min(i0, mono.Length - 1)];
            var b = mono[Math.Min(i0 + 1, mono.Length - 1)];
            o[i] = a + (b - a) * f;
        }
        return o;
    }

    public static VocalAnalysis Analyze(string wavPath) => Analyze(ToAnalysisRate(WavFile.Read(wavPath)));

    public static VocalAnalysis Analyze(float[] x)
    {
        var n = x.Length;
        var frames = Math.Max(0, (n - Win) / Hop);
        var fs = Hop / Rate;
        var peak = 0f;
        foreach (var v in x) peak = Math.Max(peak, Math.Abs(v));

        var energy = new float[frames];
        var pitch = new float[frames];
        Array.Fill(pitch, float.NaN);
        for (var f = 0; f < frames; f++) energy[f] = Rms(x, f * Hop, Win);
        var gate = Math.Max(0.01f, (frames == 0 ? 0 : energy.Max()) * 0.08f);
        for (var f = 0; f < frames; f++)
        {
            if (energy[f] <= gate) continue;
            if (FastPitch(x, f * Hop, Win) is { } hz) pitch[f] = (float)(69 + 12 * Math.Log2(hz / 440));
        }

        var voiced = Enumerable.Range(0, frames).Where(i => !float.IsNaN(pitch[i])).ToList();
        var voiceStart = (voiced.Count > 0 ? voiced[0] : 0) * fs;
        var voiceEnd = ((voiced.Count > 0 ? voiced[^1] : frames) + 1) * fs;

        // Onset strength: rises in loudness (short windows) plus note changes.
        var logE = new float[frames];
        for (var f = 0; f < frames; f++) logE[f] = MathF.Log(1 + 40 * Rms(x, f * Hop, Hop));
        var onset = new float[frames];
        for (var f = 1; f < frames; f++)
        {
            var o = Math.Max(0, logE[f] - logE[f - 1]);
            bool v = !float.IsNaN(pitch[f]), pv = !float.IsNaN(pitch[f - 1]);
            if (v && pv && Math.Abs(pitch[f] - pitch[f - 1]) > 0.8f) o += 0.15f;
            if (v && !pv) o += 0.2f;
            onset[f] = o;
        }
        var tempos = TempoGuesses(onset, 1 / fs);

        var hist = new double[12];
        foreach (var f in voiced) hist[Pc((int)Math.Round(pitch[f]))] += energy[f];
        var keys = KeyGuesses(hist);
        var inKey = keys.Count > 0 ? voiced.Count(f => PitchDetector.IsInKey(pitch[f], keys[0].Key)) : 0;

        return new VocalAnalysis
        {
            Duration = n / Rate, VoiceStart = voiceStart, VoiceEnd = voiceEnd, Peak = peak,
            Tempos = tempos, Keys = keys, InTune = voiced.Count == 0 ? 0 : inKey * 100 / voiced.Count,
            FrameSeconds = fs, Pitch = pitch, Energy = energy, Onset = onset,
        };
    }

    static int Pc(int n) => ((n % 12) + 12) % 12;

    static float Rms(float[] x, int start, int len)
    {
        double s = 0;
        var end = Math.Min(x.Length, start + len);
        for (var i = start; i < end; i++) s += x[i] * x[i];
        return (float)Math.Sqrt(s / Math.Max(1, len));
    }

    static double Dot(float[] x, int a, int b, int m)
    {
        double s = 0;
        for (var i = 0; i < m; i++) s += x[a + i] * x[b + i];
        return s;
    }

    /// Autocorrelation pitch on 1024 samples at 12 kHz (70–900 Hz).
    public static double? FastPitch(float[] x, int p, int n)
    {
        int minLag = (int)(Rate / 900), maxLag = (int)(Rate / 70);
        var m = n - maxLag;
        if (p + n + 2 > x.Length) return null;
        var e0 = Dot(x, p, p, m);
        if (e0 <= 1e-6) return null;
        var corr = new double[maxLag + 2];
        for (var lag = minLag; lag <= maxLag; lag++)
        {
            var s = Dot(x, p, p + lag, m);
            var el = Dot(x, p + lag, p + lag, m);
            corr[lag] = s / Math.Max(Math.Sqrt(e0 * el), 1e-9);
        }
        var best = double.MinValue;
        for (var l = minLag; l <= maxLag; l++) best = Math.Max(best, corr[l]);
        if (best <= 0.6) return null;
        var lagPick = minLag;
        for (var l = minLag + 1; l < maxLag; l++)
            if (corr[l] >= 0.9 * best && corr[l] >= corr[l - 1] && corr[l] >= corr[l + 1]) { lagPick = l; break; }
        if (lagPick == minLag)
            for (var l = minLag; l <= maxLag; l++) if (corr[l] == best) { lagPick = l; break; }
        if (lagPick <= minLag) lagPick = minLag + 1;
        double a = corr[lagPick - 1], b = corr[lagPick], c = corr[lagPick + 1];
        var d = a - 2 * b + c;
        var shift = d != 0 ? (a - c) / (2 * d) : 0;
        return Rate / (lagPick + shift);
    }

    /// Tempo candidates from the onset envelope's autocorrelation (60–180 BPM), each with its beat phase.
    public static List<TempoGuess> TempoGuesses(float[] onset, double fr)
    {
        if (onset.Length <= (int)(fr * 4)) return [];
        var mean = onset.Average();
        var o = onset.Select(v => v - mean).ToArray();
        double Ac(double lag)
        {
            var l0 = (int)lag;
            var t = lag - l0;
            var m = o.Length - l0 - 1;
            if (m <= 0) return 0;
            double s = 0, s1 = 0;
            for (var i = 0; i < m; i++) { s += o[i] * o[i + l0]; s1 += o[i] * o[i + l0 + 1]; }
            return (s * (1 - t) + s1 * t) / m;
        }
        var scores = new List<(double Bpm, double S)>();
        for (var bpm = 60.0; bpm <= 180; bpm += 0.25)
        {
            var lag = fr * 60 / bpm;
            var s = Ac(lag) + 0.5 * Ac(lag * 2) + 0.25 * Ac(lag * 4);
            var prior = Math.Exp(-Math.Pow(Math.Log2(bpm / 100), 2) / (2 * 0.6 * 0.6));
            scores.Add((bpm, s * (0.6 + 0.4 * prior)));
        }
        var peaks = new List<(double Bpm, double S)>();
        for (var i = 1; i < scores.Count - 1; i++)
            if (scores[i].S > scores[i - 1].S && scores[i].S >= scores[i + 1].S && scores[i].S > 0) peaks.Add(scores[i]);
        peaks.Sort((p, q) => q.S.CompareTo(p.S));
        var picked = new List<(double Bpm, double S)>();
        foreach (var p in peaks)
        {
            if (picked.Any(q => Math.Abs(q.Bpm - p.Bpm) / p.Bpm < 0.06)) continue;
            picked.Add(p);
            if (picked.Count == 3) break;
        }
        if (picked.Count == 0 || picked[0].S <= 0) return [];
        var top = picked[0].S;

        float GridFit(double bpm)
        {
            var period = fr * 60 / bpm;
            var best = -1f;
            for (var ph = 0.0; ph < period; ph += 0.5)
            {
                var sum = 0f;
                for (var t = ph; (int)t + 1 < onset.Length; t += period)
                    sum += Math.Max(onset[(int)t], onset[(int)t + 1]);
                best = Math.Max(best, sum);
            }
            return best;
        }
        picked = picked.Select(p =>
        {
            var bestBpm = p.Bpm;
            var bestFit = GridFit(p.Bpm);
            for (var b = p.Bpm - 0.4; b <= p.Bpm + 0.4; b += 0.02)
            {
                var f = GridFit(b);
                if (f > bestFit) { bestFit = f; bestBpm = b; }
            }
            return (bestBpm, p.S);
        }).ToList();

        var centre = Hop / 2.0 / Rate;
        return picked.Select(p =>
        {
            var period = fr * 60 / p.Bpm;
            double bestPhase = 0;
            var bestSum = -1f;
            for (var ph = 0.0; ph < period; ph += 0.5)
            {
                var sum = 0f;
                for (var t = ph; (int)t < onset.Length; t += period) sum += onset[(int)t];
                if (sum > bestSum) { bestSum = sum; bestPhase = ph; }
            }
            return new TempoGuess(Math.Round(p.Bpm * 100) / 100, bestPhase / fr + centre, Math.Max(0, p.S / top));
        }).ToList();
    }

    // Krumhansl–Kessler key profiles
    static readonly double[] MajorProfile = [6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88];
    static readonly double[] MinorProfile = [6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17];

    public static List<KeyGuess> KeyGuesses(double[] hist)
    {
        if (hist.Sum() <= 0) return [];
        static double Corr(double[] a, double[] b)
        {
            double ma = a.Average(), mb = b.Average(), num = 0, da = 0, db = 0;
            for (var i = 0; i < 12; i++) { num += (a[i] - ma) * (b[i] - mb); da += Math.Pow(a[i] - ma, 2); db += Math.Pow(b[i] - mb, 2); }
            return num / Math.Max(Math.Sqrt(da * db), 1e-9);
        }
        var o = new List<KeyGuess>();
        for (var root = 0; root < 12; root++)
            foreach (var minor in new[] { false, true })
            {
                var prof = minor ? MinorProfile : MajorProfile;
                var rotated = Enumerable.Range(0, 12).Select(i => prof[Pc(i - root)]).ToArray();
                o.Add(new KeyGuess(new MusicalKey(root, minor), Corr(hist, rotated)));
            }
        return o.OrderByDescending(k => k.Score).Take(4).ToList();
    }
}

public static class PitchDetector
{
    /// Autocorrelation pitch estimate for singing (70–1000 Hz). Null when unvoiced.
    public static double? Frequency(float[] x, double sampleRate)
    {
        var n = x.Length;
        int minLag = (int)(sampleRate / 1000), maxLag = Math.Min((int)(sampleRate / 70), n / 2);
        if (maxLag <= minLag) return null;
        double energy = 0;
        for (var i = 0; i < n - maxLag; i++) energy += x[i] * x[i];
        if (energy <= 0) return null;
        var best = 0;
        double bestVal = 0;
        var corr = new double[maxLag + 1];
        for (var lag = minLag; lag <= maxLag; lag++)
        {
            double s = 0;
            for (var i = 0; i < n - maxLag; i++) s += x[i] * x[i + lag];
            corr[lag] = s;
            if (s > bestVal) { bestVal = s; best = lag; }
        }
        if (best <= minLag || bestVal / energy <= 0.5) return null;
        double a = corr[best - 1], b = corr[best], c = best < maxLag ? corr[best + 1] : b;
        var denom = a - 2 * b + c;
        var shift = denom != 0 ? (a - c) / (2 * denom) : 0;
        return sampleRate / (best + shift);
    }

    /// Within 50 cents of a note of the key's scale.
    public static bool IsInKey(double midi, MusicalKey key)
    {
        var nearest = (int)Math.Round(midi);
        if (Math.Abs(midi - nearest) > 0.5) return false;
        int[] scale = key.Minor ? [0, 2, 3, 5, 7, 8, 10] : [0, 2, 4, 5, 7, 9, 11];
        return scale.Contains((((nearest - key.Root) % 12) + 12) % 12);
    }
}

/// Chords that fit a sung melody, bar by bar.
public static class ChordFinder
{
    public enum Style { Follow, Simple, Rich }

    /// Pitch-class weights of the melody inside each bar. barStart(i) gives bar i's start in file seconds.
    public static List<double[]> BarProfiles(VocalAnalysis a, int bars, Func<int, double> barStart, double barSeconds)
    {
        var o = new List<double[]>();
        for (var i = 0; i < bars; i++)
        {
            var w = new double[12];
            int f0 = Math.Max(0, (int)(barStart(i) / a.FrameSeconds)), f1 = Math.Min(a.Pitch.Length, (int)((barStart(i) + barSeconds) / a.FrameSeconds));
            for (var f = f0; f < f1; f++)
                if (!float.IsNaN(a.Pitch[f])) w[((int)Math.Round(a.Pitch[f]) % 12 + 12) % 12] += a.Energy[f];
            o.Add(w);
        }
        return o;
    }

    public static List<Chord> Palette(MusicalKey key, Style style)
    {
        List<Chord> triads = key.Minor
            ? [new(0, Quality.Min), new(3, Quality.Maj), new(5, Quality.Min), new(7, Quality.Min), new(8, Quality.Maj), new(10, Quality.Maj)]
            : [new(0, Quality.Maj), new(2, Quality.Min), new(4, Quality.Min), new(5, Quality.Maj), new(7, Quality.Maj), new(9, Quality.Min)];
        return style switch
        {
            Style.Simple => triads.Where(c => (key.Minor ? new[] { 0, 5, 8, 10 } : [0, 5, 7, 9]).Contains(c.Degree)).ToList(),
            Style.Rich => triads.Select(c => c with
            {
                Quality = c.Quality == Quality.Min ? Quality.Min7 : (c.Degree == 7 && !key.Minor ? Quality.Dom7 : Quality.Maj7),
            }).ToList(),
            _ => triads,
        };
    }

    /// How well a chord fits the pitch-class weights w sung over it (higher is better), with a small bonus for home chords.
    public static double Fit(double[] w, Chord c, MusicalKey key)
    {
        var home = c.Degree switch { 0 => 0.12, 5 or 7 or 8 or 9 => 0.06, _ => 0 };
        var total = w.Sum();
        if (total <= 0) return home * 0.5;
        var iv = c.Quality.Intervals();
        double s = 0;
        for (var pc = 0; pc < 12; pc++)
        {
            if (w[pc] <= 0) continue;
            var rel = ((pc - c.RootIn(key)) % 12 + 12) % 12;
            if (rel == 0) s += w[pc];
            else if (rel == iv[1]) s += w[pc] * 0.9;
            else if (rel == 7) s += w[pc] * 0.8;
            else if (iv.Length > 3 && rel == iv[3]) s += w[pc] * 0.5;
            else s -= w[pc] * 0.35;
        }
        return s / total + home;
    }

    /// Viterbi over bars: chords whose tones match what was sung, preferring home chords and smooth changes.
    public static List<Chord> Chords(List<double[]> profiles, MusicalKey key, Style style)
    {
        var pal = Palette(key, style);
        if (profiles.Count == 0 || pal.Count == 0) return [];
        double Emit(double[] w, Chord c) => Fit(w, c, key);
        var stay = style == Style.Simple ? 0.08 : 0.03;
        var score = pal.Select(c => Emit(profiles[0], c) + (c.Degree == 0 ? 0.1 : 0)).ToArray();
        var back = new List<int[]>();
        for (var b = 1; b < profiles.Count; b++)
        {
            var next = Enumerable.Repeat(double.NegativeInfinity, pal.Count).ToArray();
            var ptr = new int[pal.Count];
            for (var j = 0; j < pal.Count; j++)
            {
                for (var i = 0; i < pal.Count; i++)
                {
                    var v = score[i] + (i == j ? stay : 0);
                    if (v > next[j]) { next[j] = v; ptr[j] = i; }
                }
                next[j] += Emit(profiles[b], pal[j]);
            }
            back.Add(ptr);
            score = next;
        }
        var jj = Array.IndexOf(score, score.Max());
        var path = new List<int> { jj };
        for (var k = back.Count - 1; k >= 0; k--) { jj = back[k][jj]; path.Add(jj); }
        path.Reverse();
        return path.Select(i => pal[i]).ToList();
    }
}
