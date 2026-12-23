using System.IO.Compression;
using System.Text.RegularExpressions;
using Booth.Core.Audio;
using Booth.Core.Engine;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core;

/// Quick Vocal: a beat, takes on top of it, one vocal sound and a mastered song. No band, no guide, no music program.
public sealed partial class Producer
{
    /// How loud the beat sits under a new vocal. Finished beats come at full level, so they go down to leave room for the voice.
    public const double QuickBeatDb = -6;
    /// The most the singer can move the voice up or down against the beat, in dB.
    public const double QuickBalanceRange = 12;

    /// A new quick song around a beat. `wav` is a file Booth can read; `original` is what the singer picked.
    public Song StartQuick(string wav, string original)
    {
        var seconds = CheckBeat(wav);
        Directory.CreateDirectory(LibraryRoot);
        var (title, _) = NameFor(null, () => SongNamer.FromFile(TypeBeat().Replace(original, "")) ?? "Quick song");
        var name = Library.Slug(title, LibraryRoot);
        var song = new Song
        {
            Title = title,
            StartedAs = Song.QuickStart,
            Folder = Path.Combine(LibraryRoot, name),
            SessionName = name,
            Engine = Engine.Id,
            Arrangement = Arrangement.For(Genre.Acoustic, new MusicalKey(0, false), 100),
            Vocal = VocalSound.QuickPresets[0],
            Lanes =
            [
                new Lane { Role = LaneRole.Backing, Sound = "Your beat", LevelDb = QuickBeatDb },
                new Lane { Role = LaneRole.Vocal, Sound = "Mic take" },
            ],
        };
        SetQuickTempo(song, 100, seconds);
        SetBacking(song, wav);
        return song;
    }

    /// "Night Drive (type beat).mp3" says what the file is, not what the song is called.
    [GeneratedRegex(@"[\s_-]*type[\s_-]*beat", RegexOptions.IgnoreCase)]
    private static partial Regex TypeBeat();

    static double CheckBeat(string wav)
    {
        var b = WavFile.Read(wav);
        if (b.Seconds < 2) throw new InvalidOperationException("That file is too short to sing over.");
        if (b.Peak() < 0.001f) throw new InvalidOperationException("That file is silent. Pick another beat.");
        return b.Seconds;
    }

    /// The beat's tempo and key, each null when there's no clear one.
    public static (double? Bpm, MusicalKey? Key) HearBeat(Song song)
    {
        if (song.BackingFile is not { } b || !File.Exists(b)) return (null, null);
        var x = VocalAnalyzer.ToAnalysisRate(WavFile.Read(b));
        return (VocalAnalyzer.Analyze(x).Tempos is [var best, ..] ? best.Bpm : null, BeatKey.Find(x));
    }

    /// The tempo the echo follows.
    public void SetQuickTempo(Song song, double bpm, double? seconds = null)
    {
        bpm = Math.Clamp(bpm, 50, 200);
        seconds ??= song.BackingFile is { } b && File.Exists(b) ? WavFile.DurationSeconds(b) : 180;
        var bars = Math.Max(1, (int)Math.Ceiling(seconds.Value * bpm / 240));
        song.Arrangement = song.Arrangement with
        {
            Bpm = (int)Math.Round(bpm), Tempo = bpm, Sections = [new Section("Song", 1, bars, SectionKind.Verse)],
        };
    }

    // ---------- takes ----------

    /// Where a take is recorded. The song gets a copy that is lined up with the beat, so the recording itself is never changed.
    public string NextQuickRecording(Song song)
    {
        var n = song.Takes.Count == 0 ? 1 : song.Takes.Max(t => t.Number) + 1;
        return Path.Combine(song.Folder, "Takes", "Recorded", $"Take {n}.wav");
    }

    /// Adds a recording as a take. `lag` is how late it was against the beat (TakeLag), `nudge` the singer's own correction:
    /// more than 0 puts the voice later. Changing Take.Nudge afterwards counts from the next mix.
    public Take AddQuickTake(Song song, string recording, double lag, double nudge)
    {
        var take = AddTake(song, Path.Combine(song.Folder, "Takes", Path.GetFileName(recording)));
        take.Recording = recording;
        take.Lag = lag;
        take.Nudge = nudge;
        take.Seconds = WavFile.DurationSeconds(recording);
        Library.Save(song);
        return take;
    }

