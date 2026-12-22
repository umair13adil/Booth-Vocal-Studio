namespace Booth.Core.Audio;

/// One sung line: from the first note to the breath after it, in seconds of the take.
public sealed record Phrase(double Start, double End, double LevelDb)
{
    public double Seconds => End - Start;
}

/// How someone sings, measured from the take: what the three-ideas recommender decides from.
/// VocalAnalysis says what was sung (tempo, key, notes); this says how. Everything is measured on this computer.
public sealed record VocalTraits
{
    public List<Phrase> Phrases { get; init; } = [];
    /// Sung range as MIDI notes: the 5th, 50th and 95th percentile, so one stray note doesn't count.
    public double LowNote { get; init; }
    public double MidNote { get; init; }
    public double HighNote { get; init; }
    /// New notes per second while singing.
    public double NotesPerSecond { get; init; }
    /// 0..1: share of the sung time spent on notes held 0.7 s or longer.
    public double LongNotes { get; init; }
    /// 0..1: share of the sung time spent sliding between notes.
    public double Slides { get; init; }
    /// Difference between loud and quiet singing, in dB.
    public double DynamicsDb { get; init; }
    /// 0 dark .. 1 bright. Null when only the low-passed analysis audio was available.
    public double? Brightness { get; init; }
    /// 0 clear .. 1 breathy.
    public double? Breathiness { get; init; }
    /// How far the room noise between lines sits below the singing, in dB (bigger is cleaner).
    public double NoiseBelowVoiceDb { get; init; }
    /// 0..1: how regularly notes fall on the best tempo's beat.
    public double BeatStrength { get; init; }

    /// Below this the take has no beat a drummer could follow.
    public const double SteadyBeat = 0.12;
    public bool FreeTime => BeatStrength < SteadyBeat;
    public bool Noisy => NoiseBelowVoiceDb < 20;
}

public static class VocalTraitsAnalyzer
{
    const double Gap = 0.35;      // a silence this long ends a line
    const double Shortest = 0.25; // shorter blips are not lines

    /// `original` is the take at its own sample rate: the analysis audio is cut above 5 kHz, where brightness and breath are.
    public static VocalTraits Measure(VocalAnalysis a, AudioBuffer? original = null)
    {
        var fs = a.FrameSeconds;
        var n = Math.Min(a.Pitch.Length, a.Energy.Length);
        if (n == 0 || fs <= 0) return new VocalTraits();
        var voiced = Enumerable.Range(0, n).Where(i => !float.IsNaN(a.Pitch[i])).ToList();
        if (voiced.Count == 0) return new VocalTraits();

        var pitches = voiced.Select(i => (double)a.Pitch[i]).Order().ToList();
        var levels = voiced.Select(i => Db(a.Energy[i])).Order().ToList();
        var notes = Notes(a, n);
        var sung = voiced.Count * fs;
        var phrases = FindPhrases(a, n);

        var slide = 0;
        for (var i = 2; i < n; i++)
        {
            // Moving 0.25 to 2 semitones over two frames (about 43 ms) is a slide; more is a jump to another note.
            var d = Math.Abs(a.Pitch[i] - a.Pitch[i - 2]);
            if (d is >= 0.25f and <= 2f && !float.IsNaN(a.Pitch[i - 1])) slide++;
        }

        // Room noise: the quietest tenth of the frames outside the lines.
        var inLine = new bool[n];
        foreach (var p in phrases)
            for (var i = Math.Max(0, (int)(p.Start / fs) - 4); i < Math.Min(n, (int)(p.End / fs) + 12); i++) inLine[i] = true;
        var gaps = Enumerable.Range(0, n).Where(i => !inLine[i]).Select(i => Db(a.Energy[i])).Order().ToList();
        var noise = gaps.Count < 5 ? 60 : Math.Clamp(At(levels, 0.5) - At(gaps, 0.5), 0, 60);

        var (bright, breath) = original is null ? (null, null) : Tone(original, a);
        return new VocalTraits
        {
            Phrases = phrases,
            LowNote = At(pitches, 0.05), MidNote = At(pitches, 0.5), HighNote = At(pitches, 0.95),
            NotesPerSecond = notes.Count / sung,
            LongNotes = notes.Where(x => x.Seconds >= 0.7).Sum(x => x.Seconds) / Math.Max(sung, notes.Sum(x => x.Seconds)),
            Slides = (double)slide / voiced.Count,
            DynamicsDb = At(levels, 0.9) - At(levels, 0.1),
            Brightness = bright, Breathiness = breath,
            NoiseBelowVoiceDb = noise,
            BeatStrength = Beat(a),
        };
    }

    static double Db(double v) => 20 * Math.Log10(Math.Max(v, 1e-6));
    static double At(List<double> sorted, double q) => sorted[Math.Clamp((int)(q * (sorted.Count - 1)), 0, sorted.Count - 1)];

    static List<Phrase> FindPhrases(VocalAnalysis a, int n)
    {
        var fs = a.FrameSeconds;
        var o = new List<Phrase>();
        int start = -1, last = -1;
        void Close()
        {
            if (start < 0) return;
            if ((last - start + 1) * fs >= Shortest)
            {
                double e = 0;
                for (var i = start; i <= last; i++) e += a.Energy[i] * a.Energy[i];
                o.Add(new Phrase(start * fs, (last + 1) * fs, Db(Math.Sqrt(e / (last - start + 1)))));
            }
            start = -1;
        }
        for (var i = 0; i < n; i++)
        {
            if (float.IsNaN(a.Pitch[i])) continue;
            if (start >= 0 && (i - last) * fs > Gap) Close();
            if (start < 0) start = i;
            last = i;
        }
        Close();
        return o;
    }

