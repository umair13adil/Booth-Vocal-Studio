using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Booth.Core.Music;

namespace Booth.Core.Model;

/// Lyrics kept on their own, apart from any song, so the same words can be sung in several songs.
public sealed class SavedLyrics
{
    /// Never changes: songs and takes point to it.
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    /// Their vocal booth sheet (BoothSheet's Markdown). It has no takes or tapped times, so it goes with the words into any song.
    public string? BoothSheet { get; set; }
    public DateTime Created { get; set; } = DateTime.Now;
    public DateTime Updated { get; set; } = DateTime.Now;
    /// Fields written by a newer Booth: kept as they are when this one saves.
    [JsonExtensionData] public Dictionary<string, JsonElement>? More { get; set; }

    [JsonIgnore] public int LineCount => LyricBook.Words(Text).Count;
}

/// The list of saved lyrics: one JSON file each in Music\Booth\.lyrics (a song folder's name can't start with a dot,
/// so no song can land on it). A song keeps its own copy of the words plus the id of the lyrics they came from, so
/// editing or deleting saved lyrics never changes a song by itself.
public static partial class LyricBook
{
    public static string Folder(string root) => Path.Combine(root, ".lyrics");
    static string FileOf(string root, Guid id) => Path.Combine(Folder(root), $"{id:N}.json");

    public static List<SavedLyrics> Load(string root)
    {
        if (!Directory.Exists(Folder(root))) return [];
        var all = new List<SavedLyrics>();
        foreach (var file in Directory.EnumerateFiles(Folder(root), "*.json"))
        {
            try
            {
                if (JsonSerializer.Deserialize<SavedLyrics>(File.ReadAllText(file), Library.Json) is { } l) all.Add(l);
            }
            catch (Exception e) when (e is JsonException or IOException) { /* damaged or locked: leave the file alone */ }
        }
        return all.OrderByDescending(l => l.Updated).ToList();
    }

    public static SavedLyrics Add(string root, string title, string text)
    {
        var l = new SavedLyrics();
        Save(root, l, title, text);
        return l;
    }