    /// Writes the take's lined-up copy, if it isn't the one on disk already.
    static void LineUp(Take take)
    {
        if (take.Recording is not { } raw || take.File is not { } file || !File.Exists(raw)) return;
        if (File.Exists(file) && take.LinedUp == take.Nudge) return;
        WavFile.Write(file, TakeLag.Align(WavFile.Read(raw), (take.Lag ?? 0) - (take.Nudge ?? 0)), 16);
        take.LinedUp = take.Nudge;
    }

    // ---------- the mix ----------

    /// The voice against the beat, in dB. Only the beat moves, so the vocal doesn't have to be made again.
    public double QuickBalance(Song song) => QuickBeatDb - (song.LaneFor(LaneRole.Backing)?.LevelDb ?? QuickBeatDb);
    public void SetQuickBalance(Song song, double db) =>
        SetLevel(song, LaneRole.Backing, QuickBeatDb - Math.Clamp(db, -QuickBalanceRange, QuickBalanceRange));

    /// Goes up when the same settings start to sound different, so mixes made before are not used again.
    const int QuickRevision = 2;

    string QuickMixFile(Song song, bool plain) => Path.Combine(BoothFolder(song), "Quick",
        $"{(plain ? "plain" : "mix")} {MixWindow.Hash($"{QuickRevision}|{song.SoundKey()}|{song.CurrentTake?.Number}|{song.CurrentTake?.Nudge}|{song.MasterStyle}")}.wav");

    /// One at a time, whichever producer does it: mixes share the lined-up take, the vocal and the mixdown.
    static readonly SemaphoreSlim quickWork = new(1, 1);

    /// Beat and vocal mixed and mastered to streaming loudness (-14 LUFS, peaks at -1 dB at most). This is what the singer
    /// hears in the mix check, and the export is the same file. Mixes the song as it is when this is called: the singer may
    /// go on moving sliders meanwhile. `plain` is the same mix with the voice as it was sung, to compare: no sound on it, but
    /// just as loud, or the louder one would seem better.
    public Task<string> QuickMixAsync(Song song, CancellationToken ct = default, bool plain = false)
    {
        CheckQuick(song);
        var now = song.Clone();
        return QuickWork(song, now, () => MakeQuickMix(now, plain, ct), ct);
    }

    static void CheckQuick(Song song)
    {
        if (song.CurrentTake is null) throw new InvalidOperationException("Record a take first.");
        if (song.BackingFile is not { } beat || !File.Exists(beat)) throw new InvalidOperationException("Booth can't find this song's beat. Start a new song with it.");
    }

    /// Runs work on `now`, a copy of the song, after any other. Tells the song which nudge its take's file has by then.
    async Task<T> QuickWork<T>(Song song, Song now, Func<Task<T>> work, CancellationToken ct)
    {
        await quickWork.WaitAsync(ct);
        try
        {
            foreach (var t in now.Takes) t.LinedUp = song.Takes.FirstOrDefault(x => x.Number == t.Number)?.LinedUp;
            try { return await Task.Run(work, ct); }
            finally { foreach (var t in now.Takes) if (song.Takes.FirstOrDefault(x => x.Number == t.Number) is { } mine) mine.LinedUp = t.LinedUp; }
        }
        finally { quickWork.Release(); }
    }

    /// What goes into the mix: the take lined up, with its vocal sound made.
    SongMix QuickParts(Song now)
    {
        LineUp(now.CurrentTake!);
        var mix = Mix(now);
        return mix.VocalFile is null ? throw new InvalidOperationException("Booth can't find this take's recording. Pick another take or record it again.") : mix;
    }

    async Task<string> MakeQuickMix(Song now, bool plain, CancellationToken ct)
    {
        var output = QuickMixFile(now, plain);
        if (File.Exists(output)) return output;
        var mix = QuickParts(now);
        ct.ThrowIfCancellationRequested();
        if (plain) mix = mix with { VocalFile = PlainVocal(now, mix.VocalFile!) };
        ct.ThrowIfCancellationRequested();
        await Engine.SyncAsync(now, mix, Log, ct);
        var folder = Path.GetDirectoryName(output)!;
        var raw = Path.Combine(folder, "mixdown.wav");
        await Engine.RenderAsync(now, raw, Log, ct);
        ct.ThrowIfCancellationRequested();
        var master = Mastering.Process(WavFile.Read(raw), now.MasterStyle ?? "gentle");
        ct.ThrowIfCancellationRequested();
        StreamingMaster.Process(master);
        // Written under another name first, so a half-written mix is never taken for a finished one.
        var tmp = output + ".tmp";
        WavFile.Write(tmp, master, 24);
        File.Move(tmp, output, overwrite: true);
        // The song's other mix (with or without the sound) stays when it is of the song as it is now.
        Tidy(folder, output, QuickMixFile(now, !plain));
        if (!plain) Tidy(Path.GetDirectoryName(mix.VocalFile)!, mix.VocalFile!);
        return output;
    }

