using System.Text;
using Booth.Core.Music;

namespace Booth.Core.Model;

/// What the singer thinks of one line of a take.
public enum LineMark { None, Good, Redo }

/// The engineer's notes for one part of the song, beside the lead takes Booth logs itself.
public sealed class LogRow
{
    public string Part { get; set; } = "";
    public string Double { get; set; } = "";
    public string Harmonies { get; set; } = "";
    public string Notes { get; set; } = "";
}

/// The vocal comping and take log: for each part of the song, which take covered it and how its lines went.
public static class TakeLog
{
    /// Marks count only while the song still has the words the take was sung to.
    public static bool Current(Song s, Take t) => t.Lyrics is null || LyricBook.Same(t.Lyrics, s.Lyrics);

    public static LineMark MarkOf(Take t, int line) => t.Marks is { } m && m.TryGetValue(line, out var k) ? k : LineMark.None;

    public static void Mark(Take t, int line, LineMark mark)
    {
        t.Marks ??= [];
        if (mark == LineMark.None) t.Marks.Remove(line); else t.Marks[line] = mark;
    }

    /// The parts that are sung, with names that tell a second chorus from the first.
    public static List<(int Part, string Name)> Parts(SheetTimeline time)
    {
        var sung = Enumerable.Range(0, time.Parts.Count).Where(p => LinesOf(time, p).Count > 0).ToList();
        return sung.Select(p =>
        {
            var name = time.Parts[p].Name;
            var nth = sung.Count(q => q <= p && time.Parts[q].Name == name);
            return (p, nth > 1 ? $"{name} ({nth})" : name);
        }).ToList();
    }

    static List<TimedLine> LinesOf(SheetTimeline time, int part) => time.Lines.Where(l => l.Part == part).ToList();

    /// "Sung", "3 good, 1 to redo", "Part of it", or "" when the take stopped before.
    public static string Cell(Song s, SheetTimeline time, int part, Take t)
    {
        var lines = LinesOf(time, part);
        if (lines.Count == 0 || !Current(s, t)) return "";
        if (t.Seconds is { } sec && sec <= lines[0].Start + 0.5) return "";
        int good = lines.Count(l => MarkOf(t, l.Index) == LineMark.Good), redo = lines.Count(l => MarkOf(t, l.Index) == LineMark.Redo);
        if (good == lines.Count) return "All good";
        if (good + redo > 0) return string.Join(", ", new[] { good > 0 ? $"{good} good" : null, redo > 0 ? $"{redo} to redo" : null }.OfType<string>());
        return t.Seconds is { } end && end < lines[^1].Start ? "Part of it" : "Sung";
    }

    /// The take with the most good lines in a part, when the marks tell them apart.
    public static Take? Pick(Song s, SheetTimeline time, int part)
    {
        var ranked = s.Takes.Where(t => Current(s, t))
            .Select(t => (Take: t, Score: LinesOf(time, part).Sum(l => MarkOf(t, l.Index) switch { LineMark.Good => 1, LineMark.Redo => -1, _ => 0 })))
            .Where(x => x.Score > 0).OrderByDescending(x => x.Score).ToList();
        return ranked.Count == 0 || (ranked.Count > 1 && ranked[0].Score == ranked[1].Score) ? null : ranked[0].Take;
    }

    public static LogRow Row(Song s, string part)
    {
        s.Log ??= [];
        if (s.Log.FirstOrDefault(r => r.Part == part) is { } have) return have;
        var row = new LogRow { Part = part };
        s.Log.Add(row);
        return row;
    }

    // ---------- the file ----------

    public static SheetHeader Header(Song s, bool knowsBeat) => new(s.Title, s.Vocalist ?? "",
        knowsBeat ? $"{s.Arrangement.ExactBpm:0.#} BPM / {s.Arrangement.Key.LongName}" : "", s.VocalEffects ? $"Booth “{s.Vocal.Name}”" : "Dry, no effects");

    /// The whole sheet as Markdown: header, legend, lyrics with cues, and the take log.
    public static string Markdown(Song s, BoothSheet sheet, SheetTimeline time)
    {
        var h = Header(s, time.Beat is not null);
        static string Or(string v) => v.Length > 0 ? v : "________";
        var sb = new StringBuilder();
        sb.Append($"# {h.Title}: vocal booth sheet\n\n- **Track Title:** {h.Title}\n- **Vocalist:** {Or(h.Vocalist)}\n- **BPM / Key:** {Or(h.BpmKey)}\n");
        sb.Append($"- **Vocal Chain:** {Or(h.Chain)}\n- **Tuning Reference:** {h.Tuning}\n\n## Vocalist Formatting Legend\n\n{BoothSheet.Legend.ReplaceLineEndings("\n")}\n\n## Booth Lyric & Cue Sheet\n\n");
        // Two spaces at a line's end keep the lines apart when the Markdown is shown.
        foreach (var line in sheet.Page.Split('\n')) sb.Append(line.Length > 0 ? line + "  \n" : "\n");
        var takes = Math.Max(3, s.Takes.Count);
        sb.Append("\n## Engineer's Vocal Comping & Take Log\n\n| Section | " + string.Join(" | ", Enumerable.Range(1, takes).Select(n => $"Lead Take {n}")) + " | Double (L/R) | Harmonies / Ad-libs | Notes / Comp Picks |\n");
        sb.Append("|" + string.Concat(Enumerable.Repeat(" --- |", takes + 4)) + "\n");
        foreach (var (p, name) in Parts(time))
        {
            var row = s.Log?.FirstOrDefault(r => r.Part == name);
            var leads = Enumerable.Range(1, takes).Select(n => s.Takes.FirstOrDefault(t => t.Number == n) is { } t ? Cell(s, time, p, t) : "");
            var pick = Pick(s, time, p) is { } best ? $"Take {best.Number}" : "";
            var notes = string.Join(". ", new[] { pick, row?.Notes ?? "" }.Where(x => x.Length > 0));
            sb.Append("| " + string.Join(" | ", new[] { name }.Concat(leads).Concat([row?.Double ?? "", row?.Harmonies ?? "", notes]).Select(Safe)) + " |\n");
        }
        return sb.ToString();
    }
    static string Safe(string cell) => cell.Replace("|", "/").ReplaceLineEndings(" ");
}
