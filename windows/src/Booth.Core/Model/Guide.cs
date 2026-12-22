using System.Text.Json.Serialization;
using Booth.Core.Audio;
using Booth.Core.Music;

namespace Booth.Core.Model;

/// How the singer brings their voice in for a guided, vocal-first session.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GuideSource { Raw, File, OverSong }

/// Each step is one of Booth's roles taking a turn. The singer previews options, then accepts or skips.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GuideStep { Capture, Cleanup, Sound, Tempo, Chords, Band, Mix, Master }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GuideMark { Todo, Accepted, Skipped }

public sealed record GuideOption(string Id, string Title, string Detail, bool Pick = false, bool Usual = false);

public static class GuideStepInfo
{
    public static readonly GuideStep[] All = Enum.GetValues<GuideStep>();

    public static string Role(this GuideStep s) => s switch
    {
        GuideStep.Capture => "Recording engineer",
        GuideStep.Cleanup => "Audio specialist",
        GuideStep.Sound or GuideStep.Mix => "Mix engineer",
        GuideStep.Tempo or GuideStep.Band => "Music producer",
        GuideStep.Chords => "Music composer",
        _ => "Master engineer",
    };

    public static string Title(this GuideStep s) => s switch
    {
        GuideStep.Capture => "Your raw take",
        GuideStep.Cleanup => "Clean up the take",
        GuideStep.Sound => "Your vocal sound",
        GuideStep.Tempo => "Find the tempo",
        GuideStep.Chords => "Chords for your melody",
        GuideStep.Band => "Build the band",
        GuideStep.Mix => "Balance the mix",
        _ => "Master the track",
    };

    /// What the finished track needs from this step, as shown in the checklist.
    public static string Need(this GuideStep s) => s switch
    {
        GuideStep.Capture => "A vocal take",
        GuideStep.Cleanup => "Clean, even level",
        GuideStep.Sound => "Vocal effects",
        GuideStep.Tempo => "Tempo and beat grid",
        GuideStep.Chords => "Key and chords",
        GuideStep.Band => "Band parts",
        GuideStep.Mix => "Balanced mix",
        _ => "Mastered track",
    };

    public static string Intro(this GuideStep s) => s switch
    {
        GuideStep.Cleanup => "Before anything else I tidy the raw take. Preview each option, then keep the one that sounds right.",
        GuideStep.Sound => "Pick how your voice should sound. Every preview is your own take with that sound on it.",
        GuideStep.Tempo => "I listened for where your phrases land. Each option sets the song's tempo and slides your take onto the beat. Preview it with a click.",
        GuideStep.Chords => "Chords chosen bar by bar from the notes you sang. Preview them on piano under your voice.",
        GuideStep.Band => "Now the producer builds the band around your voice and your chords.",
        GuideStep.Mix => "How loud should your voice sit against the band?",
        GuideStep.Master => "Last step. I master the song and export a WAV.",
        _ => "",
    };

    public static string SkipLabel(this GuideStep s) => s switch
    {
        GuideStep.Tempo => "Skip: keep it free-time (no band)",
        GuideStep.Chords => "Skip chords",
        GuideStep.Band => "Skip: no band",
        GuideStep.Master => "Skip mastering, just export",
        _ => "Skip this step",
    };

    public static bool Skippable(this GuideStep s) => s != GuideStep.Capture;

    public static GuideStep? Next(this GuideStep s) => (int)s + 1 < All.Length ? All[(int)s + 1] : null;

    public static string CaptureIntro(this GuideSource s) => s switch
    {
        GuideSource.Raw => "Sing the song the way you hear it in your head: any tempo, any key, no click. Booth's engineers and composer work out the rest from your voice.",
        GuideSource.File => "Bring in a vocal you already have: a voice memo, WAV, M4A or MP3. Booth listens to it and builds from there.",
        _ => "Drop in the song you want to sing over, then record your vocal on top. Booth takes the tempo from the backing track.",
    };
}

public sealed class GuideState
{
    public GuideSource Source { get; set; }
    public GuideStep Step { get; set; } = GuideStep.Capture;
    public Dictionary<GuideStep, GuideMark> Marks { get; set; } = [];
    /// step → option id currently in the song.
    public Dictionary<GuideStep, string> Applied { get; set; } = [];
    public bool Finished { get; set; }
    /// The file Booth analysed.
    public string? VocalFile { get; set; }
    public string? BackingFile { get; set; }
    public double? BackingSeconds { get; set; }
    public int? LeadBars { get; set; }
    /// Tempo/key guesses (pitch frames are re-measured when needed).
    public VocalAnalysis? Analysis { get; set; }
    public string? Finding { get; set; }

    public GuideMark Mark(GuideStep s) => Marks.GetValueOrDefault(s, GuideMark.Todo);
}

/// Song form for a vocal that came first: an intro up to the first sung bar, 8-bar verse/chorus blocks, a short outro.
public static class VocalForm
{
    public static List<Section> Sections(int leadBars, int lastSungBar)
    {
        var lead = Math.Max(1, leadBars);
        var o = new List<Section> { new("Intro", 1, lead, SectionKind.Intro) };
        var bar = lead + 1;
        (string, SectionKind)[] names =
        [
            ("Verse", SectionKind.Verse), ("Chorus", SectionKind.Chorus), ("Verse 2", SectionKind.Verse), ("Chorus 2", SectionKind.Chorus),
            ("Bridge", SectionKind.Verse), ("Chorus 3", SectionKind.Chorus), ("Verse 3", SectionKind.Verse), ("Chorus 4", SectionKind.Chorus),
        ];
        var i = 0;
        while (bar <= lastSungBar)
        {
            var left = lastSungBar - bar + 1;
            var len = Math.Min(8, left);
            if (left - len is >= 1 and < 4) len = left;   // fold a short tail into this block
            var (name, kind) = i < names.Length ? names[i] : ($"Part {i + 1}", i % 2 == 0 ? SectionKind.Verse : SectionKind.Chorus);
            o.Add(new Section(name, bar, len, kind));
            bar += len;
            i++;
        }
        o.Add(new Section("Outro", bar, 2, SectionKind.Outro));
        return o;
    }
}

public static class VocalSoundInfo
{
    public static string Blurb(string name) => name switch
    {
        "Clean" => "Natural and clear, a light touch.",
        "Warm" => "Rounder and closer, softer highs.",
        "Radio" => "Bright and squeezed, cuts through.",
        "Big Room" => "A long, lush reverb for ballads.",
        "Pop shine" => "Polished and airy with a quarter-note echo.",
        "Lo-fi intimate" => "Dark and close, a small room.",
        _ => "",
    };
}
