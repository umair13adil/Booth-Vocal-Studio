using System.Text.RegularExpressions;

namespace Booth.Core.Music;

/// The groups the song styles are listed in.
public enum StyleFamily { ChillAndSoul, PopAndBand, HipHop, DanceAndGroove }

/// Everything Booth knows about one song style, apart from the notes (`Arranger`), the chords (`Progressions`) and
/// the instruments of each music program. A new style starts here.
public sealed record StyleRecipe(Genre Genre, string Title, StyleFamily Family)
{
    public required int Bpm { get; init; }
    /// The tempos the style is usually felt at.
    public required (double Low, double High) Tempo { get; init; }
    /// How much drive it has, 0..1.
    public required double Energy { get; init; }
    public required DrumStyle Drums { get; init; }
    public required DrumKit Kit { get; init; }
    /// A second kit that also works.
    public required DrumKit OtherKit { get; init; }
    public required string KeysSound { get; init; }
    /// The vocal sound the guided steps suggest.
    public required string Vocal { get; init; }
    /// The drum styles that suit it: at least one for each feel, so any feel the singer asks for can be kept.
    public required DrumStyle[] Grooves { get; init; }
    /// Styles a singer would find a small step away.
    public required Genre[] Neighbours { get; init; }
    /// Counted at either of two speeds, one twice the other (trap is written at 140 and felt at 70).
    public bool TwoSpeeds { get; init; }
}

public static class Styles
{
    static readonly DrumStyle[] AnyGroove = [DrumStyle.Lazy, DrumStyle.Straight, DrumStyle.Busy, DrumStyle.Halftime, DrumStyle.Afro];

