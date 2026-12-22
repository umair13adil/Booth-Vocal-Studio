namespace Booth.Core.Audio;

/// Where in a file the sound coming out of the speakers is. A player reads ahead of what is heard, so its own position is
/// early by the output's buffer; this remembers which part of the file went into the output when.
public sealed class HeardClock(int rate)
{
    readonly object gate = new();
    readonly List<(long Out, double File)> joins = [];
    long written;

    /// The player is about to hand over `frames` that start at `fileSeconds`.
    public void Wrote(double fileSeconds, int frames)
    {
        lock (gate)
        {
            // Only a jump (start, seek) needs remembering: between jumps file and output run together.
            if (joins.Count == 0 || Math.Abs(joins[^1].File + (written - joins[^1].Out) / (double)rate - fileSeconds) > 0.005) joins.Add((written, fileSeconds));
            if (joins.Count > 64) joins.RemoveRange(0, 32);
            written += frames;
        }
    }

    /// The file position heard once `playedFrames` have left the output.
    public double At(long playedFrames)
    {
        lock (gate)
        {
            if (joins.Count == 0) return 0;
            var played = Math.Min(playedFrames, written);
            var i = joins.FindLastIndex(j => j.Out <= played);
            var j = joins[Math.Max(i, 0)];
            return j.File + Math.Max(0, played - j.Out) / (double)rate;
        }
    }
}

/// Runs between position readings that come in steps, so words light up evenly instead of in jumps.
public sealed class SmoothClock
{
    double shown, last;
    bool running;

    public void Reset() => running = false;

    /// `measured` is the latest reading, `now` a steady clock, both in seconds.
    public double Next(double measured, double now)
    {
        if (!running) { running = true; shown = measured; last = now; return shown; }
        shown += now - last;
        last = now;
        var off = measured - shown;
        // A seek or a hiccup jumps; the small steps of the reading are evened out.
        shown = Math.Abs(off) > 0.12 ? measured : shown + off * 0.08;
        return shown;
    }
}