    /// The voice without its sound, as loud as with it.
    string PlainVocal(Song now, string shaped)
    {
        var plain = VocalChain.Process(WavFile.Read(now.CurrentTake!.File!), now.Vocal, Options(now, 0) with { Effects = false });
        double want = Loudness.Integrated(WavFile.Read(shaped)), have = Loudness.Integrated(plain);
        if (want > Loudness.Silence && have > Loudness.Silence) plain.Gain((float)Math.Pow(10, Math.Clamp(want - have, -24, 24) / 20));
        var file = Path.Combine(BoothFolder(now), "Quick", "plain voice.wav");
        WavFile.Write(file, plain, 32);
        return file;
    }

    /// Every slider move makes files as long as the song: only the ones in use are kept, and one that is still playing until next time.
    static void Tidy(string folder, params string[] keep)
    {
        var stay = keep.Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.EnumerateFiles(folder).Where(f => !stay.Contains(Path.GetFullPath(f))).ToList())
            try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // ---------- saving ----------

    /// A file in the song's Exports folder that isn't there yet: earlier exports stay.
    static string NewExport(Song song, string what, string ext)
    {
        var folder = Path.Combine(song.Folder, "Exports");
        Directory.CreateDirectory(folder);
        var name = Library.FileName(song.Title) + what;
        var output = Path.Combine(folder, name + ext);
        for (var n = 2; File.Exists(output); n++) output = Path.Combine(folder, $"{name} {n}{ext}");
        return output;
    }

    /// Saves the mastered song as a WAV. Another format comes from `convert`, which gets a 16-bit WAV (44.1 or 48 kHz) and the file to make.
    public async Task<string> QuickExportAsync(Song song, CancellationToken ct = default, string ext = ".wav", Action<string, string>? convert = null)
    {
        var mix = await QuickMixAsync(song, ct);
        var output = NewExport(song, "", ext);
        await Task.Run(() =>
        {
            if (convert is null) { File.Copy(mix, output); return; }
            var plain = Path.Combine(Path.GetTempPath(), $"booth-export-{Guid.NewGuid():N}.wav");
            try
            {
                var audio = WavFile.Read(mix);
                WavFile.Write(plain, audio.SampleRate is 44100 or 48000 ? audio : Resampler.To(audio, 48000), 16);
                convert(plain, output);
            }
            catch { if (File.Exists(output)) File.Delete(output); throw; }
            finally { File.Delete(plain); }
        }, ct);
        song.Mastered = true;
        Library.Save(song);
        Log.Step("export", Path.GetFileName(output));
        return output;
    }

    /// Saves the song's parts for any music program: the beat, the voice with its sound, and the voice as recorded. All three
    /// start at the same moment, so they line up when they're dropped in at the start.
    public async Task<string> QuickStemsAsync(Song song, CancellationToken ct = default)
    {
        CheckQuick(song);
        var now = song.Clone();
        var output = await QuickWork(song, now, () =>
        {
            var mix = QuickParts(now);
            var (beat, vocal) = StandaloneEngine.Parts(mix, ct);
            var (_, dry) = StandaloneEngine.Parts(mix with { VocalFile = now.CurrentTake!.File, BackingLevelDb = 0 }, ct);
            // The beat can be turned up past full scale. Turned down together, the parts keep their balance.
            if (Math.Max(beat!.Peak(), vocal!.Peak()) is > 1 and var peak) { beat.Gain(0.99f / peak); vocal.Gain(0.99f / peak); }
            var file = NewExport(now, " stems", ".zip");
            var name = Library.FileName(now.Title);
            try
            {
                using var zip = ZipFile.Open(file, ZipArchiveMode.Create);
                foreach (var (part, audio) in new[] { ("beat", beat), ("vocal", vocal), ("vocal dry", dry!) })
                {
                    ct.ThrowIfCancellationRequested();
                    var tmp = Path.Combine(BoothFolder(now), "Quick", "stem.wav");
                    WavFile.Write(tmp, audio, 24);
                    zip.CreateEntryFromFile(tmp, $"{name} - {part}.wav", CompressionLevel.Fastest);
                    File.Delete(tmp);
                }
                using var note = new StreamWriter(zip.CreateEntry("Read me.txt").Open());
                note.Write($"{now.Title}\r\n\r\nTempo: {now.Arrangement.ExactBpm.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)} BPM\r\n{(now.BeatKey is { } k ? $"Key: probably {k.LongName}\r\n" : "")}\r\n" +
                    "All files start together: put each one on its own track, at the very start.\r\n\r\n" +
                    "beat: your beat, at its level in the mix\r\nvocal: your voice with the sound you picked\r\nvocal dry: your voice as recorded, with nothing on it\r\n");
            }
            catch { File.Delete(file); throw; }
            return Task.FromResult(file);
        }, ct);
        Log.Step("export", Path.GetFileName(output));
        return output;
    }

