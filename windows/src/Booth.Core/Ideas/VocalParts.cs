using Booth.Core.Audio;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.Ideas;

/// Finds the song's parts in the vocal itself: the tune that comes back, sung with the most energy, is the chorus.
/// When nothing repeats, falls back to VocalForm's 8-bar blocks.
public static class VocalParts
{
    const int Block = 4;       // bars compared at a time
    const int Slots = 8;       // pitch readings per bar (one per eighth note)
    const double Same = 0.62;  // share of readings that must match for two blocks to be the same tune

    public sealed record Result(List<Section> Sections, bool Found);

    /// `offset` is where the take starts in the song, in seconds; `lead` the bars before the first sung bar.
    public static Result Find(VocalAnalysis a, double barSeconds, double offset, int lead, int lastSungBar)
    {
        var fallback = new Result(VocalForm.Sections(lead, lastSungBar), false);
        var first = Math.Max(1, lead) + 1;
        var bars = lastSungBar - first + 1;
        if (bars < Block * 3 || a.Pitch.Length == 0) return fallback;

        var starts = new List<(int Bar, int Bars)>();
        for (var b = first; b <= lastSungBar; b += Block) starts.Add((b, Math.Min(Block, lastSungBar - b + 1)));
        if (starts.Count > 1 && starts[^1].Bars < 3)
        {
            // fold a short tail into the block before it
            starts[^2] = (starts[^2].Bar, starts[^2].Bars + starts[^1].Bars);
            starts.RemoveAt(starts.Count - 1);
        }
        var blocks = starts.Select(s => Read(a, s.Bar, s.Bars, barSeconds, offset)).ToList();

        // Blocks that share a tune get the same group.
        var group = Enumerable.Range(0, blocks.Count).ToArray();
        for (var i = 0; i < blocks.Count; i++)
            for (var j = 0; j < i; j++)
                if (Alike(blocks[i], blocks[j]) >= Same) { group[i] = group[j]; break; }

        var sung = Enumerable.Range(0, blocks.Count).Where(i => blocks[i].Voiced >= 0.15).ToList();
        if (sung.Count == 0) return fallback;
        double Strength(IEnumerable<int> ix)
        {
            var l = ix.ToList();
            return l.Average(i => blocks[i].LevelDb) / 3 + l.Average(i => blocks[i].Height) / 3;
        }
        var groups = sung.GroupBy(i => group[i]).ToList();
        var everything = Strength(sung);
        // The chorus comes back at least once with something else in between, and isn't sung weaker than the rest.
        var chorus = groups
            .Where(g => g.Count() >= 2 && g.Count() < sung.Count && g.Max() - g.Min() > g.Count() - 1)
            .Select(g => (g.Key, Score: Strength(g) - everything))
            .Where(g => g.Score > 0)
            .OrderByDescending(g => g.Score).ThenBy(g => g.Key)
            .Select(g => (int?)g.Key).FirstOrDefault();
        if (chorus is null) return fallback;

        var sections = new List<Section> { new("Intro", 1, first - 1, SectionKind.Intro) };
        int verses = 0, choruses = 0;
        for (var i = 0; i < blocks.Count;)
        {
            var isChorus = group[i] == chorus;
            var len = starts[i].Bars;
            var k = i + 1;
            while (k < blocks.Count && (group[k] == chorus) == isChorus && len + starts[k].Bars <= 16) len += starts[k++].Bars;
            var n = isChorus ? ++choruses : ++verses;
            var name = isChorus ? "Chorus" : "Verse";
            sections.Add(new Section(n == 1 ? name : $"{name} {n}", starts[i].Bar, len, isChorus ? SectionKind.Chorus : SectionKind.Verse));
            i = k;
        }
        var end = sections[^1].EndBar;
        sections.Add(new Section("Outro", end, 2, SectionKind.Outro));
        return new Result(sections, true);
    }

    sealed record Reading(double[] Notes, double Voiced, double LevelDb, double Height);

