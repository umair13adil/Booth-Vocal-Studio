using Booth.Core.Audio;
using Booth.Core.Engine;
using Booth.Core.Memory;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core;

public enum OneTap { Upbeat, Warmer, Stripped, NewChords, Lift, Strings, Radio }

public static class OneTapInfo
{
    public static string Title(this OneTap t) => t switch
    {
        OneTap.Upbeat => "More upbeat",
        OneTap.Warmer => "Warmer",
        OneTap.Stripped => "Stripped back",
        OneTap.NewChords => "New chords",
        OneTap.Lift => "Chorus lift",
        OneTap.Strings => "Add strings",
        _ => "Vocal: Radio",
    };
}

/// The producer: turns singer-level intents into a song state, and has the engine (FL Studio or Ardour)
/// make its project match. Engine-agnostic port of the Mac app's Studio.swift.
public sealed partial class Producer(IStudioEngine engine, string libraryRoot)
{
    public IStudioEngine Engine { get; } = engine;
    public string LibraryRoot { get; } = libraryRoot;
    public StepLog Log { get; } = new();
    public bool RenderPreviews { get; set; } = true;
    public string? LastSummary { get; private set; }

    public List<Song> LoadSongs() => Library.Load(LibraryRoot);

    static string BoothFolder(Song s) => Path.Combine(s.Folder, "Booth");

    // ---------- songs ----------

    /// The singer's name for a new song, or one Booth makes up (unique in the library) when they left it empty.
    public (string Title, bool Auto) NameFor(string? typed, Func<string> suggest)
    {
        if (SongNamer.Clean(typed) is { } t) return (t, false);
        return (SongNamer.Unique(suggest(), Library.Load(LibraryRoot).Select(s => s.Title)), true);
    }

    /// While Booth still owns the name, a better one replaces it (from a picked file, the key it heard...).
    /// Returns true when the name changed.
    public bool ImproveName(Song song, string? better)
    {
        if (!song.AutoNamed || string.IsNullOrWhiteSpace(better) || better == song.Title) return false;
        var name = SongNamer.Unique(better, Library.Load(LibraryRoot).Where(s => s.Id != song.Id).Select(s => s.Title));
        Log.Step("song_name", $"{song.Title} → {name}");
        song.Title = name;
        Library.Save(song);
        return true;
    }

    /// Start screen → a new song with keys and a click to sing to, synced to the engine and rendered as a guide.
    public async Task<Song> StartSongAsync(string title, string vibe, Genre genre, MusicalKey key, int bpm, CancellationToken ct = default, List<Section>? form = null, bool fresh = false)
    {
        Directory.CreateDirectory(LibraryRoot);
        var (songTitle, auto) = NameFor(title, () => SongNamer.Provisional("band", vibe, genre, key));
        var name = Library.Slug(songTitle, LibraryRoot);
        var v = vibe.ToLowerInvariant();
        var arrangement = WithUsualDrums(Arrangement.For(genre, key, bpm), fresh ? Taste.None : TasteFor()) with { ChorusLift = v.Contains("lift"), Strings = v.Contains("string") };
        if (form is not null) arrangement = arrangement with { Sections = form };
        var song = new Song
        {
            Title = songTitle,
            AutoNamed = auto,
            Vibe = vibe,
            StartedAs = "band",
            StartedFresh = fresh,
            Folder = Path.Combine(LibraryRoot, name),
            SessionName = name,
            Engine = Engine.Id,
            Arrangement = arrangement,
            Vocal = SongFacts.StockVocal(genre),
        };
        StartVocal(song);
        song.Lanes.Add(new Lane { Role = LaneRole.Vocal, Sound = "Mic take" });
        song.Lanes.Add(new Lane { Role = LaneRole.Click, Sound = "Click", LevelDb = -8 });
        song.Lanes.Add(new Lane { Role = LaneRole.Keys, Sound = genre.KeysSound(), LevelDb = -6 });
        Directory.CreateDirectory(song.Folder);
        Library.Save(song);
        await RenderGuideAsync(song, ct);
        Library.Save(song);
        return song;
    }

