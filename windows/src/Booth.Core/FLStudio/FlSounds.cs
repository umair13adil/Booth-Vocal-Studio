using Booth.Core.Ideas;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.FLStudio;

/// The stock FL Studio sounds the three ideas choose from. Without this list nearly every genre would play the same
/// Chillout piano, because Booth looks for a channel called "Piano" first.
/// Channel names are from FL Studio 2024 (24.1.1); ones a machine lacks are left out. How each suits a genre and how
/// bright it is are first guesses from the names, not from listening: tune them on a PC with FL Studio.
/// Trims correct the loudness: `Booth.FlProbe sounds` measures them and writes fl-levels.json, which wins over these.
public static class FlSounds
{
    public static readonly IdeaSound[] All =
    [
        new("Chillout/Piano", "Piano", LaneRole.Keys, [Genre.Ballad, Genre.Lofi, Genre.Acoustic, Genre.House, Genre.Pop], 0.4),
        new("Jazz/Keyboard 1", "Jazz keys", LaneRole.Keys, [Genre.Jazz, Genre.Lofi, Genre.Rnb, Genre.Acoustic, Genre.HipHop], 0.35),
        new("Funk/Keyboard 1", "Funk keys", LaneRole.Keys, [Genre.Funk, Genre.Rnb, Genre.Afrobeats, Genre.House, Genre.Pop, Genre.HipHop], 0.65),
        new("Rock/Keyboard 1", "Rock keys", LaneRole.Keys, [Genre.Rock, Genre.Acoustic, Genre.Ballad], 0.6),
        new("HipHop-Trap/Synth 1", "Trap synth", LaneRole.Keys, [Genre.Rnb, Genre.Afrobeats, Genre.House, Genre.Trap, Genre.Reggaeton], 0.7),
        new("Chillout/Pad 1", "Chillout pad keys", LaneRole.Keys, [Genre.Lofi], 0.25),

        // Booth's bass came out about 9 dB louder than its keys on a real render.
        new("Chillout/Sub 1", "Warm sub", LaneRole.Bass, [Genre.Lofi, Genre.Ballad, Genre.Pop], 0.15, -5),
        new("HipHop-Trap/Sub 1", "Trap sub", LaneRole.Bass, [Genre.Rnb, Genre.Afrobeats, Genre.HipHop, Genre.Trap, Genre.Reggaeton], 0.2, -5),
        new("Jazz/Bass", "Jazz bass", LaneRole.Bass, [Genre.Jazz, Genre.Acoustic, Genre.Lofi], 0.4, -3),
        new("Funk/Bass", "Funk bass", LaneRole.Bass, [Genre.Funk, Genre.Afrobeats, Genre.Rnb], 0.55, -3),
        new("Rock/Bass", "Rock bass", LaneRole.Bass, [Genre.Rock], 0.6, -3),
        new("EDM-House/Sub 1", "House sub", LaneRole.Bass, [Genre.House], 0.3, -5),

        new("Chillout/Strings", "Soft strings", LaneRole.Pad, [Genre.Ballad, Genre.Acoustic, Genre.Jazz, Genre.Funk, Genre.Pop, Genre.HipHop], 0.45),
        new("Chillout/Pad 2", "Chillout pad", LaneRole.Pad, [Genre.Lofi], 0.25),
        // EDM-House's own "Pad" is silent on a real render, so House plays this one.
        new("HipHop-Trap/Pad", "Trap pad", LaneRole.Pad, [Genre.Rnb, Genre.Afrobeats, Genre.House, Genre.Trap, Genre.Reggaeton], 0.35),
        new("Rock/Strings", "Rock strings", LaneRole.Pad, [Genre.Rock], 0.5),

        .. Enum.GetValues<DrumKit>().Select(k => new IdeaSound(IdeaSound.KitId(k), k.Name(), LaneRole.Drums, [], 0.5)),
    ];

    /// How far a sound may be corrected, in dB. Lower than this and the notes are so soft that they change the sound itself.
    public const double LowestTrim = -12, HighestTrim = 6;

    /// The loudness every sound should have: the middle keyboard's, because the voice is balanced against the keys.
    /// Null when no keyboard was heard.
    public static double? Target(IEnumerable<(IdeaSound Sound, double Lufs)> measured)
    {
        var keys = measured.Where(m => m.Sound.Role == LaneRole.Keys && m.Lufs > Audio.Loudness.Silence).Select(m => m.Lufs).Order().ToList();
        return keys.Count == 0 ? null : keys[(keys.Count - 1) / 2];
    }

    /// Too quiet to hear, even turned up.
    public static bool Silent(double lufs, double target) => lufs <= Audio.Loudness.Silence || lufs < target - 30;

    /// The trim to measure next. Trims change how hard notes are played, and instruments answer that differently: most get
    /// about 2 dB louder for each 1 dB, some drum kits hardly change. So the step comes from how this sound answered before.
    public static double NextTrim(IReadOnlyList<(double Trim, double Lufs)> heard, double target)
    {
        var near = heard.OrderBy(h => Math.Abs(h.Lufs - target)).ToList();
        var from = near[0];
        var slope = 2.0;
        // Best is one measurement on each side of the target; otherwise the closest two.
        var other = near.Skip(1).Where(h => h.Trim != from.Trim).OrderBy(h => (h.Lufs > target) == (from.Lufs > target)).Select(h => ((double Trim, double Lufs)?)h).FirstOrDefault();
        if (other is { } o) slope = Math.Clamp((o.Lufs - from.Lufs) / (o.Trim - from.Trim), 0.25, 5);
        return Math.Round(Math.Clamp(from.Trim + (target - from.Lufs) / slope, LowestTrim, HighestTrim), 1);
    }

    /// The trim to keep: of those that were really measured, the one that came closest.
    public static double BestTrim(IReadOnlyList<(double Trim, double Lufs)> heard, double target) =>
        Silent(heard.Max(h => h.Lufs), target) ? FlKit.SilentHere : heard.MinBy(h => Math.Abs(h.Lufs - target)).Trim;
}
