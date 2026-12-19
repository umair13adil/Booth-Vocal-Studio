using Booth.Core.Audio;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.Jam;

/// A finished jam, ready to keep as a song.
public sealed record JamTake(JamSetup Setup, IReadOnlyList<JamBar> Bars, string VocalFile, double VocalLead)
{
    /// The key the band ended in.
    public MusicalKey? Key => Bars.LastOrDefault(b => b.Chord is not null)?.Key;

    public IReadOnlyList<JamBar> Range(int start, int length) => Bars.Where(b => b.Bar >= start && b.Bar < start + length).ToList();

    /// Notes of one part over a range of bars, renumbered so the range starts at bar 1.
    public List<NoteEvent> Events(JamPart p, int start, int length) =>
        Range(start, length).SelectMany(b => b.Notes(p).Select(n => new NoteEvent(b.Bar - start + 1, n.Beat, n.Note, n.Velocity, n.Length))).ToList();

    /// Writes the vocal for the kept bars to a mono WAV that starts exactly on bar 1.
    public void WriteVocal(int start, int length, string path)
    {
        var src = WavFile.Read(VocalFile);
        var mono = src.Mono();
        var rate = src.SampleRate;
        var from = (int)Math.Max(0, (VocalLead + (start - 1) * Setup.BarSeconds) * rate);
        var n = (int)(length * Setup.BarSeconds * rate);
        var o = new float[n];
        if (from < mono.Length) Array.Copy(mono, from, o, 0, Math.Min(n, mono.Length - from));
        WavFile.Write(path, new AudioBuffer(rate, [o]), 24);
    }
}

/// Runs a recorded vocal through the band's brain as if it were sung live (tests and scripted checks).
public static class JamSimulator
{
    public static List<JamBar> Run(float[] x, int rate, JamSetup setup)
    {
        var brain = new JamBrain(setup);
        int window = 1024, hop = (int)(rate * 0.04);
        var barFrames = (int)(setup.BarSeconds * rate);
        var count = 1;
        brain.NextBar();
        var next = barFrames;
        var chunk = new float[window];
        for (var pos = 0; pos + window <= x.Length; pos += hop)
        {
            Array.Copy(x, pos, chunk, 0, window);
            double rms = 0;
            foreach (var s in chunk) rms += s * s;
            rms = Math.Sqrt(rms / window);
            var f = rms > 0.01 ? PitchDetector.Frequency(chunk, rate) : null;
            brain.Hear(new JamFrame(f is { } hz ? 69 + 12 * Math.Log2(hz / 440) : null, rms));
            if (pos + hop >= next) { brain.NextBar(); count++; next += barFrames; }
        }
        brain.NextBar();   // close the last bar's stats
        return brain.Bars.Take(count).ToList();
    }

    public static JamTake Take(string vocalWav, JamSetup setup)
    {
        var buf = WavFile.Read(vocalWav);
        return new JamTake(setup, Run(buf.Mono(), buf.SampleRate, setup), vocalWav, 0);
    }
}
