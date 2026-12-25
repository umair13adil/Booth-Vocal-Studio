using System.Text.Json.Serialization;

namespace Booth.Core.Music;

// Port of Sources/Booth/Music/Music.swift. Keep the two in step: songs made on either platform
// use the same chords, grooves and voicings. Windows only so far: every style after Afrobeats, with the
// drum styles, kits and chords added for them.

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Genre { Lofi, Acoustic, Rnb, Ballad, Afrobeats, Jazz, Funk, Rock, House, Pop, HipHop, Trap, Reggaeton }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DrumStyle { Lazy, Straight, Busy, Halftime, Afro, Swing, Funky, FourFloor, BoomBap, Trap, Dembow }

/// Drum kits. On Ardour they are the Booth Drums Lua instrument's "Kit" control;
/// on FL Studio each kit picks drum channels from a different stock template. The Lua instrument has only the
/// first four, so Ardour plays the others as the tight kit.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DrumKit { Dusty = 0, EightOhEight = 1, Tight = 2, Brushed = 3, Rock = 4, Funk = 5 }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Quality { Maj, Min, Maj7, Min7, Dom7, Sus2, Sus4, Dim }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SectionKind { Intro, Verse, Chorus, Outro, Bridge }

public static class GenreInfo
{
    public static readonly Genre[] All = Enum.GetValues<Genre>();

    public static string Title(this Genre g) => g.Recipe().Title;
    public static int DefaultBpm(this Genre g) => g.Recipe().Bpm;
    public static DrumStyle DefaultDrums(this Genre g) => g.Recipe().Drums;
    public static DrumKit DefaultKit(this Genre g) => g.Recipe().Kit;
    public static string KeysSound(this Genre g) => g.Recipe().KeysSound;

    public static string Title(this DrumStyle s) => s switch
    {
        DrumStyle.Halftime => "Half-time", DrumStyle.FourFloor => "Four on the floor", DrumStyle.BoomBap => "Boom bap", _ => s.ToString(),
    };

    public static string Name(this DrumKit k) => k switch
    {
        DrumKit.Dusty => "Dusty lo-fi kit",
        DrumKit.EightOhEight => "808 kit",
        DrumKit.Tight => "Tight pop kit",
        DrumKit.Rock => "Rock kit",
        DrumKit.Funk => "Funk kit",
        _ => "Brushed kit",
    };

    public static string Tag(this DrumKit k) => k switch
    {
        DrumKit.Dusty => "LO-FI", DrumKit.EightOhEight => "BEATS", DrumKit.Tight => "POP", DrumKit.Rock => "ROCK", DrumKit.Funk => "FUNK", _ => "SOFT",
    };

    public static int[] Intervals(this Quality q) => q switch
    {
        Quality.Maj => [0, 4, 7],
        Quality.Min => [0, 3, 7],
        Quality.Maj7 => [0, 4, 7, 11],
        Quality.Min7 => [0, 3, 7, 10],
        Quality.Dom7 => [0, 4, 7, 10],
        Quality.Sus4 => [0, 5, 7],
        Quality.Dim => [0, 3, 6],
        _ => [0, 2, 7],
    };

    public static string Suffix(this Quality q) => q switch
    {
        Quality.Maj => "", Quality.Min => "m", Quality.Maj7 => "maj7", Quality.Min7 => "m7", Quality.Dom7 => "7", Quality.Sus4 => "sus4", Quality.Dim => "dim", _ => "sus2",
    };
}

public sealed record MusicalKey(int Root, bool Minor)
{
    public static readonly string[] Names = ["C", "C#", "D", "Eb", "E", "F", "F#", "G", "Ab", "A", "Bb", "B"];
    [JsonIgnore] public string Name => Names[Root] + (Minor ? "m" : "");
    [JsonIgnore] public string LongName => Names[Root] + (Minor ? " minor" : " major");

    public static IEnumerable<MusicalKey> All =>
        Enumerable.Range(0, 12).SelectMany(r => new[] { new MusicalKey(r, true), new MusicalKey(r, false) });

    public override string ToString() => LongName;
}

public sealed record Chord(int Degree, Quality Quality)
{
    public int RootIn(MusicalKey key) => (key.Root + Degree) % 12;
    public string NameIn(MusicalKey key) => MusicalKey.Names[RootIn(key)] + Quality.Suffix();
}

public static class Progressions
{
    public const int VariantCount = 3;

    static Chord C(int d, Quality q) => new(d, q);
    static T Pick<T>(T[] sets, int v) => sets[((v % sets.Length) + sets.Length) % sets.Length];

    /// A style with chords of its own uses those. The first five styles share one set, and must keep it: songs store
    /// which chords they use as a number, not as names.
    public static Chord[] Verse(MusicalKey key, int variant, Genre genre = Genre.Lofi) =>
        Pick(Own.TryGetValue((genre, key.Minor), out var o) ? o.Verse : key.Minor ? MinorVerse : MajorVerse, variant);

    public static Chord[] Chorus(MusicalKey key, int variant, bool lift, Genre genre = Genre.Lofi) =>
        Pick(lift ? (key.Minor ? MinorLift : MajorLift)
            : Own.TryGetValue((genre, key.Minor), out var o) ? o.Chorus : key.Minor ? MinorChorus : MajorChorus, variant);

    static Chord[][] Sets(params string[] sets) => sets.Select(set => set.Split(' ').Select(One).ToArray()).ToArray();

    /// "10-maj7" is a maj7 chord ten semitones above the home note; "10-" is a plain major chord.
    static Chord One(string s)
    {
        var at = s.IndexOf('-');
        return new(int.Parse(s[..at], System.Globalization.CultureInfo.InvariantCulture), Enum.GetValues<Quality>().First(q => q.Suffix() == s[(at + 1)..]));
    }

