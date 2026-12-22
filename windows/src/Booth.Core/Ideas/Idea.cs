using System.Text.Json.Serialization;
using Booth.Core.Audio;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.Ideas;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum IdeaRole { Closest, DifferentFeel, Surprise, Variation }

/// An instrument the recommender can pick, with what it suits and how much louder or quieter it needs to be.
/// Id is what the engine loads ("Template/Channel" on FL Studio). For drums it is "kit:" and the kit's name, and only the trim counts.
public sealed record IdeaSound(string Id, string Name, LaneRole Role, Genre[] Suits, double Brightness, double TrimDb = 0)
{
    public static string KitId(DrumKit k) => "kit:" + k;
}

/// The musical decisions behind an idea; everything else follows from these and the vocal.
/// Groove null = no drums.
public sealed record IdeaSpec(Genre Genre, DrumStyle? Groove, DrumKit Kit, ChordFinder.Style Chords, Production Type,
    string? Keys, Mood Mood, Ambience Ambience)
{
    [JsonIgnore] public string Signature => $"{Genre}|{Groove}|{(Groove is null ? "" : Kit)}|{Chords}|{Type}|{Keys}|{Mood}|{Ambience}";

    [JsonIgnore]
    public double Energy => Math.Clamp(IdeaRules.GrooveEnergy(Groove) + Type switch
    {
        Production.Stripped => -0.2, Production.BeatLed => 0.12, Production.FullBand => 0.05, _ => 0,
    }, 0, 1);
}

/// One of the three cards: a whole production of the vocal, ready to put in the song.
public sealed class Idea
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public IdeaRole Role { get; set; }
    public string Title { get; set; } = "";
    /// Why it suits this vocal, from the rules that chose it.
    public string Why { get; set; } = "";
    public string ChordNames { get; set; } = "";
    public required IdeaSpec Spec { get; set; }
    public required Arrangement Arrangement { get; set; }
    public required VocalSound Vocal { get; set; }
    public double VocalDb { get; set; }
    /// Every lane but the vocal.
    public List<Lane> Lanes { get; set; } = [];
    /// The rendered audition, matched in loudness with the ideas it was made with.
    public string? Clip { get; set; }
}

/// The ideas mode's state, kept in booth.json with the song.
public sealed class IdeasState
{
    public IdeaChoices Choices { get; set; } = new();
    /// The answers Booth filled in from the singer's past songs.
    public IdeaChoices? Usual { get; set; }
    public VocalTraits? Traits { get; set; }
    public IdeaBrief? Heard { get; set; }
    /// The take these were measured from.
    public int? Take { get; set; }
    /// The song's chorus was found in the vocal, rather than assumed every 8 bars.
    public bool PartsFound { get; set; }
    /// Sung without a beat: ideas have held chords and no drums.
    public bool FreeTime { get; set; }
    /// The song already had a tempo and key (a studio song asking for ideas), so Booth keeps them.
    public bool GridFixed { get; set; }
    public double ClipStart { get; set; }
    public double ClipSeconds { get; set; }
    public List<Idea> Ideas { get; set; } = [];
    /// Every idea shown so far, so "Three new ideas" brings new ones.
    public List<string> Shown { get; set; } = [];
    public string? Chosen { get; set; }
}
