using Booth.Core.Model;

namespace Booth.Core.Audio;

/// RBJ cookbook biquad.
public sealed class Biquad
{
    double b0, b1, b2, a1, a2, z1, z2;

    Biquad(double b0, double b1, double b2, double a0, double a1, double a2)
    {
        this.b0 = b0 / a0; this.b1 = b1 / a0; this.b2 = b2 / a0; this.a1 = a1 / a0; this.a2 = a2 / a0;
    }

    public float Process(float x)
    {
        var y = b0 * x + z1;
        z1 = b1 * x - a1 * y + z2;
        z2 = b2 * x - a2 * y;
        return (float)y;
    }

    public void Process(float[] s)
    {
        for (var i = 0; i < s.Length; i++) s[i] = Process(s[i]);
    }

    public static Biquad HighPass(double rate, double f, double q = 0.707)
    {
        var w = 2 * Math.PI * f / rate; var c = Math.Cos(w); var al = Math.Sin(w) / (2 * q);
        return new((1 + c) / 2, -(1 + c), (1 + c) / 2, 1 + al, -2 * c, 1 - al);
    }

    public static Biquad LowPass(double rate, double f, double q = 0.707)
    {
        var w = 2 * Math.PI * f / rate; var c = Math.Cos(w); var al = Math.Sin(w) / (2 * q);
        return new((1 - c) / 2, 1 - c, (1 - c) / 2, 1 + al, -2 * c, 1 - al);
    }

    public static Biquad Peak(double rate, double f, double db, double q)
    {
        var A = Math.Pow(10, db / 40); var w = 2 * Math.PI * f / rate; var c = Math.Cos(w); var al = Math.Sin(w) / (2 * q);
        return new(1 + al * A, -2 * c, 1 - al * A, 1 + al / A, -2 * c, 1 - al / A);
    }

    public static Biquad LowShelf(double rate, double f, double db) => Shelf(rate, f, db, low: true);
    public static Biquad HighShelf(double rate, double f, double db) => Shelf(rate, f, db, low: false);

    static Biquad Shelf(double rate, double f, double db, bool low)
    {
        var A = Math.Pow(10, db / 40); var w = 2 * Math.PI * f / rate; var c = Math.Cos(w);
        var al = Math.Sin(w) / 2 * Math.Sqrt(2); var sq = 2 * Math.Sqrt(A) * al;
        return low
            ? new(A * ((A + 1) - (A - 1) * c + sq), 2 * A * ((A - 1) - (A + 1) * c), A * ((A + 1) - (A - 1) * c - sq),
                  (A + 1) + (A - 1) * c + sq, -2 * ((A - 1) + (A + 1) * c), (A + 1) + (A - 1) * c - sq)
            : new(A * ((A + 1) + (A - 1) * c + sq), -2 * A * ((A - 1) + (A + 1) * c), A * ((A + 1) + (A - 1) * c - sq),
                  (A + 1) - (A - 1) * c + sq, 2 * ((A - 1) - (A + 1) * c), (A + 1) - (A - 1) * c - sq);
    }
}

/// Feed-forward compressor with a smoothed peak detector. Linked across channels.
public static class Compressor
{
    public static void Process(float[][] ch, int rate, double thresholdDb, double ratio, double attackMs, double releaseMs, double makeupDb)
    {
        var att = Math.Exp(-1.0 / (rate * attackMs / 1000));
        var rel = Math.Exp(-1.0 / (rate * releaseMs / 1000));
        var env = 0.0;
        var makeup = Math.Pow(10, makeupDb / 20);
        var n = ch[0].Length;
        for (var i = 0; i < n; i++)
        {
            var x = 0.0;
            foreach (var c in ch) x = Math.Max(x, Math.Abs(c[i]));
            env = x > env ? att * env + (1 - att) * x : rel * env + (1 - rel) * x;
            var db = 20 * Math.Log10(env + 1e-9);
            var over = db - thresholdDb;
            var gainDb = over > 0 ? -over * (1 - 1 / ratio) : 0;
            var g = (float)(Math.Pow(10, gainDb / 20) * makeup);
            foreach (var c in ch) c[i] *= g;
        }
    }
}

/// Freeverb-style stereo reverb (8 combs + 4 allpasses per side).
public sealed class Reverb
{
    static readonly int[] Combs = [1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617];
    static readonly int[] Allpasses = [556, 441, 341, 225];
    const int Spread = 23;