    static readonly Dictionary<(Genre, bool Minor), (Chord[][] Verse, Chord[][] Chorus)> Own = new()
    {
        [(Genre.Jazz, true)] = (Sets("0-m7 5-m7 2-dim 7-7", "0-m7 8-maj7 2-dim 7-7", "5-m7 10-7 3-maj7 8-maj7"),
                                Sets("5-m7 10-7 3-maj7 7-7", "2-dim 7-7 0-m7 0-m7", "8-maj7 7-7 0-m7 0-m7")),
        [(Genre.Jazz, false)] = (Sets("0-maj7 9-m7 2-m7 7-7", "2-m7 7-7 0-maj7 9-m7", "0-maj7 5-maj7 2-m7 7-7"),
                                 Sets("2-m7 7-7 0-maj7 0-maj7", "5-maj7 7-7 4-m7 9-m7", "2-m7 7-7 4-m7 9-7")),
        [(Genre.Funk, true)] = (Sets("0-m7 0-m7 5-7 5-7", "0-m7 5-7 0-m7 5-7", "0-m7 0-m7 0-m7 10-7"),
                                Sets("8-maj7 10-7 0-m7 0-m7", "5-7 5-7 0-m7 0-m7", "3-maj7 5-7 0-m7 0-m7")),
        [(Genre.Funk, false)] = (Sets("0-7 0-7 5-7 5-7", "0-7 5-7 0-7 5-7", "0-7 0-7 0-7 10-7"),
                                 Sets("5-7 5-7 0-7 0-7", "2-m7 7-7 0-7 0-7", "9-m7 2-7 5-7 7-7")),
        [(Genre.Rock, true)] = (Sets("0-m 10- 8- 10-", "0-m 0-m 8- 10-", "0-m 3- 10- 5-"),
                                Sets("8- 10- 0-m 0-m", "3- 10- 0-m 8-", "8- 3- 10- 10-")),
        [(Genre.Rock, false)] = (Sets("0- 10- 5- 0-", "0- 5- 7- 5-", "0- 0- 5- 7-"),
                                 Sets("5- 7- 0- 0-", "0- 7- 5- 5-", "9-m 5- 0- 7-")),
        [(Genre.House, true)] = (Sets("0-m7 3-maj7 10- 5-m7", "0-m7 0-m7 8-maj7 10-", "0-m7 7-m7 5-m7 5-m7"),
                                 Sets("8-maj7 10- 0-m7 7-m7", "5-m7 8-maj7 0-m7 10-", "8-maj7 7-m7 0-m7 0-m7")),
        [(Genre.House, false)] = (Sets("9-m7 5-maj7 0-maj7 7-", "0-maj7 4-m7 5-maj7 5-maj7", "2-m7 4-m7 5-maj7 7-"),
                                  Sets("5-maj7 7- 9-m7 4-m7", "5-maj7 4-m7 2-m7 0-maj7", "5-maj7 7- 0-maj7 9-m7")),
        [(Genre.Pop, true)] = (Sets("0-m 8- 3- 10-", "0-m 5-m 8- 10-", "0-m 10- 8- 8-"),
                               Sets("8- 10- 0-m 3-", "3- 10- 0-m 8-", "8- 3- 10- 0-m")),
        [(Genre.Pop, false)] = (Sets("9-m 5- 0- 7-", "0- 9-m 5- 7-", "0- 4-m 5- 5-"),
                                Sets("0- 7- 9-m 5-", "5- 0- 7- 9-m", "5- 7- 0- 9-m")),
        [(Genre.HipHop, true)] = (Sets("0-m7 0-m7 5-m7 5-m7", "0-m7 8-maj7 0-m7 8-maj7", "0-m7 0-m7 8-maj7 7-7"),
                                  Sets("5-m7 5-m7 0-m7 7-m7", "8-maj7 7-m7 0-m7 0-m7", "8-maj7 10-7 0-m7 7-7")),
        [(Genre.HipHop, false)] = (Sets("5-maj7 4-m7 5-maj7 4-m7", "2-m7 2-m7 0-maj7 0-maj7", "9-m7 9-m7 5-maj7 4-m7"),
                                   Sets("2-m7 4-m7 5-maj7 4-m7", "5-maj7 4-m7 2-m7 0-maj7", "5-maj7 7-7 9-m7 9-m7")),
        // One chord for two bars in the verses, and the half step above home for the dark turn.
        [(Genre.Trap, true)] = (Sets("0-m 0-m 8- 8-", "0-m 0-m 1- 1-", "0-m 0-m 5-m 7-m"),
                                Sets("8- 8- 0-m 0-m", "8- 7-m 0-m 0-m", "5-m 8- 0-m 0-m")),
        [(Genre.Trap, false)] = (Sets("9-m 9-m 5- 5-", "0- 0- 4-m 4-m", "9-m 9-m 2-m 4-m"),
                                 Sets("5- 5- 0- 7-", "5- 4-m 9-m 9-m", "5- 7- 9-m 9-m")),
        [(Genre.Reggaeton, true)] = (Sets("0-m 5-m 8- 7-", "0-m 8- 5-m 7-", "0-m 5-m 10- 3-"),
                                     Sets("8- 10- 0-m 0-m", "8- 3- 10- 0-m", "5-m 10- 3- 7-")),
        [(Genre.Reggaeton, false)] = (Sets("9-m 5- 0- 7-", "0- 9-m 2-m 7-", "9-m 2-m 5- 4-"),
                                      Sets("5- 7- 4-m 9-m", "5- 0- 7- 9-m", "2-m 7- 0- 9-m")),
    };

