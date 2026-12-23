using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Booth.Core.Ideas;
using Booth.Core.Music;

namespace Booth.Core.Model;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LaneRole { Vocal, Keys, Bass, Drums, Pad, Click, Backing }

public static class LaneRoleInfo
{
    public static string Title(this LaneRole r) => r switch
    {
        LaneRole.Vocal => "Your vocal",
        LaneRole.Keys => "Keys",
        LaneRole.Bass => "Bass",
        LaneRole.Drums => "Drums",
        LaneRole.Pad => "Strings pad",
        LaneRole.Click => "Click",
        _ => "Backing track",
    };

    public static string TrackName(this LaneRole r) => r switch
    {
        LaneRole.Vocal => "Vocal",
        LaneRole.Pad => "Pad",
        LaneRole.Backing => "Backing",
        _ => r.ToString(),
    };

    public static bool IsDrum(this LaneRole r) => r is LaneRole.Drums or LaneRole.Click;

    public static LaneRole? Parse(string s) =>
        Enum.TryParse<LaneRole>(s, ignoreCase: true, out var r) ? r : null;
}

public sealed class Lane
{
    public LaneRole Role { get; set; }
    /// Engine-specific handle: an Ardour route id, or the FL Studio channel name Booth gave the lane.
    public string TrackId { get; set; } = "";
    public string? RegionId { get; set; }
    public string Sound { get; set; } = "";
    public string? PluginId { get; set; }
    public double LevelDb { get; set; }
    public bool Muted { get; set; }

    public Lane Copy() => (Lane)MemberwiseClone();
}

/// The singer-facing sound of the vocal chain. Each macro is 0...1. Warmth is Quick Vocal's own slider for the low end; without
/// it, Tone moves the low end together with the top, as everywhere else in Booth.
public sealed record VocalSound(string Name, double Tone, double Smooth, double Echo, double Space, double? Warmth = null)
{
    /// How far the chain moves the voice's low end, in dB.
    [JsonIgnore] public double BodyDb => Warmth is { } w ? -8 + 10 * w : -4 - 4 * (1 - Tone);
    /// Where that happens. Warmth reaches further up, to be heard on high voices too.
    [JsonIgnore] public double BodyHz => Warmth is null ? 160 : 260;
    /// The Warmth closest to what this sound already has.
    [JsonIgnore] public double WarmthNow => Warmth ?? 0.4 * Tone;

    /// Quick Vocal's sounds, by the kind of song.
    public static readonly VocalSound[] QuickPresets =
    [
        new("Clean Pop", 0.7, 0.62, 0.08, 0.16, 0.45),
        new("Melodic Trap", 0.82, 0.85, 0.3, 0.2, 0.4),
        new("Smooth R&B", 0.55, 0.7, 0.16, 0.32, 0.6),
        new("Lo-fi Bedroom", 0.3, 0.6, 0.05, 0.26, 0.7),
        new("Intimate Acoustic", 0.5, 0.4, 0, 0.12, 0.6),
        new("Big Ballad", 0.6, 0.55, 0.14, 0.65, 0.45),
    ];

    public static readonly VocalSound[] Presets =
    [
        new("Clean", 0.5, 0.4, 0, 0.12),
        new("Warm", 0.32, 0.6, 0, 0.25),
        new("Radio", 0.9, 0.85, 0.08, 0.08),
        new("Big Room", 0.55, 0.55, 0.25, 0.8),
        new("Pop shine", 0.78, 0.72, 0.15, 0.35),
        new("Lo-fi intimate", 0.4, 0.6, 0, 0.28),
    ];

    public static VocalSound Preset(string name) => Presets.FirstOrDefault(p => p.Name == name) ?? Presets[0];
}

public sealed class Take
{
    public int Number { get; set; }
    /// Ardour region id when Ardour recorded it.
    public string? RegionId { get; set; }
    /// The words on screen when it was recorded, so a take keeps them when the song gets other lyrics.
    public string? Lyrics { get; set; }
    /// How long it was recorded for, in seconds (null for a file the singer brought in).
    public double? Seconds { get; set; }
    /// The singer's marks on its lines, by the line's place in the song.
    public Dictionary<int, LineMark>? Marks { get; set; }
    /// The raw WAV Booth recorded (Booth records the vocal itself for engines that can't, like FL Studio).
    public string? File { get; set; }
    /// Quick Vocal: the recording as the mic heard it. File is the same take lined up with the beat: `Lag` seconds earlier
    /// (measured while recording), then moved later by `Nudge` (the singer's own correction). `LinedUp` is the nudge File has.
    public string? Recording { get; set; }
    public double? Lag { get; set; }
    public double? Nudge { get; set; }
    public double? LinedUp { get; set; }
    public int? InKey { get; set; }
    public string Note { get; set; } = "";
    /// The key it was sung in, kept once the song has moved to another key. Null = the key the song is in.
    public MusicalKey? Key { get; set; }
}

