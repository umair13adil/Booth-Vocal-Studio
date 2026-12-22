using System.Text;
using System.Text.RegularExpressions;

namespace Booth.Core.Music;

public enum Breath { None, Quick, Full }
public enum Tone { Normal, Loud, Soft }

/// One sung word and the marks on it: how loud, held after it or not, and the breath after it.
public sealed record BoothWord(string Text, Tone Tone = Tone.Normal, bool Hold = false, Breath Breath = Breath.None);

/// One line to sing. `Cue` is what stands in parentheses: ad-libs, doubles, harmonies. It is shown, not timed.
public sealed record BoothLine(List<BoothWord> Words, string? Cue = null)
{
    public string Plain => string.Join(" ", Words.Select(w => w.Text));
    public Breath Breath => Words.Count == 0 ? Breath.None : Words[^1].Breath;
    public bool Hold => Words.Count > 0 && Words[^1].Hold;
    public Tone Tone => Words.Count > 0 && Words.All(w => w.Tone == Words[0].Tone) ? Words[0].Tone : Tone.Normal;

    public BoothLine With(Breath b) => Last(w => w with { Breath = b });
    public BoothLine WithHold(bool hold) => Last(w => w with { Hold = hold });
    public BoothLine With(Tone t) => this with { Words = Words.Select(w => w with { Tone = t }).ToList() };
    BoothLine Last(Func<BoothWord, BoothWord> f) =>
        Words.Count == 0 ? this : this with { Words = [.. Words.Take(Words.Count - 1), f(Words[^1])] };
}

/// A part of the sheet: its name, the director's cue next to it, and notes on their own line (count-in, break).
public sealed record BoothSection(string Name, string Cue, List<string> Notes, List<BoothLine> Lines)
{
    /// "8 Bars" and "0:15" next to the heading, when the sheet has them.
    public int? Bars { get; init; }
    public double? Start { get; init; }
    public int? CountIn => Notes.Append(Cue).Select(n => BoothSheet.CountInOf(n)).FirstOrDefault(n => n is not null);
}

/// What stands above the lyrics when the sheet is saved as a file.
public sealed record SheetHeader(string Title, string Vocalist, string BpmKey, string Chain, string Tuning = "A = 440 Hz");

/// A studio vocal tracking sheet: the lyrics with breaths, holds, loud and soft words and cues for the singer.
/// Kept as Markdown text (Read and Body), so it can be read, edited and pasted anywhere.
public sealed partial record BoothSheet(List<BoothSection> Sections)
{
    public const string Legend = """
        - `/` : Quick catch-breath (end of short phrases)
        - `//` : Full breath / Pause (end of couplets, stanzas, or before big drops)
        - `UPPERCASE` : Push volume / Belt / High vocal intensity
        - `*italics*` : Soft / Intimate / Whisper / Head voice or falsetto
        - `(Parentheses)` : Background vocals, ad-libs, vocal doubles `(Double L/R)`, or harmony cues
        - `[—]` : Hold note / Vibrato tail on sustained ending words
        """;

    public IEnumerable<BoothLine> Lines => Sections.SelectMany(s => s.Lines);
    /// The lyrics without any marks, under the same headings.
    public string PlainText => string.Join("\n\n", Sections.Where(s => s.Lines.Count > 0)
        .Select(s => (s.Name.Length > 0 ? $"[{s.Name}]\n" : "") + string.Join("\n", s.Lines.Select(l => l.Plain))));

    /// True when the sheet still has exactly the words of the lyrics (marks, capitals and punctuation aside).
    public bool Fits(string lyrics) => Lines.SelectMany(l => Keys(l.Plain)).SequenceEqual(Lyrics(lyrics).SelectMany(p => p.Lines).SelectMany(l => Keys(l.Plain)));

    // ---------- reading ----------

