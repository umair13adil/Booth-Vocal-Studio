using System.Globalization;
using System.Text.RegularExpressions;

namespace Booth.Core.Music;

// Port of Sources/Booth/Music/SongSheet.swift. Keep the two in step.

/// A tempo the sheet offers, with the genre Booth plays it in.
public sealed record TempoOption(int Bpm, string Label, Genre Genre);

/// What Booth understood from a song sheet (the kind Gemini, ChatGPT or Claude writes:
/// key, tempo, rhythm feel, and sections with one chord per bar and lyric cues).
public sealed record SheetPlan
{
    public string? Title { get; init; }
    public required MusicalKey Key { get; init; }
    public bool KeyGuessed { get; init; }
    public required List<TempoOption> Tempos { get; init; }
    public string TimeSignature { get; init; } = "4/4";
    public Groove? Groove { get; init; }
    public bool Swing { get; init; }
    public required List<Section> Sections { get; init; }
    /// One chord per bar, whole song.
    public required List<Chord> Chords { get; init; }
    public required string KeysSound { get; init; }
    /// Things Booth noticed and the singer should know (capo tip, what it can't play yet).
    public List<string> Notes { get; init; } = [];

    public int TotalBars => Sections.Sum(s => s.Bars);

    /// The song title to suggest: the sheet's title, or the first lyric line.
    public string SuggestedTitle
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Title)) return Title;
            var first = Sections.Select(s => s.Cues?.Lines.FirstOrDefault()?.Text).FirstOrDefault(t => t is not null);
            if (first is not null)
            {
                var cleaned = first.Replace("...", "").Replace("…", "").Trim().Trim('.', ',', '!', '?', ';', ':', '"', '\'').Trim();
                if (cleaned.Length is > 0 and <= 40 && !cleaned.StartsWith("repeat", StringComparison.OrdinalIgnoreCase)) return cleaned;
            }
            return "From my song sheet";
        }
    }

    public Arrangement ArrangementFor(TempoOption tempo) => Arrangement.For(tempo.Genre, Key, tempo.Bpm) with
    {
        Sections = Sections,
        CustomChords = Chords,
        Groove = Groove,
        Swing = Swing ? 0.55 : 0.15,
        Fills = 0.35,
    };

    /// The lyric sheet the Record screen shows: section by section, with the sheet's singing tips.
    public string LyricsText => string.Join("\n\n", Sections
        .Where(s => s.Cues is { Lines.Count: > 0 })
        .Select(s => $"[{s.Name}]\n" + string.Join("\n", s.Cues!.Lines.Select(l => l.Hint is { } h ? $"{l.Text}  ({h})" : l.Text))));

    /// "Dm Dm Bb Bb Gm Gm C A7" for one section.
    public string ChordLine(Section s) =>
        string.Join(" ", Enumerable.Range(s.StartBar, s.Bars).Where(b => b - 1 < Chords.Count).Select(b => Chords[b - 1].NameIn(Key)));
}

public sealed class SheetException(string message) : Exception(message);

public static class SongSheet
{
    const string NoChords = "Booth couldn't find any chords in that sheet. Paste the part with the sections and chord rows, like | Dm | Bb | Gm | A7 |.";

    sealed class Draft(string name, SectionKind kind, List<int> declared)
    {
        public string Name = name;
        public SectionKind Kind = kind;
        public List<int> Declared = declared;
        public int BarCount;
        public int LastRowAt = 1;
        public int? BassFrom, DrumsFrom;
        public int Sparse;
        public double? DropOut;
        public bool Sustain, Lift;
        public List<LyricCue> Lines = [];
        public List<string> Notes = [];
        // Chords stay absolute (pitch class, quality; null = repeat the previous bar) until the key is known.
        public List<(int Pc, Quality Q)?> Abs = [];
    }

