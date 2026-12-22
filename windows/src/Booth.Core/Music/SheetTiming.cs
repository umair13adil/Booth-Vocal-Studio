namespace Booth.Core.Music;

/// When the singer starts each line, in seconds of the song: tapped along once.
public sealed class LineTaps
{
    public List<double> Starts { get; set; } = [];
    /// The tempo they were tapped at, so they still fit when the song's tempo changes. Null over a recorded song.
    public double? Bpm { get; set; }
    /// The words they were tapped for: other lines need new taps.
    public string Words { get; set; } = "";
}

public sealed record TimedWord(BoothWord Word, double Start, double End, double HoldEnd);

/// A line in its place in the song. `End` is where the next one can start: the breath is inside it.
public sealed record TimedLine(int Index, BoothLine Line, int Part, double Start, double End, List<TimedWord> Words);

/// A part of the song as the booth screen shows it, sung or instrumental. `Section` is null when nobody sings.
public sealed record TimedPart(string Name, string Cue, double Start, double End, BoothSection? Section);

/// Places a sheet's lines and words in a song. A sheet says roughly where a part starts, never when a word is sung, so:
/// parts come from the song, lines share a part's bars by their syllables, and the singer's taps win over both.
public sealed record SheetTimeline(List<TimedPart> Parts, List<TimedLine> Lines, double Seconds, double? Beat)
{
    public List<string> Notes { get; init; } = [];
    public bool Tapped { get; init; }

    /// `beats` false: a recorded song whose bars Booth doesn't know, `seconds` long.
    public static SheetTimeline For(BoothSheet sheet, Arrangement a, LineTaps? taps = null, bool beats = true, double seconds = 0)
    {
        double? beat = beats ? 60 / a.ExactBpm : null;
        var notes = new List<string>();
        var parts = beats ? Place(sheet, a, notes) : Spread(sheet, seconds);
        var length = beats ? a.TotalBars * a.BarSeconds : seconds;

        var starts = new List<(BoothLine Line, int Part, double Start, double End)>();
        for (var p = 0; p < parts.Count; p++)
            if (parts[p].Section is { Lines.Count: > 0 } s)
            {
                var at = LineStarts(s, parts[p], beat, beats ? a : null);
                for (var i = 0; i < s.Lines.Count; i++) starts.Add((s.Lines[i], p, at[i], i + 1 < at.Count ? at[i + 1] : parts[p].End));
            }

        var useTaps = taps is not null && taps.Starts.Count == starts.Count && taps.Words == WordsOf(starts.Select(x => x.Line));
        if (useTaps)
        {
            var scale = taps!.Bpm is { } b && beats ? b / a.ExactBpm : 1;
            var tapped = new List<(BoothLine, int, double, double)>();
            for (var i = 0; i < starts.Count; i++)
            {
                var from = taps.Starts[i] * scale;
                var next = i + 1 < starts.Count ? taps.Starts[i + 1] * scale : length;
                // The last line of a part ends with the part; the gap after it is instrumental.
                var last = i + 1 == starts.Count || starts[i + 1].Part != starts[i].Part;
                var end = last ? Math.Min(next, Math.Max(starts[i].End, from + (starts[i].End - starts[i].Start) / 2)) : next;
                tapped.Add((starts[i].Line, starts[i].Part, from, Math.Max(end, from + 0.2)));
            }
            starts = tapped;
        }
        var lines = starts.Select((x, i) => new TimedLine(i, x.Line, x.Part, x.Start, x.End, WordTimes(x.Line, x.Start, x.End, beat ?? 0.6))).ToList();
        return new SheetTimeline(parts, lines, length, beat) { Notes = notes, Tapped = useTaps };
    }

    /// What taps belong to. Marks can change without new taps, words can't.
    public string Words => WordsOf(Lines.Select(l => l.Line));
    static string WordsOf(IEnumerable<BoothLine> lines) => string.Join("\n", lines.Select(l => string.Join(" ", BoothSheet.Keys(l.Plain))));