    static readonly Chord[][] MinorVerse =
    [
        [C(0, Quality.Min7), C(8, Quality.Maj7), C(0, Quality.Min7), C(7, Quality.Min7)],
        [C(0, Quality.Min), C(8, Quality.Maj), C(3, Quality.Maj), C(10, Quality.Maj)],
        [C(0, Quality.Min7), C(5, Quality.Min7), C(10, Quality.Dom7), C(3, Quality.Maj7)],
    ];
    static readonly Chord[][] MinorChorus =
    [
        [C(8, Quality.Maj7), C(10, Quality.Maj), C(0, Quality.Min7), C(0, Quality.Min7)],
        [C(8, Quality.Maj), C(3, Quality.Maj), C(10, Quality.Maj), C(0, Quality.Min)],
        [C(5, Quality.Min7), C(10, Quality.Dom7), C(3, Quality.Maj7), C(8, Quality.Maj7)],
    ];
    static readonly Chord[][] MinorLift =
    [
        [C(3, Quality.Maj), C(10, Quality.Maj), C(8, Quality.Maj7), C(0, Quality.Min7)],
        [C(8, Quality.Maj), C(10, Quality.Maj), C(3, Quality.Maj), C(7, Quality.Maj)],
        [C(3, Quality.Maj7), C(10, Quality.Sus2), C(8, Quality.Maj7), C(7, Quality.Dom7)],
    ];
    static readonly Chord[][] MajorVerse =
    [
        [C(0, Quality.Maj), C(7, Quality.Maj), C(9, Quality.Min), C(5, Quality.Maj)],
        [C(0, Quality.Maj7), C(9, Quality.Min7), C(2, Quality.Min7), C(7, Quality.Dom7)],
        [C(0, Quality.Maj), C(5, Quality.Maj), C(9, Quality.Min), C(7, Quality.Maj)],
    ];
    static readonly Chord[][] MajorChorus =
    [
        [C(5, Quality.Maj), C(0, Quality.Maj), C(7, Quality.Maj), C(9, Quality.Min)],
        [C(5, Quality.Maj7), C(7, Quality.Maj), C(4, Quality.Min7), C(9, Quality.Min7)],
        [C(9, Quality.Min), C(5, Quality.Maj), C(0, Quality.Maj), C(7, Quality.Maj)],
    ];
    static readonly Chord[][] MajorLift =
    [
        [C(5, Quality.Maj), C(7, Quality.Maj), C(9, Quality.Min7), C(0, Quality.Maj)],
        [C(2, Quality.Min7), C(7, Quality.Sus2), C(5, Quality.Maj7), C(0, Quality.Maj)],
        [C(9, Quality.Min7), C(5, Quality.Maj7), C(7, Quality.Maj), C(7, Quality.Dom7)],
    ];
}

public sealed record Section(string Name, int StartBar, int Bars, SectionKind Kind, SectionCues? Cues = null)
{
    [JsonIgnore] public int EndBar => StartBar + Bars;   // exclusive
    /// Chorus and bridge play with full energy.
    [JsonIgnore] public bool IsBig => Kind is SectionKind.Chorus or SectionKind.Bridge;
}

/// A line the singer sings, placed at a bar of its section (1-based).
public sealed record LyricCue(int Bar, string Text, string? Hint = null);

/// What a song sheet asks of one section, in bars of that section (1-based).
public sealed record SectionCues
{
    public int? BassFromBar { get; init; }
    public int? DrumsFromBar { get; init; }
    /// The first N bars keep only kick and snare (no hats or percussion).
    public int SparseDrumBars { get; init; }
    /// In the last bar the band stops on this beat (the singer holds the note).
    public double? DropOutBeat { get; init; }
    /// The last bar is one held chord.
    public bool SustainEnd { get; init; }
    public bool Lift { get; init; }
    public List<LyricCue> Lines { get; init; } = [];
    public List<string> Notes { get; init; } = [];

    public bool Equals(SectionCues? o) =>
        o is not null && BassFromBar == o.BassFromBar && DrumsFromBar == o.DrumsFromBar && SparseDrumBars == o.SparseDrumBars &&
        DropOutBeat == o.DropOutBeat && SustainEnd == o.SustainEnd && Lift == o.Lift &&
        Lines.SequenceEqual(o.Lines) && Notes.SequenceEqual(o.Notes);

    public override int GetHashCode() => HashCode.Combine(BassFromBar, DrumsFromBar, SparseDrumBars, DropOutBeat, SustainEnd, Lift, Lines.Count);
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Backbeat { Snare, Rim, RimInVerses }

/// A drum pattern written out in a song sheet ("kick on 1 and the and of 3, snare on 2 and 4").
public sealed record Groove
{
    /// Beats in the bar, 1-based.
    public List<double> Kicks { get; init; } = [1, 3];
    public List<double> Backbeats { get; init; } = [2, 4];
    public Backbeat Backbeat { get; init; } = Backbeat.Snare;
    /// Quiet ghost notes on the 16ths (tabla or shaker feel).
    public bool Ghost16 { get; init; }
    public string? Percussion { get; init; }

    [JsonIgnore]
    public string Summary
    {
        get
        {
            static string B(IEnumerable<double> b) => string.Join(" ", b.Select(x => x == Math.Round(x) ? $"{(int)x}" : $"{(int)x}&"));
            var s = $"Kick {B(Kicks)} · {(Backbeat == Backbeat.Snare ? "snare" : Backbeat == Backbeat.Rim ? "rimshot" : "rim/snare")} {B(Backbeats)}";
            if (Ghost16) s += $" · {Percussion ?? "ghost"} 16ths";
            return s;
        }
    }

    public bool Equals(Groove? o) =>
        o is not null && Kicks.SequenceEqual(o.Kicks) && Backbeats.SequenceEqual(o.Backbeats) && Backbeat == o.Backbeat &&
        Ghost16 == o.Ghost16 && Percussion == o.Percussion;

    public override int GetHashCode() => HashCode.Combine(Kicks.Count, Backbeats.Count, Backbeat, Ghost16);
}

public static class SongForm
{
    public static List<Section> Standard()
    {
        var bar = 1;
        var output = new List<Section>();
        foreach (var (name, len, kind) in new[]
                 {
                     ("Intro", 4, SectionKind.Intro), ("Verse", 8, SectionKind.Verse), ("Chorus", 8, SectionKind.Chorus),
                     ("Verse 2", 8, SectionKind.Verse), ("Chorus 2", 8, SectionKind.Chorus), ("Outro", 4, SectionKind.Outro),
                 })
        {
            output.Add(new Section(name, bar, len, kind));
            bar += len;
        }
        return output;
    }
}

/// Everything a version needs to be rebuilt.
public sealed record Arrangement
{
    public required MusicalKey Key { get; init; }
    public required int Bpm { get; init; }
    public required Genre Genre { get; init; }
    public List<Section> Sections { get; init; } = SongForm.Standard();
    public int ProgressionVariant { get; init; }
    public bool ChorusLift { get; init; }
    public required DrumStyle DrumStyle { get; init; }
    public required DrumKit Kit { get; init; }
    public double Swing { get; init; } = 0.6;
    public double Feel { get; init; } = 0.7;
    public double Fills { get; init; } = 0.3;
    public bool Strings { get; init; }
    public bool Stripped { get; init; }
    public double? Tempo { get; init; }
    public List<Chord>? CustomChords { get; init; }
    /// One held chord per bar instead of the genre's keyboard pattern (free-time vocals, very calm ideas).
    public bool HeldKeys { get; init; }
    /// The string pad plays in every sung part, not only the big ones.
    public bool PadThroughout { get; init; }
    /// Lowest note of the keyboard voicings, to keep the chords out of the singer's range. Unset = Booth's usual E3.
    public int? KeysLow { get; init; }
    /// Bars already played before this arrangement starts, so a live band that plays one bar at a time still gets to the
    /// second half of a two-bar pattern.
    [JsonIgnore] public int PlayedBars { get; init; }
    /// A drum pattern from a song sheet; replaces the drum style when set.
    public Groove? Groove { get; init; }