    /// Start screen, song sheet → a song with the whole band already playing the sheet. The guide the singer
    /// hears while recording is the full band (plus the click).
    public async Task<Song> StartFromSheetAsync(SheetPlan plan, TempoOption tempo, string title, string sheetText, CancellationToken ct = default, bool fresh = false)
    {
        Directory.CreateDirectory(LibraryRoot);
        var (songTitle, auto) = NameFor(title, () => plan.SuggestedTitle);
        var name = Library.Slug(songTitle, LibraryRoot);
        var a = plan.ArrangementFor(tempo);
        var song = new Song
        {
            Title = songTitle,
            AutoNamed = auto,
            Vibe = "From a song sheet" + (tempo.Label.Length > 0 ? $" · {tempo.Label}" : ""),
            Lyrics = plan.LyricsText,
            StartedAs = "sheet",
            StartedFresh = fresh,
            Sheet = sheetText,
            Folder = Path.Combine(LibraryRoot, name),
            SessionName = name,
            Engine = Engine.Id,
            Arrangement = a,
            Vocal = SongFacts.StockVocal(tempo.Genre),
        };
        StartVocal(song);
        song.Lanes.Add(new Lane { Role = LaneRole.Vocal, Sound = "Mic take" });
        song.Lanes.Add(new Lane { Role = LaneRole.Click, Sound = "Click", LevelDb = -14 });
        song.Lanes.Add(new Lane { Role = LaneRole.Keys, Sound = plan.KeysSound, LevelDb = -6 });
        song.Lanes.Add(new Lane { Role = LaneRole.Bass, Sound = "Warm sub", LevelDb = -7 });
        song.Lanes.Add(new Lane { Role = LaneRole.Drums, Sound = a.Kit.Name(), LevelDb = -5 });
        song.BandBuilt = true;   // the band comes first here; reopening the song must not build it again
        Directory.CreateDirectory(song.Folder);
        Library.Save(song);
        Log.Step("song_sheet", $"{plan.Key.LongName} · {tempo.Bpm} BPM · {plan.Sections.Count} sections · {plan.TotalBars} bars");
        await RenderGuideAsync(song, ct);
        Library.Save(song);
        return song;
    }

    public static string GuideFile(Song s) => Path.Combine(BoothFolder(s), "guide.wav");

    /// The backing the singer hears while recording: the click and guide chords (plus the band, once built).
    public async Task RenderGuideAsync(Song song, CancellationToken ct = default)
    {
        var mix = Mix(song, vocal: false, forGuide: true);
        await Engine.SyncAsync(song, mix, Log, ct);
        if (!Engine.Features.HeadlessRender) return;
        var madeFrom = GuideKey(song);
        await Engine.RenderAsync(song, GuideFile(song), Log, ct);
        song.GuideMade = madeFrom;
    }

    /// What the singer follows in the guide: key, tempo, parts, chords and groove. Sounds and levels are left out, so a
    /// moved slider never makes them wait for a render before a take.
    static string GuideKey(Song song)
    {
        var a = song.Arrangement;
        return MixWindow.Hash(System.Text.Json.JsonSerializer.Serialize(
            new object?[] { a.Key, a.ExactBpm, a.Genre, a.Sections, a.ChordPerBar, a.DrumStyle, a.Groove, a.HeldKeys, a.Stripped }, Library.Json));
    }

    /// The song has changed since its guide was made (an idea was kept, or new chords, or an older version came back), so a
    /// take sung to it wouldn't fit. Songs that start from a vocal have no guide to sing to.
    public bool GuideOutOfDate(Song song) =>
        Engine.Features.HeadlessRender && song.Guide is null && song.GuideMade is { } made && made != GuideKey(song);