    // ---------- what's on now ----------

    /// The line to show big at `t`: the next one takes over a little before it starts, so the eye is there before the voice.
    public int LineAt(double t)
    {
        var early = Math.Min(0.35, (Beat ?? 0.6) / 2);
        var i = Lines.FindLastIndex(l => l.Start - early <= t);
        return i < 0 ? 0 : i;
    }
    public TimedPart? PartAt(double t) => Parts.LastOrDefault(p => p.Start <= t + 0.001) ?? Parts.FirstOrDefault();

    /// Counting the singer in: the bar of the count-in (from 1) and the beat, or null. Before the first line for as many
    /// bars as the sheet asks (2 when it doesn't say), and for one bar after a break of two bars or more.
    public (int Bar, int Bars, int Beat)? CountIn(double t)
    {
        if (Beat is not { } beat) return null;
        var next = Lines.FirstOrDefault(l => l.Start > t);
        if (next is null) return null;
        var bar = beat * 4;
        var before = next.Index > 0 ? Lines[next.Index - 1].End : 0;
        var gap = next.Start - before;
        if (gap < bar * (next.Index == 0 ? 1 : 2) - 0.01) return null;
        var asked = next.Index == 0 ? Parts.Select(p => p.Section?.CountIn).FirstOrDefault(c => c is not null) ?? 2 : 1;
        var bars = Math.Min(asked, (int)Math.Floor(gap / bar + 0.01));
        var into = t - (next.Start - bars * bar);
        if (into < 0) return null;
        var n = Math.Min((int)(into / beat), bars * 4 - 1);
        return (n / 4 + 1, bars, n % 4 + 1);
    }

    // ---------- parts ----------

    static bool SameKind(string a, string b) => Pre(a) == Pre(b) && SongSheet.KindOf(a) == SongSheet.KindOf(b);
    static bool Pre(string n) => n.Contains("pre", StringComparison.OrdinalIgnoreCase);

    static List<TimedPart> Place(BoothSheet sheet, Arrangement a, List<string> notes)
    {
        var bar = a.BarSeconds;
        var song = a.Sections;
        // Each sheet section takes the next song part with its name, else the next of its kind.
        var at = new int?[sheet.Sections.Count];
        var from = 0;
        for (var i = 0; i < sheet.Sections.Count; i++)
        {
            var name = sheet.Sections[i].Name;
            var k = song.FindIndex(from, s => BoothSheet.SameName(s.Name, name));
            if (k < 0) k = song.FindIndex(from, s => SameKind(s.Name, name));
            // Don't jump over the place of a section that comes later by name.
            if (k >= 0 && !BoothSheet.SameName(song[k].Name, name)
                && sheet.Sections.Skip(i + 1).Any(l => song.FindIndex(from, s => BoothSheet.SameName(s.Name, l.Name)) is >= 0 and var later && later <= k)) k = -1;
            if (k < 0) continue;
            at[i] = k;
            from = k + 1;
        }
        // Sung sections the song has no part for share the bars of the one before them (or after, at the start).
        var homes = new Dictionary<int, List<int>>();
        int? home = at.FirstOrDefault(x => x is not null) ?? song.FindIndex(s => s.Kind is not (SectionKind.Intro or SectionKind.Outro)) switch { < 0 => 0, var x => x };
        for (var i = 0; i < at.Length; i++)
        {
            if (at[i] is { } k) home = k;
            else if (sheet.Sections[i].Lines.Count == 0) continue;
            else notes.Add($"The song has no part for {sheet.Sections[i].Name}, so it shares the bars of {song[home!.Value].Name}.");
            if (!homes.TryGetValue(home!.Value, out var list)) homes[home.Value] = list = [];
            list.Add(i);
        }

        var parts = new List<TimedPart>();
        for (var k = 0; k < song.Count; k++)
        {
            double start = (song[k].StartBar - 1) * bar, end = (song[k].EndBar - 1) * bar;
            if (!homes.TryGetValue(k, out var mine))
            {
                // A chorus that comes back is often written once.
                var again = song[k].Kind == SectionKind.Chorus ? sheet.Sections.LastOrDefault(s => s.Lines.Count > 0 && !Pre(s.Name) && SongSheet.KindOf(s.Name) == SectionKind.Chorus) : null;
                parts.Add(new TimedPart(song[k].Name, again?.Cue ?? "Instrumental", start, end, again));
                continue;
            }
            if (mine.Count > 1 && mine.Any(i => sheet.Sections[i].Lines.Count > 0)) mine = mine.Where(i => sheet.Sections[i].Lines.Count > 0).ToList();
            var cuts = Cuts(mine.Select(i => sheet.Sections[i].Lines.Sum(Weight) + 0.01).ToList(), song[k].Bars * 4);
            for (var j = 0; j < mine.Count; j++)
            {
                var s = sheet.Sections[mine[j]];
                parts.Add(new TimedPart(mine.Count == 1 ? song[k].Name : s.Name, s.Cue.Length > 0 ? s.Cue : s.Lines.Count == 0 ? "Instrumental" : "",
                    start + cuts[j] * bar / 4, j + 1 < mine.Count ? start + cuts[j + 1] * bar / 4 : end, s.Lines.Count > 0 || s.Notes.Count > 0 ? s : null));
            }
        }
        return parts;
    }