    [GeneratedRegex(@"^\s*(?:#+\s*)?[*_]*\[([^\]]+)\][*_:]*\s*(.*)$")] private static partial Regex HeadingRx();
    [GeneratedRegex(@"\[\s*[—–-]+\s*\]")] private static partial Regex HoldRx();
    [GeneratedRegex(@"(\d{1,2}):(\d\d)(?:\s*[–—-]\s*\d{1,2}:\d\d)?")] private static partial Regex TimeRx();
    [GeneratedRegex(@"\b(\d{1,3})\s*bars?\b(?!\s*count)", RegexOptions.IgnoreCase)] private static partial Regex BarsRx();
    [GeneratedRegex(@"\b(\d)[\s-]*bars?\s+count", RegexOptions.IgnoreCase)] private static partial Regex CountInRx();
    [GeneratedRegex(@"\s*\(([^()]*)\)")] private static partial Regex ParenRx();
    [GeneratedRegex(@"(?<=^|[\s\])*])(/{1,2})(?=$|[\s(*\[])|(/{1,2})\s*$")] private static partial Regex BreathRx();
    [GeneratedRegex(@"^\s*(?:[-•]\s+|\d+[.)]\s+)")] private static partial Regex BulletRx();

    public static int? CountInOf(string note) => CountInRx().Match(note) is { Success: true } m ? Math.Clamp(int.Parse(m.Groups[1].Value), 1, 4) : null;

    static bool IsHold(string inside) => inside.Trim().Trim('—', '–', '-').Length == 0;
    static Match? Heading(string line) => HeadingRx().Match(line) is { Success: true } m && !IsHold(m.Groups[1].Value) && m.Groups[1].Value.Length <= 40 ? m : null;

