namespace Booth.Core.Audio;

/// How late a take is against the music it was sung to. The mic opens before the music is heard, so everything the
/// singer sings lands late in the file by that much. Measured while recording: each time the mic hands over sound, how much
/// has been recorded is compared with the place in the music that is heard at that moment.
public sealed class TakeLag
{
    const int Enough = 100;
    readonly object gate = new();
    readonly List<double> readings = [];

    public void Reset() { lock (gate) readings.Clear(); }

    public void Read(double recordedSeconds, double heardSeconds)
    {
        if (heardSeconds < 0.25) return;   // still starting up
        lock (gate) if (readings.Count < Enough) readings.Add(recordedSeconds - heardSeconds);
    }

    /// Seconds, or null when too little was recorded to tell. The middle reading, so a hiccup doesn't count.
    public double? Seconds
    {
        get
        {
            lock (gate)
            {
                if (readings.Count < 5) return null;
                var s = readings.Order().ToList();
                return s[s.Count / 2];
            }
        }
    }

    /// The take moved so it starts with the music: `late` seconds come off the front, or silence is added when it is negative.
    public static AudioBuffer Align(AudioBuffer take, double late)
    {
        var cut = (int)Math.Round(late * take.SampleRate);
        if (cut == 0) return take;
        return new AudioBuffer(take.SampleRate, take.Channels.Select(c =>
        {
            if (cut > 0) return c[Math.Min(cut, c.Length)..];
            var moved = new float[c.Length - cut];
            c.CopyTo(moved, -cut);
            return moved;
        }).ToArray());
    }
}