    public static Arrangement For(Genre genre, MusicalKey key, int bpm)
    {
        var a = new Arrangement { Key = key, Bpm = bpm, Genre = genre, DrumStyle = genre.DefaultDrums(), Kit = genre.DefaultKit() };
        // The first five styles keep the swing and feel their songs have always had.
        if (genre <= Genre.Afrobeats) return a;
        var (swing, feel) = Ideas.IdeaRules.Timing(a.DrumStyle);
        return a with { Swing = swing, Feel = feel };
    }

    [JsonIgnore] public int TotalBars => Sections.Sum(s => s.Bars);
    [JsonIgnore] public double ExactBpm => Tempo ?? Bpm;
    [JsonIgnore] public double BarSeconds => 240.0 / ExactBpm;

    public Chord[] ChordsFor(Section section)
    {
        if (CustomChords is { Count: > 0 } c)
            return Enumerable.Range(section.StartBar, section.Bars).Select(b => c[Math.Clamp(b - 1, 0, c.Count - 1)]).ToArray();
        return section.Kind == SectionKind.Chorus
            ? Progressions.Chorus(Key, ProgressionVariant, ChorusLift, Genre)
            : Progressions.Verse(Key, ProgressionVariant, Genre);
    }

    /// One chord per bar across the whole song.
    [JsonIgnore]
    public Chord[] ChordPerBar
    {
        get
        {
            if (CustomChords is { Count: > 0 } c)
                return Enumerable.Range(0, TotalBars).Select(i => c[Math.Min(c.Count - 1, i)]).ToArray();
            return Sections.SelectMany(s =>
            {
                var prog = ChordsFor(s);
                return Enumerable.Range(0, s.Bars).Select(i => prog[i % prog.Length]);
            }).ToArray();
        }
    }

    public bool Equals(Arrangement? other) =>
        other is not null && Key == other.Key && Bpm == other.Bpm && Genre == other.Genre &&
        Sections.SequenceEqual(other.Sections) && ProgressionVariant == other.ProgressionVariant &&
        ChorusLift == other.ChorusLift && DrumStyle == other.DrumStyle && Kit == other.Kit &&
        Swing == other.Swing && Feel == other.Feel && Fills == other.Fills && Strings == other.Strings &&
        Stripped == other.Stripped && Tempo == other.Tempo &&
        HeldKeys == other.HeldKeys && PadThroughout == other.PadThroughout && KeysLow == other.KeysLow && PlayedBars == other.PlayedBars && Equals(Groove, other.Groove) &&
        (CustomChords ?? []).SequenceEqual(other.CustomChords ?? []);

    public override int GetHashCode() => HashCode.Combine(Key, Bpm, Genre, ProgressionVariant, Kit, DrumStyle);
}

/// One note. Bar is 1-based from song bar 1, beat is 1-based (4/4), length in beats.
public readonly record struct NoteEvent
{
    public int Bar { get; }
    public double Beat { get; }
    public int Note { get; }
    public int Velocity { get; }
    public double Length { get; }

    /// Humanised timing never leaves the bar (Ardour wants 1 <= beat < 5 in 4/4).
    public NoteEvent(int bar, double beat, int note, int velocity, double length)
    {
        Bar = bar;
        Beat = Math.Min(4.98, Math.Max(1, beat));
        Note = note;
        Velocity = Math.Clamp(velocity, 1, 127);
        Length = length;
    }

    /// Absolute position in beats from the start of the song.
    public double StartBeats => (Bar - 1) * 4 + (Beat - 1);
}

/// Part generators: pure functions, unit-tested.
public static class Arranger
{
    /// Deterministic pseudo-random number so the same arrangement always renders the same notes.
    public static double Jitter(int seed, double amount)
    {
        unchecked
        {
            var x = (ulong)(long)(seed * 2654435761L + 97);
            x ^= x >> 13;
            x *= 0x5bd1e995UL;
            x ^= x >> 15;
            return ((x % 10_000) / 10_000.0 - 0.5) * 2 * amount;
        }
    }

    public static int[] Voicing(Chord chord, MusicalKey key, int low = 52)
    {
        var r = chord.RootIn(key);
        var b = 48 + r;
        while (b < low) b += 12;
        while (b >= low + 12) b -= 12;
        return chord.Quality.Intervals().Select(i => b + i).ToArray();
    }

    public static Section SectionAt(int bar, Arrangement a) =>
        a.Sections.FirstOrDefault(s => bar >= s.StartBar && bar < s.EndBar) ?? a.Sections[0];

    /// Trap is written in four-beat steps that last one bar at its usual 125 to 170 BPM. At half that count (70 for 140)
    /// two steps share a bar, so the drums sound the same whichever way the tempo was counted.
    /// Each step gives its number in the phrase and where one of its beats (1-based) falls in the bar.
    static IEnumerable<(int Step, double Scale, Func<double, double> At)> TrapSteps(Arrangement a, Section sec, int bar)
    {
        if (a.ExactBpm >= 100) yield return ((bar - sec.StartBar + a.PlayedBars) % 2, 1, b => b);
        else for (var half = 0; half < 2; half++) { var from = 1 + half * 2; yield return (half, 0.5, b => from + (b - 1) * 0.5); }
    }

