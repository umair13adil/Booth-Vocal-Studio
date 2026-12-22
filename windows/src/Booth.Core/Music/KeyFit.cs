using Booth.Core.Audio;

namespace Booth.Core.Music;

/// The tune moved by `Shift` semitones and held against the singer's range.
public sealed record KeyFit(int Shift, MusicalKey Key, List<RangeNote> TooHigh, List<RangeNote> TooLow, double Strain)
{
    public bool Fits => TooHigh.Count == 0 && TooLow.Count == 0;
    public double OutSeconds => TooHigh.Sum(n => n.Seconds) + TooLow.Sum(n => n.Seconds);
}

/// What Booth found for the key a song is in now, and the key it would sing better in (the same one when that's best).
public sealed record KeyAdvice(KeyFit Now, KeyFit Best)
{
    public bool Move => Best.Shift != Now.Shift;
}

/// Fits a tune to a voice by moving the key. Fixed rules: no AI.
public static class KeyFitter
{
    /// Every key is within six semitones, up or down.
    public const int Furthest = 6;

    public static MusicalKey Move(MusicalKey key, int shift) => key with { Root = (((key.Root + shift) % 12) + 12) % 12 };

    /// The shortest way from one key to another, -5..6 semitones.
    public static int Between(MusicalKey from, MusicalKey to)
    {
        var d = (((to.Root - from.Root) % 12) + 12) % 12;
        return d > 6 ? d - 12 : d;
    }

    /// One note far out of reach is worse than a few that are just out.
    static double Out(int semitones) => 1 + 0.25 * semitones * semitones;

    public static KeyFit At(SungTune tune, VoiceRange range, int shift)
    {
        List<RangeNote> high = [], low = [];
        double strain = 0;
        foreach (var n in tune.Notes.Select(n => n with { Note = n.Note + shift }))
        {
            if (n.Note > range.High) { high.Add(n); strain += n.Seconds * Out(n.Note - range.High); }
            else if (n.Note < range.Low) { low.Add(n); strain += n.Seconds * Out(range.Low - n.Note); }
            // Living at the very edge is tiring at the top and weak at the bottom, but a moment there is fine.
            else if (n.Note > range.High - 2 || n.Note < range.Low + 2) strain += n.Seconds * 0.12;
        }
        return new KeyFit(shift, Move(tune.Key, shift), high, low, strain);
    }

    /// `now` is the key the song is in, which can differ from the key the tune was sung in.
    public static KeyAdvice Advise(SungTune tune, VoiceRange range, MusicalKey now)
    {
        var at = Between(tune.Key, now);
        // Half an octave away, up and down are the same key: the singer takes whichever is easier.
        if (at == Furthest && At(tune, range, -at).Strain < At(tune, range, at).Strain) at = -at;
        var current = At(tune, range, at);
        // The nearest key wins unless a further one is clearly easier to sing.
        double Cost(KeyFit f) => f.Strain / Math.Max(tune.Seconds, 0.1) + 0.01 * Math.Abs(f.Shift - at);
        var best = Enumerable.Range(at - Furthest, 2 * Furthest + 1).Select(s => At(tune, range, s))
            .OrderBy(Cost).ThenBy(f => Math.Abs(f.Shift - at)).First();
        // Every note already fits: leave the singer's key alone. And don't move a song for a hair.
        var worth = !current.Fits && Cost(current) - Cost(best) > 0.01 && best.Key != current.Key;
        return new KeyAdvice(current, worth ? best : current);
    }

    public static string ShiftText(int shift) => shift == 0 ? "as it is"
        : $"{(shift > 0 ? "up" : "down")} {Math.Abs(shift)} semitone{(Math.Abs(shift) == 1 ? "" : "s")}";

    // ---------- in the singer's words ----------

    /// A try-out that follows the band this little says nothing about the key.
    public const int SureInKey = 70;

    /// "C5 and B4 in the Chorus": the notes furthest out first, and where most of that singing is.
    static string Names(List<RangeNote> notes, bool high)
    {
        var top = (high ? notes.OrderByDescending(n => n.Note) : notes.OrderBy(n => n.Note)).Select(n => SungNotes.NoteName(n.Note)).ToList();
        var list = top.Count switch
        {
            1 => top[0],
            2 => $"{top[0]} and {top[1]}",
            3 => $"{top[0]}, {top[1]} and {top[2]}",
            _ => $"{top[0]}, {top[1]} and {top.Count - 2} more",
        };
        var part = notes.Where(n => n.Part is not null).GroupBy(n => n.Part).MaxBy(g => g.Sum(n => n.Seconds))?.Key;
        return part is null ? list : $"{list} (mostly in {part})";
    }

    /// One line about a key: what's out of reach there, or that all of it fits.
    public static string Line(KeyFit f, VoiceRange r)
    {
        if (f.Fits) return $"In {f.Key.LongName} every note sits inside your range, {r.Name}.";
        var parts = new List<string>();
        if (f.TooHigh.Count > 0) parts.Add($"{Names(f.TooHigh, true)} {(f.TooHigh.Count == 1 ? "sits" : "sit")} above your top note, {SungNotes.NoteName(r.High)}");
        if (f.TooLow.Count > 0) parts.Add($"{Names(f.TooLow, false)} {(f.TooLow.Count == 1 ? "sits" : "sit")} below your lowest, {SungNotes.NoteName(r.Low)}");
        return $"In {f.Key.LongName}, {string.Join(", and ", parts)}.";
    }

    public static string Title(KeyAdvice a) => a.Move
        ? $"Try {a.Best.Key.LongName}, {ShiftText(a.Best.Shift - a.Now.Shift)}"
        : a.Now.Fits ? $"{a.Now.Key.LongName} suits your voice" : $"{a.Now.Key.LongName} is the closest fit";

    public static string Detail(KeyAdvice a, VoiceRange r)
    {
        if (a.Move) return $"{Line(a.Now, r)} {(a.Best.Fits ? $"In {a.Best.Key.LongName} all of it fits." : $"{a.Best.Key.LongName} gets closest, but some notes stay out of reach.")}";
        return a.Now.Fits ? Line(a.Now, r) : $"{Line(a.Now, r)} No key brings all of it inside your range, so try those notes an octave {(a.Now.TooHigh.Count > 0 ? "lower" : "higher")}.";
    }
}
