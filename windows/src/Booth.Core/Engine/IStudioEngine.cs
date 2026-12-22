using Booth.Core.Ideas;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.Engine;

/// One DAW operation Booth made, shown to the singer as "Studio steps".
public sealed record StudioStep(string Tool, string Detail);

public interface IStepLog
{
    void Step(string tool, string detail);
}

public sealed class StepLog : IStepLog
{
    public event Action<StudioStep>? Added;
    public List<StudioStep> Steps { get; } = [];

    public void Step(string tool, string detail)
    {
        var s = new StudioStep(tool, detail);
        Steps.Add(s);
        Added?.Invoke(s);
    }
}

/// One lane as the engine should play it.
/// Source is the instrument the singer picked for this lane (FL Studio "Template/Channel", or an Ardour plugin id).
public sealed record MixLane(LaneRole Role, string Sound, IReadOnlyList<NoteEvent> Notes, double LevelDb, bool Muted, string? Source = null);

/// An instrument an engine can put on a lane. Kind groups it in the sound picker.
public sealed record InstrumentChoice(string Id, string Name, string Detail, InstrumentKind Kind = InstrumentKind.Synth);

/// Everything an engine needs to make its project match the song. Booth computes it; engines don't arrange.
public sealed record SongMix
{
    public required string Title { get; init; }
    public required Arrangement Arrangement { get; init; }
    public required IReadOnlyList<MixLane> Lanes { get; init; }
    /// The vocal as Booth processed it (EQ, compression, echo, space already applied), or null.
    public string? VocalFile { get; init; }
    public double VocalLevelDb { get; init; }
    public bool VocalMuted { get; init; }
    /// Where the vocal starts in the song, seconds.
    public double VocalOffsetSeconds { get; init; }
    /// The song the singer sings over (a WAV), placed at the same offset as the vocal.
    public string? BackingFile { get; init; }
    public double BackingLevelDb { get; init; }
    public bool BackingMuted { get; init; }
    /// Set for a short clip (see MixWindow): how long the project is, in beats. Otherwise the whole song.
    public double? LengthBeats { get; init; }
    public int TotalBars => Arrangement.TotalBars;
    public double Beats => LengthBeats ?? TotalBars * 4;
}

/// One clip to render: a version of the song and the file it goes to.
public sealed record ClipJob(SongMix Mix, string OutputWav);

public sealed record EngineCheck(bool Ready, string Message, IReadOnlyList<string> Details);

public sealed record EngineFeatures(
    /// The engine can play and record live while Booth controls it (Ardour). Otherwise Booth renders and plays.
    bool LiveTransport,
    /// The engine can load instruments and effects by id.
    bool LoadsPlugins,
    /// Booth can render audio without the singer touching the DAW.
    bool HeadlessRender,
    string Notes);

/// A DAW that Booth drives. Booth keeps the song (arrangement, takes, versions) itself and tells
/// the engine what the project must contain; the engine owns how that maps onto its own project.
public interface IStudioEngine
{
    string Id { get; }
    string DisplayName { get; }
    EngineFeatures Features { get; }

    Task<EngineCheck> CheckAsync(CancellationToken ct = default);

    /// Makes the DAW project match the mix. Returns the project path (e.g. the .flp) or session name.
    Task<string> SyncAsync(Song song, SongMix mix, IStepLog log, CancellationToken ct = default);

    /// Renders the synced project to a WAV file (whole song) and returns its path.
    Task<string> RenderAsync(Song song, string outputWav, IStepLog log, CancellationToken ct = default);

    /// Renders only part of the song, from `startSeconds` for `lengthSeconds`, as fast as the engine can, to
    /// `outputWav`. Used while the singer tries things; the whole song is rendered only when they finish.
    /// The project must already be synced to `mix`. By default this renders the whole song and cuts the part out;
    /// engines that can render a smaller project (FL Studio) override it.
    async Task<string> RenderClipAsync(Song song, SongMix mix, double startSeconds, double lengthSeconds, string outputWav,
        IStepLog log, CancellationToken ct = default)
    {
        var full = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(outputWav))!, "render.wav");
        await RenderAsync(song, full, log, ct);
        Booth.Core.Audio.WavFile.Write(outputWav, MixWindow.Slice(Booth.Core.Audio.WavFile.Read(full), startSeconds, lengthSeconds), 16);
        return outputWav;
    }

    /// Renders the same part of several versions of a song (the three ideas), one file per job, and reports how many are
    /// ready. By default one after the other; engines that are slow to start can do them all in one go (FL Studio).
    /// Rendering this way may leave the engine's own project on the last job: check `ClipsKeepProject`.
    async Task RenderClipsAsync(Song song, IReadOnlyList<ClipJob> jobs, double startSeconds, double lengthSeconds, IStepLog log,
        Action<int>? ready = null, CancellationToken ct = default)
    {
        for (var i = 0; i < jobs.Count; i++)
        {
            ready?.Invoke(i);
            await SyncAsync(song, jobs[i].Mix, log, ct);
            await RenderClipAsync(song, jobs[i].Mix, startSeconds, lengthSeconds, jobs[i].OutputWav, log, ct);
        }
        ready?.Invoke(jobs.Count);
    }

    /// RenderClipsAsync leaves the song's own project as it was.
    bool ClipsKeepProject => false;

    /// Instruments this machine really has that suit the three ideas, with their loudness corrections.
    /// Empty = the engine picks its own instrument for each lane.
    Task<IReadOnlyList<IdeaSound>> IdeaSoundsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<IdeaSound>>([]);

    /// "Open in FL Studio" / "Open in Ardour".
    Task OpenInDawAsync(Song song, CancellationToken ct = default);

    /// Instruments the singer can pick for a melodic lane (keys, bass, pad).
    Task<IReadOnlyList<InstrumentChoice>> InstrumentsAsync(LaneRole role, CancellationToken ct = default);
}