    public static SheetPlan Parse(string raw)
    {
        string? title = null;
        MusicalKey? key = null;
        var tempos = new List<TempoOption>();
        var timeSig = "4/4";
        var feel = "";
        var swing = false;
        var notes = new List<string>();
        var drafts = new List<Draft>();

        foreach (var rawLine in raw.Split('\n'))
        {
            var line = Clean(rawLine);
            if (line.Length == 0) continue;
            var lower = line.ToLowerInvariant();

            if (Header(line) is { } h)
            {
                var d = new Draft(h.Name, h.Kind, h.Bars);
                if (h.Note is { } n) ApplyCue(n, d);
                drafts.Add(d);
                continue;
            }

            if (ChordRow(line) is { } row)
            {
                if (drafts.Count == 0) drafts.Add(new Draft("Verse", SectionKind.Verse, []));
                var d = drafts[^1];
                d.LastRowAt = d.BarCount + 1;
                for (var r = 0; r < row.Repeats; r++) d.Abs.AddRange(row.Bars);
                d.BarCount += row.Bars.Count * row.Repeats;
                if (row.Split) notes.Add("Some bars have two chords. Booth plays the first chord of each bar.");
                continue;
            }

            if (drafts.Count == 0)
            {
                foreach (var l in new[] { "title", "song title", "song" })
                    if (lower.StartsWith(l + ":") && title is null)
                        title = line[(l.Length + 1)..].Trim().Trim('"', '\'', ' ');
                if (lower.StartsWith("key") || lower.Contains("key:"))
                {
                    key = ParseKey(line) ?? key;
                    if (lower.Contains("capo") && line.Split('|')[^1].Trim() is var tip && tip.Contains("capo", StringComparison.OrdinalIgnoreCase))
                        notes.Add($"Guitar tip from the sheet: {tip.Replace("Alternative ", "")}.");
                }
                if (lower.Contains("bpm") || lower.StartsWith("tempo"))
                    tempos.AddRange(ParseTempos(line).Where(t => tempos.All(x => x.Bpm != t.Bpm)));
                if (lower.StartsWith("time signature") || lower.StartsWith("meter") || lower.StartsWith("time:"))
                    if (Regex.Match(line, @"(\d{1,2})\s*/\s*(\d{1,2})") is { Success: true } m) timeSig = $"{m.Groups[1].Value}/{m.Groups[2].Value}";
                if (lower.Contains("swing")) swing = true;
                if (new[] { "rhythm", "feel", "groove", "drums", "beat", "percussion" }.Any(lower.StartsWith)) feel += " " + line;
                continue;
            }

            var cur = drafts[^1];
            var isNote = new[] { "instrumentation", "production", "cue", "note", "arrangement", "mix", "drums", "texture", "sound", "vibe" }
                .Any(lower.StartsWith);
            if (isNote)
            {
                var parts = line.Split(':', 2);
                var text = (parts.Length == 2 ? parts[1] : line).Trim();
                cur.Notes.Add(text);
                ApplyCue(text, cur);
            }
            else
            {
                cur.Lines.Add(LyricCueFrom(line, cur.LastRowAt));
                ApplyCue(line, cur);
            }
        }

        if (!drafts.Any(d => d.Abs.Any(c => c is not null))) throw new SheetException(NoChords);

        var keyGuessed = false;
        if (key is null && drafts.SelectMany(d => d.Abs).FirstOrDefault(c => c is not null) is { } f)
        {
            key = new MusicalKey(f.Pc, f.Q is Quality.Min or Quality.Min7);
            keyGuessed = true;
        }
        var songKey = key ?? new MusicalKey(9, true);

        var sections = new List<Section>();
        var chords = new List<Chord>();
        var bar = 1;
        var previous = new Chord(0, songKey.Minor ? Quality.Min : Quality.Maj);
        foreach (var d in drafts)
        {
            var sectionChords = new List<Chord>();
            foreach (var c in d.Abs)
            {
                if (c is { } cc) previous = new Chord(((cc.Pc - songKey.Root) % 12 + 12) % 12, cc.Q);
                sectionChords.Add(previous);
            }
            var written = sectionChords.Count;
            var bars = d.Declared.Count > 0 ? d.Declared.Max() : written;
            if (bars == 0) continue;
            if (sectionChords.Count == 0) sectionChords.Add(previous);
            if (written > 0 && bars < written)
            {
                notes.Add($"{d.Name} is marked {string.Join(" or ", d.Declared)} bars but has {written} bars of chords. Booth plays all {written}.");
                bars = written;
            }
            var cues = new SectionCues
            {
                BassFromBar = d.BassFrom, DrumsFromBar = d.DrumsFrom, SparseDrumBars = d.Sparse, DropOutBeat = d.DropOut,
                SustainEnd = d.Sustain, Lift = d.Lift, Notes = d.Notes,
                Lines = d.Lines.Select(l => l with { Bar = Math.Clamp(l.Bar, 1, bars) }).ToList(),
            };
            sections.Add(new Section(d.Name, bar, bars, d.Kind, cues));
            chords.AddRange(Enumerable.Range(0, bars).Select(i => sectionChords[i % sectionChords.Count]));
            bar += bars;
        }
        if (sections.Count == 0) throw new SheetException(NoChords);

        if (tempos.Count == 0)
        {
            var genre = GenreFrom(raw.ToLowerInvariant()) ?? Genre.Lofi;
            tempos.Add(new TempoOption(genre.DefaultBpm(), $"Booth's pick for {genre.Title()}", genre));
            notes.Add($"The sheet has no tempo, so Booth picked {genre.DefaultBpm()} BPM.");
        }
        if (timeSig != "4/4") notes.Add($"The sheet is in {timeSig}. Booth plays every song in 4/4 for now.");
        var all = raw.ToLowerInvariant();
        if (all.Contains("vinyl") || all.Contains("room texture"))
            notes.Add("Booth doesn't add vinyl or room texture yet. Your keys and drums carry the intro.");
        if (all.Contains("tabla"))
            notes.Add("No tabla in Booth's kit yet: the tabla ghost notes are played on soft hats and rimshots.");
        if (keyGuessed) notes.Add($"The sheet doesn't name a key, so Booth took {songKey.LongName} from the first chord.");

        return new SheetPlan
        {
            Title = title, Key = songKey, KeyGuessed = keyGuessed, Tempos = tempos, TimeSignature = timeSig,
            Groove = ParseGroove(feel), Swing = swing, Sections = sections, Chords = chords,
            KeysSound = KeysSoundFrom(all, tempos[0].Genre), Notes = notes.Distinct().ToList(),
        };
    }