    // ---------- on to a music program ----------

    /// Makes an FL Studio project of the song: the beat and the voice on tracks of their own, at the song's tempo. Every call
    /// makes a new one, because the singer may have worked on the last. Returns the song as that project knows it.
    public async Task<Song> QuickToFlAsync(Song song, FLStudio.FlStudioEngine fl, CancellationToken ct = default)
    {
        CheckQuick(song);
        var now = song.Clone();
        var name = now.SessionName;
        for (var n = 2; File.Exists(FLStudio.FlStudioEngine.ProjectFile(now)); n++) now.SessionName = $"{name} {n}";
        return await QuickWork(song, now, async () =>
        {
            var mix = QuickParts(now);
            // Copies of its own: Booth tidies up the ones it mixes with.
            var audio = Path.Combine(FLStudio.FlStudioEngine.ProjectFolder(now), "Audio");
            Directory.CreateDirectory(audio);
            string Own(string file, string part)
            {
                var copy = Path.Combine(audio, $"{now.SessionName} {part}.wav");
                File.Copy(file, copy, overwrite: true);
                return copy;
            }
            await fl.SyncAsync(now, mix with { VocalFile = Own(mix.VocalFile!, "vocal"), BackingFile = Own(mix.BackingFile!, "beat") }, Log, ct);
            return now;
        }, ct);
    }

    /// Makes a studio song of a quick one, with its beat, takes, sound and balance. The quick song stays as it is. It comes in
    /// like "Sing over a song" with the steps up to the tempo done, so the singer can go back and add chords or a band.
    /// Call it on the studio's own producer.
    public async Task<Song> FromQuickAsync(Song quick, CancellationToken ct = default)
    {
        CheckQuick(quick);
        var now = quick.Clone();
        return await QuickWork(quick, now, async () =>
        {
            foreach (var t in now.Takes) LineUp(t);
            var song = StartGuided(now.Title, "", now.Arrangement.Genre, GuideSource.OverSong);
            try
            {
                SetBacking(song, now.BackingFile!);
                var takes = Path.Combine(song.Folder, "Takes");
                Directory.CreateDirectory(takes);
                int? chosen = null;
                foreach (var t in now.Takes.Where(t => File.Exists(t.File)))
                {
                    var copy = Path.Combine(takes, $"Take {song.Takes.Count + 1}.wav");
                    File.Copy(t.File!, copy);
                    AddTake(song, copy).Seconds = t.Seconds;
                    if (t.Number == now.CurrentTake!.Number) chosen = song.Takes.Count;
                }
                song.ChosenTake = chosen;
                await FinishCaptureAsync(song, ct);
                song.Vocal = now.Vocal;
                song.VocalCleanup = now.VocalCleanup;
                foreach (var role in new[] { LaneRole.Vocal, LaneRole.Backing })
                    if (song.LaneFor(role) is { } to && now.LaneFor(role) is { } from) to.LevelDb = from.LevelDb;
                AlignTake(song, now.Arrangement.ExactBpm);
                SetMute(song, LaneRole.Click, true);
                if (now.BeatKey is { } key) song.Arrangement = song.Arrangement with { Key = key };
                var g = song.Guide!;
                foreach (var st in new[] { GuideStep.Cleanup, GuideStep.Sound, GuideStep.Tempo, GuideStep.Mix }) g.Marks[st] = GuideMark.Accepted;
                g.Applied[GuideStep.Tempo] = Id(now.Arrangement.ExactBpm);
                foreach (var st in new[] { GuideStep.Chords, GuideStep.Band }) g.Marks[st] = GuideMark.Skipped;
                g.Step = GuideStep.Master;
                g.Finished = true;
                song.BandBuilt = true;
                Library.Save(song);
                return song;
            }
            catch { try { Library.Delete(song, LibraryRoot); } catch (IOException) { } throw; }
        }, ct);
    }
}
