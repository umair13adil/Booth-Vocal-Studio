using System.Text.RegularExpressions;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.Engine;

public enum InstrumentKind { Keys, Synth, Bass, Strings, Guitar, Brass, Effects }

/// Sorts instruments into the groups the sound picker shows. Engines only give names, so this goes by the name first and
/// the plugin second; anything without a telling name is a synth, which is what most plugins are.
public static partial class InstrumentKinds
{
    public static string Title(this InstrumentKind k) => k switch
    {
        InstrumentKind.Keys => "Pianos and keys",
        InstrumentKind.Bass => "Basses",
        InstrumentKind.Strings => "Strings and pads",
        InstrumentKind.Guitar => "Guitars, plucks and bells",
        InstrumentKind.Brass => "Brass and winds",
        InstrumentKind.Effects => "Percussion and effects",
        _ => "Synths",
    };

    /// Plugins that play back a recording (a sliced drum loop, a sung or spoken phrase), so Booth's notes would not come out as notes.
    public static bool PlaysNotes(string plugin) => !RecordingPlugins().IsMatch(plugin);

    public static InstrumentKind Of(string name, string plugin = "") => ByWord(name) ?? ByWord(plugin) ?? InstrumentKind.Synth;

    static InstrumentKind? ByWord(string s) =>
        EffectWords().IsMatch(s) ? InstrumentKind.Effects
        : BassWords().IsMatch(s) ? InstrumentKind.Bass
        : StringWords().IsMatch(s) ? InstrumentKind.Strings
        : GuitarWords().IsMatch(s) ? InstrumentKind.Guitar
        : BrassWords().IsMatch(s) ? InstrumentKind.Brass
        : SynthWords().IsMatch(s) ? InstrumentKind.Synth
        : KeyWords().IsMatch(s) ? InstrumentKind.Keys
        : null;

    /// The groups in the order the picker shows them for a lane: the kind that suits it first, sounds in the order given.
    public static IReadOnlyList<(InstrumentKind Kind, IReadOnlyList<InstrumentChoice> Sounds)> Grouped(LaneRole role, IEnumerable<InstrumentChoice> choices)
    {
        InstrumentKind[] first = role switch
        {
            LaneRole.Bass => [InstrumentKind.Bass, InstrumentKind.Synth],
            LaneRole.Pad => [InstrumentKind.Strings, InstrumentKind.Synth],
            _ => [InstrumentKind.Keys, InstrumentKind.Synth, InstrumentKind.Guitar, InstrumentKind.Strings],
        };
        return choices.GroupBy(c => c.Kind)
            .OrderBy(g => Array.IndexOf(first, g.Key) is >= 0 and var i ? i : first.Length + (int)g.Key)
            .Select(g => (g.Key, (IReadOnlyList<InstrumentChoice>)g.ToList())).ToList();
    }

    [GeneratedRegex(@"bass|\bsub\b|808", RegexOptions.IgnoreCase)] private static partial Regex BassWords();
    [GeneratedRegex(@"\b(drum|kick|snare|clap|hat|hihat|perc|percussion|crash|ride|tom|shaker|cymbal|fx|sfx|riser|sweep|impact|noise)s?\b", RegexOptions.IgnoreCase)] private static partial Regex EffectWords();
    [GeneratedRegex(@"\b(string|pad|choir|violin|viola|cello|orchestra|atmosphere|ambience|vox)s?\b", RegexOptions.IgnoreCase)] private static partial Regex StringWords();
    [GeneratedRegex(@"guitar|\b(pluck|harp|bell|mallet|marimba|vibraphone|vibes|sitar)s?\b", RegexOptions.IgnoreCase)] private static partial Regex GuitarWords();
    [GeneratedRegex(@"wind\b|\b(brass|trumpet|trombone|sax|saxophone|flute|clarinet|horn)(e?s)?\b", RegexOptions.IgnoreCase)] private static partial Regex BrassWords();
    [GeneratedRegex(@"slice|granulizer|vocoder|audio clip", RegexOptions.IgnoreCase)] private static partial Regex RecordingPlugins();
    [GeneratedRegex(@"synth|\b(lead|arp|saw)s?\b", RegexOptions.IgnoreCase)] private static partial Regex SynthWords();
    [GeneratedRegex(@"piano|keyboard|\b(key|chord|organ|rhodes|wurli|wurlitzer|clav|clavinet)s?\b", RegexOptions.IgnoreCase)] private static partial Regex KeyWords();
}