    // ---------- lines ----------

    /// Strips Markdown and bullets, and normalises dashes and quotes.
    public static string Clean(string s)
    {
        var t = s.Replace("**", "").Replace("__", "").Replace("&amp;", "&").Replace("&quot;", "\"").Replace("&#34;", "\"")
            .Replace("&#39;", "'").Replace("“", "\"").Replace("”", "\"").Replace("’", "'").Replace("\t", " ").Replace("\r", "").Trim();
        while (t.Length > 0 && (t[0] == '#' || t[0] == '>')) t = t[1..].Trim();
        foreach (var bullet in new[] { "* ", "- ", "• ", "+ " })
            if (t.StartsWith(bullet)) t = t[bullet.Length..].Trim();
        if (t.StartsWith('*')) t = t[1..].Trim();
        return t;
    }

    public sealed record HeaderInfo(string Name, SectionKind Kind, List<int> Bars, string? Note);

    static readonly string[] SectionWords =
    [
        "intro", "verse", "hook", "chorus", "bridge", "outro", "pre-chorus", "prechorus", "refrain", "matla", "maqta", "antara",
        "mukhda", "interlude", "breakdown", "drop", "coda", "ending", "instrumental", "solo", "tag",
    ];

    public static HeaderInfo? Header(string line)
    {
        string body;
        string? note = null;
        if (line.StartsWith('['))
        {
            var close = line.IndexOf(']');
            if (close < 0) return null;
            body = line[1..close];
            var rest = line[(close + 1)..].Trim();
            if (rest.Length > 0) note = rest;
        }
        else
        {
            var lower = line.ToLowerInvariant();
            if (line.Contains('|') || line.Length > 70) return null;
            if (!SectionWords.Any(w => lower.StartsWith(w) || lower.StartsWith("final " + w) || lower.StartsWith("last " + w))) return null;
            if (!Regex.IsMatch(lower, @"\d+\s*bars?") && !line.EndsWith(':') && line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > 4) return null;
            body = line.EndsWith(':') ? line[..^1] : line;
        }
        var lowerBody = body.ToLowerInvariant();
        var bars = new List<int>();
        if (Regex.Match(lowerBody, @"(\d+)(?:\s*(?:or|/|-|–|to)\s*(\d+))?\s*bars?") is { Success: true } m)
        {
            bars.Add(int.Parse(m.Groups[1].Value));
            if (m.Groups[2].Success) bars.Add(int.Parse(m.Groups[2].Value));
        }
        var name = body;
        foreach (var sep in new[] { " — ", " – ", " - ", "—", "–" })
        {
            var i = name.IndexOf(sep, StringComparison.Ordinal);
            if (i >= 0) { name = name[..i]; break; }
        }
        name = Regex.Replace(name, @"[\(:]?\s*\d+\s*(?:or\s*\d+\s*)?bars?\)?", "", RegexOptions.IgnoreCase);
        name = name.Trim().Trim(':', '-').Trim();
        var p = name.IndexOf(" (", StringComparison.Ordinal);
        if (p >= 0) name = name[..p];
        name = name.Trim();
        if (name.Length == 0) name = "Section";
        if (name.Length > 30) name = name[..30].Trim();
        return new HeaderInfo(name, KindOf(lowerBody), bars, note);
    }

