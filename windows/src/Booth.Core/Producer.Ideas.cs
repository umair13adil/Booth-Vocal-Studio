using Booth.Core.Audio;
using Booth.Core.Engine;
using Booth.Core.Ideas;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core;

/// "Three ideas for my vocal": Booth listens to a take, and offers three different productions of it to compare.
/// Ideas are built and auditioned on copies of the song, so nothing in the song changes until the singer keeps one.
public sealed partial class Producer
{
    /// Start screen → a song waiting for a vocal, for the ideas screen.
    public Song StartIdeas(string title, bool fresh = false)
    {
        var song = StartGuided(title, "", Genre.Lofi, GuideSource.File, fresh);
        song.StartedAs = "ideas";
        var usual = TasteFor(song).UsualChoices();
        song.Ideas = usual == new IdeaChoices { Locked = usual.Locked } ? new IdeasState() : new IdeasState { Choices = usual, Usual = usual };
        Library.Save(song);
        return song;
    }

    /// Whether a song can be given ideas: it needs a take, and no backing track (that already is the arrangement).
    public static bool CanHaveIdeas(Song song) => song.CurrentTake?.File is not null && song.BackingFile is null;

    /// Listens closely to the take: tempo, key, parts, and how it's sung. A song that already has a band keeps its
    /// tempo, key and parts, since the take was sung or lined up to them.
    public async Task ListenForIdeasAsync(Song song, CancellationToken ct = default)
    {
        var file = song.CurrentTake?.File ?? throw new InvalidOperationException("Record or bring in a vocal first.");
        var state = song.Ideas ??= new IdeasState();
        state.GridFixed = song.Versions.Count > 0 || song.Guide is null || song.Guide.Finished;
        if (!state.GridFixed) await FinishCaptureAsync(song, ct);
        await Task.Run(() =>
        {
            var original = WavFile.Read(file);
            if (state.GridFixed) analyses[song.Id] = VocalAnalyzer.Analyze(VocalAnalyzer.ToAnalysisRate(original));
            var a = analyses[song.Id];
            if (a.Pitch.All(float.IsNaN)) throw new InvalidOperationException("Booth couldn't hear any singing in this file. Try another one.");
            var traits = VocalTraitsAnalyzer.Measure(a, original);
            state.Traits = traits;
            state.Take = song.CurrentTake!.Number;
            state.Ideas.Clear();
            state.Shown.Clear();
            state.Chosen = null;
            if (state.GridFixed)
            {
                state.FreeTime = song.Guide?.Mark(GuideStep.Tempo) == GuideMark.Skipped;
                SetIdeaWindow(song);
            }
            else
            {
                state.FreeTime = traits.FreeTime;
                song.VocalCleanup = "rumble";
                SetIdeaTempo(song, a.Tempos.Count > 0 ? TasteFor(song).SettleTempo(TempoChoices(song)) ?? a.Tempos[0].Bpm : 80);
            }
            Log.Step("listen", $"{traits.Phrases.Count} lines · {traits.NotesPerSecond:0.0} notes a second · {(state.PartsFound ? "found the chorus" : "no repeated chorus")}{(state.FreeTime ? " · free time" : "")}");
            Library.Save(song);
        }, ct);
    }

    /// Tempos to choose from on the check screen, best first, with half or double time when it could be that.
    public List<GuideOption> IdeaTempos(Song song) => song.Ideas is { GridFixed: false } ? GuideOptions(song, GuideStep.Tempo) : [];

    List<double> TempoChoices(Song song) => StockOptions(song, GuideStep.Tempo).Select(o => BpmOf(o.Id)).ToList();

    public static List<MusicalKey> IdeaKeys(Song song) =>
        song.Ideas is { GridFixed: false } && song.Guide?.Analysis is { } a ? a.Keys.Select(k => k.Key).ToList() : [song.Arrangement.Key];

    /// The singer fixes the tempo: the take slides onto the new grid and the parts are found again.
    public void SetIdeaTempo(Song song, double bpm)
    {
        if (song.Ideas is not { GridFixed: false } state || Analysis(song) is not { } a) return;
        AlignTake(song, bpm);
        var lead = song.Guide?.LeadBars ?? 1;
        var bar = song.Arrangement.BarSeconds;
        var last = (int)Math.Ceiling((song.VocalOffsetSeconds + a.VoiceEnd) / bar);
        var parts = VocalParts.Find(a, bar, song.VocalOffsetSeconds, lead, Math.Max(lead + 1, last));
        song.Arrangement = song.Arrangement with { Sections = parts.Sections };
        state.PartsFound = parts.Found;
        SetIdeaWindow(song);
        ForgetIdeas(song);
    }

    public void SetIdeaKey(Song song, MusicalKey key)
    {
        if (song.Ideas is not { GridFixed: false }) return;
        song.Arrangement = song.Arrangement with { Key = key };
        ForgetIdeas(song);
    }

