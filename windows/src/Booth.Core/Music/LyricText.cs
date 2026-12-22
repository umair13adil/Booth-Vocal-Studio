namespace Booth.Core.Music;

/// The song's lyrics are plain text with a "[Verse]" line above each part, like a song sheet's.
public static class LyricText
{
    static bool IsHeader(string line, string part) =>
        line.Trim() is { Length: > 2 } t && t[0] == '[' && t[^1] == ']' && t[1..^1].Trim().Equals(part, StringComparison.OrdinalIgnoreCase);
    static bool IsHeader(string line) => line.Trim() is { Length: > 2 } t && t[0] == '[' && t[^1] == ']';

    static (int From, int To)? Find(List<string> lines, string part)
    {
        var from = lines.FindIndex(l => IsHeader(l, part));
        if (from < 0) return null;
        var to = lines.FindIndex(from + 1, IsHeader);
        return (from, to < 0 ? lines.Count : to);
    }

    static List<string> Split(string text) => text.Replace("\r\n", "\n").Split('\n').ToList();

    /// Every part in order with its sung lines. Words before the first heading are a part without a name.
    public static List<(string Name, List<string> Lines)> Parts(string text)
    {
        var parts = new List<(string Name, List<string> Lines)>();
        foreach (var raw in Split(text))
        {
            if (IsHeader(raw)) { parts.Add((raw.Trim()[1..^1].Trim(), [])); continue; }
            if (string.IsNullOrWhiteSpace(raw)) continue;
            if (parts.Count == 0) parts.Add(("", []));
            parts[^1].Lines.Add(raw.Trim());
        }
        return parts;
    }

    /// The words under a part's heading, or "" when it has none.
    public static string Get(string lyrics, string part)
    {
        var lines = Split(lyrics);
        return Find(lines, part) is { } at ? string.Join("\n", lines.Skip(at.From + 1).Take(at.To - at.From - 1)).Trim() : "";
    }

    /// The lyrics without one part.
    public static string Without(string lyrics, string part)
    {
        var lines = Split(lyrics);
        if (Find(lines, part) is { } at) lines.RemoveRange(at.From, at.To - at.From);
        return string.Join("\n", lines).Trim();
    }

    /// Puts words under a part's heading: replaces what was there, or adds the part at the end. Everything else stays as typed.
    public static string Put(string lyrics, string part, IEnumerable<string> words)
    {
        var block = new List<string> { $"[{part}]" };
        block.AddRange(words);
        var lines = Split(lyrics);
        if (Find(lines, part) is { } at)
        {
            if (at.To < lines.Count) block.Add("");
            lines.RemoveRange(at.From, at.To - at.From);
            lines.InsertRange(at.From, block);
            return string.Join("\n", lines);
        }
        var before = lyrics.TrimEnd();
        return (before.Length == 0 ? "" : before + "\n\n") + string.Join("\n", block);
    }
}