    /// Over a recorded song: the sheet's own times when it has them all, else everything spread over the length.
    static List<TimedPart> Spread(BoothSheet sheet, double seconds)
    {
        var s = sheet.Sections;
        var starts = s.Select(x => x.Start).ToList();
        var timed = starts.All(x => x is not null) && starts.Zip(starts.Skip(1), (x, y) => x < y).All(x => x) && (starts.Count == 0 || starts[^1] < seconds);
        if (!timed)
        {
            var sum = s.Sum(x => x.Lines.Sum(Weight) + (x.Lines.Count == 0 ? 8 : 4));
            double at = 0;
            starts = s.Select(x => { var from = at; at += seconds * (x.Lines.Sum(Weight) + (x.Lines.Count == 0 ? 8 : 4)) / Math.Max(sum, 1); return (double?)from; }).ToList();
        }
        return s.Select((x, i) => new TimedPart(x.Name, x.Cue, starts[i]!.Value, i + 1 < s.Count ? starts[i + 1]!.Value : seconds, x.Lines.Count > 0 || x.Notes.Count > 0 ? x : null)).ToList();
    }

    /// The parts for a new song made from a sheet: its own bar counts, else its times at this tempo, else two bars a line.
    public static List<Section> FormFor(BoothSheet sheet, double bpm)
    {
        var output = new List<Section>();
        var bar = 1;
        void Add(string name, int bars, SectionKind kind) { output.Add(new Section(name, bar, bars, kind)); bar += bars; }
        var s = sheet.Sections;
        if (s.Count == 0) return SongForm.Standard();
        if (s[0].Lines.Count > 0) Add(SongSheet.KindOf(s[0].Name) == SectionKind.Intro ? "Count-in" : "Intro", 4, SectionKind.Intro);
        for (var i = 0; i < s.Count; i++)
        {
            var timed = s[i].Start is { } t0 && i + 1 < s.Count && s[i + 1].Start is { } t1 && t1 > t0 ? (int)Math.Round((t1 - t0) * bpm / 240) : 0;
            var bars = s[i].Bars ?? (timed > 0 ? timed : s[i].Lines.Count == 0 ? 4 : Math.Max(4, s[i].Lines.Count * 2));
            Add(s[i].Name, Math.Clamp(Math.Max(bars, (s[i].Lines.Count + 1) / 2), 1, 64), SongSheet.KindOf(s[i].Name));
        }
        if (output[^1].Kind != SectionKind.Outro) Add("Outro", 2, SectionKind.Outro);
        return output;
    }

    // ---------- lines ----------

    const double QuickGap = 1, FullGap = 2;
    static double Gap(Breath b) => b switch { Breath.Quick => QuickGap, Breath.Full => FullGap, _ => 0 };