    static readonly Dictionary<Genre, StyleRecipe> Recipes = new StyleRecipe[]
    {
        new(Genre.Lofi, "Lo-fi", StyleFamily.ChillAndSoul)
        {
            Bpm = 85, Tempo = (68, 96), Energy = 0.35, Drums = DrumStyle.Lazy, Kit = DrumKit.Dusty, OtherKit = DrumKit.Brushed,
            KeysSound = "Felt piano", Vocal = "Lo-fi intimate", Grooves = AnyGroove, Neighbours = [Genre.Rnb, Genre.Acoustic, Genre.Jazz],
        },
        new(Genre.Acoustic, "Acoustic", StyleFamily.PopAndBand)
        {
            Bpm = 96, Tempo = (72, 128), Energy = 0.5, Drums = DrumStyle.Straight, Kit = DrumKit.Brushed, OtherKit = DrumKit.Dusty,
            KeysSound = "Soft pluck", Vocal = "Warm", Grooves = AnyGroove, Neighbours = [Genre.Ballad, Genre.Lofi, Genre.Rock],
        },
        new(Genre.Rnb, "R&B", StyleFamily.ChillAndSoul)
        {
            Bpm = 78, Tempo = (60, 100), Energy = 0.5, Drums = DrumStyle.Halftime, Kit = DrumKit.EightOhEight, OtherKit = DrumKit.Dusty,
            KeysSound = "Electric keys", Vocal = "Pop shine", Grooves = AnyGroove, Neighbours = [Genre.Lofi, Genre.Afrobeats, Genre.Funk],
        },
        new(Genre.Ballad, "Pop ballad", StyleFamily.PopAndBand)
        {
            Bpm = 72, Tempo = (54, 88), Energy = 0.3, Drums = DrumStyle.Straight, Kit = DrumKit.Tight, OtherKit = DrumKit.Brushed,
            KeysSound = "Grand keys", Vocal = "Big Room", Grooves = AnyGroove, Neighbours = [Genre.Acoustic, Genre.Rnb, Genre.Jazz],
        },
        new(Genre.Afrobeats, "Afrobeats", StyleFamily.DanceAndGroove)
        {
            Bpm = 104, Tempo = (94, 122), Energy = 0.8, Drums = DrumStyle.Afro, Kit = DrumKit.EightOhEight, OtherKit = DrumKit.Tight,
            KeysSound = "Bright keys", Vocal = "Pop shine", Grooves = AnyGroove, Neighbours = [Genre.Rnb, Genre.House, Genre.Lofi],
        },
        new(Genre.Jazz, "Jazz", StyleFamily.ChillAndSoul)
        {
            Bpm = 110, Tempo = (70, 160), Energy = 0.45, Drums = DrumStyle.Swing, Kit = DrumKit.Brushed, OtherKit = DrumKit.Dusty,
            KeysSound = "Jazz keys", Vocal = "Warm", Grooves = [DrumStyle.Swing, DrumStyle.Straight, DrumStyle.Halftime, DrumStyle.Funky],
            Neighbours = [Genre.Lofi, Genre.Rnb, Genre.Funk],
        },
        new(Genre.Funk, "Funk", StyleFamily.DanceAndGroove)
        {
            Bpm = 106, Tempo = (88, 120), Energy = 0.75, Drums = DrumStyle.Funky, Kit = DrumKit.Funk, OtherKit = DrumKit.Tight,
            KeysSound = "Funk keys", Vocal = "Pop shine", Grooves = [DrumStyle.Funky, DrumStyle.Straight, DrumStyle.Halftime, DrumStyle.Lazy],
            Neighbours = [Genre.Rnb, Genre.House, Genre.Jazz],
        },
        new(Genre.Rock, "Rock", StyleFamily.PopAndBand)
        {
            Bpm = 120, Tempo = (92, 160), Energy = 0.8, Drums = DrumStyle.Straight, Kit = DrumKit.Rock, OtherKit = DrumKit.Tight,
            KeysSound = "Rock keys", Vocal = "Pop shine", Grooves = [DrumStyle.Straight, DrumStyle.Busy, DrumStyle.Halftime, DrumStyle.Lazy],
            Neighbours = [Genre.Acoustic, Genre.Funk, Genre.Ballad],
        },
        new(Genre.House, "House", StyleFamily.DanceAndGroove)
        {
            Bpm = 122, Tempo = (114, 130), Energy = 0.85, Drums = DrumStyle.FourFloor, Kit = DrumKit.Tight, OtherKit = DrumKit.EightOhEight,
            KeysSound = "House stabs", Vocal = "Pop shine", Grooves = [DrumStyle.FourFloor, DrumStyle.Afro, DrumStyle.Halftime, DrumStyle.Lazy],
            Neighbours = [Genre.Afrobeats, Genre.Funk, Genre.Rnb],
        },
        new(Genre.Pop, "Pop", StyleFamily.PopAndBand)
        {
            Bpm = 112, Tempo = (98, 130), Energy = 0.65, Drums = DrumStyle.Straight, Kit = DrumKit.Tight, OtherKit = DrumKit.EightOhEight,
            KeysSound = "Bright piano", Vocal = "Pop shine", Grooves = [DrumStyle.Straight, DrumStyle.FourFloor, DrumStyle.Busy, DrumStyle.Halftime, DrumStyle.Lazy],
            Neighbours = [Genre.Ballad, Genre.Acoustic, Genre.House],
        },
        new(Genre.HipHop, "Hip-hop", StyleFamily.HipHop)
        {
            Bpm = 90, Tempo = (80, 100), Energy = 0.55, Drums = DrumStyle.BoomBap, Kit = DrumKit.Dusty, OtherKit = DrumKit.EightOhEight,
            KeysSound = "Jazz keys", Vocal = "Pop shine", Grooves = [DrumStyle.BoomBap, DrumStyle.Straight, DrumStyle.Halftime, DrumStyle.Funky],
            Neighbours = [Genre.Lofi, Genre.Rnb, Genre.Trap],
        },
        new(Genre.Trap, "Trap", StyleFamily.HipHop)
        {
            Bpm = 140, Tempo = (125, 170), TwoSpeeds = true, Energy = 0.65, Drums = DrumStyle.Trap, Kit = DrumKit.EightOhEight, OtherKit = DrumKit.Tight,
            KeysSound = "Dark synth", Vocal = "Pop shine", Grooves = [DrumStyle.Trap, DrumStyle.Straight, DrumStyle.Lazy, DrumStyle.Busy],
            Neighbours = [Genre.HipHop, Genre.Rnb, Genre.Reggaeton],
        },
        new(Genre.Reggaeton, "Reggaeton", StyleFamily.DanceAndGroove)
        {
            Bpm = 94, Tempo = (85, 110), Energy = 0.8, Drums = DrumStyle.Dembow, Kit = DrumKit.EightOhEight, OtherKit = DrumKit.Tight,
            KeysSound = "Bright synth", Vocal = "Pop shine", Grooves = [DrumStyle.Dembow, DrumStyle.Straight, DrumStyle.Halftime, DrumStyle.Lazy],
            Neighbours = [Genre.Afrobeats, Genre.Trap, Genre.Pop],
        },
    }.ToDictionary(r => r.Genre);

