using Booth.Core.Music;

namespace Booth.Core.Jam;

/// The live band for Windows: a small built-in synth (electric piano, bass, pad, drum kit) driven by the JamBrain,
/// with sample-accurate timing. The audio output pulls samples with Render(); the bar clock is the sample counter,
/// so the band never drifts and needs no timer thread.
public sealed class JamBand
{
    public JamSetup Setup { get; }
    public int SampleRate { get; }
    public JamBrain Brain { get; }
    /// Silence before bar 1, beat 1 (seconds), so the first bar can be planned.
    public const double LeadIn = 0.3;

    readonly object gate = new();
    readonly HashSet<JamPart> muted = [];
    readonly List<(long At, JamPart Part, int Note, int Velocity)> queue = [];   // velocity 0 = off
    readonly List<Voice> voices = [];
    readonly Random noise = new(7);
    readonly long barSamples, leadSamples, lookAhead;
    long pos;
    int planned;

    /// A bar was decided (called on the audio thread).
    public event Action<JamBar>? BarPlanned;

    public JamBand(JamSetup setup, int sampleRate = 48000)
    {
        Setup = setup;
        SampleRate = sampleRate;
        Brain = new JamBrain(setup);
        barSamples = (long)Math.Round(setup.BarSeconds * sampleRate);
        leadSamples = (long)(LeadIn * sampleRate);
        lookAhead = (long)(0.12 * sampleRate);
    }

    public long Position => Interlocked.Read(ref pos);
    public double Seconds => (double)Position / SampleRate;

    // ---------- controls (any thread) ----------

    public void Hear(JamFrame f) { lock (gate) Brain.Hear(f); }
    public void SetMuted(JamPart p, bool on) { lock (gate) { if (on) muted.Add(p); else muted.Remove(p); } }
    public void SetHold(bool on) { lock (gate) Brain.Hold = on; }
    public void Build() { lock (gate) Brain.Build(); }
    public void Drop() { lock (gate) Brain.Drop(); }
    public void LockKey() { lock (gate) Brain.LockKey(); }
    public bool KeyLocked { get { lock (gate) return Brain.KeyLocked; } }
    public List<JamBar> Bars { get { lock (gate) return Brain.Bars.ToList(); } }

    // ---------- audio ----------

    /// Fills `count` mono samples starting at buffer[offset].
    public void Render(float[] buffer, int offset, int count)
    {
        var decided = new List<JamBar>(1);
        lock (gate)
        {
            for (var i = 0; i < count; i++)
            {
                var p = pos + i;
                if (p >= leadSamples + planned * barSamples - lookAhead) decided.Add(Plan());
                while (queue.Count > 0 && queue[0].At <= p)
                {
                    var e = queue[0];
                    queue.RemoveAt(0);
                    if (e.Velocity > 0) voices.Add(new Voice(e.Part, e.Note, e.Velocity / 127.0, SampleRate));
                    else foreach (var v in voices) if (v.Part == e.Part && v.Note == e.Note && !v.Released) v.Release();
                }
                double sum = 0;
                for (var v = voices.Count - 1; v >= 0; v--)
                {
                    sum += voices[v].Next(noise);
                    if (voices[v].Done) voices.RemoveAt(v);
                }
                buffer[offset + i] = (float)Math.Tanh(sum * 0.35);
            }
            Interlocked.Add(ref pos, count);
        }
        foreach (var b in decided) BarPlanned?.Invoke(b);
    }

    /// Decides the next bar and queues its notes (caller holds the lock).
    JamBar Plan()
    {
        var start = leadSamples + planned * barSamples;
        var beat = barSamples / 4.0;
        var bar = Brain.NextBar();
        planned++;
        foreach (var part in JamPartInfo.All)
        {
            if (muted.Contains(part)) continue;
            foreach (var n in bar.Notes(part))
            {
                var on = start + (long)((n.Beat - 1) * beat);
                var off = on + Math.Max((long)(0.05 * SampleRate), (long)(n.Length * beat * 0.95));
                queue.Add((on, part, n.Note, n.Velocity));
                queue.Add((off, part, n.Note, 0));
            }
        }
        queue.Sort((a, b) => a.At.CompareTo(b.At));
        return bar;
    }

    /// One sounding note of the built-in synth.
    sealed class Voice
    {
        public JamPart Part { get; }
        public int Note { get; }
        readonly double vel, rate, freq;
        double t, phase, phase2, phase3, lp, hpPrev, releaseAt = -1;
        readonly double[] saw = new double[3];
        public bool Released => releaseAt >= 0;
        public bool Done { get; private set; }

        public Voice(JamPart part, int note, double velocity, int sampleRate)
        {
            Part = part; Note = note; vel = velocity; rate = sampleRate;
            freq = 440 * Math.Pow(2, (note - 69) / 12.0);
        }

