using System.Text;
using System.Text.RegularExpressions;
using Booth.Core.Music;

namespace Booth.Core.Model;

/// Names a song when the singer leaves the name empty: from the vocal (or backing) file they pick, from the
/// vibe they typed, or from the key Booth heard. Port of SongNamer.swift: keep the two in step.
public static partial class SongNamer
{
    /// Words that describe the recording rather than the song: dropped from either end of a file name.
    static readonly HashSet<string> TrailingNoise = new(StringComparer.OrdinalIgnoreCase)
    {
        "vocal", "vocals", "vox", "voc", "acapella", "acappella", "accapella", "cappella", "dry", "wet", "raw",
        "take", "takes", "final", "finals", "master", "mastered", "mix", "mixed", "mixdown", "demo", "rough",
        "draft", "scratch", "bounce", "bounced", "export", "stem", "stems", "mono", "stereo", "copy", "edit",
        "edited", "recording", "rec", "audio", "track", "voice", "memo", "mic", "untitled", "instrumental",
        "inst", "karaoke", "backing", "beat", "version", "ver", "clean", "full", "song",
        "wav", "mp3", "m4a", "aif", "aiff", "flac", "ogg",
    };
    static readonly HashSet<string> LeadingNoise = new(StringComparer.OrdinalIgnoreCase)
    {
        "vocal", "vocals", "vox", "voc", "acapella", "acappella", "take", "rec", "recording", "audio", "track",
        "untitled", "demo", "instrumental", "karaoke", "backing", "copy", "of",
    };
    /// What's left of a phone's "New Recording 12" or "Audio 3": not a song name.
    static readonly HashSet<string> Meaningless = new(StringComparer.OrdinalIgnoreCase)
    {
        "new", "my", "the", "a", "an", "and", "of", "untitled", "audio", "sound", "file", "song", "test",
    };
    static readonly HashSet<string> SmallWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "the", "and", "or", "of", "in", "on", "at", "to", "for", "by", "with", "e", "ke", "ki", "ka", "de", "la", "el", "le",
    };

    [GeneratedRegex(@"^(v|ver|take|tk|t|mix|demo|rev)?\d+[a-z]?$", RegexOptions.IgnoreCase)]
    private static partial Regex NumberLike();
    [GeneratedRegex(@"^\d+(st|nd|rd|th)?$", RegexOptions.IgnoreCase)]
    private static partial Regex PlainNumber();
    [GeneratedRegex(@"(?<=[a-z])(?=[A-Z])")]
    private static partial Regex CamelBoundary();
    [GeneratedRegex(@"\b(?:for|about|on|under|after|before|like)\s+(?:a|an|the|my|our|your|late)?\s*([A-Za-z][A-Za-z' -]{2,40}?)(?=[.,;!?\n]|$| with | and | but )", RegexOptions.IgnoreCase)]
    private static partial Regex VibePhrase();

    /// A song name from an audio file: "dil_e_nadaan-vocal_take3_FINAL.m4a" → "Dil e Nadaan".
    /// Null when nothing song-like is left (a phone's "New Recording 12", "Audio 3", "vocal.wav").
    public static string? FromFile(string path)
    {
        var stem = Path.GetFileNameWithoutExtension(Path.GetFileName(path.Replace('\\', '/').Split('/').Last()));
        if (string.IsNullOrWhiteSpace(stem)) return null;
        stem = CamelBoundary().Replace(stem, " ");
        var sb = new StringBuilder();
        foreach (var ch in stem)
            sb.Append(char.IsLetterOrDigit(ch) || ch == '\'' ? ch : ' ');
        var words = sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();

        static bool Noise(string w, HashSet<string> list) => list.Contains(w) || NumberLike().IsMatch(w) || PlainNumber().IsMatch(w);
        while (words.Count > 0 && Noise(words[^1], TrailingNoise)) words.RemoveAt(words.Count - 1);
        while (words.Count > 0 && Noise(words[0], LeadingNoise)) words.RemoveAt(0);
        // "(Acapella)" or "- vocal" in the middle often ends the real title: cut from the first trailing-only word on.
        var cut = words.Count > 1 ? words.FindIndex(1, IsStrongNoise) : -1;
        if (cut > 0) words = words.Take(cut).ToList();
        while (words.Count > 0 && Noise(words[^1], TrailingNoise)) words.RemoveAt(words.Count - 1);

        if (words.Count == 0 || words.All(w => Meaningless.Contains(w) || PlainNumber().IsMatch(w))) return null;
        if (!words.Any(w => w.Any(char.IsLetter))) return null;
        return Tidy(TitleCase(words.Take(7)));
    }

    /// Words that only ever describe a recording, so a title ends before them even mid-name.
    static bool IsStrongNoise(string w) => w.ToLowerInvariant() is "acapella" or "acappella" or "accapella" or "vocals" or "vox"
        or "instrumental" or "karaoke" or "stems" or "mixdown" or "bounce";

    /// A name from the vibe ("Mellow lo-fi for a rainy night" → "Rainy Night"), else genre and key ("Lo-fi in A minor").
    public static string FromVibe(string vibe, Genre genre, MusicalKey? key) =>
        PhraseFrom(vibe) ?? (key is { } k ? $"{genre.Title()} in {k.LongName}" : $"{genre.Title()} sketch");

    static string? PhraseFrom(string? vibe)
    {
        var m = VibePhrase().Match(vibe ?? "");
        if (!m.Success) return null;
        var words = m.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(4).ToList();
        while (words.Count > 0 && SmallWords.Contains(words[^1])) words.RemoveAt(words.Count - 1);
        if (words.Count == 0 || words.All(w => Meaningless.Contains(w) || SmallWords.Contains(w))) return null;
        return Tidy(TitleCase(words));
    }

    /// The name a song gets before Booth knows more. Replaced by a better one (the vocal file's name, the key it
    /// heard) as long as the singer hasn't named it themselves.
    /// mode is the Start screen's: "band", "raw", "file", "overSong", "sheet" or "jam".
    public static string Provisional(string mode, string vibe, Genre genre, MusicalKey? key) => mode switch
    {
        "file" => "New vocal",
        "overSong" => "New cover",
        "raw" => PhraseFrom(vibe) ?? "Voice sketch",
        _ => FromVibe(vibe, genre, key),
    };

    /// The name for a song sung over a backing track: "Midnight Rain (my version)".
    public static string? FromBacking(string path) => FromFile(path) is { } n ? $"{n} (my version)" : null;

    /// Adds " 2", " 3"... so two songs in the list never share a name.
    public static string Unique(string name, IEnumerable<string> taken)
    {
        var set = new HashSet<string>(taken, StringComparer.OrdinalIgnoreCase);
        if (!set.Contains(name)) return name;
        var n = 2;
        while (set.Contains($"{name} {n}")) n++;
        return $"{name} {n}";
    }

    /// Cleans a name the singer typed: trimmed, single spaces, at most 80 characters. Null when empty.
    public static string? Clean(string? typed)
    {
        if (string.IsNullOrWhiteSpace(typed)) return null;
        var s = string.Join(' ', typed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return s.Length > 80 ? s[..80].TrimEnd() : s;
    }

    static string TitleCase(IEnumerable<string> words)
    {
        var outw = new List<string>();
        var i = 0;
        foreach (var w in words)
        {
            var mixed = w.Skip(1).Any(char.IsUpper) && w.Any(char.IsLower);
            var acronym = w.Length is 2 or 3 && w.All(char.IsUpper) && !SmallWords.Contains(w);
            string t;
            if (mixed || acronym) t = w;          // "iPhone", "McCartney", "DJ", "LA": leave as written
            else if (i > 0 && SmallWords.Contains(w)) t = w.ToLowerInvariant();
            else t = char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant();
            outw.Add(t);
            i++;
        }
        return string.Join(' ', outw);
    }

    static string Tidy(string s) => s.Length > 48 ? s[..48].TrimEnd() : s;
}