    public static float[][] Process(float[] mono, int rate, double roomSize, double damp, double wet)
    {
        var scale = rate / 44100.0;
        var output = new[] { new float[mono.Length], new float[mono.Length] };
        for (var side = 0; side < 2; side++)
        {
            var combs = Combs.Select(c => new Comb((int)((c + side * Spread) * scale), roomSize, damp)).ToArray();
            var aps = Allpasses.Select(a => new Allpass((int)((a + side * Spread) * scale))).ToArray();
            var o = output[side];
            for (var i = 0; i < mono.Length; i++)
            {
                var x = mono[i] * 0.015f;
                var s = 0f;
                foreach (var c in combs) s += c.Process(x);
                foreach (var a in aps) s = a.Process(s);
                o[i] = (float)(s * wet);
            }
        }
        return output;
    }

    sealed class Comb(int size, double feedback, double damp)
    {
        readonly float[] buf = new float[Math.Max(1, size)];
        int idx;
        float store;
        public float Process(float x)
        {
            var y = buf[idx];
            store = (float)(y * (1 - damp) + store * damp);
            buf[idx] = (float)(x + store * feedback);
            if (++idx >= buf.Length) idx = 0;
            return y;
        }
    }

    sealed class Allpass(int size)
    {
        readonly float[] buf = new float[Math.Max(1, size)];
        int idx;
        public float Process(float x)
        {
            var b = buf[idx];
            var y = -x + b;
            buf[idx] = x + b * 0.5f;
            if (++idx >= buf.Length) idx = 0;
            return y;
        }
    }
}

/// Booth's vocal chain in software, so every engine gets the same vocal sound (FL Studio projects can't
/// have plugins added from outside). Same four singer macros as the Mac app's ACE chain:
/// tone (EQ), smooth (compressor), echo (tempo-synced delay), space (reverb).
public static class VocalChain
{
    /// Normalize evens out the take; RumbleFilter cuts below 90 Hz; Effects off gives the dry voice; Denoise turns down room noise.
    public sealed record Options(double Bpm, double LevelDb = 0, bool RumbleFilter = true, bool Normalize = true, bool Effects = true, bool Denoise = false);

    /// `harmonies` are backing voices lined up with the input; they're mixed `harmonyDb` under the lead.
    public static AudioBuffer Process(AudioBuffer input, VocalSound v, Options o, IReadOnlyList<HarmonyVoice>? harmonies = null, double harmonyDb = -11)
    {
        var rate = input.SampleRate;
        var dry = input.Mono();
        var tail = (int)(rate * (0.4 + 2.5 * v.Space + 60.0 / o.Bpm * 4 * v.Echo));
        Array.Resize(ref dry, dry.Length + tail);

        if (o.Denoise) dry = NoiseCleanup.Process(dry);

        // Even out the take first, the way the Mac guide normalises the region to -3 dB.
        var peak = dry.Length == 0 ? 0 : dry.Max(MathF.Abs);
        if (o.Normalize && peak > 1e-5f) for (var i = 0; i < dry.Length; i++) dry[i] *= (float)(0.708 / peak);

        if (o.RumbleFilter) Biquad.HighPass(rate, 90).Process(dry);
        if (!o.Effects)
        {
            var d = new AudioBuffer(rate, [(float[])dry.Clone(), (float[])dry.Clone()]);
            if (HarmonyBus(dry, harmonies, rate, harmonyDb, compress: false) is { } plain) Add(d.Channels, plain);
            if (d.Peak() > 0.944f) d.Gain(0.944f / d.Peak());
            if (o.LevelDb != 0) d.Gain((float)Math.Pow(10, o.LevelDb / 20));
            return d;
        }

        // Tone: low shelf, presence and air (same mapping as Studio.parameters(for:) on the Mac).
        var t = v.Tone;
        Biquad.LowShelf(rate, v.BodyHz, v.BodyDb).Process(dry);
        Biquad.Peak(rate, 3200, (t - 0.35) * 8, 1.2).Process(dry);
        Biquad.HighShelf(rate, 9000, (t - 0.45) * 12).Process(dry);

        // Smoothness: compressor.
        var c = v.Smooth;
        Compressor.Process([dry], rate, -10 - 20 * c, 1.5 + 4.5 * c, 10, 80, 1 + 7 * c);

        var left = (float[])dry.Clone();
        var right = (float[])dry.Clone();
        var bus = HarmonyBus(dry, harmonies, rate, harmonyDb, compress: true);
        if (bus is not null) Add([left, right], bus);

        // Echo: quarter-note delay, darker repeats, ping-pong.
        if (v.Echo > 0.01)
        {
            var delay = Math.Max(1, (int)(rate * 60.0 / o.Bpm));
            var fb = 0.15 + 0.45 * v.Echo;
            var mix = 0.45 * v.Echo;
            var lp = Biquad.LowPass(rate, 6000);
            var bufL = new float[delay];
            var bufR = new float[delay];
            var k = 0;
            for (var i = 0; i < dry.Length; i++)
            {
                var outL = bufL[k];
                var outR = bufR[k];
                bufL[k] = lp.Process((float)(dry[i] + outR * fb));
                bufR[k] = (float)(outL * fb);
                left[i] += (float)(outL * mix);
                right[i] += (float)(outR * mix);
                if (++k >= delay) k = 0;
            }
        }

        // Space: reverb.
        if (v.Space > 0.01)
        {
            // The backing voices share the lead's room, a little deeper in it.
            var send = dry;
            if (bus is not null)
            {
                send = (float[])dry.Clone();
                for (var i = 0; i < send.Length; i++) send[i] += 0.75f * (bus[0][i] + bus[1][i]);
            }
            var rev = Reverb.Process(send, rate, 0.7 + 0.28 * v.Space, 0.3, 0.04 + 0.6 * v.Space);
            for (var i = 0; i < dry.Length; i++) { left[i] += rev[0][i]; right[i] += rev[1][i]; }
        }

        var output = new AudioBuffer(rate, [left, right]);
        var p = output.Peak();
        if (p > 0.944f) output.Gain(0.944f / p);   // never above -0.5 dBFS
        if (o.LevelDb != 0) output.Gain((float)Math.Pow(10, o.LevelDb / 20));
        return output;
    }