    /// "No steady beat": held chords that follow the singer, and no drums.
    public void SetFreeTime(Song song, bool freeTime)
    {
        if (song.Ideas is not { } state) return;
        state.FreeTime = freeTime;
        ForgetIdeas(song);
    }

    /// Tempo, key or beat changed: the ideas made so far no longer fit the vocal.
    void ForgetIdeas(Song song)
    {
        var state = song.Ideas!;
        state.Ideas.Clear();
        state.Shown.Clear();
        state.Chosen = null;
        if (state.Traits is { } t) state.Heard = IdeaBrief.Heard(state.FreeTime ? t with { BeatStrength = 0 } : t, song.Arrangement.Key, song.Arrangement.ExactBpm);
        Library.Save(song);
    }

    void SetIdeaWindow(Song song)
    {
        var state = song.Ideas!;
        var arr = song.Arrangement;
        (state.ClipStart, state.ClipSeconds) = VocalParts.Strongest(Analysis(song)!, arr.Sections, arr.BarSeconds, song.VocalOffsetSeconds);
        if (state.Traits is { } t) state.Heard = IdeaBrief.Heard(t, arr.Key, arr.ExactBpm);
    }

    /// The audition part with a click on the beat, mixed by Booth in a moment, to check the tempo before rendering anything.
    public string IdeaClickPreview(Song song)
    {
        var state = song.Ideas ?? throw new InvalidOperationException("Bring in a vocal first.");
        var output = Path.Combine(song.Folder, "Booth previews", "ideas", "click.wav");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        WavFile.Write(output, LocalMix(song, state.ClipStart, state.ClipSeconds, click: true), 16);
        return output;
    }

    /// Three ideas for the choices, or three close variations of one of the ideas. Renders the same part of the song for
    /// each, and matches them in loudness so the loudest doesn't win by default. `ready` hears how many are done.
    public async Task MakeIdeasAsync(Song song, IdeaChoices choices, Idea? like = null, Action<int>? ready = null, CancellationToken ct = default)
    {
        if (!Engine.Features.HeadlessRender) throw new InvalidOperationException($"{Engine.DisplayName} can't render ideas from Booth.");
        var state = song.Ideas ?? throw new InvalidOperationException("Bring in a vocal first.");
        if (state.Traits is null || state.Take != song.CurrentTake?.Number) await ListenForIdeasAsync(song, ct);
        // New choices start afresh; the same choices again mean "show me something else".
        if (!SameChoices(choices, state.Choices)) state.Shown.Clear();
        var input = await Task.Run(async () => IdeaInputFor(song, await Engine.IdeaSoundsAsync(ct)), ct);
        var ideas = like is null ? IdeaRecommender.Three(input, choices, state.Shown) : IdeaRecommender.MoreLike(input, choices, like.Spec, state.Shown);
        if (ideas.Count == 0) throw new InvalidOperationException("Booth has no more ideas like that one. Unlock a choice, or ask for three new ideas.");
        foreach (var i in ideas) Log.Step("idea", $"{i.Title} · {i.ChordNames}");
        await RenderIdeasAsync(song, ideas, ready, ct);

        // Only now, with everything rendered, do the new ideas replace the old ones.
        state.Choices = choices;
        state.Ideas = ideas;
        foreach (var i in ideas) if (!state.Shown.Contains(i.Spec.Signature)) state.Shown.Add(i.Spec.Signature);
        Library.Save(song);
    }

    static bool SameChoices(IdeaChoices a, IdeaChoices b) =>
        a with { Locked = b.Locked } == b && a.Locked.Order().SequenceEqual(b.Locked.Order());

    public IdeaInput IdeaInputFor(Song song, IReadOnlyList<IdeaSound> sounds)
    {
        var state = song.Ideas!;
        var arr = song.Arrangement;
        var a = Analysis(song) ?? (song.CurrentTake?.File is { } f ? analyses[song.Id] = VocalAnalyzer.Analyze(f) : throw new InvalidOperationException("Bring in a vocal first."));
        var profiles = ChordFinder.BarProfiles(a, arr.TotalBars, i => i * arr.BarSeconds - song.VocalOffsetSeconds, arr.BarSeconds);
        var chords = Enum.GetValues<ChordFinder.Style>().ToDictionary(s => s, s => ChordFinder.Chords(profiles, arr.Key, s));
        var sung = Enumerable.Range(0, profiles.Count).Where(i => profiles[i].Sum() > 0).ToList();
        var fit = chords.ToDictionary(c => c.Key, c => sung.Count == 0 ? 0 : sung.Average(i => ChordFinder.Fit(profiles[i], c.Value[i], arr.Key)));
        return new IdeaInput(state.Traits!, arr, chords, fit, sounds, state.FreeTime, TasteFor(song).ForIdeas(state.Usual));
    }

