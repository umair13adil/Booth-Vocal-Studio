using Booth.Core.Audio;
using Booth.Core.Engine;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core;

/// Pitch correction and harmonies: what the song knows (key, chords, choruses) handed to the voice tuner.
public sealed partial class Producer
{
    /// The last take listened to closely, so nudging a slider doesn't measure it again.
    (string File, DateTime Written, PitchTrack Pitch)? heard;

    public void SetTuning(Song song, VocalTuning tuning) => song.Tuning = tuning;

    /// The song has a chorus or bridge to keep the harmonies for.
    public static bool HasChorus(Song song) => song.Arrangement.Sections.Any(s => s.IsBig);

    public static TuneContext TuneContextFor(Song song, VocalTuning tuning)
    {
        var a = song.Arrangement;
        // In a guided song the band's chords are only real once they've been picked from the melody.
        var chords = song.Guide is null || a.CustomChords is { Count: > 0 } ? a.ChordPerBar : null;
        var parts = tuning.Where == HarmonyWhere.Choruses && HasChorus(song) ? a.Sections.Where(s => s.IsBig).ToList() : null;
        return new TuneContext(a.Key, chords, a.BarSeconds, song.VocalOffsetSeconds, parts);
    }

    /// Tuning and harmonies (when on), then the vocal chain. Also says where the first harmony comes in, in seconds.
    (AudioBuffer Vocal, double? FirstHarmony) ShapeVocal(Song song, string raw, VocalSound sound, VocalTuning tuning, VocalChain.Options options)
    {
        var take = WavFile.Read(raw);
        if (tuning.IsOff) return (VocalChain.Process(take, sound, options), null);
        var r = VoiceTuner.Process(take, PitchOf(raw, take), tuning, TuneContextFor(song, tuning));
        return (VocalChain.Process(new AudioBuffer(take.SampleRate, [r.Lead]), sound, options, r.Voices, tuning.HarmonyDb), r.FirstHarmony);
    }

    PitchTrack PitchOf(string raw, AudioBuffer take)
    {
        var written = File.GetLastWriteTimeUtc(raw);
        if (heard is { } h && h.File == raw && h.Written == written) return h.Pitch;
        var pitch = PitchTrack.Of(take);
        heard = (raw, written, pitch);
        return pitch;
    }

    /// Marks a processed vocal's file name with everything the tuning depends on. Empty when it's off, so songs
    /// without it keep the vocals they already have.
    static string TuningKey(Song song)
    {
        var t = song.Tuning;
        if (t.IsOff) return "";
        var c = TuneContextFor(song, t);
        var what = $"{VoiceTuner.Revision}|{t.Tune:0.00}|{t.Harmony}|{t.Where}|{t.HarmonyLevel:0.00}|{c.Key}|{c.Offset:0.000}|{c.BarSeconds:0.0000}|" +
                   string.Join(",", c.Chords?.Select(x => $"{x.Degree}{x.Quality}") ?? []) + "|" +
                   string.Join(",", c.HarmonySections?.Select(s => $"{s.StartBar}+{s.Bars}") ?? []);
        return "-tuned " + MixWindow.Hash(what);
    }
}
