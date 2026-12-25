using System.Text.Json;
using Booth.Core.Audio;
using Booth.Core.Engine;
using Booth.Core.Ideas;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.FLStudio;

/// Where one Booth lane plays in FL Studio.
public sealed record FlSource(string Template, string Channel);

/// Which FL Studio stock templates and channels Booth uses for each genre, lane and drum kit.
/// Every list is tried in order; the first template and channel that exist on this machine win.
/// Checked against FL Studio 2024 (24.1.1) stock templates:
///   Chillout / Chillout-Ambient: Drums (FPC), Sub 1 (3x Osc), Pad 1-5, Piano + Strings (DirectWave)
///   HipHop-Trap / Trap: Drums + Add. Drums (FPC), Sub 1, Synth 1-4, Pad (Autogun); no piano
///   EDM-House: Kick (BassDrum), Snare/Hi-Hats (Drumpad), Cymbals (FPC, cymbals only), Sub 1, Pad
///   Funk / Jazz / Rock: Drums (FPC), Bass, Keyboard 1, Strings (DirectWave)
///   Basic / Club Basic: Kick, Clap, Hat, Snare samplers; Basic 808: 808 Kick/Clap/HiHat/Snare samplers
/// Users can pin their own in %APPDATA%\Booth\fl-kit.json, e.g. { "keys": "My Template/Rhodes" }.
public sealed class FlKit
{
    public Dictionary<Genre, string[]> BaseTemplates { get; init; } = new()
    {
        [Genre.Lofi] = ["Chillout", "Chillout-Ambient", "Basic"],
        [Genre.Acoustic] = ["Chillout", "Basic"],
        [Genre.Rnb] = ["HipHop-Trap", "Chillout", "Basic"],
        [Genre.Ballad] = ["Chillout", "Chillout-Ambient", "Basic"],
        [Genre.Afrobeats] = ["HipHop-Trap", "EDM-House", "Basic"],
        [Genre.Jazz] = ["Jazz", "Chillout", "Basic"],
        [Genre.Funk] = ["Funk", "Chillout", "Basic"],
        [Genre.Rock] = ["Rock", "Chillout", "Basic"],
        [Genre.House] = ["EDM-House", "Chillout", "Basic"],
        [Genre.Pop] = ["Chillout", "Basic"],
        [Genre.HipHop] = ["Chillout", "HipHop-Trap", "Basic"],
        [Genre.Trap] = ["HipHop-Trap", "Trap", "Chillout", "Basic"],
        [Genre.Reggaeton] = ["HipHop-Trap", "Trap", "Chillout", "Basic"],
    };

    public Dictionary<LaneRole, string[]> ChannelNames { get; init; } = new()
    {
        [LaneRole.Keys] = ["Piano", "Grand Piano", "Keys", "Keyboard 1", "E-Piano", "Electric Piano", "Rhodes", "FL Keys", "Chords"],
        [LaneRole.Bass] = ["Bass", "Bass 1", "Sub", "Sub 1", "Sub Bass", "808", "Moog Bass"],
        [LaneRole.Pad] = ["Strings", "Pad", "Pad 1", "Choir", "Pad 2"],
    };

    /// Templates to borrow an instrument from when the song's own template lacks it.
    public string[] DonorTemplates { get; init; } =
        ["Chillout", "HipHop-Trap", "Chillout-Ambient", "EDM-House", "Funk", "Jazz", "Create a chord progression", "Basic"];

    /// Drum kit -> templates whose drums give that sound (an FPC "Drums" channel, or single-hit samplers).
    public Dictionary<DrumKit, string[]> KitTemplates { get; init; } = new()
    {
        [DrumKit.Dusty] = ["Chillout", "Chillout-Ambient", "Basic"],
        [DrumKit.EightOhEight] = ["HipHop-Trap", "Trap", "Basic 808", "Basic"],
        // EDM-House has no full-kit FPC (its drums are BassDrum/Drumpad synths), so the tight kit is Basic's one-shots.
        [DrumKit.Tight] = ["Basic", "Club Basic", "Funk"],
        [DrumKit.Brushed] = ["Jazz", "Funk", "Chillout", "Basic"],
        [DrumKit.Rock] = ["Rock", "Funk", "Basic"],
        [DrumKit.Funk] = ["Funk", "Rock", "Basic"],
    };

    /// Single-hit sampler names per General MIDI drum note, used when a kit has no FPC.
    public Dictionary<int, string[]> DrumPieces { get; init; } = new()
    {
        [Arranger.Kick] = ["Kick", "808 Kick", "BD"],
        [Arranger.Snare] = ["Snare", "808 Snare", "SD"],
        [Arranger.Clap] = ["Clap", "808 Clap"],
        [Arranger.Rim] = ["Rim", "Rimshot", "Snap", "Perc"],
        [Arranger.ClosedHat] = ["Hi-Hats", "HiHat", "Hihat", "Hat", "808 HiHat", "Closed"],
        [Arranger.OpenHat] = ["Open Hat", "OpenHat", "Open"],
        [Arranger.Crash] = ["Crash", "Cymbal", "Ride"],
        [Arranger.Ride] = ["Ride"],
        [50] = ["Tom", "Hi Tom"], [47] = ["Tom", "Mid Tom"], [45] = ["Tom", "Low Tom"], [43] = ["Tom", "Floor Tom"],
    };