    public static List<NoteEvent> Keys(Arrangement a)
    {
        var ev = new List<NoteEvent>();
        var chords = a.ChordPerBar;
        for (var i = 0; i < chords.Length; i++)
        {
            var chord = chords[i];
            var bar = i + 1;
            var sec = SectionAt(bar, a);
            var energy = sec.IsBig ? 1.0 : sec.Kind == SectionKind.Verse ? 0.75 : 0.6;
            var vel = (int)(70 * energy + 20);
            var notes = Voicing(chord, a.Key, a.KeysLow ?? 52);
            var human = a.Feel * 0.03;
            if (a.HeldKeys)
            {
                for (var j = 0; j < notes.Length; j++)
                    ev.Add(new NoteEvent(bar, 1 + j * 0.03, notes[j], vel - 8 - j * 4, 3.9));
                continue;
            }
            switch (a.Genre)
            {
                case Genre.Lofi:
                case Genre.Ballad:
                    for (var j = 0; j < notes.Length; j++)
                        ev.Add(new NoteEvent(bar, 1 + j * 0.02 + Jitter(bar * 31 + j, human), notes[j], vel - j * 4, 2.4));
                    if (sec.Kind != SectionKind.Intro && !a.Stripped)
                        for (var j = 0; j < Math.Min(3, notes.Length); j++)
                            ev.Add(new NoteEvent(bar, 3.5 + j * 0.02, notes[j], vel - 18, 1.3));
                    break;
                case Genre.Acoustic:
                    int[] pattern = [.. notes, notes[1] + 12, notes[0] + 12, notes[2], notes[1]];
                    for (var k = 0; k < 8; k++)
                        ev.Add(new NoteEvent(bar, 1 + k * 0.5 + Jitter(bar * 17 + k, human), pattern[k % pattern.Length], vel - (k % 2) * 12, 0.9));
                    break;
                case Genre.Rnb:
                    for (var j = 0; j < notes.Length; j++)
                    {
                        var n = notes[j];
                        ev.Add(new NoteEvent(bar, 1 + Jitter(bar * 7 + j, human), n, vel, 1.4));
                        ev.Add(new NoteEvent(bar, 2.75 + Jitter(bar * 9 + j, human), n, vel - 10, 1.0));
                        ev.Add(new NoteEvent(bar, 4 + Jitter(bar * 11 + j, human), n + (j == 0 ? 12 : 0), vel - 16, 0.9));
                    }
                    break;
                case Genre.Afrobeats:
                    foreach (var pos in new[] { 1.0, 1.75, 2.5, 3.5, 4.25 })
                        for (var j = 0; j < notes.Length; j++)
                            ev.Add(new NoteEvent(bar, pos + Jitter(bar * 13 + j + (int)(pos * 4), human), notes[j] + 12, vel - (pos == 1 ? 0 : 14), 0.4));
                    break;
                case Genre.Jazz:
                    // Comping: a chord on the beat, answered on a swung offbeat that moves from bar to bar.
                    foreach (var (pos, len) in new[] { (1.0, 1.3), ((bar % 2 == 1 ? 2 : 3) + SwingOffset(a), 0.5) })
                        for (var j = 0; j < notes.Length; j++)
                            ev.Add(new NoteEvent(bar, pos + Jitter(bar * 19 + j + (int)(pos * 4), human), notes[j], vel - (pos == 1 ? 0 : 12), len));
                    break;
                case Genre.Funk:
                    foreach (var pos in new[] { 1.0, 1.75, 2.5, 3.75, 4.5 })
                        for (var j = 0; j < notes.Length; j++)
                            ev.Add(new NoteEvent(bar, pos + Jitter(bar * 23 + j + (int)(pos * 4), human * 0.5), notes[j], vel - (pos == 1 ? 0 : 12), 0.2));
                    break;
                case Genre.Rock:
                    for (var k = 0; k < 4; k++)
                        for (var j = 0; j < notes.Length; j++)
                            ev.Add(new NoteEvent(bar, 1 + k + Jitter(bar * 29 + j + k * 4, human * 0.5), notes[j], vel - (k == 0 ? 0 : 10), 0.9));
                    break;
                case Genre.House:
                    // Offbeat stabs, with the first beat kept so the singer hears each chord arrive.
                    foreach (var pos in new[] { 1.0, 1.5, 2.5, 3.5, 4.5 })
                        for (var j = 0; j < notes.Length; j++)
                            ev.Add(new NoteEvent(bar, pos, notes[j], vel - (pos == 1 ? 6 : 0), 0.3));
                    break;
                case Genre.Pop:
                    // Three long pushes across the bar.
                    foreach (var (pos, len) in new[] { (1.0, 1.4), (2.5, 1.4), (4.0, 0.9) })
                        for (var j = 0; j < notes.Length; j++)
                            ev.Add(new NoteEvent(bar, pos + Jitter(bar * 37 + j + (int)(pos * 4), human * 0.5), notes[j], vel - (pos == 1 ? 0 : 8), len));
                    break;
                case Genre.HipHop:
                    // A sampled-sounding loop: the chord rings, then two short answers.
                    foreach (var (pos, len, soft) in new[] { (1.0, 1.6, 0), (2.75, 0.5, 14), (4.5, 0.4, 20) })
                        for (var j = 0; j < notes.Length; j++)
                            ev.Add(new NoteEvent(bar, pos + Jitter(bar * 41 + j + (int)(pos * 4), human), notes[j], vel - soft, len));
                    break;
                case Genre.Trap:
                    // A slow broken chord high up, over one held low note.
                    ev.Add(new NoteEvent(bar, 1, notes[0], vel - 14, 3.9));
                    foreach (var (step, scale, at) in TrapSteps(a, sec, bar))
                    {
                        int[] line = [notes[0] + 12, notes[2], notes[1] + 12, step == 0 ? notes[2] : notes[1]];
                        double[] on = [1, 2.5, 3, 4.5];
                        for (var k = 0; k < line.Length; k++) ev.Add(new NoteEvent(bar, at(on[k]), line[k], vel - (k == 0 ? 0 : 10), 0.9 * scale));
                    }
                    break;
                case Genre.Reggaeton:
                    // Short chords between the kicks, with the first beat kept so the singer hears each chord arrive.
                    foreach (var pos in new[] { 1.0, 1.75, 2.5, 3.75, 4.5 })
                        for (var j = 0; j < notes.Length; j++)
                            ev.Add(new NoteEvent(bar, pos + Jitter(bar * 43 + j + (int)(pos * 4), human * 0.5), notes[j], vel - (pos == 1 ? 0 : 10), pos == 1 ? 0.6 : 0.3));
                    break;
            }
        }
        return Shape(ev, a, Part.Keys);
    }