    static Reading Read(VocalAnalysis a, int bar, int bars, double barSeconds, double offset)
    {
        var notes = new double[Block * Slots];
        Array.Fill(notes, double.NaN);
        double energy = 0, height = 0;
        int voiced = 0, all = 0;
        for (var s = 0; s < bars * Slots; s++)
        {
            var t = (bar - 1) * barSeconds + s * barSeconds / Slots - offset;
            var f0 = (int)(t / a.FrameSeconds);
            var f1 = (int)((t + barSeconds / Slots) / a.FrameSeconds);
            var here = new List<float>();
            for (var f = Math.Max(0, f0); f < Math.Min(a.Pitch.Length, f1); f++)
            {
                all++;
                if (float.IsNaN(a.Pitch[f])) continue;
                here.Add(a.Pitch[f]);
                energy += a.Energy[f] * a.Energy[f];
                height += a.Pitch[f];
                voiced++;
            }
            if (s < notes.Length && here.Count * 3 >= f1 - f0) { here.Sort(); notes[s] = here[here.Count / 2]; }
        }
        return new Reading(notes, all == 0 ? 0 : (double)voiced / all,
            voiced == 0 ? -60 : 10 * Math.Log10(Math.Max(energy / voiced, 1e-9)), voiced == 0 ? 0 : height / voiced);
    }

    /// Share of the readings that land on the same note (either may be an octave apart), allowing one reading of timing slip.
    static double Alike(Reading x, Reading y)
    {
        if (x.Voiced < 0.15 || y.Voiced < 0.15) return 0;
        var best = 0.0;
        foreach (var slip in new[] { 0, -1, 1 })
        {
            int same = 0, seen = 0;
            for (var i = 0; i < x.Notes.Length; i++)
            {
                var j = i + slip;
                if (j < 0 || j >= y.Notes.Length) continue;
                bool nx = double.IsNaN(x.Notes[i]), ny = double.IsNaN(y.Notes[j]);
                if (nx && ny) continue;
                seen++;
                if (nx || ny) continue;
                var d = Math.Abs(x.Notes[i] - y.Notes[j]) % 12;
                if (Math.Min(d, 12 - d) <= 0.8) same++;
            }
            if (seen >= Slots) best = Math.Max(best, (double)same / seen);
        }
        return best;
    }

    /// The part to audition: about `seconds` of whole bars with the most singing and energy, better still if a chorus arrives in it.
    public static (double Start, double Length) Strongest(VocalAnalysis a, IReadOnlyList<Section> sections, double barSeconds, double offset, double seconds = 24)
    {
        var total = sections.Sum(s => s.Bars);
        var bars = Math.Clamp((int)Math.Round(seconds / barSeconds), 1, Math.Max(1, total));
        var voiced = new double[total];
        var level = new double[total];
        for (var b = 0; b < total; b++)
        {
            int f0 = Math.Max(0, (int)((b * barSeconds - offset) / a.FrameSeconds)), f1 = Math.Min(a.Pitch.Length, (int)(((b + 1) * barSeconds - offset) / a.FrameSeconds));
            double e = 0; var n = 0;
            for (var f = f0; f < f1; f++) if (!float.IsNaN(a.Pitch[f])) { n++; e += a.Energy[f] * a.Energy[f]; }
            voiced[b] = f1 > f0 ? (double)n / (f1 - f0) : 0;
            level[b] = n == 0 ? 0 : Math.Sqrt(e / n);
        }
        var loudest = Math.Max(level.DefaultIfEmpty(0).Max(), 1e-9);
        var best = 0;
        var bestScore = double.MinValue;
        for (var s = 0; s + bars <= total; s++)
        {
            double score = 0;
            for (var b = s; b < s + bars; b++) score += voiced[b] + level[b] / loudest * 0.7;
            score /= bars;
            // Hearing the band lift into a chorus says the most about an idea.
            if (sections.Any(x => x.Kind == SectionKind.Chorus && x.StartBar - 1 - s >= bars / 4.0 && x.StartBar - 1 - s <= bars * 0.6)) score += 0.35;
            if (score > bestScore + 1e-9) { bestScore = score; best = s; }
        }
        return (best * barSeconds, bars * barSeconds);
    }
}