    /// Text that already is a vocal sheet, rather than plain lyrics: breath or hold marks, or a cue or time beside a heading.
    public static bool LooksLike(string text)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n').Where(l => !l.TrimStart().StartsWith('|')).ToList();
        if (!lines.Any(l => Heading(l) is not null)) return false;
        return lines.Any(l => Heading(l) is null && (HoldRx().IsMatch(l) || BreathRx().IsMatch(l.Trim())))
            || lines.Any(l => Heading(l) is { } h && h.Groups[2].Value.Contains("tone:", StringComparison.OrdinalIgnoreCase));
    }

    /// Reads a sheet, Booth's own or one pasted from an AI chat. The header and legend above the first [Section] and the
    /// take log below the lyrics are skipped.
    public static BoothSheet Read(string text)
    {
        var sections = new List<BoothSection>();
        foreach (var raw in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = raw.Replace("“", "\"").Replace("”", "\"").Trim();
            if (line.Length == 0 || line.All(c => c is '-' or '*' or '_')) continue;
            if (Heading(line) is { } h) { sections.Add(NewSection(h.Groups[1].Value.Trim(), h.Groups[2].Value)); continue; }
            if (sections.Count == 0) continue;
            if (line.StartsWith('|') || line.StartsWith('#')) break;
            var s = sections[^1];
            var read = ReadLine(BulletRx().Replace(line, ""));
            if (read.Words.Count > 0) { s.Lines.Add(read); continue; }
            if (read.Cue is not { } cue) continue;
            AddCue(s, cue);
        }
        return new BoothSheet(sections);
    }

    /// A cue on its own line belongs to the line above it; before any line, to the whole section.
    static void AddCue(BoothSection s, string cue)
    {
        if (s.Lines.Count == 0 || CountInOf(cue) is not null) s.Notes.Add(cue);
        else s.Lines[^1] = s.Lines[^1] with { Cue = s.Lines[^1].Cue is { } c ? $"{c} · {cue}" : cue };
    }

    /// Reads a sheet kept beside its lyrics. Capitals mean loud there, so the words' own spelling comes from the lyrics.
    public static BoothSheet Read(string text, string lyrics)
    {
        var sheet = Read(text);
        if (!sheet.Fits(lyrics)) return sheet;
        var words = new Queue<string>(Lyrics(lyrics).SelectMany(s => s.Lines).SelectMany(l => l.Words).Select(w => w.Text).Where(w => Keys(w).Count > 0));
        return new BoothSheet(sheet.Sections.Select(s => s with
        {
            Lines = s.Lines.Select(l => l with
            {
                Words = l.Words.Select(w => Keys(w.Text).Count > 0 && words.TryPeek(out var own) && Keys(own).SequenceEqual(Keys(w.Text)) ? w with { Text = words.Dequeue() } : w).ToList(),
            }).ToList(),
        }).ToList());
    }

    /// What a pasted sheet's header says about the song: "**BPM / Key:** 90 BPM / D Minor". Blanks and placeholders are null.
    public static (string? Title, string? Vocalist, int? Bpm, MusicalKey? Key) HeaderOf(string text)
    {
        string? title = null, vocalist = null;
        int? bpm = null;
        MusicalKey? key = null;
        foreach (var raw in text.ReplaceLineEndings("\n").Split('\n'))
        {
            if (Heading(raw) is not null) break;
            var line = SongSheet.Clean(raw);
            var parts = line.Split(':', 2);
            var value = parts.Length == 2 ? parts[1].Trim(' ', '*', '"') : "";
            if (value.StartsWith('[') || value.Trim('_', ' ').Length == 0) value = "";
            var label = parts[0].ToLowerInvariant();
            if (label.Contains("title") && value.Length > 0) title ??= value;
            if (label.Contains("vocalist") && !label.Contains("legend") && value.Length > 0) vocalist ??= value;
            if (Regex.Match(value, @"\b(\d{2,3})\s*bpm", RegexOptions.IgnoreCase) is { Success: true } b && int.Parse(b.Groups[1].Value) is >= 40 and <= 220 and var n) bpm ??= n;
            // The mode has to be there: a lone letter could be anything, such as the B of BPM.
            if (label.Contains("key") && Regex.Match(value, @"\b[A-G]\s*[#b♯♭]?\s*(?:[Mm]ajor|[Mm]inor|maj|min|m\b)") is { Success: true } k) key ??= SongSheet.ParseKey(k.Value);
        }
        return (title, vocalist, bpm, key);
    }

    static BoothSection NewSection(string name, string rest)
    {
        rest = rest.Trim().Trim('*', '_', ' ');
        if (rest.StartsWith('(') && rest.EndsWith(')')) rest = rest[1..^1];
        rest = rest.Trim('*', '_', ' ');
        double? start = TimeRx().Match(rest) is { Success: true } t ? int.Parse(t.Groups[1].Value) * 60 + int.Parse(t.Groups[2].Value) : null;
        int? bars = BarsRx().Match(rest) is { Success: true } b ? int.Parse(b.Groups[1].Value) : null;
        var cue = BarsRx().Replace(TimeRx().Replace(rest, ""), "").Trim(' ', '—', '–', '-', '|', ',', ';', '·');
        if (cue.StartsWith("tone:", StringComparison.OrdinalIgnoreCase)) cue = cue[5..].Trim();
        return new BoothSection(PlainName(name), cue, [], []) { Bars = bars is > 0 and <= 64 ? bars : null, Start = start };
    }

    /// "PRE-CHORUS" → "Pre-chorus"; a name the singer typed in small letters stays.
    static string PlainName(string name) => name.Any(char.IsLower) || name.Length < 2 ? name : name[..1] + name[1..].ToLowerInvariant();

    /// One line with its marks.
    public static BoothLine ReadLine(string line)
    {
        var cues = new List<string>();
        var text = ParenRx().Replace(line, m => { if (m.Groups[1].Value.Trim() is { Length: > 0 } c) cues.Add(c.Trim('*', '_', ' ')); return " "; });
        text = HoldRx().Replace(text, " \u0001 ");
        text = BreathRx().Replace(text.Trim(), m => $" {(m.Value.Trim().Length > 1 ? "\u0003" : "\u0002")} ");
        var words = new List<BoothWord>();
        bool soft = false, bold = false;
        foreach (var token in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (token is "\u0001" or "\u0002" or "\u0003")
            {
                if (words.Count > 0)
                    words[^1] = token == "\u0001" ? words[^1] with { Hold = true } : words[^1] with { Breath = token == "\u0002" ? Breath.Quick : Breath.Full };
                continue;
            }
            var w = token;
            while (w.StartsWith('*')) { if (w.StartsWith("**")) { bold = true; w = w[2..]; } else { soft = true; w = w[1..]; } }
            bool endSoft = false, endBold = false;
            // A comma can stand after the closing star.
            var tail = Regex.Match(w, @"(\*+)([^\w*]*)$");
            if (tail.Success)
            {
                endBold = tail.Groups[1].Length >= 2;
                endSoft = tail.Groups[1].Length != 2;
                w = w[..tail.Index] + tail.Groups[2].Value;
            }
            if (w.Length > 0) words.Add(new BoothWord(w, bold || Shouted(w) ? Tone.Loud : soft ? Tone.Soft : Tone.Normal));
            if (endSoft) soft = false;
            if (endBold) bold = false;
        }
        // "I" and "A" can't show by themselves whether they are loud: they go with the words beside them.
        for (var i = 0; i < words.Count; i++)
            if (words[i].Tone == Tone.Normal && words[i].Text.Count(char.IsLetter) == 1 && words[i].Text.Any(char.IsUpper)
                && words.Where((_, k) => k != i && Math.Abs(k - i) == 1).ToList() is { Count: > 0 } near && near.All(n => n.Tone == Tone.Loud))
                words[i] = words[i] with { Tone = Tone.Loud };
        // Loud is kept as a mark, so a word that turns normal again isn't left in capitals.
        for (var i = 0; i < words.Count; i++)
            if (words[i].Tone == Tone.Loud) words[i] = words[i] with { Text = Calm(words[i].Text, first: i == 0) };
        return new BoothLine(words, cues.Count > 0 ? string.Join(" · ", cues) : null);
    }

    static string Calm(string w, bool first)
    {
        if (w.Any(char.IsLower)) return w;
        var low = w.ToLowerInvariant();
        var at = low.ToList().FindIndex(char.IsLetter);
        return at >= 0 && (first || low[at..] is "i" || low[at..].StartsWith("i'")) ? low[..at] + char.ToUpperInvariant(low[at]) + low[(at + 1)..] : low;
    }

    static bool Shouted(string w) => w.Count(char.IsUpper) >= 2 && !w.Any(char.IsLower);

    /// The words of a line for comparing: small letters, no punctuation or marks.
    public static List<string> Keys(string line) => HoldRx().Replace(line, " ").Split(new[] { ' ', '\t', '/', '(', ')', '*', '—', '–' }, StringSplitOptions.RemoveEmptyEntries)
        .Select(w => new string(w.Normalize(NormalizationForm.FormC).Where(c => char.IsLetterOrDigit(c) || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark)
            .ToArray()).ToLowerInvariant()).Where(w => w.Length > 0).ToList();

    // ---------- writing ----------

    /// The lyrics part as Markdown. Read gives the same sheet back.
    public string Body => Write(s => s);
    /// As Body, with the headings in capitals as studios write them.
    public string Page => Write(s => s.ToUpperInvariant());

    string Write(Func<string, string> heading)
    {
        var sb = new StringBuilder();
        foreach (var s in Sections)
        {
            if (sb.Length > 0) sb.Append('\n');
            var where = string.Join(" | ", new[] { s.Start is { } t ? $"{(int)t / 60}:{(int)t % 60:00}" : null, s.Bars is { } b ? $"{b} Bars" : null }.OfType<string>());
            var beside = string.Join(" — ", new[] { where, s.Cue.Length == 0 ? "" : s.Lines.Count > 0 ? $"Tone: {NoParens(s.Cue)}" : s.Cue }.Where(x => x.Length > 0));
            sb.Append($"[{heading(s.Name)}]{(beside.Length > 0 ? $" *({beside})*" : "")}\n");
            foreach (var n in s.Notes) sb.Append($"({NoParens(n)})\n");
            foreach (var l in s.Lines) sb.Append(Write(l)).Append('\n');
        }
        return sb.ToString().TrimEnd();
    }

    static string NoParens(string cue) => cue.Replace('(', '[').Replace(')', ']').ReplaceLineEndings(" ");

    public static string Write(BoothLine l)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < l.Words.Count; i++)
        {
            var w = l.Words[i];
            if (i > 0) sb.Append(' ');
            var cased = w.Text.Any(char.IsLetter) && w.Text.ToUpperInvariant() != w.Text.ToLowerInvariant();
            // Urdu and Hindi script have no capitals, so loud words are bold there.
            if (w.Tone == Tone.Loud && !cased) sb.Append("**").Append(w.Text).Append("**");
            else
            {
                if (w.Tone == Tone.Soft && (i == 0 || Closed(l.Words[i - 1]))) sb.Append('*');
                sb.Append(w.Tone == Tone.Loud ? w.Text.ToUpperInvariant() : w.Text);
                if (w.Tone == Tone.Soft && (i == l.Words.Count - 1 || Closed(w) || l.Words[i + 1].Tone != Tone.Soft)) sb.Append('*');
            }
            if (w.Hold) sb.Append(" [—]");
            if (w.Breath != Breath.None) sb.Append(w.Breath == Breath.Quick ? " /" : " //");
        }
        if (l.Cue is { Length: > 0 } c) sb.Append(sb.Length > 0 ? " " : "").Append($"({NoParens(c)})");
        return sb.ToString();

        static bool Closed(BoothWord w) => w.Tone != Tone.Soft || w.Hold || w.Breath != Breath.None;
    }

    // ---------- marks without AI ----------

    /// The parts of plain lyrics. Without [Headings], blank lines part them, and a verse that comes back word for word is the chorus.
    public static List<BoothSection> Lyrics(string lyrics)
    {
        var parts = LyricText.Parts(lyrics);
        if (parts.Count > 0 && parts.All(p => p.Name.Length == 0))
        {
            var blocks = Regex.Split(lyrics.ReplaceLineEndings("\n").Trim(), @"\n\s*\n").Select(b => b.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList()).Where(b => b.Count > 0).ToList();
            var keys = blocks.Select(b => string.Join(" ", Keys(string.Join(" ", b)))).ToList();
            int verse = 0, chorus = 0;
            parts = blocks.Select((b, i) => (Name: keys.Count(k => k == keys[i]) > 1
                ? ++chorus == 1 ? "Chorus" : $"Chorus {chorus}" : $"Verse {++verse}", Lines: b)).ToList();
        }
        // What stands in parentheses is a cue: a background voice, or a song sheet's tip.
        return parts.Select(p =>
        {
            var s = new BoothSection(p.Name.Length > 0 ? p.Name : "Verse", "", [], []);
            foreach (var l in p.Lines)
            {
                var cue = string.Join(" · ", ParenRx().Matches(l).Select(m => m.Groups[1].Value.Trim()).Where(c => c.Length > 0));
                var words = ParenRx().Replace(l, " ").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(w => new BoothWord(w)).ToList();
                if (words.Any(w => Keys(w.Text).Count > 0)) s.Lines.Add(new BoothLine(words, cue.Length > 0 ? cue : null));
                else if (cue.Length > 0) AddCue(s, cue);
            }
            return s;
        }).ToList();
    }

    /// Booth's own marking, with no AI: a breath after every line, a full one after each couplet, choruses pushed,
    /// the last word of a part held.
    public static BoothSheet Simple(string lyrics)
    {
        var sections = Lyrics(lyrics).Select(s =>
        {
            var kind = SongSheet.KindOf(s.Name);
            var pre = s.Name.Contains("pre", StringComparison.OrdinalIgnoreCase);
            var loud = kind == SectionKind.Chorus;
            var soft = kind is SectionKind.Intro or SectionKind.Outro;
            var cue = pre ? "Rising tension, step back a little from the mic" : kind switch
            {
                SectionKind.Chorus => "Full voice, bright, a hand's width from the mic",
                SectionKind.Bridge => "New color, build to the end",
                SectionKind.Intro or SectionKind.Outro => "Soft and close to the mic",
                _ => "Conversational, close to the mic",
            };
            var lines = s.Lines.Select((l, i) =>
            {
                var last = i == s.Lines.Count - 1;
                var marked = l.With(last || i % 2 == 1 ? Breath.Full : Breath.Quick).WithHold(last);
                return loud ? marked.With(Tone.Loud) : soft ? marked.With(Tone.Soft) : marked;
            }).ToList();
            return s with { Cue = cue, Lines = lines };
        }).ToList();
        if (sections.Count > 0 && SongSheet.KindOf(sections[0].Name) != SectionKind.Intro)
            sections[0] = sections[0] with { Notes = [$"Cue: 2-bar count-in before {sections[0].Name}"] };
        return new BoothSheet(sections);
    }

    /// The sheet for changed words: lines that are still there keep their marks and cues, new ones get Booth's own.
    public BoothSheet Follow(string lyrics)
    {
        var old = Sections.SelectMany(s => s.Lines.Select(l => (s.Name, Key: string.Join(" ", Keys(l.Plain)), Line: l))).ToList();
        return new BoothSheet(Simple(lyrics).Sections.Select(s =>
        {
            var was = Sections.FirstOrDefault(o => SameName(o.Name, s.Name));
            return s with
            {
                Cue = was?.Cue ?? s.Cue, Notes = was?.Notes ?? s.Notes, Bars = was?.Bars, Start = was?.Start,
                Lines = s.Lines.Select(l =>
                {
                    var key = string.Join(" ", Keys(l.Plain));
                    var same = old.Where(o => o.Key == key).OrderByDescending(o => SameName(o.Name, s.Name)).Select(o => o.Line).FirstOrDefault();
                    return same is null ? l : same.Words.Count == l.Words.Count
                        ? same with { Words = same.Words.Zip(l.Words, (a, b) => a with { Text = b.Text }).ToList() } : same;
                }).ToList(),
            };
        }).ToList());
    }

    /// "VERSE 1" is "Verse", "Pre-Chorus" is "prechorus".
    public static bool SameName(string a, string b) => NameKey(a) == NameKey(b);
    static string NameKey(string n)
    {
        var k = new string(n.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        return k.Length > 1 && k[^1] == '1' && !char.IsDigit(k[^2]) ? k[..^1] : k;
    }

    /// Two lines on what the marks do: where the energy goes, and where the breaths are.
    public string Summary
    {
        get
        {
            var sung = Sections.Where(s => s.Lines.Count > 0).ToList();
            if (sung.Count == 0) return "";
            string Feel(BoothSection s) =>
                s.Lines.Count(l => l.Words.Any(w => w.Tone == Tone.Loud)) * 2 > s.Lines.Count ? "full" : s.Lines.Count(l => l.Words.Any(w => w.Tone == Tone.Soft)) * 2 > s.Lines.Count ? "soft" : "easy";
            var words = Lines.SelectMany(l => l.Words).ToList();
            int full = words.Count(w => w.Breath == Breath.Full), quick = words.Count(w => w.Breath == Breath.Quick), hold = words.Count(w => w.Hold);
            return $"Energy: {string.Join(", ", sung.Select(s => $"{s.Name} {Feel(s)}"))}.\n"
                 + $"Breaths: {quick} quick, {full} full. Held notes: {hold}.";
        }
    }
}
