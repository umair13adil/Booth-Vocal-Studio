using System.Text.RegularExpressions;
using Booth.Core.Audio;
using Booth.Core.Ideas;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.Memory;

/// How someone sang one song, kept so Booth needn't measure the take again.
public sealed record VoiceFacts(string Take, double Low, double High, double NotesPerSecond, double LongNotes, double DynamicsDb, double? Brightness)
{
    public static VoiceFacts? From(string take, VocalTraits t) =>
        t.HighNote <= 0 ? null : new(take, t.LowNote, t.HighNote, t.NotesPerSecond, t.LongNotes, t.DynamicsDb, t.Brightness);
}

/// What one song says about how the singer likes to work. A field is null when the song says nothing about it:
/// a backing track's tempo isn't the singer's, and a sound they never heard isn't a choice.
public sealed partial record SongFacts
{
    public required Guid Id { get; init; }
    /// How much the song counts: more once it was rendered, and most once it was mastered.
    public required double Weight { get; init; }
    public string? Mode { get; init; }
    public Genre? Genre { get; init; }
    public MusicalKey? Key { get; init; }
    public double? Bpm { get; init; }
    public bool? Strings { get; init; }
    public DrumChoice? Drums { get; init; }
    public VocalSound? Vocal { get; init; }
    /// The vocal still has the sound Booth started it with, which says less than one the singer picked.
    public bool VocalUntouched { get; init; }
    public VocalTuning? Tuning { get; init; }
    public Mood? Mood { get; init; }
    public Production? Type { get; init; }
    public Ambience? Ambience { get; init; }
    public Feel? Feel { get; init; }
    public string? KeysSound { get; init; }
    public string? Master { get; init; }
    /// Guided step → what the singer kept ("skip" when they skipped it). Chords are kept as their style.
    public Dictionary<GuideStep, string> Answers { get; init; } = [];
    public VoiceFacts? Voice { get; init; }

    public const string Skip = "skip";
    /// Stands for "No effects" where a vocal sound is expected.
    public static readonly VocalSound Dry = new("No effects", 0.5, 0, 0, 0);

    /// The sound Booth gives a new vocal when it knows nothing about the singer.
    public static VocalSound StockVocal(Genre g) => VocalSound.Preset(g == Music.Genre.Lofi ? "Lo-fi intimate" : "Clean");

    /// Null when nothing was sung or made in it: an abandoned start teaches nothing.
    public static SongFacts? Of(Song s, VoiceFacts? voice = null)
    {
        if (s.Takes.Count == 0 && s.Versions.Count == 0) return null;
        // A quick song has no band, key or steps of its own, so it says nothing about how the singer makes songs.
        if (s.IsQuick) return null;
        var a = s.Arrangement;
        var g = s.Guide;
        var over = s.BackingFile is not null || g?.Source == GuideSource.OverSong;
        var sheet = s.Sheet is not null;
        var idea = s.Ideas is { Chosen: { } id } i ? i.Ideas.FirstOrDefault(x => x.Id == id) : null;
        var fromIdea = s.Ideas?.Chosen is not null;
        bool Kept(GuideStep st) => g is not null && g.Mark(st) == GuideMark.Accepted;
        bool Plays(LaneRole r) => s.LaneFor(r) is { Muted: false };

        var band = !over && (g is null || (Kept(GuideStep.Band) && g.Applied.GetValueOrDefault(GuideStep.Band) != "keys"));
        var played = band && s.Versions.Count > 0 && Plays(LaneRole.Drums);
        var heard = s.Versions.Count > 0 || Kept(GuideStep.Sound) || (g is not null && g.Applied.GetValueOrDefault(GuideStep.Sound) == Skip);
        var vocal = !heard ? null : s.VocalEffects ? s.Vocal : Dry;

        var answers = new Dictionary<GuideStep, string>();
        // Keeping an idea fills the steps in by itself, so only steps the singer went through count.
        if (g is not null && !fromIdea)
            foreach (var st in new[] { GuideStep.Cleanup, GuideStep.Tempo, GuideStep.Chords, GuideStep.Band, GuideStep.Mix })
            {
                if (!g.Applied.TryGetValue(st, out var o) || g.Mark(st) == GuideMark.Todo) continue;
                if (g.Mark(st) == GuideMark.Skipped) { if (o == Skip) answers[st] = Skip; }
                else if (st == GuideStep.Chords) answers[st] = o.Split(':')[^1];
                else if (st != GuideStep.Tempo) answers[st] = o;
            }

        return new SongFacts
        {
            Id = s.Id,
            Weight = s.Mastered ? 3 : s.Versions.Count > 0 ? 2 : 1,
            Mode = s.StartedAs ?? GuessMode(s),
            Genre = band ? a.Genre : null,
            Key = over || sheet || (g is not null && !Kept(GuideStep.Capture)) ? null : a.Key,
            Bpm = over || sheet || (g is not null && !Kept(GuideStep.Tempo)) ? null : a.ExactBpm,
            Strings = played ? a.Strings : null,
            Drums = played && a.Groove is null ? new DrumChoice(a.Kit, a.DrumStyle, a.Swing, a.Feel, a.Fills) : null,
            Vocal = vocal,
            VocalUntouched = g is null && vocal == StockVocal(a.Genre),
            Tuning = heard ? s.Tuning : null,
            Mood = idea?.Spec.Mood ?? MoodIn(s.Vibe),
            Type = idea?.Spec.Type ?? (played && a.Stripped ? Production.Stripped : null),
            Ambience = idea?.Spec.Ambience ?? (vocal is null ? null : AmbienceOf(vocal)),
            Feel = played ? IdeaRules.FeelOf(a.DrumStyle) : null,
            KeysSound = played ? s.LaneFor(LaneRole.Keys)?.PluginId : null,
            Master = s.Mastered ? s.MasterStyle : null,
            Answers = answers,
            Voice = voice,
        };
    }

