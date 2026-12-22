using Booth.Core.Music;

namespace Booth.Core.Audio;

/// The notes a singer reaches without strain, as MIDI numbers (60 = C4).
public sealed record VoiceRange(int Low, int High)
{
    /// Narrower than this is a slide that stopped early, not a voice.
    public const int Narrowest = 7;
    [System.Text.Json.Serialization.JsonIgnore] public string Name => $"{SungNotes.NoteName(Low)} to {SungNotes.NoteName(High)}";
}

/// How long one note was sung, and the part of the song where most of it was.
public sealed record RangeNote(int Note, double Seconds, string? Part = null);

/// The notes of a song's tune as the singer sang them, in the key they sang them in.
public sealed record SungTune(MusicalKey Key, List<RangeNote> Notes, string Source)
{
    /// % of the singing that lands on the key: low when the singer wasn't following the band.
    public int InKey { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public double Seconds => Notes.Sum(n => n.Seconds);
}

/// Reads notes out of VocalAnalysis for the range check. Slides, scoops and octave slips are left out, because one
/// wrong note at the top or bottom would change the key Booth suggests.
public static class SungNotes
{
    /// A note sung for less than this in the whole tune is passing, and doesn't decide a key.
    public const double Shortest = 0.12;

    public static string NoteName(int midi) => MusicalKey.Names[((midi % 12) + 12) % 12] + (midi / 12 - 1);

    /// The singer slides from their lowest comfortable note to their highest: every note they passed through counts.
    /// Null when there's too little singing, or it hardly moved.
    public static VoiceRange? Range(VocalAnalysis a)
    {
        var p = FixOctaves(a.Pitch);
        var frames = new int[128];
        for (var i = 0; i < p.Length;)
        {
            if (float.IsNaN(p[i])) { i++; continue; }
            var j = i + 1;
            while (j < p.Length && !float.IsNaN(p[j]) && Math.Abs(p[j] - p[j - 1]) < 1.5f) j++;
            if (j - i >= 8)   // about 0.17 s without a break: a voice, not a bump
                for (var k = i; k < j; k++) frames[Math.Clamp((int)Math.Round(p[k]), 0, 127)]++;
            i = j;
        }
        var reached = Enumerable.Range(0, 128).Where(n => frames[n] >= 3).ToList();
        if (reached.Count == 0) return null;
        var r = new VoiceRange(reached[0], reached[^1]);
        return r.High - r.Low >= VoiceRange.Narrowest ? r : null;
    }

    /// The notes of a take or a try-out. `partAt` names the part of the song at a moment of the recording.
    public static SungTune? Tune(VocalAnalysis a, MusicalKey key, string source, Func<double, string?>? partAt = null)
    {
        var p = FixOctaves(a.Pitch);
        var smooth = Smooth(p);
        var parts = new Dictionary<int, Dictionary<string, double>>();
        var seconds = new double[128];
        int inKey = 0, voiced = 0;
        for (var i = 3; i < p.Length - 3; i++)
        {
            float before = smooth[i - 3], now = smooth[i], after = smooth[i + 3];
            // Moving faster than a semitone in 0.13 s is a slide between notes.
            if (float.IsNaN(now) || (!float.IsNaN(before) && !float.IsNaN(after) && Math.Abs(after - before) > 1)) continue;
            var n = Math.Clamp((int)Math.Round(now), 0, 127);
            seconds[n] += a.FrameSeconds;
            voiced++;
            if (PitchDetector.IsInKey(now, key)) inKey++;
            if (partAt?.Invoke(i * a.FrameSeconds) is { } part)
            {
                var at = parts.TryGetValue(n, out var d) ? d : parts[n] = [];
                at[part] = at.GetValueOrDefault(part) + a.FrameSeconds;
            }
        }
        var notes = Enumerable.Range(0, 128).Where(n => seconds[n] >= Shortest)
            .Select(n => new RangeNote(n, Math.Round(seconds[n], 2), parts.TryGetValue(n, out var d) ? d.MaxBy(x => x.Value).Key : null)).ToList();
        return notes.Sum(n => n.Seconds) < 1.5 ? null : new SungTune(key, notes, source) { InKey = inKey * 100 / Math.Max(1, voiced) };
    }

    /// The pitch finder sometimes hears a moment an octave off. A stretch that sits an octave from the half second
    /// around it is moved back.
    static float[] FixOctaves(float[] pitch)
    {
        const int half = 12;
        var o = (float[])pitch.Clone();
        var near = new List<float>(2 * half + 1);
        for (var i = 0; i < pitch.Length; i++)
        {
            if (float.IsNaN(pitch[i])) continue;
            near.Clear();
            for (var k = Math.Max(0, i - half); k <= Math.Min(pitch.Length - 1, i + half); k++)
                if (!float.IsNaN(pitch[k])) near.Add(pitch[k]);
            near.Sort();
            var d = pitch[i] - near[near.Count / 2];
            if (Math.Abs(Math.Abs(d) - 12) < 1) o[i] -= 12 * Math.Sign(d);
        }
        return o;
    }

    /// Averages out vibrato (a cycle is about 9 frames), and only takes a median where the tune is moving.
    static float[] Smooth(float[] p)
    {
        var o = new float[p.Length];
        var w = new List<float>(9);
        for (var i = 0; i < p.Length; i++)
        {
            o[i] = float.NaN;
            if (float.IsNaN(p[i])) continue;
            float Window(int half)
            {
                w.Clear();
                for (var k = Math.Max(0, i - half); k <= Math.Min(p.Length - 1, i + half); k++)
                    if (!float.IsNaN(p[k])) w.Add(p[k]);
                w.Sort();
                return w[^1] - w[0];
            }
            var spread = Window(4);
            if (w.Count < 4) continue;   // a blip
            if (spread < 1.8f) { o[i] = w.Average(); continue; }
            Window(2);
            o[i] = w[w.Count / 2];
        }
        return o;
    }
}