    public static StyleRecipe Recipe(this Genre g) => Recipes[g];

    public static string Title(this StyleFamily f) => f switch
    {
        StyleFamily.ChillAndSoul => "Chill and soul", StyleFamily.PopAndBand => "Pop and band", StyleFamily.HipHop => "Hip-hop", _ => "Dance and groove",
    };

    /// Every style in its group, in the order the screens list them.
    public static IReadOnlyList<(StyleFamily Family, Genre[] Genres)> Families { get; } =
        Enum.GetValues<StyleFamily>().Select(f => (f, Recipes.Values.Where(r => r.Family == f).Select(r => r.Genre).ToArray())).ToList();

    static readonly Genre[] Common = [Genre.Lofi, Genre.Acoustic, Genre.Rnb, Genre.Pop, Genre.HipHop, Genre.Afrobeats];

    /// The few styles shown before "More styles": the singer's usual one first, and always the one that is picked.
    public static List<Genre> Short(Genre picked, Genre? usual = null)
    {
        var o = Common.ToList();
        if (usual is { } u) { o.Remove(u); o.Insert(0, u); }
        o = o.Take(Common.Length).ToList();
        if (!o.Contains(picked)) o[^1] = picked;
        return o;
    }

    // The first match wins, so the telling words come before the loose ones ("lo-fi hip-hop" is lo-fi, "pop rock" is rock).
    static readonly (Regex Words, Genre Genre)[] Names = new (string Words, Genre Genre)[]
    {
        (@"lo-?\s?fi", Genre.Lofi),
        (@"reggaeton|dembow", Genre.Reggaeton),
        (@"(?<!\b(a|the|your|my|this) )\btrap\b", Genre.Trap),
        (@"hip-?\s?hop|boom-?\s?bap|\brap\b", Genre.HipHop),
        (@"(?<!\b(a|an|the|your|my|our|his|her|their|this|that|old|empty|coffee) )\bhouse\b", Genre.House),
        (@"afro", Genre.Afrobeats),
        (@"\br\s?&\s?b\b|\brnb\b|soul|\bneo\b", Genre.Rnb),
        (@"\bjazz", Genre.Jazz),
        (@"\bfunk", Genre.Funk),
        (@"ballad", Genre.Ballad),
        (@"acoustic", Genre.Acoustic),
        (@"\brock\b", Genre.Rock),
        (@"\bindie\b|\bfolk", Genre.Acoustic),
        (@"\bpop\b", Genre.Pop),
        (@"\bchill", Genre.Lofi),
        (@"groove", Genre.Acoustic),
    }.Select(x => (new Regex(x.Words, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), x.Genre)).ToArray();

    /// The style a description asks for ("mellow lo-fi", "112 BPM, pop"), or null when it names none.
    public static Genre? FromWords(string text) =>
        Names.Where(n => n.Words.IsMatch(text)).Select(n => (Genre?)n.Genre).FirstOrDefault();
}