    public static List<NoteEvent> Bass(Arrangement a)
    {
        var ev = new List<NoteEvent>();
        var chords = a.ChordPerBar;
        for (var i = 0; i < chords.Length; i++)
        {
            var bar = i + 1;
            var sec = SectionAt(bar, a);
            var inSection = bar - sec.StartBar + 1;
            if (sec.Cues?.BassFromBar is { } from) { if (inSection < from) continue; }
            else if (sec.Kind == SectionKind.Intro) continue;
            var root = 36 + chords[i].RootIn(a.Key);
            if (root > 43) root -= 12;
            var fifth = root + 7;
            var vel = sec.IsBig ? 100 : 88;
            switch (a.Genre)
            {
                case Genre.Lofi:
                case Genre.Ballad:
                    ev.Add(new NoteEvent(bar, 1, root, vel, 1.8));
                    ev.Add(new NoteEvent(bar, 3.5, a.Genre == Genre.Lofi ? fifth : root, vel - 12, 1.2));
                    break;
                case Genre.Acoustic:
                    ev.Add(new NoteEvent(bar, 1, root, vel, 1.5));
                    ev.Add(new NoteEvent(bar, 3, fifth, vel - 8, 1.5));
                    break;
                case Genre.Rnb:
                    ev.Add(new NoteEvent(bar, 1, root, vel, 1.6));
                    ev.Add(new NoteEvent(bar, 2.75, root, vel - 10, 0.5));
                    ev.Add(new NoteEvent(bar, 3.5, root + 12, vel - 14, 0.4));
                    ev.Add(new NoteEvent(bar, 4, fifth, vel - 10, 0.9));
                    break;
                case Genre.Afrobeats:
                    foreach (var (pos, n) in new[] { (1.0, root), (2.5, root), (3.0, fifth), (3.75, root + 12), (4.5, fifth) })
                        ev.Add(new NoteEvent(bar, pos, n, vel - (pos == 1 ? 0 : 10), 0.45));
                    break;
                case Genre.Jazz:
                {
                    // Walking: up the chord, then a step below the next root.
                    var next = 36 + chords[Math.Min(i + 1, chords.Length - 1)].RootIn(a.Key);
                    if (next > 43) next -= 12;
                    var tones = chords[i].Quality.Intervals();
                    int[] walk = [root, root + tones[1], root + tones[2], next - 1];
                    for (var k = 0; k < 4; k++) ev.Add(new NoteEvent(bar, 1 + k, walk[k], vel - (k % 2) * 6, 0.9));
                    break;
                }
                case Genre.Funk:
                    foreach (var (pos, n) in new[] { (1.0, root), (1.75, root), (2.5, root + 12), (3.5, root), (4.25, fifth), (4.75, root + 12) })
                        ev.Add(new NoteEvent(bar, pos, n, vel - (pos == 1 ? 0 : 12), 0.3));
                    break;
                case Genre.Rock:
                    for (var k = 0; k < 8; k++) ev.Add(new NoteEvent(bar, 1 + k * 0.5, root, vel - (k % 2) * 10, 0.45));
                    break;
                case Genre.House:
                    // On the offbeats, between the kicks; the first beat is soft so the chord still has its root.
                    ev.Add(new NoteEvent(bar, 1, root, vel - 18, 0.4));
                    for (var k = 0; k < 4; k++) ev.Add(new NoteEvent(bar, 1.5 + k, k == 3 ? root + 12 : root, vel, 0.4));
                    break;
                case Genre.Pop:
                    // Room for the words in the verses, driving in the choruses.
                    if (sec.IsBig) for (var k = 0; k < 8; k++) ev.Add(new NoteEvent(bar, 1 + k * 0.5, k == 7 ? root + 12 : root, vel - (k % 2) * 10, 0.45));
                    else { ev.Add(new NoteEvent(bar, 1, root, vel, 1.4)); ev.Add(new NoteEvent(bar, 2.5, root, vel - 8, 1.4)); ev.Add(new NoteEvent(bar, 4, root, vel - 8, 0.9)); }
                    break;
                case Genre.HipHop:
                    ev.Add(new NoteEvent(bar, 1, root, vel, 1.3));
                    ev.Add(new NoteEvent(bar, 3.5, root, vel - 8, 0.7));
                    if ((bar - sec.StartBar + a.PlayedBars) % 2 == 1) ev.Add(new NoteEvent(bar, 4.5, fifth, vel - 14, 0.4));
                    break;
                case Genre.Trap:
                    // The long 808 follows the kicks. The first note of each bar is always there, because the chord may have changed.
                    foreach (var (step, scale, at) in TrapSteps(a, sec, bar))
                        foreach (var (pos, len) in step == 0 ? new[] { (1.0, 2.8), (4.0, 0.9) } : [(1.0, 0.9), (2.0, 2.8)])
                            ev.Add(new NoteEvent(bar, at(pos), root, vel - (pos == 1 ? 0 : 6), len * scale));
                    break;
                case Genre.Reggaeton:
                    foreach (var (pos, n, len) in new[] { (1.0, root, 0.7), (1.75, root, 0.6), (2.5, fifth, 0.4), (3.0, root, 0.7), (3.75, root, 0.6), (4.5, fifth, 0.4) })
                        ev.Add(new NoteEvent(bar, pos, n, vel - (pos is 1 or 3 ? 0 : 10), len));
                    break;
            }
        }
        return Shape(a.Stripped ? ev.Where(e => e.Beat == 1).ToList() : ev, a, Part.Bass);
    }

    public const int Kick = 36, Rim = 37, Snare = 38, Clap = 39, ClosedHat = 42, OpenHat = 46, Crash = 49, Ride = 51;
    public static readonly int[] Toms = [50, 47, 45, 43];

    /// Where the second eighth of a beat falls: 0.5 is straight, 0.67 is a full triplet swing.
    static double SwingOffset(Arrangement a) => 0.5 + 0.17 * a.Swing;

