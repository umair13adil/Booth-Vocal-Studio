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
            Vocal = VocalSound.Preset("Clean"),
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

    /// The beat's tempo, or null when it has no steady one.
    public static double? HearTempo(Song song) =>
        song.BackingFile is { } b && File.Exists(b) && VocalAnalyzer.Analyze(b).Tempos is [var best, ..] ? best.Bpm : null;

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

    string QuickMixFile(Song song) => Path.Combine(BoothFolder(song), "Quick",
        $"mix {MixWindow.Hash($"{song.SoundKey()}|{song.CurrentTake?.Number}|{song.CurrentTake?.Nudge}|{song.MasterStyle}")}.wav");

    /// Beat and vocal mixed and mastered (peaks at -1 dB). This is what the singer hears in the mix check, and the export is
    /// the same file. Mixes the song as it is when this is called: the singer may go on moving sliders meanwhile.
    public async Task<string> QuickMixAsync(Song song, CancellationToken ct = default)
    {
        if (song.CurrentTake is null) throw new InvalidOperationException("Record a take first.");
        if (song.BackingFile is not { } beat || !File.Exists(beat)) throw new InvalidOperationException("Booth can't find this song's beat. Start a new song with it.");
        var output = QuickMixFile(song);
        if (File.Exists(output)) return output;
        var now = song.Clone();
        await Task.Run(async () =>
        {
            LineUp(now.CurrentTake!);
            var mix = Mix(now);
            if (mix.VocalFile is null) throw new InvalidOperationException("Booth can't find this take's recording. Pick another take or record it again.");
            await Engine.SyncAsync(now, mix, Log, ct);
            var raw = Path.Combine(BoothFolder(now), "Quick", "mixdown.wav");
            await Engine.RenderAsync(now, raw, Log, ct);
            // Written under another name first, so a half-written mix is never taken for a finished one.
            var tmp = output + ".tmp";
            WavFile.Write(tmp, Mastering.Process(WavFile.Read(raw), now.MasterStyle ?? "gentle"), 24);
            File.Move(tmp, output, overwrite: true);
            Tidy(Path.GetDirectoryName(output)!, output);
            Tidy(Path.GetDirectoryName(mix.VocalFile)!, mix.VocalFile);
        }, ct);
        if (song.Takes.FirstOrDefault(t => t.Number == now.CurrentTake!.Number) is { } take) take.LinedUp = now.CurrentTake!.LinedUp;
        return output;
    }

    /// Every slider move makes files as long as the song: only the ones in use are kept, and one that is still playing until next time.
    static void Tidy(string folder, string keep)
    {
        foreach (var f in Directory.EnumerateFiles(folder).Where(f => !string.Equals(Path.GetFullPath(f), Path.GetFullPath(keep), StringComparison.OrdinalIgnoreCase)).ToList())
            try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// Saves the mastered song in the song's Exports folder. Earlier exports stay.
    public async Task<string> QuickExportAsync(Song song, CancellationToken ct = default)
    {
        var mix = await QuickMixAsync(song, ct);
        var folder = Path.Combine(song.Folder, "Exports");
        Directory.CreateDirectory(folder);
        var name = Library.FileName(song.Title);
        var output = Path.Combine(folder, $"{name}.wav");
        for (var n = 2; File.Exists(output); n++) output = Path.Combine(folder, $"{name} {n}.wav");
        await Task.Run(() => File.Copy(mix, output), ct);
        song.Mastered = true;
        Library.Save(song);
        Log.Step("export", Path.GetFileName(output));
        return output;
    }
}