    /// Renders the guide again if the song has moved on from it. Called just before the singer needs it, because every
    /// render takes a while.
    public async Task FreshGuideAsync(Song song, CancellationToken ct = default)
    {
        if (!GuideOutOfDate(song)) return;
        try { await RenderGuideAsync(song, ct); }
        catch
        {
            try { await SyncSongAsync(song, CancellationToken.None); } catch (Exception e) when (e is IOException or InvalidOperationException) { }
            throw;
        }
        Library.Save(song);
        if (song.Versions.Count > 0) await SyncSongAsync(song, ct);
    }

    // ---------- takes ----------

    public string NextTakeFile(Song song)
    {
        var dir = Path.Combine(song.Folder, "Takes");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, $"Take {song.Takes.Count + 1}.wav");
    }

    public Take AddTake(Song song, string file, string note = "Recorded")
    {
        var take = new Take { Number = song.Takes.Count + 1, File = file, Note = note };
        song.Takes.Add(take);
        song.ChosenTake = take.Number;
        Library.Save(song);
        return take;
    }

    /// Booth's own vocal chain applied to the chosen take, at the vocal lane's level.
    public string? ProcessedVocal(Song song)
    {
        if (VocalPath(song) is not { } output) return null;
        if (VocalIsMade(song, output)) return output;
        MakeVocal(song, output);
        Log.Step("vocal_chain", $"Take {song.CurrentTake!.Number} · {song.Vocal.Name}");
        if (!song.Tuning.IsOff) Log.Step("vocal_tuning", song.Tuning.Summary);
        return output;
    }

    /// Makes the vocals of several versions of a song at once, each on its own processor core: a long take needs a few
    /// seconds per vocal sound. Tuned vocals are left for `ProcessedVocal`, because they share what Booth heard in the take.
    void MakeVocalsTogether(IEnumerable<Song> songs)
    {
        var todo = songs.Where(s => s.Tuning.IsOff).Select(s => (Song: s, Path: VocalPath(s))).Where(x => x.Path is not null && !VocalIsMade(x.Song, x.Path))
            .DistinctBy(x => x.Path).ToList();
        if (todo.Count < 2) return;
        Parallel.ForEach(todo, x => MakeVocal(x.Song, x.Path!));
        Log.Step("vocal_chain", $"Take {todo[0].Song.CurrentTake!.Number} · {string.Join(", ", todo.Select(x => x.Song.Vocal.Name))}");
    }

    static bool VocalIsMade(Song song, string output) =>
        File.Exists(output) && File.GetLastWriteTimeUtc(output) >= File.GetLastWriteTimeUtc(song.CurrentTake!.File!);

    void MakeVocal(Song song, string output) =>
        WavFile.Write(output, ShapeVocal(song, song.CurrentTake!.File!, song.Vocal, song.Tuning, Options(song, song.LaneFor(LaneRole.Vocal)?.LevelDb ?? 0)).Vocal, 24);

    /// Where the processed vocal goes: its name says everything it depends on. Null without a take.
    string? VocalPath(Song song)
    {
        var take = song.CurrentTake;
        if (take?.File is not { } raw || !File.Exists(raw)) return null;
        var lane = song.LaneFor(LaneRole.Vocal);
        var v = song.Vocal;
        var fx = song.VocalEffects ? $"{v.Tone:0.00}-{v.Smooth:0.00}-{v.Echo:0.00}-{v.Space:0.00}{(v.Warmth is { } w ? $"-{w:0.00}" : "")}" : "dry";
        var key = $"{take.Number}-{song.VocalCleanup}-{fx}-{lane?.LevelDb ?? 0:0.0}-{song.Arrangement.ExactBpm:0.0}{TuningKey(song)}";
        return Path.Combine(BoothFolder(song), "Vocal", $"vocal {key}.wav");
    }

    public static VocalChain.Options Options(Song song, double levelDb) => new(song.Arrangement.ExactBpm, levelDb,
        RumbleFilter: song.VocalCleanup is "rumble" or "clean", Normalize: song.VocalCleanup != "raw", Effects: song.VocalEffects, Denoise: song.VocalCleanup == "clean");

    // ---------- the mix the engine plays ----------

    public SongMix Mix(Song song, bool vocal = true, bool forGuide = false)
    {
        var a = song.Arrangement;
        var lanes = new List<MixLane>();
        foreach (var lane in song.Lanes)
        {
            if (lane.Role is LaneRole.Vocal or LaneRole.Backing) continue;
            var notes = lane.Role switch
            {
                LaneRole.Keys => Arranger.Keys(a),
                LaneRole.Bass => Arranger.Bass(a),
                LaneRole.Drums => Arranger.Drums(a),
                LaneRole.Pad => Arranger.Pad(a),
                LaneRole.Click => Arranger.Click(a),
                _ => [],
            };
            // The guide always has the click, whatever the mix says.
            var muted = lane.Muted && !(forGuide && lane.Role == LaneRole.Click);
            lanes.Add(new MixLane(lane.Role, lane.Sound, notes, lane.LevelDb, muted, lane.PluginId));
        }
        var v = song.LaneFor(LaneRole.Vocal);
        return new SongMix
        {
            Title = song.Title,
            Arrangement = a,
            Lanes = lanes,
            VocalFile = vocal ? ProcessedVocal(song) : null,
            VocalLevelDb = v?.LevelDb ?? 0,
            VocalMuted = v?.Muted ?? false,
            VocalOffsetSeconds = song.VocalOffsetSeconds,
            BackingFile = song.BackingFile is { } b && File.Exists(b) ? b : null,
            BackingLevelDb = song.LaneFor(LaneRole.Backing)?.LevelDb ?? -3,
            BackingMuted = song.LaneFor(LaneRole.Backing)?.Muted ?? false,
        };
    }

    // ---------- build the band ----------

    /// The song already has its band (a song sheet, or built before): get it ready for the studio without
    /// building it again. Mutes the guide click. Returns false when there is no band yet.
    public bool UseExistingBand(Song song)
    {
        if (!song.BandReady) return false;
        if (song.LaneFor(LaneRole.Click) is { } click) click.Muted = true;
        song.BandBuilt = true;
        return true;
    }

    public async Task BuildBandAsync(Song song, CancellationToken ct = default)
    {
        var a = song.Arrangement;
        Ensure(song, LaneRole.Bass, "Warm sub", -7);
        Ensure(song, LaneRole.Drums, a.Kit.Name(), -5);
        Ensure(song, LaneRole.Keys, a.Genre.KeysSound(), -6);
        if (a.Strings) Ensure(song, LaneRole.Pad, "Soft strings", -12);
        if (song.LaneFor(LaneRole.Click) is { } click) click.Muted = true;
        song.BandBuilt = true;
        LastSummary = $"Your band: {a.Genre.KeysSound().ToLowerInvariant()}, a warm bass and the {a.Kit.Name().ToLowerInvariant()}, around your vocal.";
        await CommitVersionAsync(song, "first band", ct);
    }

    static void Ensure(Song song, LaneRole role, string sound, double level)
    {
        if (song.LaneFor(role) is { } l) { l.Muted = false; return; }
        song.Lanes.Add(new Lane { Role = role, Sound = sound, LevelDb = level });
    }

    // ---------- changes ----------

    public void SetLevel(Song song, LaneRole role, double db)
    {
        if (song.LaneFor(role) is { } lane) lane.LevelDb = Math.Clamp(db, -40, 6);
    }

    public void ToggleMute(Song song, LaneRole role)
    {
        if (song.LaneFor(role) is { } lane) lane.Muted = !lane.Muted;
    }

    public void SetVocal(Song song, VocalSound sound) { song.Vocal = sound; song.VocalEffects = true; }

    /// Swaps a melodic lane's instrument (an FL Studio "Template/Channel" or an Ardour plugin id).
    public void SetInstrument(Song song, LaneRole role, InstrumentChoice choice)
    {
        if (song.LaneFor(role) is not { } lane) return;
        lane.PluginId = choice.Id;
        lane.Sound = choice.Name;
    }

    public void SetDrums(Song song, DrumKit kit, DrumStyle style, double swing, double feel, double fills)
    {
        song.Arrangement = song.Arrangement with { Kit = kit, DrumStyle = style, Swing = swing, Feel = feel, Fills = fills };
        if (song.LaneFor(LaneRole.Drums) is { } d) d.Sound = kit.Name();
    }

    /// Applies a one-tap change to the song state and returns what Booth says about it.
    public string ApplyOneTap(Song song, OneTap change)
    {
        var a = song.Arrangement;
        string summary;
        switch (change)
        {
            case OneTap.Upbeat:
                a = a with { DrumStyle = DrumStyle.Busy, Fills = Math.Max(a.Fills, 0.6) };
                summary = "The drums play busier with more fills, and the bass pushes a little more.";
                break;
            case OneTap.Warmer:
                song.Vocal = song.Vocal with
                {
                    Name = "Custom · warmer", Tone = Math.Max(0, song.Vocal.Tone - 0.2), Space = Math.Min(1, song.Vocal.Space + 0.1),
                };
                if (a.Kit == DrumKit.Tight) a = a with { Kit = DrumKit.Dusty };
                summary = "Your voice is a touch darker with a little more room around it.";
                break;
            case OneTap.Stripped:
                a = a with { Stripped = !a.Stripped };
                summary = a.Stripped
                    ? "The verses are stripped back to keys and a soft pulse; the chorus keeps the band."
                    : "The full band is back in the verses.";
                break;
            case OneTap.NewChords:
                a = a with { ProgressionVariant = (a.ProgressionVariant + 1) % Progressions.VariantCount };
                summary = "New verse chords: " + string.Join(" ", a.ChordsFor(a.Sections[1]).Select(c => c.NameIn(a.Key))) + ".";
                break;
            case OneTap.Lift:
                a = a with { ChorusLift = !a.ChorusLift };
                summary = "The chorus now moves through " + string.Join(" ", a.ChordsFor(a.Sections[2]).Select(c => c.NameIn(a.Key))) + ".";
                break;
            case OneTap.Strings:
                a = a with { Strings = !a.Strings };
                if (a.Strings) Ensure(song, LaneRole.Pad, "Soft strings", -12);
                else if (song.LaneFor(LaneRole.Pad) is { } pad) pad.Muted = true;
                summary = a.Strings ? "A soft string pad comes in on the choruses." : "The string pad is out.";
                break;
            default:
                song.Vocal = VocalSound.Preset("Radio");
                summary = "Your voice has the bright, squeezed radio sound.";
                break;
        }
        song.Arrangement = a;
        if (song.LaneFor(LaneRole.Drums) is { } d) d.Sound = a.Kit.Name();
        LastSummary = summary;
        return summary;
    }

    public async Task<string> OneTapAsync(Song song, OneTap change, CancellationToken ct = default)
    {
        var summary = ApplyOneTap(song, change);
        await CommitVersionAsync(song, change.Title().ToLowerInvariant(), ct);
        LastSummary = summary;
        return summary;
    }

    // ---------- versions ----------

    /// Has the engine rebuild its project, renders a preview, and records a version to compare or go back to.
    public async Task<SongVersion> CommitVersionAsync(Song song, string label, CancellationToken ct = default)
    {
        var n = (song.Versions.Count == 0 ? 0 : song.Versions.Max(v => v.Number)) + 1;
        var project = await Engine.SyncAsync(song, Mix(song), Log, ct);
        string? projectCopy = null;
        if (File.Exists(project))
        {
            var dir = Path.Combine(BoothFolder(song), "Versions");
            Directory.CreateDirectory(dir);
            projectCopy = Path.Combine(dir, $"v{n}{Path.GetExtension(project)}");
            File.Copy(project, projectCopy, overwrite: true);
        }
        string? preview = null;
        if (RenderPreviews && Engine.Features.HeadlessRender)
        {
            preview = Path.Combine(song.Folder, "Booth previews", $"v{n}.wav");
            await Engine.RenderAsync(song, preview, Log, ct);
        }
        var version = new SongVersion
        {
            Number = n, Label = label, Arrangement = song.Arrangement, Vocal = song.Vocal, Tuning = song.Tuning,
            Levels = song.Lanes.ToDictionary(l => l.Role.ToString(), l => l.LevelDb),
            Mutes = song.Lanes.ToDictionary(l => l.Role.ToString(), l => l.Muted),
            Lanes = song.Lanes.Select(l => l.Copy()).ToList(),
            Preview = preview, Project = projectCopy, Take = song.CurrentTake?.Number,
        };
        song.Versions.Add(version);
        song.CurrentVersion = n;
        Library.Save(song);
        return version;
    }

    /// Gives the song these lanes' instruments, levels and mutes. A lane keeps its own track in the DAW, and one the song has
    /// but `lanes` doesn't is muted, not removed.
    static void SetLanes(Song song, IEnumerable<Lane> lanes)
    {
        var wanted = lanes.ToList();
        foreach (var lane in song.Lanes.Where(l => l.Role is not (LaneRole.Vocal or LaneRole.Backing) && wanted.All(w => w.Role != l.Role)))
            lane.Muted = true;
        foreach (var w in wanted)
        {
            if (song.LaneFor(w.Role) is not { } lane) { song.Lanes.Add(w.Copy()); continue; }
            (lane.Sound, lane.PluginId, lane.LevelDb, lane.Muted) = (w.Sound, w.PluginId, w.LevelDb, w.Muted);
        }
    }

    public async Task RestoreAsync(Song song, SongVersion v, CancellationToken ct = default)
    {
        FollowKey(song, v);
        song.Arrangement = v.Arrangement;
        song.Vocal = v.Vocal;
        song.Tuning = v.Tuning ?? VocalTuning.Off;
        foreach (var lane in song.Lanes)
        {
            if (v.Levels.TryGetValue(lane.Role.ToString(), out var db)) lane.LevelDb = db;
            if (v.Mutes.TryGetValue(lane.Role.ToString(), out var m)) lane.Muted = m;
        }
        if (v.Lanes is { } saved) SetLanes(song, saved);
        await Engine.SyncAsync(song, Mix(song), Log, ct);
        song.CurrentVersion = v.Number;
        LastSummary = $"Back to v{v.Number} ({v.Label}).";
        Library.Save(song);
    }

    public async Task UndoAsync(Song song, CancellationToken ct = default)
    {
        var i = song.Versions.FindIndex(v => v.Number == song.CurrentVersion);
        if (i > 0) await RestoreAsync(song, song.Versions[i - 1], ct);
    }

    // ---------- master & export ----------

    /// Renders the whole song with the engine, then masters it in Booth (glue, tone, peaks at -1 dB).
    /// `mixdown` is a whole-song render of the song as it stands, when one was just made (no need to render twice).
    public async Task<string> MasterAsync(Song song, string style, CancellationToken ct = default, string? mixdown = null)
    {
        song.MasterStyle = style;
        var folder = Path.Combine(song.Folder, "Exports");
        Directory.CreateDirectory(folder);
        var name = $"{song.Title} v{song.CurrentVersion}";
        var raw = mixdown;
        if (raw is null || !File.Exists(raw))
        {
            await Engine.SyncAsync(song, Mix(song), Log, ct);
            raw = Path.Combine(BoothFolder(song), "mixdown.wav");
            await Engine.RenderAsync(song, raw, Log, ct);
        }
        var mastered = Mastering.Process(WavFile.Read(raw), style);
        var output = Path.Combine(folder, name + ".wav");
        WavFile.Write(output, mastered, 24);
        Log.Step("master", $"{Mastering.Title(style)} → {Path.GetFileName(output)}");
        song.Mastered = true;
        Library.Save(song);
        LastSummary = $"Mastered and exported {Path.GetFileName(output)}.";
        return output;
    }
}