    public static List<NoteEvent> Drums(Arrangement a)
    {
        var ev = new List<NoteEvent>();
        var human = a.Feel * 6;
        void Hit(int bar, double beat, int n, int v)
        {
            var vv = (int)(v + Jitter(bar * 101 + (int)(beat * 16) + n, human));
            ev.Add(new NoteEvent(bar, beat, n, vv, 0.1));
        }

        for (var bar = 1; bar <= a.TotalBars; bar++)
        {
            var sec = SectionAt(bar, a);
            var lastOfSection = bar == sec.EndBar - 1;
            var chorus = sec.IsBig;
            var inSection = bar - sec.StartBar + 1;
            var drumsFrom = sec.Cues?.DrumsFromBar;
            var waiting = drumsFrom is { } f && inSection < f;
            if (waiting || (sec.Kind == SectionKind.Intro && drumsFrom is null))
            {
                // soft hats so the singer hears the time
                if (sec.Kind == SectionKind.Intro || !waiting)
                {
                    for (var k = 0; k < 4; k++) Hit(bar, 1 + k, ClosedHat, 55);
                    if (bar == sec.EndBar - 1) { Hit(bar, 4, Snare, 70); Hit(bar, 4.5, Snare, 80); }
                }
                continue;
            }
            var barStart = ev.Count;
            if (a.Stripped && !chorus)
            {
                Hit(bar, 1, Kick, 80); Hit(bar, 3, Rim, 60);
                continue;
            }
            if (bar == sec.StartBar && chorus) Hit(bar, 1, Crash, 100);
            var swingOffset = SwingOffset(a);
            if (a.Groove is { } g)
            {
                for (var i = 0; i < g.Kicks.Count; i++) Hit(bar, g.Kicks[i], Kick, i == 0 ? 104 : 90);
                var useRim = g.Backbeat == Backbeat.Rim || (g.Backbeat == Backbeat.RimInVerses && !chorus);
                foreach (var b in g.Backbeats) Hit(bar, b, useRim ? Rim : Snare, useRim ? 90 : 100);
                for (var k = 0; k < 8; k++)
                    Hit(bar, 1 + k * 0.5 + (k % 2 == 1 ? swingOffset - 0.5 : 0), ClosedHat, k % 2 == 0 ? 70 : 52);
                if (g.Ghost16)
                {
                    // tabla / shaker ghost notes on the "e" and "a" of each beat
                    for (var k = 0; k < 4; k++)
                    {
                        Hit(bar, 1.25 + k, k % 2 == 0 ? ClosedHat : Rim, 34);
                        Hit(bar, 1.75 + k + (swingOffset - 0.5) * 0.5, Rim, 38);
                    }
                }
            }
            else
            switch (a.DrumStyle)
            {
                case DrumStyle.Lazy:
                    Hit(bar, 1, Kick, 100); Hit(bar, 2.75, Kick, 80); if (bar % 2 == 0) Hit(bar, 3.5, Kick, 70);
                    Hit(bar, 2, Snare, 92); Hit(bar, 4, Snare, 95);
                    for (var k = 0; k < 4; k++) { Hit(bar, 1 + k, ClosedHat, 70); Hit(bar, k + 1 + swingOffset, ClosedHat, 52); }
                    break;
                case DrumStyle.Straight:
                    Hit(bar, 1, Kick, 104); Hit(bar, 3, Kick, 96);
                    Hit(bar, 2, Snare, 100); Hit(bar, 4, Snare, 100);
                    for (var k = 0; k < 8; k++) Hit(bar, 1 + k * 0.5, ClosedHat, k % 2 == 0 ? 78 : 58);
                    break;
                case DrumStyle.Busy:
                    Hit(bar, 1, Kick, 108); Hit(bar, 1.75, Kick, 84); Hit(bar, 3, Kick, 100); Hit(bar, 3.5, Kick, 86);
                    Hit(bar, 2, Snare, 104); Hit(bar, 4, Snare, 104); Hit(bar, 4.75, Snare, 45);
                    for (var k = 0; k < 16; k++) Hit(bar, 1 + k * 0.25, ClosedHat, k % 4 == 0 ? 80 : (k % 2 == 0 ? 64 : 48));
                    break;
                case DrumStyle.Halftime:
                    Hit(bar, 1, Kick, 104); Hit(bar, 2.75, Kick, 78);
                    Hit(bar, 3, Snare, 102);
                    for (var k = 0; k < 8; k++) Hit(bar, 1 + k * 0.5 + (k % 2 == 1 ? swingOffset - 0.5 : 0), ClosedHat, k % 2 == 0 ? 72 : 54);
                    break;
                case DrumStyle.Afro:
                    Hit(bar, 1, Kick, 104); Hit(bar, 2.75, Kick, 86); Hit(bar, 3.5, Kick, 92);
                    Hit(bar, 1.75, Rim, 76); Hit(bar, 2.5, Rim, 70); Hit(bar, 4, Rim, 80);
                    Hit(bar, 3, Snare, 90);
                    for (var k = 0; k < 8; k++) Hit(bar, 1 + k * 0.5, k == 7 ? OpenHat : ClosedHat, k % 2 == 0 ? 74 : 60);
                    break;
                case DrumStyle.Swing:
                {
                    // Time on the hats in the verses and on the ride in the choruses.
                    var time = chorus ? Ride : ClosedHat;
                    for (var k = 0; k < 4; k++) Hit(bar, 1 + k, time, k % 2 == 0 ? 74 : 84);
                    Hit(bar, 2 + swingOffset, time, 60); Hit(bar, 4 + swingOffset, time, 60);
                    if (chorus) { Hit(bar, 2, ClosedHat, 60); Hit(bar, 4, ClosedHat, 60); }
                    Hit(bar, 1, Kick, 72); Hit(bar, 3, Kick, 62);
                    Hit(bar, 4, Rim, 66); if (bar % 2 == 0) Hit(bar, 2 + swingOffset, Snare, 48);
                    break;
                }
                case DrumStyle.Funky:
                    Hit(bar, 1, Kick, 108); Hit(bar, 1.5, Kick, 84); Hit(bar, 3.5, Kick, 98); if (bar % 2 == 0) Hit(bar, 3.75, Kick, 82);
                    Hit(bar, 2, Snare, 106); Hit(bar, 4, Snare, 106);
                    Hit(bar, 2.75, Snare, 42); Hit(bar, 3.25, Snare, 40);
                    for (var k = 0; k < 16; k++) Hit(bar, 1 + k * 0.25, ClosedHat, k % 4 == 0 ? 78 : (k % 2 == 0 ? 64 : 46));
                    break;
                case DrumStyle.FourFloor:
                    for (var k = 0; k < 4; k++)
                    {
                        Hit(bar, 1 + k, Kick, 108);
                        Hit(bar, 1.5 + k, OpenHat, 76);
                        Hit(bar, 1.25 + k, ClosedHat, 44); Hit(bar, 1.75 + k, ClosedHat, 48);
                    }
                    Hit(bar, 2, Clap, 98); Hit(bar, 4, Clap, 98);
                    break;
                case DrumStyle.BoomBap:
                {
                    // Kicks around the snare, with the sixteenths leaning late.
                    var late = (swingOffset - 0.5) * 0.5;
                    var second = (inSection - 1 + a.PlayedBars) % 2 == 1;
                    Hit(bar, 1, Kick, 108); Hit(bar, 3.5, Kick, 98); Hit(bar, (second ? 2.75 : 1.75) + late, Kick, 76);
                    Hit(bar, 2, Snare, 104); Hit(bar, 4, Snare, 106); if (second) Hit(bar, 4.75 + late, Snare, 46);
                    for (var k = 0; k < 8; k++) Hit(bar, 1 + k * 0.5, ClosedHat, k % 2 == 0 ? 76 : 56);
                    break;
                }
                case DrumStyle.Trap:
                    foreach (var (step, scale, at) in TrapSteps(a, sec, bar))
                    {
                        foreach (var k in step == 0 ? new[] { 1.0, 4 } : [2.0]) Hit(bar, at(k), Kick, 108);
                        Hit(bar, at(3), Clap, 104);
                        for (var k = 0; k < 8; k++) if (k != 3) Hit(bar, at(1 + k * 0.5), ClosedHat, k % 2 == 0 ? 76 : 60);
                        // The roll fills the fourth hat's place, getting louder into the clap.
                        for (var k = 0; k < 4; k++) Hit(bar, at(2.5 + k * 0.125), ClosedHat, 48 + k * 8);
                    }
                    break;
                case DrumStyle.Dembow:
                    for (var k = 0; k < 4; k++) { Hit(bar, 1 + k, Kick, 106); Hit(bar, 1 + k, ClosedHat, 58); Hit(bar, 1.5 + k, ClosedHat, 66); }
                    // Three, three, two: the snares that make it reggaeton.
                    foreach (var b in new[] { 1.75, 2.5, 3.75, 4.5 }) Hit(bar, b, Snare, b is 1.75 or 3.75 ? 98 : 104);
                    break;
            }
            // Four on the floor already has an open hat there.
            if (chorus && bar % 2 == 0 && (a.Groove is not null || a.DrumStyle != DrumStyle.FourFloor)) Hit(bar, 4.5, OpenHat, 70);
            if (lastOfSection && a.Fills > 0.15 && sec.Kind != SectionKind.Outro)
            {
                var n = a.Fills > 0.6 ? 4 : 2;
                for (var k = 0; k < n; k++) Hit(bar, 4 + k * (1.0 / n), Toms[k % Toms.Length], 90);
            }
            // "strip back the hats": only kick and snare in the first bars of the section
            if (inSection <= (sec.Cues?.SparseDrumBars ?? 0))
            {
                var kept = ev.Skip(barStart).Where(e => e.Note is not (ClosedHat or 44 or OpenHat or Ride) && !(e.Note == Rim && e.Velocity < 50)).ToList();
                ev.RemoveRange(barStart, ev.Count - barStart);
                ev.AddRange(kept);
            }
        }
        return Shape(ev, a, Part.Drums);
    }

