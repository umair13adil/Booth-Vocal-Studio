using System.Text.Json.Serialization;

namespace Booth.Core.Model;

/// The backing voices Booth makes from the singer's own take.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HarmonyStyle { None, Double, High, Low, Both }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HarmonyWhere { Choruses, Whole }

/// Pitch correction and harmonies. Kept apart from VocalSound, so picking another preset leaves them alone.
/// Tune is 0 (as sung) to 1 (tight); HarmonyLevel is 0 (barely there) to 1 (nearly as loud as the lead).
public sealed record VocalTuning(double Tune = 0, HarmonyStyle Harmony = HarmonyStyle.None,
    HarmonyWhere Where = HarmonyWhere.Choruses, double HarmonyLevel = 0.5)
{
    public static readonly VocalTuning Off = new();
    /// Where the Tuning slider's "Natural" sits.
    public const double Natural = 0.6;

    [JsonIgnore] public bool Tunes => Tune > 0.01;
    [JsonIgnore] public bool Harmonizes => Harmony != HarmonyStyle.None;
    [JsonIgnore] public bool IsOff => !Tunes && !Harmonizes;

    /// How far the harmonies sit below the lead, in dB.
    [JsonIgnore] public double HarmonyDb => -18 + 14 * Math.Clamp(HarmonyLevel, 0, 1);

    /// "natural tuning, harmony above", for version labels and what Booth says.
    [JsonIgnore]
    public string Summary
    {
        get
        {
            var parts = new List<string>();
            if (Tunes) parts.Add(Tune.TuneName().ToLowerInvariant() + " tuning");
            if (Harmonizes) parts.Add(Harmony.Phrase());
            return parts.Count == 0 ? "no tuning or harmonies" : string.Join(", ", parts);
        }
    }
}

public static class VocalTuningInfo
{
    public static string TuneName(this double tune) => tune switch
    {
        <= 0.01 => "Off", < 0.4 => "Light", < 0.75 => "Natural", < 0.95 => "Firm", _ => "Tight",
    };

    public static string Title(this HarmonyStyle h) => h switch
    {
        HarmonyStyle.None => "None", HarmonyStyle.Double => "Double me", HarmonyStyle.High => "Above",
        HarmonyStyle.Low => "Below", _ => "Above + below",
    };

    public static string Phrase(this HarmonyStyle h) => h switch
    {
        HarmonyStyle.Double => "doubled voice", HarmonyStyle.High => "harmony above", HarmonyStyle.Low => "harmony below",
        HarmonyStyle.Both => "harmonies above and below", _ => "no harmonies",
    };
}