public sealed class SongVersion
{
    public int Number { get; set; }
    public string Label { get; set; } = "";
    public required Arrangement Arrangement { get; set; }
    public required VocalSound Vocal { get; set; }
    /// Pitch correction and harmonies. Missing in versions made before Booth had them.
    public VocalTuning? Tuning { get; set; }
    public Dictionary<string, double> Levels { get; set; } = [];
    public Dictionary<string, bool> Mutes { get; set; } = [];
    /// Every lane as it was, instruments included. Missing in versions made before Booth kept it.
    public List<Lane>? Lanes { get; set; }
    /// Rendered preview WAV.
    public string? Preview { get; set; }
    /// The DAW project saved for this version (FL Studio .flp, or Ardour snapshot name).
    public string? Project { get; set; }
    /// The take that was in the song when this version was made.
    public int? Take { get; set; }
}

public sealed class Song
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "";
    /// True while Booth chose the name (the singer left it empty). Booth may then improve it, e.g. from the
    /// vocal file's name; renaming the song makes it the singer's and Booth leaves it alone.
    public bool AutoNamed { get; set; }
    public string Vibe { get; set; } = "";
    public string Lyrics { get; set; } = "";
    /// The saved lyrics (LyricBook) the words came from. The song's own copy only changes when the singer asks.
    public Guid? LyricsId { get; set; }
    /// The vocal booth sheet: the words with breaths, holds and cues (BoothSheet's Markdown).
    public string? BoothSheet { get; set; }
    /// When each line starts, tapped by the singer.
    public LineTaps? LineTaps { get; set; }
    /// Doubles, harmonies and notes per part, beside the takes.
    public List<LogRow>? Log { get; set; }
    /// The singer's name on the booth sheet.
    public string? Vocalist { get; set; }
    public DateTime Created { get; set; } = DateTime.Now;
    /// Which card on the start screen it came from ("band", "raw", "ideas"...). Missing in songs made before Booth noted it.
    public string? StartedAs { get; set; }
    public const string QuickStart = "quick";
    /// Made in Quick Vocal: a beat and a voice, with no music program behind it.
    [JsonIgnore] public bool IsQuick => StartedAs == QuickStart;
    /// The singer asked for a fresh start: Booth keeps its memory of other songs out of this one.
    public bool StartedFresh { get; set; }
    /// Absolute path of the song folder.
    public string Folder { get; set; } = "";
    public string SessionName { get; set; } = "";
    /// Which engine made this song: "flstudio" or "ardour".
    public string Engine { get; set; } = "flstudio";
    public required Arrangement Arrangement { get; set; }
    public required VocalSound Vocal { get; set; }
    /// Pitch correction and harmonies on the vocal.
    public VocalTuning Tuning { get; set; } = VocalTuning.Off;
    public List<Lane> Lanes { get; set; } = [];
    public List<Take> Takes { get; set; } = [];
    /// The take that goes into the song (1-based take number); the newest when unset.
    public int? ChosenTake { get; set; }
    public List<SongVersion> Versions { get; set; } = [];
    public int CurrentVersion { get; set; }
    public bool BandBuilt { get; set; }
    public bool Mastered { get; set; }
    public string? MasterStyle { get; set; }
    /// Guided, vocal-first session state (Sing it raw / Sing over a song / Use a vocal I have).
    public GuideState? Guide { get; set; }
    /// "Three ideas for my vocal": the singer's choices and the ideas made so far.
    public IdeasState? Ideas { get; set; }
    /// What the guide on disk was made from (see Producer.GuideKey). Unset in songs from before Booth kept track.
    public string? GuideMade { get; set; }
    /// The song sheet the band was built from (pasted from Gemini, ChatGPT, Claude...).
    public string? Sheet { get; set; }
    /// How Booth tidies the raw take: "raw", "level" (even out the level), "rumble" (level + 90 Hz high-pass) or "clean"
    /// (all that, and room noise turned down).
    public string VocalCleanup { get; set; } = "rumble";
    /// False when the singer chose "No effects" (dry voice).
    public bool VocalEffects { get; set; } = true;
    /// Where the vocal starts in the song, seconds (moved by the guide so a sung beat lands on a bar line).
    public double VocalOffsetSeconds { get; set; }
    /// The song the singer sings over (Sing over a song), as a WAV.
    public string? BackingFile { get; set; }
    /// Quick Vocal: the key Booth heard in the beat, when it was clear.
    public MusicalKey? BeatKey { get; set; }

    [JsonIgnore]
    public string Subtitle => IsQuick ? $"{Arrangement.Bpm} BPM · Quick · {Takes.Count} take{(Takes.Count == 1 ? "" : "s")}"
        : $"{Arrangement.Bpm} BPM · {Arrangement.Key.Name} · {(Versions.Count == 0 ? "sketch" : $"v{CurrentVersion}")}";

    /// Seconds the song lasts.
    [JsonIgnore]
    public double Seconds => Arrangement.TotalBars * Arrangement.BarSeconds;

    public Lane? LaneFor(LaneRole role) => Lanes.FirstOrDefault(l => l.Role == role);

    /// True once the song has its band: built around a take, or made from a song sheet (band first).
    /// Reopening such a song never builds the band again.
    [JsonIgnore]
    public bool BandReady => BandBuilt || LaneFor(LaneRole.Drums) is not null;

    /// The version that's playing now.
    [JsonIgnore]
    public SongVersion? Current => Versions.FirstOrDefault(v => v.Number == CurrentVersion);

    /// The song has changes that no version holds yet (a slider moved, or a change whose render was refused).
    public bool Unrendered { get; set; }

    /// Play has to render first: there is no version of the song as it is now.
    [JsonIgnore]
    public bool NeedsRender => Versions.Count == 0 || Unrendered || TakeChangedSinceVersion;

    /// Everything but the chosen take that decides how the song sounds, to tell whether some work changed it.
    public string SoundKey() => JsonSerializer.Serialize(
        new object?[] { Arrangement, Vocal, Tuning, VocalEffects, VocalCleanup, VocalOffsetSeconds, BackingFile, Lanes }, Library.Json);

    /// True when the current version was made with a different take than the one now chosen (its preview is out of date).
    [JsonIgnore]
    public bool TakeChangedSinceVersion => Current is { } v && CurrentTake is { } t && v.Take is int n && n != t.Number;

    public Take? CurrentTake =>
        (ChosenTake is int n ? Takes.FirstOrDefault(t => t.Number == n) : null) ?? Takes.LastOrDefault();

    public Song Clone() => JsonSerializer.Deserialize<Song>(JsonSerializer.Serialize(this, Library.Json), Library.Json)!;
}