    public static List<NoteEvent> Pad(Arrangement a)
    {
        var ev = new List<NoteEvent>();
        if (!a.Strings) return ev;
        var chords = a.ChordPerBar;
        for (var i = 0; i < chords.Length; i++)
        {
            var bar = i + 1;
            var sec = SectionAt(bar, a);
            if (!sec.IsBig && !(a.PadThroughout && sec.Kind != SectionKind.Intro)) continue;
            var v = Voicing(chords[i], a.Key, 60);
            for (var j = 0; j < v.Length; j++) ev.Add(new NoteEvent(bar, 1, v[j], (sec.IsBig ? 62 : 50) - j * 3, 3.95));
        }
        return Shape(ev, a, Part.Pad);
    }

    public enum Part { Keys, Bass, Drums, Pad }

    /// Applies song-sheet cues that touch every part: the band dropping out under a held note,
    /// and a last bar that is one sustained chord.
    public static List<NoteEvent> Shape(List<NoteEvent> ev, Arrangement a, Part part)
    {
        if (!a.Sections.Any(s => s.Cues is not null)) return ev;
        var output = new List<NoteEvent>();
        foreach (var e in ev)
        {
            var sec = SectionAt(e.Bar, a);
            if (sec.Cues is not { } c || e.Bar != sec.EndBar - 1) { output.Add(e); continue; }
            if (c.SustainEnd) continue;
            if (c.DropOutBeat is { } b)
            {
                if (e.Beat >= b - 0.01) continue;
                output.Add(new NoteEvent(e.Bar, e.Beat, e.Note, e.Velocity, Math.Min(e.Length, b - e.Beat)));
                continue;
            }
            output.Add(e);
        }
        var chords = a.ChordPerBar;
        foreach (var sec in a.Sections.Where(s => s.Cues?.SustainEnd == true))
        {
            var bar = sec.EndBar - 1;
            if (bar < 1 || bar > chords.Length) continue;
            var chord = chords[bar - 1];
            switch (part)
            {
                case Part.Keys:
                    var v = Voicing(chord, a.Key);
                    for (var j = 0; j < v.Length; j++) output.Add(new NoteEvent(bar, 1 + j * 0.03, v[j], 84 - j * 4, 3.9));
                    break;
                case Part.Pad when a.Strings:
                    var p = Voicing(chord, a.Key, 60);
                    for (var j = 0; j < p.Length; j++) output.Add(new NoteEvent(bar, 1, p[j], 60 - j * 3, 3.95));
                    break;
                case Part.Bass:
                    var root = 36 + chord.RootIn(a.Key);
                    if (root > 43) root -= 12;
                    output.Add(new NoteEvent(bar, 1, root, 92, 3.9));
                    break;
                case Part.Drums:
                    output.Add(new NoteEvent(bar, 1, Kick, 100, 0.1));
                    output.Add(new NoteEvent(bar, 1, Crash, 92, 0.1));
                    break;
            }
        }
        return output;
    }

    /// Guide click: rim on every beat, accent (clap) on beat 1.
    public static List<NoteEvent> Click(Arrangement a) =>
        Enumerable.Range(1, a.TotalBars)
            .SelectMany(bar => Enumerable.Range(0, 4).Select(k =>
                new NoteEvent(bar, 1 + k, k == 0 ? Clap : Rim, k == 0 ? 110 : 80, 0.1)))
            .ToList();
}