    public static int SyllablesOf(string word)
    {
        var n = Syllables.Count(word);
        // Urdu and Hindi script: about one syllable per two letters.
        return n > 0 ? n : Math.Max(1, (int)Math.Round(word.Count(char.IsLetter) / 2.0));
    }

    /// How much room a line wants, in beats: its syllables, its held notes and its breaths.
    static double Weight(BoothLine l) => l.Words.Sum(w => SyllablesOf(w.Text) * 0.6 + (w.Hold ? 2 : 0) + Gap(w.Breath));

    /// Cuts `beats` into pieces by weight, on bar lines when there are enough bars, else on half bars, else on beats.
    static List<double> Cuts(List<double> weights, double beats)
    {
        var n = weights.Count;
        double q = beats / 4 >= n ? 4 : beats / 2 >= n ? 2 : beats >= n ? 1 : beats / n;
        var units = (int)Math.Round(beats / q);
        var total = weights.Sum();
        var cuts = new List<double>();
        double sum = 0;
        var last = -1;
        for (var i = 0; i < n; i++)
        {
            var u = Math.Clamp((int)Math.Round(units * sum / total), last + 1, units - (n - i));
            cuts.Add(u * q);
            last = u;
            sum += weights[i];
        }
        return cuts;
    }

    static List<double> LineStarts(BoothSection s, TimedPart part, double? beat, Arrangement? a)
    {
        // A song sheet already says at which bar each line starts.
        var sec = a?.Sections.FirstOrDefault(x => Math.Abs((x.StartBar - 1) * a.BarSeconds - part.Start) < 0.01 && Math.Abs((x.EndBar - 1) * a.BarSeconds - part.End) < 0.01);
        if (sec?.Cues?.Lines is { } cues && cues.Count == s.Lines.Count && cues.Zip(cues.Skip(1), (x, y) => x.Bar < y.Bar).All(x => x))
            return cues.Select(c => part.Start + (c.Bar - 1) * a!.BarSeconds).ToList();
        var length = part.End - part.Start;
        var beats = beat is { } b ? Math.Round(length / b) : 0;
        var weights = s.Lines.Select(l => Math.Max(Weight(l), 0.5)).ToList();
        // Singing that starts with the song still needs a count-in: up to two bars of it, when there are bars to spare.
        var lead = part.Start > 0.01 ? 0 : new[] { 8.0, 4 }.FirstOrDefault(l => beats - l >= Math.Max(l, s.Lines.Count * 4));
        if (beats >= s.Lines.Count) return Cuts(weights, beats - lead).Select(c => part.Start + (lead + c) * beat!.Value).ToList();
        var sum = weights.Sum();
        double at = 0;
        return weights.Select(w => { var from = part.Start + length * at / sum; at += w; return from; }).ToList();
    }

    // ---------- words ----------

    /// Words by their syllables, at most a beat for each; what's left over goes to the held ones.
    static List<TimedWord> WordTimes(BoothLine l, double start, double end, double beat)
    {
        if (l.Words.Count == 0) return [];
        var length = end - start;
        var gaps = l.Words.Sum(w => Gap(w.Breath)) * beat;
        var gapScale = gaps > length * 0.3 ? length * 0.3 / gaps : 1;
        var sung = length - gaps * gapScale;
        var syllables = l.Words.Sum(w => SyllablesOf(w.Text));
        var holds = l.Words.Count(w => w.Hold);
        var each = Math.Min((holds > 0 ? sung * 0.65 : sung) / syllables, beat);
        var hold = holds > 0 ? (sung - each * syllables) / holds : 0;
        var output = new List<TimedWord>();
        var t = start;
        foreach (var w in l.Words)
        {
            var e = t + each * SyllablesOf(w.Text);
            var h = w.Hold ? e + hold : e;
            output.Add(new TimedWord(w, t, e, h));
            t = h + Gap(w.Breath) * beat * gapScale;
        }
        return output;
    }
}