    public static SectionKind KindOf(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.Contains("intro")) return SectionKind.Intro;
        if (n.Contains("outro") || n.Contains("coda") || n.Contains("ending")) return SectionKind.Outro;
        if (n.Contains("bridge") || n.Contains("peak") || n.Contains("middle 8") || n.Contains("breakdown")) return SectionKind.Bridge;
        if (n.Contains("pre-chorus") || n.Contains("prechorus") || n.Contains("pre chorus")) return SectionKind.Verse;
        if (new[] { "chorus", "hook", "matla", "maqta", "refrain", "mukhda", "drop" }.Any(n.Contains)) return SectionKind.Chorus;
        return SectionKind.Verse;
    }

    public sealed record Row(List<(int Pc, Quality Q)?> Bars, int Repeats, bool Split);

    static readonly string[] RepeatTokens = ["%", "-", "/", "//", "n.c.", "nc", "n.c", "~"];

    /// "| Dm | Bb | Gm | A7 | (x2)" or "Dm  Bb  Gm  A7". null when the line isn't only chords.
    public static Row? ChordRow(string line)
    {
        var text = line;
        var repeats = 1;
        var rep = Regex.Match(text, @"[\(\[]?\s*[x×]\s*(\d+)\s*[\)\]]?\s*$", RegexOptions.IgnoreCase);
        if (!rep.Success) rep = Regex.Match(text, @"[\(\[]\s*(\d+)\s*[x×]\s*[\)\]]\s*$", RegexOptions.IgnoreCase);
        if (rep.Success)
        {
            repeats = Math.Clamp(int.Parse(rep.Groups[1].Value), 1, 8);
            text = text[..rep.Index];
        }
        List<string> cells;
        if (text.Contains('|'))
            cells = text.Split('|').Select(c => c.Trim()).Where(c => c.Length > 0).ToList();
        else
        {
            cells = text.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            if (cells.Count < 2) return null;
        }
        if (cells.Count == 0) return null;
        var bars = new List<(int, Quality)?>();
        var split = false;
        foreach (var cell in cells)
        {
            var tokens = cell.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0) continue;
            if (RepeatTokens.Contains(tokens[0].ToLowerInvariant())) bars.Add(null);
            else if (ParseChord(tokens[0]) is { } c) bars.Add(c);
            else return null;
            if (tokens.Length > 1)
            {
                if (!tokens.Skip(1).All(t => ParseChord(t) is not null || t is "%" or "-" or "/")) return null;
                if (text.Contains('|')) split = true; else return null;
            }
        }
        if (!bars.Any(b => b is not null)) return null;
        return new Row(bars, repeats, split);
    }

    static readonly Dictionary<char, int> Letters = new() { ['C'] = 0, ['D'] = 2, ['E'] = 4, ['F'] = 5, ['G'] = 7, ['A'] = 9, ['B'] = 11 };

    /// "Dm", "Bb", "A7", "F#m7", "Cmaj7", "Gsus4", "Dm/F". Returns (pitch class, quality).
    public static (int Pc, Quality Q)? ParseChord(string token)
    {
        var t = token.Trim('(', ')', '[', ']', ',', '.');
        if (t.Length == 0 || !Letters.TryGetValue(t[0], out var pc)) return null;
        t = t[1..];
        if (t.Length > 0 && (t[0] == '#' || t[0] == '♯')) { pc++; t = t[1..]; }
        else if (t.Length > 0 && (t[0] == 'b' || t[0] == '♭')) { pc--; t = t[1..]; }
        var slash = t.IndexOf('/');
        if (slash >= 0 && t != "6/9")
        {
            var bass = t[(slash + 1)..];
            if (bass.Length is 0 or > 2 || !Letters.ContainsKey(bass[0])) return null;
            t = t[..slash];
        }
        Quality? q = t switch
        {
            "" or "maj" or "M" or "6" or "add9" or "add2" or "aug" or "+" or "5" or "69" or "6/9" => Quality.Maj,
            "maj7" or "M7" or "Δ" or "Δ7" or "maj9" or "M9" or "ma7" or "maj13" => Quality.Maj7,
            "m" or "min" or "mi" or "-" or "m6" or "madd9" or "m(add9)" => Quality.Min,
            "m7" or "min7" or "mi7" or "-7" or "m9" or "m11" or "min9" or "m7b5" or "ø" or "ø7" => Quality.Min7,
            "7" or "9" or "11" or "13" or "7b9" or "7#9" or "dom7" or "7sus" => Quality.Dom7,
            "sus2" => Quality.Sus2,
            "sus4" or "sus" or "7sus4" => Quality.Sus4,
            "dim" or "°" or "dim7" or "°7" or "o" or "o7" => Quality.Dim,
            _ => null,
        };
        if (q is null) return null;
        return ((pc % 12 + 12) % 12, q.Value);
    }

    // ---------- specs ----------

    public static MusicalKey? ParseKey(string line)
    {
        var parts = line.Split(':', 2);
        var after = parts.Length == 2 ? parts[1] : line;
        var main = after.Split('|')[0];
        var m = Regex.Match(main, @"\b([A-G])\s*([#b♯♭])?\s*(major|minor|maj|min|m\b|aeolian|dorian|phrygian|ionian|lydian|mixolydian|Major|Minor|Aeolian|Dorian|Phrygian|Ionian|Lydian|Mixolydian)?");
        if (!m.Success) return null;
        var pc = Letters[m.Groups[1].Value[0]];
        if (m.Groups[2].Value is "#" or "♯") pc++;
        if (m.Groups[2].Value is "b" or "♭") pc--;
        var mode = m.Groups[3].Value.ToLowerInvariant();
        var lowerMain = main.ToLowerInvariant();
        var minor = mode is "minor" or "min" or "m" or "aeolian" or "dorian" or "phrygian"
                    || (mode.Length == 0 && (lowerMain.Contains("minor") || lowerMain.Contains("aeolian")));
        return new MusicalKey((pc % 12 + 12) % 12, minor);
    }

    public static List<TempoOption> ParseTempos(string line)
    {
        var output = new List<TempoOption>();
        foreach (Match m in Regex.Matches(line, @"(\d{2,3})\s*bpm\s*(?:\(([^)]*)\))?", RegexOptions.IgnoreCase))
        {
            var bpm = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            if (bpm is < 40 or > 220) continue;
            var label = m.Groups[2].Success ? m.Groups[2].Value : "";
            var genre = GenreFrom(label.ToLowerInvariant()) ?? GenreFrom(line.ToLowerInvariant()) ?? (bpm < 90 ? Genre.Lofi : Genre.Acoustic);
            output.Add(new TempoOption(bpm, label, genre));
        }
        return output;
    }

    public static Genre? GenreFrom(string t)
    {
        if (t.Contains("lo-fi") || t.Contains("lofi") || t.Contains("lo fi") || t.Contains("chill")) return Genre.Lofi;
        if (t.Contains("afro")) return Genre.Afrobeats;
        if (t.Contains("r&b") || t.Contains("rnb") || t.Contains("soul") || t.Contains("neo")) return Genre.Rnb;
        if (t.Contains("acoustic") || t.Contains("indie") || t.Contains("folk") || t.Contains("groove")) return Genre.Acoustic;
        if (t.Contains("ballad") || t.Contains("pop")) return Genre.Ballad;
        return null;
    }

    public static string KeysSoundFrom(string t, Genre genre)
    {
        (string Word, string Sound)[] options =
        [
            ("electric piano", "Electric keys"), ("rhodes", "Electric keys"), ("wurli", "Electric keys"), ("e-piano", "Electric keys"),
            ("guitar", "Soft pluck"), ("pluck", "Soft pluck"), ("grand piano", "Grand keys"), ("piano", "Felt piano"), ("synth", "Bright keys"),
        ];
        var best = options.Select(o => (At: t.IndexOf(o.Word, StringComparison.Ordinal), o.Sound)).Where(x => x.At >= 0)
            .OrderBy(x => x.At).FirstOrDefault();
        return best.Sound ?? genre.KeysSound();
    }

    /// "Kick on Beat 1 & the "and" of Beat 3; Snare/Rimshot on Beats 2 & 4; subtle tabla/shaker ghost notes on 16ths."
    public static Groove? ParseGroove(string feel)
    {
        var kicks = new List<double>();
        var backs = new List<double>();
        var backbeat = Backbeat.Snare;
        var ghost = false;
        string? perc = null;
        foreach (var p in feel.Split(new[] { ';', '.', '\n' }))
        {
            var l = p.ToLowerInvariant();
            if (l.Contains("kick")) kicks.AddRange(Beats(l));
            if (l.Contains("snare") || l.Contains("rim") || l.Contains("clap"))
            {
                backs.AddRange(Beats(l));
                if (l.Contains("rim")) backbeat = l.Contains("snare") ? Backbeat.RimInVerses : Backbeat.Rim;
            }
            if (l.Contains("ghost") || l.Contains("16th") || l.Contains("sixteenth"))
            {
                ghost = true;
                var found = new[] { "tabla", "shaker", "hi-hat", "hat", "tambourine", "conga", "percussion" }.Where(l.Contains).ToList();
                if (found.Count > 0) perc = string.Join("/", found.Where(x => x != "hat" || !found.Contains("hi-hat")));
            }
        }
        if (kicks.Count == 0 && backs.Count == 0) return null;
        return new Groove
        {
            Kicks = kicks.Count == 0 ? [1, 3] : kicks.Distinct().ToList(),
            Backbeats = backs.Count == 0 ? [2, 4] : backs.Distinct().ToList(),
            Backbeat = backbeat, Ghost16 = ghost, Percussion = perc,
        };
    }

    /// "beat 1 & the "and" of beat 3" → [1, 3.5]; "beats 2 & 4" → [2, 4].
    public static List<double> Beats(string l)
    {
        var output = new List<double>();
        foreach (Match m in Regex.Matches(l, @"(?:""?(and|&|e|a)""?\s+of\s+)?beats?\s+(\d(?:\s*(?:&|and|,|\+)\s*\d)*)"))
        {
            var sub = m.Groups[1].Success ? m.Groups[1].Value : "";
            var offset = sub == "e" ? 0.25 : sub == "a" ? 0.75 : sub.Length == 0 ? 0 : 0.5;
            foreach (var d in m.Groups[2].Value.Where(char.IsDigit))
            {
                var n = d - '0';
                if (n is >= 1 and <= 4) output.Add(n + offset);
            }
        }
        return output;
    }

    // ---------- cues ----------

    public static LyricCue LyricCueFrom(string line, int bar)
    {
        var text = line;
        string? hint = null;
        var m = Regex.Match(line, "\"([^\"]+)\"");
        if (m.Success)
        {
            text = m.Groups[1].Value;
            var q = line.IndexOf("\"" + text + "\"", StringComparison.Ordinal);
            var rest = line[(q + text.Length + 2)..];
            var close = rest.LastIndexOf(')');
            if (close >= 0) rest = rest[..close];
            rest = rest.Trim().Trim('—', '–', '-', ',', ':', ';', ')', ' ');
            if (rest.Length > 0) hint = rest;
            var lead = line.IndexOf("(\"" + text, StringComparison.Ordinal);
            if (lead < 0) lead = q;
            var before = line[..lead].Trim();
            if (before.Length > 0 && !before.StartsWith("line", StringComparison.OrdinalIgnoreCase))
                hint = string.Join(": ", new[] { before, hint }.Where(x => x is not null));
        }
        return new LyricCue(bar, text.Trim(), hint);
    }

    static void ApplyCue(string text, Draft c)
    {
        var l = text.ToLowerInvariant();
        int? Num(string pattern) => Regex.Match(l, pattern) is { Success: true } m ? int.Parse(m.Groups[1].Value) : null;
        if (Num(@"bring in (?:the )?bass (?:on|at|from|in) bar (\d+)") is { } b1) c.BassFrom = b1;
        if (Num(@"bass (?:comes in|enters|joins) (?:on|at|from|in) bar (\d+)") is { } b2) c.BassFrom = b2;
        if (Num(@"bring in (?:the )?(?:drums|beat|percussion) (?:on|at|from|in) bar (\d+)") is { } d1) c.DrumsFrom = d1;
        if (Num(@"(?:strip|pull) (?:back|out)[^.;]*?first (\d+) bars") is { } s1) c.Sparse = s1;
        if (Num(@"drop (?:the )?(?:full )?(?:beat|drums) back in (?:on|at) bar (\d+)") is { } s2) c.Sparse = Math.Max(c.Sparse, s2 - 1);
        if (Num(@"(?:drops? out|cuts? out|stops?)\s+(?:on|at)\s+beat (\d)(?: of bar \d+)?") is { } d) c.DropOut = d;
        if (l.Contains("sustain") && (l.Contains("end") || l.Contains("final") || l.Contains("last"))) c.Sustain = true;
        if (l.Contains("let it ring") && l.Contains("end")) c.Sustain = true;
        if (l.Contains("harmon") || l.Contains("octave") || l.Contains("lift")) c.Lift = true;
    }
}