    /// Songs made before Booth noted how they were started.
    static string? GuessMode(Song s) =>
        s.Sheet is not null ? "sheet"
        : s.Guide is { } g ? g.Source switch { GuideSource.OverSong => "overSong", GuideSource.Raw => "raw", _ => s.Ideas is null ? "file" : null }
        : s.LaneFor(LaneRole.Vocal)?.Sound == "Jam take" ? "jam" : "band";

    static Ambience AmbienceOf(VocalSound v) =>
        v.Echo > 0.3 ? Ideas.Ambience.Dreamy : v.Space > 0.55 ? Ideas.Ambience.BigHall : v.Space > 0.18 ? Ideas.Ambience.WarmRoom : Ideas.Ambience.Close;

    static readonly (Mood Mood, Regex Words)[] MoodWords =
    [
        (Ideas.Mood.Sad, SadWords()), (Ideas.Mood.Dark, DarkWords()), (Ideas.Mood.Romantic, RomanticWords()),
        (Ideas.Mood.Energetic, EnergeticWords()), (Ideas.Mood.Calm, CalmWords()), (Ideas.Mood.Happy, HappyWords()),
    ];

    /// The mood in the singer's own description, when it names one. Words for two different moods say nothing sure.
    public static Mood? MoodIn(string vibe)
    {
        var hits = MoodWords.Select(m => (m.Mood, Count: m.Words.Count(vibe))).Where(m => m.Count > 0).OrderByDescending(m => m.Count).ToList();
        return hits.Count == 0 || (hits.Count > 1 && hits[0].Count == hits[1].Count) ? null : hits[0].Mood;
    }

    const RegexOptions Words = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    [GeneratedRegex(@"\b(sad|heartbreak|heartbroken|broken|melanchol\w*|lonely|tears?|crying|grief|udaas|udas|gham)\b", Words)] private static partial Regex SadWords();
    [GeneratedRegex(@"\b(dark|moody|haunting|brooding|sinister|eerie)\b", Words)] private static partial Regex DarkWords();
    [GeneratedRegex(@"\b(romantic|romance|love|tender|intimate|ishq|pyaar|pyar|mohabbat)\b", Words)] private static partial Regex RomanticWords();
    [GeneratedRegex(@"\b(energetic|energy|upbeat|party|dance|driving|hype|powerful)\b", Words)] private static partial Regex EnergeticWords();
    [GeneratedRegex(@"\b(calm|mellow|soft|chill|relaxed|peaceful|gentle|rainy|sleepy|dreamy)\b", Words)] private static partial Regex CalmWords();
    [GeneratedRegex(@"\b(happy|joyful|joy|bright|sunny|cheerful|fun|playful|khushi)\b", Words)] private static partial Regex HappyWords();
}

/// A kit and how the drummer plays it.
public sealed record DrumChoice(DrumKit Kit, DrumStyle Style, double Swing, double Feel, double Fills)
{
    public string Name => $"{Kit.Name()}, {Style.Title().ToLowerInvariant()}";
}