    /// Notes as runs of frames that stay within 0.7 semitones of the run's start, ended by silence, a jump or a new attack.
    static List<(double Start, double Seconds)> Notes(VocalAnalysis a, int n)
    {
        var fs = a.FrameSeconds;
        var o = new List<(double, double)>();
        var start = -1;
        var centre = 0.0;
        void Close(int end)
        {
            if (start >= 0 && (end - start) * fs >= 0.06) o.Add((start * fs, (end - start) * fs));
            start = -1;
        }
        for (var i = 0; i < n; i++)
        {
            var p = a.Pitch[i];
            if (float.IsNaN(p)) { Close(i); continue; }
            var attack = i < a.Onset.Length && a.Onset[i] > 0.5f && start >= 0 && (i - start) * fs > 0.1;
            if (start >= 0 && (Math.Abs(p - centre) > 0.7 || attack)) Close(i);
            if (start < 0) { start = i; centre = p; }
            else centre += (p - centre) * 0.15;
        }
        Close(n);
        return o;
    }

    /// How alike the pattern of note starts is one beat (or two, or four) later, for the best tempo. 0 = no pulse.
    static double Beat(VocalAnalysis a)
    {
        if (a.Onset.Length < 50 || a.Tempos.Count == 0) return 0;
        // Smooth over about 60 ms: nobody sings with a drum machine's timing.
        var x = new double[a.Onset.Length];
        for (var i = 0; i < x.Length; i++)
        {
            double s = 0; var c = 0;
            for (var k = Math.Max(0, i - 1); k <= Math.Min(x.Length - 1, i + 1); k++) { s += a.Onset[k]; c++; }
            x[i] = s / c;
        }
        var mean = x.Average();
        for (var i = 0; i < x.Length; i++) x[i] -= mean;
        var power = x.Sum(v => v * v);
        if (power <= 0) return 0;
        double Alike(double lag)
        {
            var l = (int)Math.Round(lag);
            if (l < 1 || l >= x.Length / 2) return 0;
            double s = 0;
            for (var i = 0; i + l < x.Length; i++) s += x[i] * x[i + l];
            return s / power * x.Length / (x.Length - l);
        }
        var beat = 60 / a.Tempos[0].Bpm / a.FrameSeconds;
        return Math.Clamp((Alike(beat) + Alike(beat * 2) + Alike(beat * 4)) / 3, 0, 1);
    }

    /// Brightness from where the energy sits (spectral centroid), breathiness from how much of it is above 5 kHz.
    static (double? Brightness, double? Breathiness) Tone(AudioBuffer b, VocalAnalysis a)
    {
        const int size = 2048;
        if (b.SampleRate < 16_000 || b.Length < size) return (null, null);
        var mono = b.Mono();
        var re = new double[size];
        var im = new double[size];
        var centroids = new List<double>();
        double high = 0, all = 0;
        var step = Math.Max(size, mono.Length / 1500);   // enough frames for a steady answer, whatever the length
        for (var p = 0; p + size <= mono.Length; p += step)
        {
            var f = (int)((p + size / 2.0) / b.SampleRate / a.FrameSeconds);
            if (f >= a.Pitch.Length || float.IsNaN(a.Pitch[f])) continue;
            for (var i = 0; i < size; i++)
            {
                re[i] = mono[p + i] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / size));
                im[i] = 0;
            }
            Fft(re, im);
            double num = 0, den = 0;
            for (var k = 1; k < size / 2; k++)
            {
                var hz = (double)k * b.SampleRate / size;
                if (hz < 80) continue;
                var pow = re[k] * re[k] + im[k] * im[k];
                var mag = Math.Sqrt(pow);
                num += hz * mag; den += mag;
                all += pow;
                if (hz > 5000) high += pow;
            }
            if (den > 0) centroids.Add(num / den);
        }
        if (centroids.Count == 0 || all <= 0) return (null, null);
        centroids.Sort();
        // Sung voices sit around 900 Hz (dark, close) to 3500 Hz (bright, forward).
        var bright = Math.Clamp((At(centroids, 0.5) - 900) / 2600, 0, 1);
        // Air above 5 kHz: about -45 dB for a clear tone, -20 dB for a breathy one.
        var breath = Math.Clamp((10 * Math.Log10(Math.Max(high / all, 1e-9)) + 45) / 25, 0, 1);
        return (bright, breath);
    }

    /// In-place radix-2 FFT (length a power of two).
    static void Fft(double[] re, double[] im)
    {
        var n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (var len = 2; len <= n; len <<= 1)
        {
            var ang = -2 * Math.PI / len;
            double wr = Math.Cos(ang), wi = Math.Sin(ang);
            for (var i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (var k = 0; k < len / 2; k++)
                {
                    int p = i + k, q = p + len / 2;
                    double tr = re[q] * cr - im[q] * ci, ti = re[q] * ci + im[q] * cr;
                    re[q] = re[p] - tr; im[q] = im[p] - ti;
                    re[p] += tr; im[p] += ti;
                    (cr, ci) = (cr * wr - ci * wi, cr * wi + ci * wr);
                }
            }
        }
    }
}
