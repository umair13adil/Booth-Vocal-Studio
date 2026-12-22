using Booth.Core.Audio;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.Ideas;

/// The musical meaning of each choice, as numbers the recommender can weigh. Energy and brightness are 0..1.
public static class IdeaRules
{
    public static double Energy(Mood m) => m switch
    {
        Mood.Happy => 0.65, Mood.Romantic => 0.4, Mood.Calm => 0.15, Mood.Sad => 0.28, Mood.Dark => 0.5, _ => 0.95,
    };

    public static double Brightness(Mood m) => m switch
    {
        Mood.Happy => 0.75, Mood.Romantic => 0.45, Mood.Calm => 0.4, Mood.Sad => 0.25, Mood.Dark => 0.1, _ => 0.65,
    };

    public static ChordFinder.Style Chords(Mood m) => m switch
    {
        Mood.Romantic or Mood.Calm => ChordFinder.Style.Rich,
        Mood.Happy or Mood.Energetic => ChordFinder.Style.Simple,
        _ => ChordFinder.Style.Follow,
    };

    public static double GrooveEnergy(DrumStyle? d) => d switch
    {
        null => 0.05, DrumStyle.Halftime => 0.35, DrumStyle.Lazy => 0.42, DrumStyle.Swing => 0.48, DrumStyle.Straight => 0.58, DrumStyle.Afro => 0.75,
        DrumStyle.FourFloor => 0.82, DrumStyle.Funky => 0.85, _ => 0.92,
    };

    public static Feel? FeelOf(DrumStyle? d) => d switch
    {
        null => null, DrumStyle.Lazy or DrumStyle.Swing => Feel.LaidBack, DrumStyle.Straight or DrumStyle.FourFloor => Feel.Straight, DrumStyle.Halftime => Feel.HalfTime, _ => Feel.Groovy,
    };

    public static (double Swing, double Human) Timing(DrumStyle? d) => d switch
    {
        DrumStyle.Lazy => (0.75, 0.85), DrumStyle.Straight => (0.1, 0.5), DrumStyle.Halftime => (0.45, 0.6), DrumStyle.Afro => (0.3, 0.6), DrumStyle.Busy => (0.35, 0.5),
        DrumStyle.Swing => (1, 0.7), DrumStyle.Funky => (0.2, 0.45), DrumStyle.FourFloor => (0, 0.2), _ => (0.3, 0.7),
    };

    /// The drum styles that suit a genre. Every genre has one for each feel, so any style the singer asks for can be kept.
    public static DrumStyle[] Grooves(Genre g) => g switch
    {
        Genre.Jazz => [DrumStyle.Swing, DrumStyle.Straight, DrumStyle.Halftime, DrumStyle.Funky],
        Genre.Funk => [DrumStyle.Funky, DrumStyle.Straight, DrumStyle.Halftime, DrumStyle.Lazy],
        Genre.Rock => [DrumStyle.Straight, DrumStyle.Busy, DrumStyle.Halftime, DrumStyle.Lazy],
        Genre.House => [DrumStyle.FourFloor, DrumStyle.Afro, DrumStyle.Halftime, DrumStyle.Lazy],
        _ => [DrumStyle.Lazy, DrumStyle.Straight, DrumStyle.Busy, DrumStyle.Halftime, DrumStyle.Afro],
    };

    /// A second kit that also works for the genre.
    public static DrumKit OtherKit(Genre g) => g switch
    {
        Genre.Lofi or Genre.Ballad => DrumKit.Brushed, Genre.Afrobeats or Genre.Funk or Genre.Rock => DrumKit.Tight,
        Genre.House => DrumKit.EightOhEight, _ => DrumKit.Dusty,
    };

    /// The vocal's own sound for an idea: the room comes from the ambience, the tone from the mood and from how
    /// bright the voice already is, the compression from how much the take swells.
    public static VocalSound Vocal(Ambience ambience, Mood mood, VocalTraits t)
    {
        var (echo, space) = ambience switch
        {
            Ambience.Close => (0.0, 0.08), Ambience.WarmRoom => (0.0, 0.28), Ambience.BigHall => (0.08, 0.72), _ => (0.42, 0.45),
        };
        var tone = 0.5 + (Brightness(mood) - 0.4) * 0.5 - ((t.Brightness ?? 0.5) - 0.5) * 0.35;
        var smooth = 0.4 + Math.Clamp(t.DynamicsDb / 18, 0, 1) * 0.35;
        return new VocalSound(ambience.Title(), Math.Round(Math.Clamp(tone, 0.2, 0.85), 2), Math.Round(smooth, 2), echo, space);
    }

    /// Where the keyboard's chords sit so they stay clear of the middle of the singer's range.
    public static int KeysLow(double midNote)
    {
        if (midNote <= 0) return 52;
        // The chords span about 14 notes up from the lowest one.
        return new[] { 52, 55, 48, 60, 45 }.Where(low => Math.Abs(low + 7 - midNote) >= 6).DefaultIfEmpty(52).First();
    }
}
