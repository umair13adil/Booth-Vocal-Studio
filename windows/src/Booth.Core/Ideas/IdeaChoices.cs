using System.Text.Json.Serialization;
using Booth.Core.Audio;
using Booth.Core.Music;

namespace Booth.Core.Ideas;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Mood { Happy, Romantic, Calm, Sad, Dark, Energetic }

/// "Type" on screen: what kind of production it is.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Production { FullBand, Stripped, BeatLed, Cinematic }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Ambience { Close, WarmRoom, BigHall, Dreamy }

/// "Style" on screen: how the band plays.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Feel { LaidBack, Straight, Groovy, HalfTime }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum IdeaField { Mood, Type, Ambience, Style, Genre }

public static class IdeaNames
{
    public static string Title(this Production p) => p switch
    {
        Production.FullBand => "Full band", Production.Stripped => "Stripped back", Production.BeatLed => "Beat-led", _ => "Cinematic",
    };
    public static string Title(this Ambience a) => a switch
    {
        Ambience.Close => "Close and dry", Ambience.WarmRoom => "Warm room", Ambience.BigHall => "Big hall", _ => "Dreamy echo",
    };
    public static string Title(this Feel f) => f switch
    {
        Feel.LaidBack => "Laid-back", Feel.HalfTime => "Half-time", _ => f.ToString(),
    };
}

/// What the singer wants. Null = "Let Booth decide". A locked choice holds for all three ideas; one that is only
/// picked holds for the closest match, and the other two may bend it.
public sealed record IdeaChoices
{
    public Mood? Mood { get; init; }
    public Production? Type { get; init; }
    public Ambience? Ambience { get; init; }
    public Feel? Style { get; init; }
    public Genre? Genre { get; init; }
    public List<IdeaField> Locked { get; init; } = [];

    /// Only a choice that was made can be locked.
    public bool IsLocked(IdeaField f) => Locked.Contains(f) && f switch
    {
        IdeaField.Mood => Mood is not null, IdeaField.Type => Type is not null, IdeaField.Ambience => Ambience is not null,
        IdeaField.Style => Style is not null, _ => Genre is not null,
    };
}

/// The five choices with every gap filled in.
public sealed record IdeaBrief(Mood Mood, Production Type, Ambience Ambience, Feel Style, Genre Genre)
{
    public static IdeaBrief From(IdeaChoices c, IdeaBrief heard) => new(
        c.Mood ?? heard.Mood, c.Type ?? heard.Type, c.Ambience ?? heard.Ambience, c.Style ?? heard.Style, c.Genre ?? heard.Genre);

    /// What Booth suggests from the voice alone. Mood is a hint, never a verdict: a voice says little about
    /// what the words mean, so the screen shows it as a suggestion and the singer's choice always wins.
    public static IdeaBrief Heard(VocalTraits t, MusicalKey key, double bpm)
    {
        var energy = Energy(t, bpm);
        var mood = energy > 0.72 ? (key.Minor && bpm < 100 ? Mood.Dark : Mood.Energetic)
            : key.Minor ? (energy < 0.42 ? Mood.Sad : Mood.Romantic)
            : energy < 0.42 ? Mood.Calm : Mood.Happy;
        var type = t.FreeTime ? Production.Stripped : energy < 0.3 ? Production.Stripped : t.LongNotes > 0.6 ? Production.Cinematic : Production.FullBand;
        var ambience = t.NotesPerSecond > 3.5 ? Ambience.Close : t.LongNotes > 0.6 ? Ambience.BigHall : Ambience.WarmRoom;
        var style = energy > 0.68 ? Feel.Groovy : t.LongNotes > 0.55 || bpm > 125 ? Feel.HalfTime : bpm < 96 ? Feel.LaidBack : Feel.Straight;
        var genre = GenreInfo.All.OrderBy(g => GenreFit.TempoGap(g, bpm) * 2 + Math.Abs(GenreFit.Energy(g) - energy)).First();
        return new(mood, type, ambience, style, genre);
    }

    /// 0..1: how much drive there is in the singing (tempo, how many notes, how much it swells).
    public static double Energy(VocalTraits t, double bpm) => Math.Clamp(
        0.45 * Math.Clamp((bpm - 60) / 80, 0, 1) + 0.4 * Math.Clamp((t.NotesPerSecond - 1) / 3.5, 0, 1) + 0.15 * Math.Clamp(t.DynamicsDb / 18, 0, 1), 0, 1);
}

/// What Booth knows about each genre when it chooses between them.
public static class GenreFit
{
    public static (double Low, double High) Tempo(Genre g) => g.Recipe().Tempo;

    /// Octaves outside the genre's tempo range (0 = inside).
    public static double TempoGap(Genre g, double bpm)
    {
        var (lo, hi) = Tempo(g);
        double Gap(double b) => b < lo ? Math.Log2(lo / b) : b > hi ? Math.Log2(b / hi) : 0;
        return g.Recipe().TwoSpeeds ? Math.Min(Gap(bpm), Gap(bpm * 2)) : Gap(bpm);
    }

    public static double Energy(Genre g) => g.Recipe().Energy;

    /// Genres a singer of `g` would find a small step away. Which one wins is up to the mood, the feel and the tempo.
    public static Genre[] Neighbours(Genre g) => g.Recipe().Neighbours;
}