    /// The one place saved words change. `Updated` moves only when the title or the words did.
    public static void Save(string root, SavedLyrics lyrics, string title, string text)
    {
        title = title.Trim();
        if (title.Length == 0) title = TitleFrom(text);
        if (title != lyrics.Title || text != lyrics.Text) lyrics.Updated = DateTime.Now;
        // The sheet follows the words: lines that stay keep their marks.
        if (lyrics.BoothSheet is { } sheet && !Same(text, lyrics.Text)) lyrics.BoothSheet = Followed(sheet, text);
        lyrics.Title = title;
        lyrics.Text = text;
        Directory.CreateDirectory(Folder(root));
        var file = FileOf(root, lyrics.Id);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(lyrics, Library.Json));
        File.Move(tmp, file, overwrite: true);
    }

    /// A sheet for changed words, or null when there are none left.
    public static string? Followed(string sheet, string text)
    {
        var old = BoothSheet.Read(sheet);
        return Words(text).Count == 0 ? null : old.Fits(text) ? sheet : old.Follow(text).Body;
    }

    /// Songs that used the lyrics keep their words.
    public static void Delete(string root, SavedLyrics lyrics) => File.Delete(FileOf(root, lyrics.Id));

    // ---------- words ----------

    /// The same words, whatever the line endings and the blank space around them.
    public static bool Same(string? a, string? b) => Tidy(a) == Tidy(b);
    static string Tidy(string? t) => string.Join("\n", (t ?? "").Replace("\r\n", "\n").Split('\n').Select(l => l.TrimEnd())).Trim();

    /// The lines that are sung: no blank lines, no [Verse] headings.
    public static List<string> Words(string text) => LyricText.Parts(text).SelectMany(p => p.Lines).ToList();

    /// A name for lyrics without one: their first line, cut at a word.
    public static string TitleFrom(string text)
    {
        var first = Hint().Replace(Words(text).FirstOrDefault() ?? "", "").Trim().TrimEnd(',', '.', ';', ':', '/');
        if (first.Length == 0) return "Untitled lyrics";
        if (first.Length <= 40) return first;
        var cut = first.LastIndexOf(' ', 40);
        return first[..(cut > 10 ? cut : 40)].TrimEnd(',', ' ') + "…";
    }

    // ---------- songs ----------

    /// Saves a song's words as new lyrics and links the song to them.
    public static SavedLyrics AddFrom(string root, Song song)
    {
        var name = song.AutoNamed ? TitleFrom(song.Lyrics) : song.Title;
        var l = Add(root, SongNamer.Unique(name, Load(root).Select(x => x.Title)), song.Lyrics);
        song.LyricsId = l.Id;
        KeepSheet(root, song, l);
        return l;
    }

    /// Keeps a song's booth sheet with its saved lyrics too, when both have the same words.
    public static void KeepSheet(string root, Song song, SavedLyrics lyrics)
    {
        if (song.BoothSheet is null || song.LyricsId != lyrics.Id || !Same(song.Lyrics, lyrics.Text)) return;
        lyrics.BoothSheet = song.BoothSheet;
        Save(root, lyrics, lyrics.Title, lyrics.Text);
    }

    /// Songs whose words aren't linked to saved lyrics yet.
    public static List<Song> NotSaved(IEnumerable<Song> songs, IReadOnlyCollection<SavedLyrics> saved) =>
        songs.Where(s => !string.IsNullOrWhiteSpace(s.Lyrics) && saved.All(l => l.Id != s.LyricsId)).ToList();

    /// Brings the words of songs into the list. Songs with the same words share one entry.
    public static void BringIn(string root, IEnumerable<Song> songs)
    {
        foreach (var s in NotSaved(songs, Load(root)))
        {
            if (Load(root).FirstOrDefault(l => Same(l.Text, s.Lyrics)) is { } have) s.LyricsId = have.Id;
            else AddFrom(root, s);
            Library.Save(s);
        }
    }

    /// Puts saved lyrics in a song: its own copy of the words, and the link. In a song made from a song sheet the lines
    /// shown bar by bar while recording change too.
    public static void UseIn(Song song, SavedLyrics lyrics)
    {
        song.LyricsId = lyrics.Id;
        if (Same(song.Lyrics, lyrics.Text)) { song.BoothSheet ??= lyrics.BoothSheet; return; }
        song.Lyrics = lyrics.Text;
        song.BoothSheet = lyrics.BoothSheet;
        if (song.Arrangement.Sections.All(s => s.Cues is not { Lines.Count: > 0 })) return;
        var parts = LyricText.Parts(lyrics.Text);
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        song.Arrangement = song.Arrangement with
        {
            Sections = song.Arrangement.Sections.Select(sec =>
            {
                // The second Chorus takes the second [Chorus], or the only one there is.
                var nth = seen[sec.Name] = seen.GetValueOrDefault(sec.Name) + 1;
                var named = parts.Where(p => p.Name.Equals(sec.Name, StringComparison.OrdinalIgnoreCase)).ToList();
                var lines = named.Count == 0 ? [] : named[Math.Min(nth, named.Count) - 1].Lines;
                return sec.Cues is null && lines.Count == 0 ? sec
                    : sec with { Cues = (sec.Cues ?? new SectionCues()) with { Lines = Cues(lines, sec) } };
            }).ToList(),
        };
    }

    /// The lines spread over a section's bars; on the old lines' bars when there are as many. One cue shows at a time,
    /// so lines that start in the same bar share it.
    static List<LyricCue> Cues(List<string> lines, Section sec)
    {
        var old = sec.Cues?.Lines ?? [];
        return lines.Select((l, i) => (Line: l, Bar: old.Count == lines.Count ? old[i].Bar : 1 + i * sec.Bars / lines.Count))
            .GroupBy(x => x.Bar)
            .Select(g => new LyricCue(g.Key, string.Join(" / ", g.Select(x => Hint().Replace(x.Line, "").Trim())),
                g.Select(x => Hint().Match(x.Line)).FirstOrDefault(m => m.Success)?.Groups[1].Value))
            .ToList();
    }

    /// A singing tip after a line: "Dil-e-nadaan  (soft)". Two spaces, as a song sheet's lyrics are written.
    [GeneratedRegex(@"\s{2,}\(([^()]*)\)\s*$")] private static partial Regex Hint();
}
