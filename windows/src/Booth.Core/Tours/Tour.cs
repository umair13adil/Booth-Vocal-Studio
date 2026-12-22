namespace Booth.Core.Tours;

/// The moving picture of a scene. Drawn by TourStage in the app.
public enum TourArt
{
    /// A voice line being sung over the notes of the key. Labels: caption.
    Sing,
    /// Chord boxes lighting up in time. Labels: the chords.
    Chords,
    /// Band lanes arriving one by one. Labels: the lanes.
    Lanes,
    /// Options, one of them previewed and picked. Labels: the options.
    Cards,
    /// A checklist being ticked off, then one step opened again. Labels: the steps.
    Steps,
    /// A page being pasted, and what Booth read in it. Labels: the lines, then the result.
    Paste,
    /// An ask and Booth's answer. Labels: ask, answer.
    Chat,
    /// Sliders moving while the voice changes. Labels: the sliders.
    Sliders,
    /// Version tabs, switched back and forth. Labels: the versions.
    Versions,
    /// A quiet wave turned into a loud, even one. Labels: before, after.
    Master,
    /// The song going from Booth to another program. Labels: from, to.
    HandOff,
    /// The song's parts, one of them jumped to. Labels: the parts.
    Jump,
    /// The same, with that part looped. Labels: the parts.
    SongMap,
    /// A sound file dropped into Booth. Labels: file name, result.
    File,
    /// The mic level finding its place. Labels: too quiet, good.
    Mic,
    /// The tune's notes moving into the singer's range. Labels: the tune, the range.
    Range,
    /// Lyrics lit up line by line. Labels: the lines.
    Words,
    /// One voice, then more of them. Labels: the voices.
    Voices,
    /// Takes being added and one being chosen. Labels: the takes.
    Takes,
}

/// One picture and what it says.
public sealed record TourScene(TourArt Art, string Title, string Text, params string[] Labels)
{
    /// Long enough to read the words without hurrying.
    public double Seconds => Math.Clamp(3 + Text.Split(' ').Length * 0.3, 6, 12);
}

/// A short animated walkthrough of one feature. It plays once, the first time the singer uses the feature.
public sealed record Tour(string Id, string Name, params TourScene[] Scenes)
{
    /// Buttons that start it, by command name; "PickMode/raw" is the button with that value.
    /// The click waits while the walkthrough is open and carries on when it closes.
    public string[] Clicks { get; init; } = [];
    /// Screens and sheets that start it when they open, by view name.
    public string[] Views { get; init; } = [];
    /// What the waiting click does next, for clicks that start work.
    public string? Then { get; init; }
}
