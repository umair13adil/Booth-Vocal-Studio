namespace Booth.Core.Audio;

public enum Speakers { Full, Phone, Earbuds, Car }

/// Roughly how a mix comes across on a phone, in cheap earbuds or in a car, while it plays. For listening only: it never
/// goes into a file. The curves are typical ones, not measurements of a certain model.
public sealed class SpeakerCheck
{
    sealed class Chain(Biquad[][] filters, float gain, float narrow)
    {
        public (float L, float R) Next(float l, float r)
        {
            var mid = (l + r) / 2;
            l += (mid - l) * narrow;
            r += (mid - r) * narrow;
            foreach (var f in filters[0]) l = f.Process(l);
            foreach (var f in filters[1]) r = f.Process(r);
            return (Soft(l * gain), Soft(r * gain));
        }
        /// Small speakers give in at their limit rather than crackle.
        static float Soft(float x) => MathF.Abs(x) < 0.7f ? x : MathF.CopySign(0.7f + 0.3f * MathF.Tanh((MathF.Abs(x) - 0.7f) / 0.3f), x);
    }

    static Chain? Make(Speakers s, int rate)
    {
        Biquad[][] Both(Func<Biquad[]> f) => [f(), f()];
        return s switch
        {
            // One small speaker: no bass at all, a hard middle.
            Speakers.Phone => new Chain(Both(() => [Biquad.HighPass(rate, 420, 0.54), Biquad.HighPass(rate, 420, 1.31), Biquad.Peak(rate, 2200, 4, 0.9), Biquad.LowPass(rate, 11000)]), 1.3f, 1),
            // Little deep bass, sharp around the "s" sounds.
            Speakers.Earbuds => new Chain(Both(() => [Biquad.HighPass(rate, 70), Biquad.LowShelf(rate, 180, -2), Biquad.Peak(rate, 3800, 4.5, 1.1), Biquad.LowPass(rate, 15000)]), 0.85f, 0),
            // Boomy cabin, dull top, both sides reach both ears.
            Speakers.Car => new Chain(Both(() => [Biquad.HighPass(rate, 35), Biquad.LowShelf(rate, 110, 6), Biquad.Peak(rate, 500, -2.5, 0.8), Biquad.HighShelf(rate, 5000, -4)]), 0.7f, 0.35f),
            _ => null,
        };
    }

    Speakers now;
    Chain? chain;
    int rateNow;

    /// Changes `count` interleaved samples in place. A change of speakers is blended in, so switching doesn't click.
    public void Process(float[] buffer, int offset, int count, int channels, int rate, Speakers want)
    {
        var old = chain;
        var blend = want != now && rateNow == rate;
        if (want != now || rateNow != rate) { chain = Make(want, rate); now = want; rateNow = rate; }
        if (chain is null && !blend) return;
        var frames = count / channels;
        var fade = blend ? Math.Min(frames, rate / 50) : 0;
        for (var i = 0; i < frames; i++)
        {
            var at = offset + i * channels;
            float l = buffer[at], r = channels > 1 ? buffer[at + 1] : l;
            var (nl, nr) = chain?.Next(l, r) ?? (l, r);
            if (i < fade)
            {
                var (ol, or) = old?.Next(l, r) ?? (l, r);
                var t = (float)i / fade;
                (nl, nr) = (ol + (nl - ol) * t, or + (nr - or) * t);
            }
            buffer[at] = channels > 1 ? nl : (nl + nr) / 2;
            if (channels > 1) buffer[at + 1] = nr;
        }
    }
}