    static void Add(float[][] to, float[][] from)
    {
        for (var c = 0; c < to.Length; c++)
            for (var i = 0; i < to[c].Length; i++) to[c][i] += from[c][i];
    }

    /// The backing voices as a stereo pair: thinner, softer on top and evener than the lead so they sit behind it,
    /// at `db` relative to the lead's loudness where they sing. Null when there are none.
    static float[][]? HarmonyBus(float[] lead, IReadOnlyList<HarmonyVoice>? voices, int rate, double db, bool compress)
    {
        if (voices is not { Count: > 0 }) return null;
        float[][] bus = [new float[lead.Length], new float[lead.Length]];
        foreach (var v in voices)
        {
            var angle = (v.Pan + 1) * Math.PI / 4;
            float l = (float)Math.Cos(angle), r = (float)Math.Sin(angle);
            for (var i = 0; i < Math.Min(lead.Length, v.Samples.Length); i++) { bus[0][i] += v.Samples[i] * l; bus[1][i] += v.Samples[i] * r; }
        }
        var peak = bus.Max(c => c.Max(MathF.Abs));
        if (peak < 1e-5f) return null;
        foreach (var c in bus)
        {
            for (var i = 0; i < c.Length; i++) c[i] *= 0.708f / peak;
            Biquad.HighPass(rate, 180).Process(c);
            Biquad.HighShelf(rate, 7000, -3).Process(c);
        }
        if (compress) Compressor.Process(bus, rate, -22, 3, 8, 120, 0);
        double a = 0, b = 0;
        for (var i = 0; i < lead.Length; i++)
        {
            var h = bus[0][i] * bus[0][i] + bus[1][i] * bus[1][i];
            if (h < 1e-6) continue;
            a += 2.0 * lead[i] * lead[i];   // the lead plays on both sides
            b += h;
        }
        if (a <= 0 || b <= 0) return null;
        var gain = (float)(Math.Sqrt(a / b) * Math.Pow(10, db / 20));
        foreach (var c in bus) for (var i = 0; i < c.Length; i++) c[i] *= gain;
        return bus;
    }
}

/// Master bus: glue compression, a touch of tone, peaks at -1 dBFS.
public static class Mastering
{
    public static readonly string[] Styles = ["gentle", "loud", "warm"];

    public static string Title(string style) => style switch
    {
        "loud" => "Loud and punchy", "warm" => "Soft and warm", "none" => "No mastering", _ => "Gentle polish",
    };

    public static AudioBuffer Process(AudioBuffer mix, string style)
    {
        var rate = mix.SampleRate;
        var ch = mix.Channels.Select(c => (float[])c.Clone()).ToArray();
        // Bring the mix to a known level so thresholds mean the same for every song.
        var buf = new AudioBuffer(rate, ch);
        if (style == "none") { buf.NormalizePeak(-1); return buf; }
        buf.NormalizePeak(-3);
        foreach (var c in ch) Biquad.HighPass(rate, 25).Process(c);
        switch (style)
        {
            case "loud":
                Compressor.Process(ch, rate, -18, 4, 10, 120, 6);
                foreach (var c in ch) for (var i = 0; i < c.Length; i++) c[i] = (float)Math.Tanh(c[i] * 1.4) / 1.1f;
                break;
            case "warm":
                foreach (var c in ch) Biquad.HighShelf(rate, 8000, -2.5).Process(c);
                foreach (var c in ch) Biquad.LowShelf(rate, 180, 1.5).Process(c);
                Compressor.Process(ch, rate, -14, 1.8, 30, 250, 2);
                break;
            default:
                Compressor.Process(ch, rate, -12, 2, 20, 200, 3);
                break;
        }
        buf.NormalizePeak(-1);
        return buf;
    }
}