    /// Where a missing drum piece falls back to.
    public static readonly Dictionary<int, int[]> DrumFallback = new()
    {
        [Arranger.Rim] = [Arranger.Clap, Arranger.Snare],
        [Arranger.Clap] = [Arranger.Snare],
        [Arranger.Snare] = [Arranger.Clap],
        [Arranger.OpenHat] = [Arranger.ClosedHat],
        [Arranger.Crash] = [Arranger.OpenHat, Arranger.ClosedHat],
        [Arranger.Ride] = [Arranger.ClosedHat, Arranger.OpenHat],
        [50] = [Arranger.Snare], [47] = [Arranger.Snare], [45] = [Arranger.Snare], [43] = [Arranger.Kick],
    };

    /// Where a genre's own template has an instrument of the right name that doesn't work for a song.
    /// EDM-House's "Bass 1" doesn't sound the notes written for it, and its "Pad" is silent (measured on FL Studio 2024).
    /// The pad is Chillout's strings, the "Soft strings" the studio shows: HipHop-Trap's pad (Autogun) made a full song
    /// take 84 seconds to render instead of under 42.
    public Dictionary<(Genre, LaneRole), string> GenreSounds { get; init; } = new()
    {
        [(Genre.House, LaneRole.Bass)] = "EDM-House/Sub 1",
        [(Genre.House, LaneRole.Pad)] = "Chillout/Strings",
        // Chillout's own sub played louder than the drums under Pop's busy bass line (measured on FL Studio 2024).
        [(Genre.Pop, LaneRole.Bass)] = "HipHop-Trap/Sub 1",
        [(Genre.Pop, LaneRole.Pad)] = "Chillout/Strings",
        [(Genre.HipHop, LaneRole.Keys)] = "Jazz/Keyboard 1",
        [(Genre.HipHop, LaneRole.Bass)] = "HipHop-Trap/Sub 1",
        [(Genre.HipHop, LaneRole.Pad)] = "Chillout/Strings",
        [(Genre.Trap, LaneRole.Keys)] = "HipHop-Trap/Synth 1",
        [(Genre.Trap, LaneRole.Pad)] = "Chillout/Strings",
        [(Genre.Reggaeton, LaneRole.Keys)] = "HipHop-Trap/Synth 1",
        [(Genre.Reggaeton, LaneRole.Pad)] = "Chillout/Strings",
    };

    /// Kits FL ships much hotter than the others, in dB. The Funk kit alone went 2 dB over full scale.
    public Dictionary<DrumKit, double> KitTrims { get; init; } = new() { [DrumKit.Funk] = -5 };

    /// User pins, role name -> "Template/Channel".
    public Dictionary<string, string> Pins { get; init; } = [];

    /// Loudness corrections in dB per sound, measured on this PC by `Booth.FlProbe sounds` and kept beside fl-kit.json.
    public Dictionary<string, double> LevelTrims { get; init; } = [];

    public const string LevelsFile = "fl-levels.json";

    static Dictionary<string, double> LoadTrims(string? kitFile)
    {
        var f = kitFile is null ? null : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(kitFile))!, LevelsFile);
        if (f is null || !File.Exists(f)) return [];
        try { return (JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(f)) ?? []).ToDictionary(x => x.Key, x => x.Value <= SilentHere ? SilentHere : Math.Clamp(x.Value, FlSounds.LowestTrim, FlSounds.HighestTrim)); }
        catch (JsonException) { return []; }
    }

    /// Written for a sound that came out silent here, so ideas leave it out.
    public const double SilentHere = -99;

    public static FlKit LoadOrDefault(string? file)
    {
        var kit = new FlKit { LevelTrims = LoadTrims(file) };
        if (file is null || !File.Exists(file)) return kit;
        try
        {
            var pins = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file)) ?? [];
            return new FlKit { LevelTrims = kit.LevelTrims, Pins = new Dictionary<string, string>(pins, StringComparer.OrdinalIgnoreCase) };
        }
        catch (JsonException) { return kit; }
    }
}

/// Booth's FL Studio engine. FL Studio's own scripting can't add instruments, place playlist clips or render,
/// so Booth writes the .flp itself from FL's stock templates and renders it with FL64.exe /R.
/// The result opens in FL Studio with every channel, pattern and playlist clip editable.
public sealed class FlStudioEngine(FlStudioInstall install, FlKit kit, IFlRenderer? renderer = null) : IStudioEngine
{
    readonly IFlRenderer fl = renderer ?? install;