/// Songs live in Music\Booth\&lt;Song&gt;\ : the DAW project plus booth.json.
public static class Library
{
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string DefaultRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic) is { Length: > 0 } m
            ? m
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Music"), "Booth");

    public static List<Song> Load(string root)
    {
        if (!Directory.Exists(root)) return [];
        var songs = new List<Song>();
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            var file = Path.Combine(dir, "booth.json");
            if (!File.Exists(file)) continue;
            try
            {
                if (JsonSerializer.Deserialize<Song>(File.ReadAllText(file), Json) is { } s) songs.Add(s);
            }
            catch (JsonException) { /* a Mac booth.json or a damaged file: skip it */ }
        }
        return songs.OrderByDescending(s => s.Created).ToList();
    }

    public static void Save(Song song)
    {
        Directory.CreateDirectory(song.Folder);
        var file = Path.Combine(song.Folder, "booth.json");
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(song, Json));
        File.Move(tmp, file, overwrite: true);
    }

    /// Renames a song (its title only: the folder and DAW project keep their first name, so nothing breaks).
    /// False when the new name is empty.
    public static bool Rename(Song song, string newTitle)
    {
        if (SongNamer.Clean(newTitle) is not { } t) return false;
        song.Title = t;
        song.AutoNamed = false;
        Save(song);
        return true;
    }

    /// Deletes a song for good: its folder in the library (takes, previews, exports and the DAW project).
    /// Only a song folder inside `root` that holds a booth.json is ever deleted.
    public static void Delete(Song song, string root)
    {
        var folder = Path.GetFullPath(song.Folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var library = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!string.Equals(Path.GetDirectoryName(folder), library, comparison))
            throw new InvalidOperationException("Booth only deletes songs in its own library folder.");
        if (!Directory.Exists(folder)) return;
        if (!File.Exists(Path.Combine(folder, "booth.json")))
            throw new InvalidOperationException("That folder doesn't look like a Booth song, so Booth left it alone.");
        Directory.Delete(folder, recursive: true);
    }

    /// File-system safe folder name made from the title, unique in root.
    public static string Slug(string title, string root)
    {
        var b = FileName(title);
        var name = b;
        var n = 2;
        while (Directory.Exists(Path.Combine(root, name))) name = $"{b} {n++}";
        return name;
    }

    /// The title with only what every file system takes in a name.
    public static string FileName(string title)
    {
        var sb = new StringBuilder();
        foreach (var ch in title)
            if (char.IsLetterOrDigit(ch) || ch == ' ' || ch == '-') sb.Append(ch);
        var cleaned = sb.ToString().Trim();
        return cleaned.Length == 0 ? "Untitled song" : cleaned;
    }
}