    /// What to render for each idea, mixed on copies of the song.
    public List<ClipJob> IdeaJobs(Song song, IEnumerable<Idea> ideas)
    {
        var copies = ideas.Select(idea =>
        {
            var copy = song.Clone();
            PutInSong(copy, idea);
            return (Song: copy, idea.Clip);
        }).ToList();
        MakeVocalsTogether(copies.Select(c => c.Song));
        return copies.Select(c => new ClipJob(Mix(c.Song) with { Title = "Booth idea" }, c.Clip!)).ToList();
    }

    async Task RenderIdeasAsync(Song song, List<Idea> ideas, Action<int>? ready, CancellationToken ct)
    {
        var state = song.Ideas!;
        var folder = Path.Combine(song.Folder, "Booth previews", "ideas");
        Directory.CreateDirectory(folder);
        foreach (var idea in ideas) idea.Clip = Path.Combine(folder, $"{idea.Id}.wav");
        var jobs = await Task.Run(() => IdeaJobs(song, ideas), ct);
        try
        {
            await Engine.RenderClipsAsync(song, jobs, state.ClipStart, state.ClipSeconds, Log, ready, ct);
        }
        finally
        {
            // Engines that audition in the song's own project get the song back as it was.
            if (!Engine.ClipsKeepProject && song.Versions.Count > 0) await Engine.SyncAsync(song, Mix(song), Log, CancellationToken.None);
        }
        await Task.Run(() =>
        {
            var clips = ideas.Select(i => WavFile.Read(i.Clip!)).ToList();
            for (var i = 0; i < clips.Count; i++)
                if (clips[i].Peak() < 1e-4f) throw new InvalidOperationException($"“{ideas[i].Title}” came out silent, so Booth didn't keep these ideas. Try again.");
            var lufs = Loudness.Match(clips);
            for (var i = 0; i < clips.Count; i++) WavFile.Write(ideas[i].Clip!, clips[i], 24);
            Log.Step("loudness", $"All {clips.Count} matched at {lufs:0.0} LUFS");
        }, ct);
    }

    /// Puts an idea into a song's state. Saves and renders nothing.
    static void PutInSong(Song song, Idea idea)
    {
        song.Arrangement = idea.Arrangement;
        song.Vocal = idea.Vocal;
        song.VocalEffects = true;
        SetLanes(song, idea.Lanes);
        if (song.LaneFor(LaneRole.Vocal) is { } v) { v.LevelDb = idea.VocalDb; v.Muted = false; }
    }

    /// "Use this one": the idea becomes the song, as a new version rendered in full. If that fails (FL Studio is open,
    /// say), the song stays exactly as it was.
    public async Task<SongVersion> UseIdeaAsync(Song song, Idea idea, CancellationToken ct = default)
    {
        var before = (song.Arrangement, song.Vocal, song.VocalEffects, song.BandBuilt, Lanes: song.Lanes.Select(l => l.Copy()).ToList());
        try
        {
            PutInSong(song, idea);
            song.BandBuilt = true;
            var v = await CommitVersionAsync(song, idea.Title.ToLowerInvariant(), ct);
            song.Ideas!.Chosen = idea.Id;
            song.Ideas.GridFixed = true;   // a rendered song plays at this tempo, so more ideas keep it
            if (song.Guide is { Finished: false } g) FinishGuideFor(song, g, idea);
            Library.Save(song);
            LastSummary = $"“{idea.Title}” is your song now. {idea.Why}";
            return v;
        }
        catch
        {
            (song.Arrangement, song.Vocal, song.VocalEffects, song.BandBuilt) = (before.Arrangement, before.Vocal, before.VocalEffects, before.BandBuilt);
            song.Lanes = before.Lanes;
            // The DAW project may already hold the idea: write it back.
            if (song.Versions.Count > 0) try { await Engine.SyncAsync(song, Mix(song), Log, CancellationToken.None); } catch (Exception e) when (e is IOException or InvalidOperationException) { }
            throw;
        }
    }

    /// The guided steps show what the idea decided, so the singer can go back and redo any one of them from the studio.
    static void FinishGuideFor(Song song, GuideState g, Idea idea)
    {
        foreach (var st in GuideStepInfo.All) g.Marks[st] = GuideMark.Accepted;
        g.Marks[GuideStep.Master] = GuideMark.Skipped;
        if (song.Ideas!.FreeTime) g.Marks[GuideStep.Tempo] = GuideMark.Skipped;
        var key = song.Arrangement.Key;
        g.Applied[GuideStep.Cleanup] = song.VocalCleanup;
        g.Applied[GuideStep.Tempo] = song.Ideas.FreeTime ? "skip" : Id(song.Arrangement.ExactBpm);
        g.Applied[GuideStep.Chords] = $"c:{key.Root}:{(key.Minor ? 1 : 0)}:{idea.Spec.Chords.ToString().ToLowerInvariant()}";
        g.Applied[GuideStep.Band] = $"g:{idea.Spec.Genre}";
        g.Step = GuideStep.Band;
        g.Finished = true;
    }
}