    public string Id => "flstudio";
    public string DisplayName => "FL Studio";

    public EngineFeatures Features { get; } = new(
        LiveTransport: false, LoadsPlugins: false, HeadlessRender: true,
        Notes: "Booth writes the FL Studio project file and renders with FL Studio's command line. "
             + "Booth records and shapes your vocal itself; FL Studio must be closed while Booth renders.");

    public FlStudioInstall Install => install;

    public Task<EngineCheck> CheckAsync(CancellationToken ct = default)
    {
        var details = new List<string>();
        var exe = install.FindExe();
        if (exe is null)
            return Task.FromResult(new EngineCheck(false, "FL Studio not found", ["Install FL Studio 20.7 or newer, or set FL64.exe in Settings."]));
        details.Add($"FL Studio: {exe}");
        var templates = install.Templates();
        details.Add($"{templates.Count} templates in {string.Join("; ", install.TemplateDirs())}");
        if (templates.Count == 0)
            return Task.FromResult(new EngineCheck(false, "No FL Studio templates found", details));
        if (FlStudioInstall.IsRunning()) details.Add("FL Studio is open: close it before Booth renders.");
        return Task.FromResult(new EngineCheck(true, "FL Studio ready", details));
    }

    public static string ProjectFolder(Song song) => Path.Combine(song.Folder, "FL Studio");
    public static string ProjectFile(Song song) => Path.Combine(ProjectFolder(song), song.SessionName + ".flp");

    public Task<string> SyncAsync(Song song, SongMix mix, IStepLog log, CancellationToken ct = default)
    {
        var project = Build(mix, log, out _);
        Directory.CreateDirectory(ProjectFolder(song));
        var file = ProjectFile(song);
        project.Save(file);
        behind[file] = install.RunningPids();
        log.Step("flp_write", $"{Path.GetFileName(file)} · {mix.Lanes.Count(l => !l.Muted)} parts · {mix.Arrangement.ExactBpm:0.##} BPM");
        return Task.FromResult(file);
    }

    /// Project file → the FL Studios that were already open when Booth last wrote it.
    /// Static, because saving Booth's settings makes a new engine.
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, IReadOnlyList<int>> behind = new(StringComparer.OrdinalIgnoreCase);

    /// Booth rewrote this song's project while FL Studio was open, and hasn't opened it there since.
    public bool OpenFlIsBehind(Song song) =>
        behind.TryGetValue(ProjectFile(song), out var pids) && pids.Intersect(install.RunningPids()).Any();