        public void Release() { releaseAt = t; }

        double ReleaseGain(double seconds)
        {
            if (releaseAt < 0) return 1;
            var g = 1 - (t - releaseAt) / seconds;
            if (g <= 0) { Done = true; return 0; }
            return g;
        }

        public double Next(Random rnd)
        {
            var dt = 1 / rate;
            double y;
            switch (Part)
            {
                case JamPart.Keys:
                {
                    // electric piano: sine body + bell partial, both decaying
                    phase += freq * dt; phase2 += freq * 2 * dt; phase3 += freq * 4.01 * dt;
                    var body = Math.Sin(2 * Math.PI * phase) * Math.Exp(-t / 1.6);
                    var bell = Math.Sin(2 * Math.PI * phase2) * 0.25 * Math.Exp(-t / 0.4) + Math.Sin(2 * Math.PI * phase3) * 0.08 * Math.Exp(-t / 0.12);
                    var attack = Math.Min(1, t / 0.004);
                    y = (body + bell) * attack * vel * 0.55 * ReleaseGain(0.12);
                    if (t > 6) Done = true;
                    break;
                }
                case JamPart.Bass:
                {
                    phase += freq * dt; phase2 += freq * 2 * dt;
                    var tone = Math.Sin(2 * Math.PI * phase) + 0.25 * Math.Sin(2 * Math.PI * phase2);
                    y = tone * Math.Min(1, t / 0.006) * (0.75 + 0.25 * Math.Exp(-t / 0.3)) * vel * 0.7 * ReleaseGain(0.07);
                    break;
                }
                case JamPart.Pad:
                {
                    // three detuned saws through a soft low-pass, slow swell
                    double s = 0;
                    for (var k = 0; k < 3; k++)
                    {
                        saw[k] += freq * (1 + (k - 1) * 0.004) * dt;
                        saw[k] -= Math.Floor(saw[k]);
                        s += 2 * saw[k] - 1;
                    }
                    lp += (s / 3 - lp) * 0.06;
                    y = lp * Math.Min(1, t / 0.35) * vel * 0.35 * ReleaseGain(0.45);
                    break;
                }
                default:
                    y = Drum(rnd) * vel;
                    break;
            }
            t += dt;
            return y;
        }

        double Drum(Random rnd)
        {
            var n = rnd.NextDouble() * 2 - 1;
            var hp = n - hpPrev; hpPrev = n;   // crude high-pass for hats and cymbals
            double y;
            switch (Note)
            {
                case 36: // kick: falling sine
                {
                    var f = 45 + 85 * Math.Exp(-t / 0.035);
                    phase += f / rate;
                    y = Math.Sin(2 * Math.PI * phase) * Math.Exp(-t / 0.22) * 1.3;
                    if (t > 0.6) Done = true;
                    break;
                }
                case 38: case 39: // snare / clap
                    phase += 190 / rate;
                    y = n * 0.7 * Math.Exp(-t / 0.13) + Math.Sin(2 * Math.PI * phase) * 0.5 * Math.Exp(-t / 0.06);
                    if (t > 0.5) Done = true;
                    break;
                case 37: // rim
                    phase += 1700 / rate;
                    y = Math.Sin(2 * Math.PI * phase) * 0.5 * Math.Exp(-t / 0.018) + n * 0.3 * Math.Exp(-t / 0.01);
                    if (t > 0.15) Done = true;
                    break;
                case 42: // closed hat
                    y = hp * 0.35 * Math.Exp(-t / 0.035);
                    if (t > 0.2) Done = true;
                    break;
                case 46: // open hat
                    y = hp * 0.3 * Math.Exp(-t / 0.25);
                    if (t > 1) Done = true;
                    break;
                case 49: // crash
                    y = hp * 0.35 * Math.Exp(-t / 1.1);
                    if (t > 3.5) Done = true;
                    break;
                case 51: // ride: a short ping over a long wash
                    phase += 3100 / rate;
                    y = Math.Sin(2 * Math.PI * phase) * 0.12 * Math.Exp(-t / 0.09) + hp * 0.2 * Math.Exp(-t / 0.35);
                    if (t > 1.4) Done = true;
                    break;
                default: // toms
                {
                    var f0 = Note switch { 50 => 200.0, 47 => 160.0, 45 => 130.0, _ => 100.0 };
                    var f = f0 * (1 + 0.5 * Math.Exp(-t / 0.04));
                    phase += f / rate;
                    y = Math.Sin(2 * Math.PI * phase) * 0.9 * Math.Exp(-t / 0.28);
                    if (t > 0.9) Done = true;
                    break;
                }
            }
            return y;
        }
    }
}
