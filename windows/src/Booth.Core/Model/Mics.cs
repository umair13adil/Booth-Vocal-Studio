using System.Text.RegularExpressions;

namespace Booth.Core.Model;

/// What Booth can tell about a microphone from its Windows name.
public static partial class Mics
{
    /// Inputs that carry another program's sound instead of a voice (Voicemeeter, virtual cables, "Stereo Mix") or a processed copy of a mic (Maono's "AI Microphone").
    public static bool IsVirtual(string name) => VirtualNames().IsMatch(name);

    /// The mic to use, as its place in the list: the one picked, or else the first real one. -1 when there are none.
    public static int Pick(IReadOnlyList<string> names, string? picked)
    {
        for (var i = 0; i < names.Count; i++) if (names[i] == picked) return i;
        for (var i = 0; i < names.Count; i++) if (!IsVirtual(names[i])) return i;
        return names.Count > 0 ? 0 : -1;
    }

    /// What to say about microphones that are switched off in Windows, or null. Windows leaves those out of every app's list.
    public static string? OffNote(IEnumerable<string> off)
    {
        var real = off.Where(n => !IsVirtual(n)).Distinct().ToList();
        return real.Count == 0 ? null
            : $"Turned off in Windows: {string.Join(", ", real)}. To use {(real.Count == 1 ? "it" : "one")}, open the sound settings, right-click the list, tick Show Disabled Devices, then right-click the mic and choose Enable.";
    }

    public static string SilentNote(string name) => IsVirtual(name)
        ? $"Nothing is coming in from {name}. It's a virtual mic: it stays silent unless its own app sends it sound. Pick your real mic."
        : $"Nothing is coming in from {name}. It may be muted, or the wrong mic.";

    [GeneratedRegex(@"voicemeeter|vb-audio|virtual|\bcable\b|stereo mix|what u hear|wave out mix|internal aux|\bai microphone\b", RegexOptions.IgnoreCase)]
    private static partial Regex VirtualNames();
}

/// Notices a mic that gives no sound at all from the moment it opens. Once anything is heard it stays quiet: a singer
/// may rest, and some mics mute themselves between lines.
public sealed class SilentMicWatch(double afterSeconds = 4)
{
    double silent;
    bool heard;

    public bool Silent => !heard && silent >= afterSeconds;

    public void Feed(float peak, double seconds)
    {
        if (peak >= 0.0002f) heard = true;   // an open mic always has a little noise
        else silent += seconds;
    }

    public void Reset() { silent = 0; heard = false; }
}
