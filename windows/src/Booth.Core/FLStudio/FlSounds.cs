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
        new("Chillout/Piano", "Piano", LaneRole.Keys, [Genre.Ballad, Genre.Lofi, Genre.Acoustic, Genre.House], 0.4),
        new("Jazz/Keyboard 1", "Jazz keys", LaneRole.Keys, [Genre.Jazz, Genre.Lofi, Genre.Rnb, Genre.Acoustic], 0.35),
        new("Funk/Keyboard 1", "Funk keys", LaneRole.Keys, [Genre.Funk, Genre.Rnb, Genre.Afrobeats, Genre.House], 0.65),
        new("Rock/Keyboard 1", "Rock keys", LaneRole.Keys, [Genre.Rock, Genre.Acoustic, Genre.Ballad], 0.6),
        new("HipHop-Trap/Synth 1", "Trap synth", LaneRole.Keys, [Genre.Rnb, Genre.Afrobeats, Genre.House], 0.7),
        new("Chillout/Pad 1", "Chillout pad keys", LaneRole.Keys, [Genre.Lofi], 0.25),

        // Booth's bass came out about 9 dB louder than its keys on a real render.
        new("Chillout/Sub 1", "Warm sub", LaneRole.Bass, [Genre.Lofi, Genre.Ballad], 0.15, -5),
        new("HipHop-Trap/Sub 1", "Trap sub", LaneRole.Bass, [Genre.Rnb, Genre.Afrobeats], 0.2, -5),
        new("Jazz/Bass", "Jazz bass", LaneRole.Bass, [Genre.Jazz, Genre.Acoustic, Genre.Lofi], 0.4, -3),
        new("Funk/Bass", "Funk bass", LaneRole.Bass, [Genre.Funk, Genre.Afrobeats, Genre.Rnb], 0.55, -3),
        new("Rock/Bass", "Rock bass", LaneRole.Bass, [Genre.Rock], 0.6, -3),
        new("EDM-House/Sub 1", "House sub", LaneRole.Bass, [Genre.House], 0.3, -5),

        new("Chillout/Strings", "Soft strings", LaneRole.Pad, [Genre.Ballad, Genre.Acoustic, Genre.Jazz, Genre.Funk], 0.45),
        new("Chillout/Pad 2", "Chillout pad", LaneRole.Pad, [Genre.Lofi], 0.25),
        // EDM-House's own "Pad" is silent on a real render, so House plays this one.
        new("HipHop-Trap/Pad", "Trap pad", LaneRole.Pad, [Genre.Rnb, Genre.Afrobeats, Genre.House], 0.35),
        new("Rock/Strings", "Rock strings", LaneRole.Pad, [Genre.Rock], 0.5),

        .. Enum.GetValues<DrumKit>().Select(k => new IdeaSound(IdeaSound.KitId(k), k.Name(), LaneRole.Drums, [], 0.5)),
    ];

    /// The trims that make every sound equally loud, from how loud each was measured at the same lane level with its
    /// current trim: the middle keyboard is the reference, because the voice is balanced against the keys.
    /// Sounds too quiet to hear, even turned up, are marked FlKit.SilentHere.
    public static Dictionary<string, double> Trims(IReadOnlyList<(IdeaSound Sound, double Lufs)> measured)
    {
        var heard = measured.Where(m => m.Lufs > Audio.Loudness.Silence).ToList();
        var keys = heard.Where(m => m.Sound.Role == LaneRole.Keys).Select(m => m.Lufs - m.Sound.TrimDb).Order().ToList();
        if (keys.Count == 0) return [];
        var target = keys[(keys.Count - 1) / 2];
        double Needed((IdeaSound Sound, double Lufs) m) => m.Sound.TrimDb + target - m.Lufs;
        return measured.ToDictionary(m => m.Sound.Id, m => m.Lufs <= Audio.Loudness.Silence || Needed(m) > 30
            ? FlKit.SilentHere : Math.Round(Math.Clamp(Needed(m), -24, 6), 1));
    }
}