    public async Task<string> RenderAsync(Song song, string outputWav, IStepLog log, CancellationToken ct = default)
    {
        var file = ProjectFile(song);
        var wav = await fl.RenderAsync(file, "wav", ct: ct);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputWav))!);
        var audio = WavFile.Read(wav);
        var over = Loudness.KeepUnder(audio);
        if (over > 0) WavFile.Write(outputWav, audio, 24);
        else File.Copy(wav, outputWav, overwrite: true);
        log.Step("fl_render", $"FL64 /R → {Path.GetFileName(outputWav)}{(over > 0 ? $" · peaked at +{over:0.0} dB, turned down" : "")}");
        if (fl.LastRenderNote is { } note) log.Step("fl_reopen", note);
        return outputWav;
    }

    /// Renders just a short part of the song: Booth writes a small project holding only that part (the notes in
    /// it and the vocal cut to fit) and FL Studio renders it, which is much quicker than the whole song.
    /// Each clip is kept under the name of what's in it, so trying an option again plays at once.
    public async Task<string> RenderClipAsync(Song song, SongMix mix, double startSeconds, double lengthSeconds, string outputWav,
        IStepLog log, CancellationToken ct = default)
    {
        var dir = Path.Combine(song.Folder, "Booth previews", "clips");
        var (clipMix, start) = MixWindow.Cut(mix, startSeconds, lengthSeconds, dir);
        var project = Build(clipMix, new StepLog(), out _);
        project.KeepPlayedChannels();
        var id = MixWindow.Hash(project.ToBytes());
        var flp = Path.Combine(dir, $"clip-{id}.flp");
        var wav = Path.ChangeExtension(flp, ".wav");
        if (File.Exists(wav))
            log.Step("fl_render", $"Same as before, no render needed ({clipMix.Beats / 4:0} bars)");
        else
        {
            project.Save(flp);
            var rendered = await fl.RenderAsync(flp, "wav", ct: ct);
            if (!string.Equals(Path.GetFullPath(rendered), Path.GetFullPath(wav), StringComparison.OrdinalIgnoreCase))
                File.Copy(rendered, wav, overwrite: true);
            try { File.Delete(flp); } catch (IOException) { }
            log.Step("fl_render", $"FL64 /R → {clipMix.Beats / 4:0} bars only ({lengthSeconds:0} s), not the whole song");
            if (fl.LastRenderNote is { } note) log.Step("fl_reopen", note);
            Prune(dir, keep: 40);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputWav))!);
        var clip = MixWindow.Slice(WavFile.Read(wav), startSeconds - start, lengthSeconds);
        Loudness.KeepUnder(clip);
        WavFile.Write(outputWav, clip, 16);
        return outputWav;
    }

    public bool ClipsKeepProject => true;

    /// Renders the same part of several versions of the song in one FL Studio launch: each clip becomes a small project
    /// in a folder of its own, and FL renders the folder. Clips made before are reused. If FL leaves any out, Booth
    /// renders those one by one.
    public async Task RenderClipsAsync(Song song, IReadOnlyList<ClipJob> jobs, double startSeconds, double lengthSeconds, IStepLog log,
        Action<int>? ready = null, CancellationToken ct = default)
    {
        var dir = Path.Combine(song.Folder, "Booth previews", "clips");
        var clips = new List<(ClipJob Job, string Wav, FlpProject Project, double Start)>();
        foreach (var job in jobs)
        {
            var (mix, start) = MixWindow.Cut(job.Mix, startSeconds, lengthSeconds, dir);
            var project = Build(mix, new StepLog(), out var wiring);
            project.KeepPlayedChannels();
            log.Step("flp_write", $"{Path.GetFileNameWithoutExtension(job.OutputWav)} · {string.Join(" · ", wiring.Lanes.Where(l => l.Key != LaneRole.Vocal).Select(l => $"{l.Key}: {l.Value}"))}");
            clips.Add((job, Path.Combine(dir, $"clip-{MixWindow.Hash(project.ToBytes())}.wav"), project, start));
        }

        var missing = clips.Where(c => !File.Exists(c.Wav)).DistinctBy(c => c.Wav).ToList();
        var done = jobs.Count - missing.Count;
        ready?.Invoke(done);
        if (missing.Count > 0)
        {
            var batch = Path.Combine(dir, "batch-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(batch);
            try
            {
                string Flp(string wav) => Path.Combine(batch, Path.GetFileNameWithoutExtension(wav) + ".flp");
                foreach (var c in missing) c.Project.Save(Flp(c.Wav));
                if (missing.Count > 1)
                {
                    IReadOnlyList<string> made = [];
                    try { made = await fl.RenderFolderAsync(batch, n => ready?.Invoke(done + n), FolderTimeout(missing.Count), ct); }
                    catch (TimeoutException) { log.Step("fl_render", "The one-launch render took too long, so Booth renders the clips one by one"); }
                    foreach (var wav in made)
                        if (missing.Any(c => Path.GetFileName(c.Wav) == Path.GetFileName(wav))) File.Move(wav, Path.Combine(dir, Path.GetFileName(wav)), overwrite: true);
                    log.Step("fl_render", $"FL64 /R /F → {made.Count} of {missing.Count} clips in one launch ({lengthSeconds:0} s each)");
                }
                foreach (var c in missing.Where(c => !File.Exists(c.Wav)))
                {
                    var rendered = await fl.RenderAsync(Flp(c.Wav), "wav", ct: ct);
                    File.Move(rendered, c.Wav, overwrite: true);
                    log.Step("fl_render", $"FL64 /R → {Path.GetFileNameWithoutExtension(c.Job.OutputWav)} on its own");
                    ready?.Invoke(clips.Count(x => File.Exists(x.Wav)));
                }
                if (fl.LastRenderNote is { } note) log.Step("fl_reopen", note);
            }
            finally
            {
                try { Directory.Delete(batch, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        foreach (var c in clips)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(c.Job.OutputWav))!);
            WavFile.Write(c.Job.OutputWav, MixWindow.Slice(WavFile.Read(c.Wav), startSeconds - c.Start, lengthSeconds), 32);   // float: a clip over full scale keeps its true loudness
        }
        Prune(dir, keep: 40);
        ready?.Invoke(jobs.Count);
    }

    /// A clip takes FL Studio 10 to 25 seconds, so this only runs out when it is stuck.
    public static TimeSpan FolderTimeout(int clips) => TimeSpan.FromMinutes(1.5 + clips);

    /// The sounds in FlSounds that this FL Studio really has. Two entries that turn out to be the same instrument with
    /// the same settings count once, for the genres of both, so ideas never "differ" only in name.
    public Task<IReadOnlyList<IdeaSound>> IdeaSoundsAsync(CancellationToken ct = default) => Task.Run<IReadOnlyList<IdeaSound>>(() =>
    {
        var trims = kit.LevelTrims;
        var seen = new Dictionary<string, int>();   // what it sounds like -> its place in the list
        var o = new List<IdeaSound>();
        foreach (var s in FlSounds.All)
        {
            if (trims.GetValueOrDefault(s.Id) <= FlKit.SilentHere) continue;
            var sound = trims.TryGetValue(s.Id, out var db) ? s with { TrimDb = db } : s;
            if (s.Role == LaneRole.Drums) { o.Add(sound); continue; }
            if (s.Id.Split('/', 2) is not [var template, var channel] || LoadTemplateExact(template) is not { } p) continue;
            if (p.Channels().FirstOrDefault(c => NameMatches(c, channel)) is not { } ch) continue;
            var key = $"{s.Role}|{SoundOf(p, ch)}";
            if (seen.TryAdd(key, o.Count)) { o.Add(sound); continue; }
            var same = seen[key];
            o[same] = o[same] with { Suits = [.. o[same].Suits.Union(s.Suits)] };
        }
        return o;
    }, ct);

    /// FindTemplate also accepts part of a name ("Jazz" would match "Jazz Trio"); a listed sound needs the very template.
    FlpProject? LoadTemplateExact(string name) =>
        install.FindTemplate(name) is { } t && t.Name.Equals(name, StringComparison.OrdinalIgnoreCase) ? LoadTemplate(name) : null;

    /// Keeps the newest clips (and the vocal cuts they play) and removes the rest.
    static void Prune(string dir, int keep)
    {
        foreach (var f in new DirectoryInfo(dir).GetFiles("*.wav").OrderByDescending(f => f.LastWriteTimeUtc).Skip(keep))
            try { f.Delete(); } catch (IOException) { }
    }

    /// Everything that shapes a channel's sound: plugin and its settings, sample, envelopes. Not its name or number.
    static string SoundOf(FlpProject p, FlpChannel ch)
    {
        var block = p.ChannelBlocks().First(b => b.Id == ch.Id).Block;
        return MixWindow.Hash(block.Where(e => e.Id is not (FlpProject.ChannelNew or FlpProject.ChannelName or FlpProject.RoutedTo) && e.Id >= 192).SelectMany(e => e.Data).ToArray());
    }

    /// Copies FL Studio saves by itself, next to the singer's own templates.
    static bool IsBackup(string template) =>
        template.Contains("(autosaved", StringComparison.OrdinalIgnoreCase) || template.Contains("(overwritten", StringComparison.OrdinalIgnoreCase);

    /// Melodic instruments in FL Studio's templates (anything but drum kits and one-shot samples), as "Template/Channel".
    /// Channels that share a name but not a sound ("Keyboard 1" in Jazz, Funk and Rock) are all listed, under names that tell them apart.
    public Task<IReadOnlyList<InstrumentChoice>> InstrumentsAsync(LaneRole role, CancellationToken ct = default)
    {
        var known = FlSounds.All.Where(s => s.Role != LaneRole.Drums).OrderBy(s => s.Role == role ? 0 : 1)
            .DistinctBy(s => s.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(s => s.Id, s => s.Name, StringComparer.OrdinalIgnoreCase);
        var found = new List<(string Template, FlpChannel Channel, string Sound)>();
        foreach (var t in install.Templates().Where(t => !IsBackup(t.Name)).DistinctBy(t => t.Name, StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            if (LoadTemplate(t.Name) is not { } p) continue;
            foreach (var c in p.Channels())
            {
                if (c.Plugin.Length == 0 || c.Plugin.Equals("FPC", StringComparison.OrdinalIgnoreCase)) continue;
                if (c.Plugin.Contains("Drum", StringComparison.OrdinalIgnoreCase) || c.Plugin.Equals("Sampler", StringComparison.OrdinalIgnoreCase)) continue;
                if (!InstrumentKinds.PlaysNotes(c.Plugin)) continue;
                found.Add((t.Name, c, SoundOf(p, c)));
            }
        }
        string Id((string Template, FlpChannel Channel, string Sound) f) => $"{f.Template}/{f.Channel.Label}";
        // The same sound under the same name counts once, from the template Booth has a name for.
        var kept = found.OrderBy(f => known.ContainsKey(Id(f)) ? 0 : 1)
            .DistinctBy(f => $"{f.Channel.Plugin}|{f.Channel.Label}|{f.Sound}", StringComparer.OrdinalIgnoreCase)
            .DistinctBy(Id, StringComparer.OrdinalIgnoreCase).ToList();
        var shared = kept.GroupBy(f => f.Channel.Label, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Channels named for this lane first (a "Piano" for keys, a "Sub" for bass).
        var names = kit.ChannelNames.GetValueOrDefault(role) ?? [];
        IReadOnlyList<InstrumentChoice> sorted = kept
            .OrderBy(f => names.Any(n => f.Channel.Label.Contains(n, StringComparison.OrdinalIgnoreCase)) ? 0 : 1)
            .Select(f => new InstrumentChoice(Id(f),
                known.GetValueOrDefault(Id(f)) ?? (shared.Contains(f.Channel.Label) ? $"{f.Channel.Label} ({f.Template})" : f.Channel.Label),
                $"{f.Channel.Plugin} · from {f.Template}", InstrumentKinds.Of(f.Channel.Label, f.Channel.Plugin)))
            .ToList();
        return Task.FromResult(sorted);
    }

    public Task OpenInDawAsync(Song song, CancellationToken ct = default)
    {
        var file = ProjectFile(song);
        if (!File.Exists(file)) throw new FileNotFoundException("Build the song first", file);
        install.Open(file);
        behind.TryRemove(file, out _);
        return Task.CompletedTask;
    }

    // ---------- building the project ----------

    readonly Dictionary<string, FlpProject> cache = new(StringComparer.OrdinalIgnoreCase);

    FlpProject? LoadTemplate(string name)
    {
        if (cache.TryGetValue(name, out var p)) return p;
        var t = install.FindTemplate(name);
        if (t is null) return null;
        try { p = FlpProject.Load(t.Path); }
        catch (FlpException) { return null; }
        cache[name] = p;
        return p;
    }

    /// Resolved lane → channel wiring, for logging and tests.
    public sealed record Wiring(string BaseTemplate, Dictionary<LaneRole, string> Lanes, Dictionary<int, (int Channel, int Key)> Drums, int? DrumFpc);

    /// Builds the whole project from scratch from the genre's template.
    public FlpProject Build(SongMix mix, IStepLog log, out Wiring wiring)
    {
        var a = mix.Arrangement;
        var (baseName, proj) = PickBase(a.Genre);
        proj = FlpProject.Parse(proj.ToBytes());   // work on a copy
        proj.ClearPatterns();
        proj.ClearPlaylist();
        proj.ClearTrackNames();
        proj.ClearMarkers();
        proj.TempoBpm = Math.Clamp(a.ExactBpm, 10, 522);
        proj.SetInfo(title: mix.Title, genre: a.Genre.Title(), comment: "Made with Booth");
        proj.SetSongMode(true);
        log.Step("flp_template", $"{baseName} · FL {proj.VersionString}");

        var ppq = proj.Ppq;
        int Ticks(double beats) => (int)Math.Round(beats * ppq);
        var songTicks = Ticks(mix.Beats);
        var lanesWired = new Dictionary<LaneRole, string>();
        var drumMap = new Dictionary<int, (int Channel, int Key)>();
        int? fpc = null;
        var clips = new List<FlpClip>();
        var track = 1;

        // Vocal first, on track 1: a Sampler channel playing Booth's processed take.
        if (mix.VocalFile is { } vocal && File.Exists(vocal))
        {
            var donor = LoadTemplate("Basic");
            var ch = proj.AddSampler("Booth Vocal", vocal, donor?.SamplerBlock() is null ? null : donor);
            var seconds = WavFile.DurationSeconds(vocal);
            var startBeats = mix.VocalOffsetSeconds / 60.0 * a.ExactBpm;
            var lenBeats = Math.Max(1, seconds / 60.0 * a.ExactBpm);
            if (!mix.VocalMuted)
            {
                var pid = proj.AddPattern([new FlpNote(Ticks(startBeats), 60, Ticks(lenBeats), ch, 100)], "Vocal");
                clips.Add(new FlpClip(pid, track, 0, Math.Max(songTicks, Ticks(startBeats + lenBeats))));
            }
            proj.SetTrackName(track, "Vocal");
            lanesWired[LaneRole.Vocal] = $"Sampler: {Path.GetFileName(vocal)}";
            log.Step("flp_sampler", $"Vocal · {Path.GetFileName(vocal)} ({seconds:0.0} s)");
        }
        track++;

        // The song the singer sings over, on its own track, at the same offset as the vocal.
        if (mix.BackingFile is { } backing && File.Exists(backing))
        {
            var donor = LoadTemplate("Basic");
            var ch = proj.AddSampler("Booth Backing", backing, donor?.SamplerBlock() is null ? null : donor);
            var seconds = WavFile.DurationSeconds(backing);
            var startBeats = mix.VocalOffsetSeconds / 60.0 * a.ExactBpm;
            var lenBeats = Math.Max(1, seconds / 60.0 * a.ExactBpm);
            var vel = Scale(100, Math.Pow(10, mix.BackingLevelDb / 20.0));
            if (!mix.BackingMuted)
            {
                var pid = proj.AddPattern([new FlpNote(Ticks(startBeats), 60, Ticks(lenBeats), ch, vel)], "Backing");
                clips.Add(new FlpClip(pid, track, 0, Math.Max(songTicks, Ticks(startBeats + lenBeats))));
            }
            proj.SetTrackName(track, "Backing");
            lanesWired[LaneRole.Backing] = $"Sampler: {Path.GetFileName(backing)}";
            log.Step("flp_sampler", $"Backing · {Path.GetFileName(backing)} ({seconds:0.0} s)");
            track++;
        }

        foreach (var lane in mix.Lanes)
        {
            if (lane.Role == LaneRole.Vocal) continue;
            var trim = lane.Role.IsDrum() ? kit.KitTrims.GetValueOrDefault(a.Kit) : 0;
            var gain = Math.Pow(10, (lane.LevelDb + trim - DefaultLevel(lane.Role)) / 20.0);
            var notes = new List<FlpNote>();
            if (lane.Role.IsDrum())
            {
                if (drumMap.Count == 0 && fpc is null) (fpc, drumMap) = WireDrums(proj, a.Kit, log, lanesWired);
                foreach (var e in lane.Notes)
                {
                    int ch, key;
                    if (fpc is int f) { ch = f; key = e.Note; }
                    else if (ResolvePiece(drumMap, e.Note) is { } piece) { ch = piece.Channel; key = piece.Key; }
                    else continue;
                    notes.Add(new FlpNote(Ticks(e.StartBeats), key, Math.Max(1, Ticks(e.Length)), ch, Scale(e.Velocity, gain)));
                }
            }
            else
            {
                var ch = WireInstrument(proj, a.Genre, lane.Role, lane.Source, log, lanesWired);
                if (ch is null) continue;
                var up = lane.Role == LaneRole.Bass && PlaysAnOctaveDown(proj.Channels().First(c => c.Id == ch.Value), lanesWired[lane.Role]) ? 12 : 0;
                notes.AddRange(lane.Notes.Select(e =>
                    new FlpNote(Ticks(e.StartBeats), e.Note + up, Math.Max(1, Ticks(e.Length)), ch.Value, Scale(e.Velocity, gain))));
            }
            if (!lane.Muted && notes.Count > 0)
            {
                var pid = proj.AddPattern(notes, lane.Role.TrackName());
                clips.Add(new FlpClip(pid, track, 0, songTicks));
                proj.SetTrackName(track, lane.Role.TrackName());
                log.Step("flp_pattern", $"{lane.Role.TrackName()} · {notes.Count} notes");
            }
            track++;
        }
        proj.SetClips(clips);
        wiring = new Wiring(baseName, lanesWired, drumMap, fpc);
        return proj;
    }

    /// FL's sampled basses (the DirectWave ones in Jazz, Funk and Rock) sound an octave below the note written, like bass
    /// guitar parts on paper, and play nothing at all below their lowest string. Booth writes the notes it wants to hear.
    /// `source` is "template / channel", because the channel itself has been renamed by now.
    static bool PlaysAnOctaveDown(FlpChannel c, string source) =>
        c.Plugin.Equals("DirectWave", StringComparison.OrdinalIgnoreCase) && source.Split(" / ")[^1].Contains("Bass", StringComparison.OrdinalIgnoreCase);

    static int Scale(int velocity, double gain) => Math.Clamp((int)Math.Round(velocity * gain), 1, 127);

    /// The level Booth starts each lane at. FL templates are already mixed, so Booth's level is applied
    /// relative to this (as note velocity, since Booth can't move FL's mixer from a project file yet).
    public static double DefaultLevel(LaneRole role) => role switch
    {
        LaneRole.Keys => -6, LaneRole.Bass => -7, LaneRole.Drums => -5, LaneRole.Pad => -12, LaneRole.Click => -8, _ => 0,
    };

    (string, FlpProject) PickBase(Genre genre)
    {
        if (kit.Pins.TryGetValue("base", out var pinned) && LoadTemplate(pinned) is { } pp) return (pinned, pp);
        foreach (var name in kit.BaseTemplates[genre].Concat(kit.DonorTemplates))
            if (LoadTemplate(name) is { } p && p.Channels().Count > 0) return (name, p);
        var any = install.Templates().FirstOrDefault()
                  ?? throw new InvalidOperationException("No FL Studio templates found. Check FL Studio's install folder in Settings.");
        return (any.Name, FlpProject.Load(any.Path));
    }

    static bool NameMatches(FlpChannel c, string want) =>
        c.Label.Equals(want, StringComparison.OrdinalIgnoreCase);

    static FlpChannel? FindByNames(FlpProject p, IEnumerable<string> names)
    {
        var chans = p.Channels();
        foreach (var n in names)
            if (chans.FirstOrDefault(c => NameMatches(c, n)) is { } exact) return exact;
        foreach (var n in names)
            if (chans.FirstOrDefault(c => c.Label.Contains(n, StringComparison.OrdinalIgnoreCase)) is { } part) return part;
        return null;
    }

    FlSource? Pin(LaneRole role) =>
        kit.Pins.TryGetValue(role.ToString(), out var s) && s.Split('/', 2) is [var t, var c] ? new FlSource(t, c) : null;

    /// A mixer insert FL's templates leave empty (no effects, full volume, on to the master bus like the rest). A bass from
    /// EDM-House would otherwise play through Chillout's hi-hat insert, 20 dB quieter, and each sound's loudness would
    /// depend on the song's genre.
    static int FreeInsert(LaneRole role) => role switch { LaneRole.Keys => 41, LaneRole.Bass => 42, _ => 43 };

    int? WireInstrument(FlpProject proj, Genre genre, LaneRole role, string? source, IStepLog log, Dictionary<LaneRole, string> wired)
    {
        var names = kit.ChannelNames.GetValueOrDefault(role) ?? [role.TrackName()];
        var chosen = source?.Split('/', 2) is [var st, var sc] ? new FlSource(st, sc) : null;
        var usual = kit.GenreSounds.GetValueOrDefault((genre, role))?.Split('/', 2) is [var gt, var gc] ? new FlSource(gt, gc) : null;
        if ((chosen ?? Pin(role) ?? usual) is { } pin && LoadTemplate(pin.Template) is { } pinT && FindByNames(pinT, [pin.Channel]) is { } pinC)
        {
            var id = proj.CopyChannelFrom(pinT, pinC, "Booth " + role.TrackName(), insert: FreeInsert(role));
            wired[role] = $"{pin.Template} / {pinC.Label}";
            log.Step("flp_channel", $"{role.TrackName()} · {pin.Template} / {pinC}");
            return id;
        }
        if (FindByNames(proj, names) is { } own)
        {
            wired[role] = $"template / {own.Label}";
            log.Step("flp_channel", $"{role.TrackName()} · {own}");
            return own.Id;
        }
        foreach (var t in kit.DonorTemplates)
        {
            if (LoadTemplate(t) is not { } donor || FindByNames(donor, names) is not { } c) continue;
            var id = proj.CopyChannelFrom(donor, c, "Booth " + role.TrackName());
            wired[role] = $"{t} / {c.Label}";
            log.Step("flp_channel", $"{role.TrackName()} · {c} from {t}");
            return id;
        }
        log.Step("flp_channel", $"{role.TrackName()} · no instrument found, skipped");
        return null;
    }

    /// The template's main drum kit as an FPC: "Drums" first, then another FPC named for drums ("Add. Drums").
    /// Other FPCs are skipped: EDM-House's "Cymbals" FPC has only cymbals, so General MIDI kick/snare/hat notes
    /// played on it come out silent.
    public static FlpChannel? MainFpc(FlpProject p)
    {
        var fpcs = p.Channels().Where(c => c.Plugin.Equals("FPC", StringComparison.OrdinalIgnoreCase)).ToList();
        return fpcs.FirstOrDefault(c => c.Label.Equals("Drums", StringComparison.OrdinalIgnoreCase))
               ?? fpcs.FirstOrDefault(c => c.Label.Contains("drum", StringComparison.OrdinalIgnoreCase));
    }

    (int?, Dictionary<int, (int, int)>) WireDrums(FlpProject proj, DrumKit drumKit, IStepLog log, Dictionary<LaneRole, string> wired)
    {
        var map = new Dictionary<int, (int, int)>();
        var templates = kit.KitTemplates[drumKit];
        if (kit.Pins.TryGetValue("drums", out var pinned)) templates = [pinned.Split('/')[0], .. templates];
        foreach (var t in templates)
        {
            if (LoadTemplate(t) is not { } src) continue;
            // An FPC plays General MIDI drum notes directly.
            if (MainFpc(src) is { } fpcChannel)
            {
                var id = proj.CopyChannelFrom(src, fpcChannel, "Booth Drums");
                wired[LaneRole.Drums] = $"{t} / {fpcChannel.Label} (FPC)";
                log.Step("flp_channel", $"Drums · {drumKit.Name()} = FPC from {t}");
                return (id, map);
            }
            // Otherwise one Sampler per piece, each played at C5 (60).
            var copied = new Dictionary<int, int>();   // source channel id -> new id
            foreach (var (note, names) in kit.DrumPieces)
            {
                if (FindByNames(src, names) is not { } c || !string.IsNullOrEmpty(c.Plugin) && c.Sample.Length == 0) continue;
                if (!copied.TryGetValue(c.Id, out var nid))
                    copied[c.Id] = nid = proj.CopyChannelFrom(src, c, "Booth " + c.Label);
                map[note] = (nid, 60);
            }
            if (map.ContainsKey(Arranger.Kick) && (map.ContainsKey(Arranger.Snare) || map.ContainsKey(Arranger.Clap)))
            {
                wired[LaneRole.Drums] = $"{t} / {string.Join(", ", copied.Keys.Select(k => src.Channels().First(c => c.Id == k).Label))}";
                log.Step("flp_channel", $"Drums · {drumKit.Name()} = {map.Count} pieces from {t}");
                return (null, map);
            }
            map.Clear();
        }
        log.Step("flp_channel", "Drums · no drum channels found, skipped");
        return (null, map);
    }

    static (int Channel, int Key)? ResolvePiece(Dictionary<int, (int, int)> map, int note)
    {
        if (map.TryGetValue(note, out var hit)) return hit;
        if (FlKit.DrumFallback.TryGetValue(note, out var fb))
            foreach (var n in fb) if (map.TryGetValue(n, out var h)) return h;
        return null;
    }
}
