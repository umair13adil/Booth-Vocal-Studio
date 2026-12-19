using System.Diagnostics;
using Booth.Core;
using Booth.Core.Audio;
using Booth.Core.Engine;
using Booth.Core.FLStudio;
using Booth.Core.Model;
using Booth.Core.Music;

// Checks Booth's FL Studio engine against the FL Studio on this PC.
//   templates                 dump every FL template: version, PPQ, playlist item size, channels
//   e2e <out> [genres...]     build an 8-bar song per genre, render it with FL64 /R, and measure it
//   flp <file.flp>            dump one project

var install = new FlStudioInstall();
var cmd = args.Length > 0 ? args[0] : "templates";
switch (cmd)
{
    case "templates": Templates(); break;
    case "flp": Dump(args[1], FlpProject.Load(args[1])); break;
    case "e2e": await EndToEnd(args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "booth-e2e"), args.Skip(2).ToArray()); break;
    default: Console.WriteLine("usage: templates | flp <file> | e2e <out> [genres]"); break;
}

void Templates()
{
    Console.WriteLine($"FL64: {install.FindExe() ?? "not found"}");
    if (install.FindExe() is { } exe) Console.WriteLine($"Version: {FileVersionInfo.GetVersionInfo(exe).FileVersion}");
    foreach (var t in install.Templates())
    {
        Console.WriteLine();
        Console.WriteLine($"== {t.Group}/{t.Name}");
        try { Dump(t.Path, FlpProject.Load(t.Path)); }
        catch (Exception e) { Console.WriteLine($"   PARSE FAILED: {e.Message}"); }
    }
}

void Dump(string path, FlpProject p)
{
    string items;
    try { items = $"{p.ItemSize()} B/item, {p.Clips().Count} clips"; }
    catch (Exception e) { items = "no playlist (" + e.Message + ")"; }
    Console.WriteLine($"   FL {p.VersionString} · PPQ {p.Ppq} · {p.TempoBpm:0.##} BPM · {items} · patterns {p.PatternIds().Count}");
    foreach (var c in p.Channels())
        Console.WriteLine($"   [{c.Id,2}] {c.Label,-24} plugin={c.Plugin,-18} {(c.Sample.Length > 0 ? "sample=" + Path.GetFileName(c.Sample) : "")}");
}

async Task EndToEnd(string root, string[] genreArgs)
{
    var genres = genreArgs.Length > 0 ? genreArgs.Select(Enum.Parse<Genre>).ToArray() : [Genre.Lofi, Genre.Rnb, Genre.Afrobeats];
    Directory.CreateDirectory(root);
    var engine = new FlStudioEngine(install, new FlKit());
    var check = await engine.CheckAsync();
    Console.WriteLine($"Engine check: {check.Ready} · {check.Message}\n  " + string.Join("\n  ", check.Details));
    foreach (var genre in genres)
    {
        Console.WriteLine($"\n######## {genre}");
        var producer = new Producer(engine, root);
        var key = new MusicalKey(9, true);   // A minor
        var bpm = genre.DefaultBpm();
        var arrangement = Arrangement.For(genre, key, bpm) with
        {
            Sections = [new Section("Verse", 1, 4, SectionKind.Verse), new Section("Chorus", 5, 4, SectionKind.Chorus)],
            Strings = true,
        };
        var name = $"e2e-{genre.ToString().ToLowerInvariant()}";
        var song = new Song
        {
            Title = $"E2E {genre}", Folder = Path.Combine(root, name), SessionName = name,
            Arrangement = arrangement, Vocal = VocalSound.Preset("Clean"),
        };
        Directory.CreateDirectory(song.Folder);
        song.Lanes.Add(new Lane { Role = LaneRole.Vocal, Sound = "Mic take" });
        song.Lanes.Add(new Lane { Role = LaneRole.Click, Sound = "Click", LevelDb = -8, Muted = true });
        song.Lanes.Add(new Lane { Role = LaneRole.Keys, Sound = genre.KeysSound(), LevelDb = -6 });
        song.Lanes.Add(new Lane { Role = LaneRole.Bass, Sound = "Warm sub", LevelDb = -7 });
        song.Lanes.Add(new Lane { Role = LaneRole.Drums, Sound = arrangement.Kit.Name(), LevelDb = -5 });
        song.Lanes.Add(new Lane { Role = LaneRole.Pad, Sound = "Soft strings", LevelDb = -12 });

        // An 8-bar "vocal": a 330 Hz tone that sings only in bars 3-6, so its contribution is easy to find.
        var songSeconds = arrangement.TotalBars * arrangement.BarSeconds;
        const int sr = 44100;
        var len = (int)(songSeconds * sr);
        var mono = new float[len];
        for (var i = 0; i < len; i++)
        {
            var t = (double)i / sr;
            var bar = t / arrangement.BarSeconds;
            mono[i] = bar is >= 2 and < 6 ? (float)(0.4 * Math.Sin(2 * Math.PI * 330 * t)) : 0f;
        }
        var takeFile = producer.NextTakeFile(song);
        WavFile.Write(takeFile, new AudioBuffer(sr, [mono, (float[])mono.Clone()]), 24);
        producer.AddTake(song, takeFile, "sine");

        var full = producer.Mix(song);
        Console.WriteLine($"Song: {arrangement.TotalBars} bars @ {arrangement.ExactBpm} BPM = {songSeconds:0.00} s; kit {arrangement.Kit}; vocal {full.VocalFile}");

        // Full mix
        var res = await RenderAndMeasure(engine, song, full, Path.Combine(song.Folder, "full.wav"), songSeconds, verbose: true);
        // Each part alone
        foreach (var role in new[] { LaneRole.Keys, LaneRole.Bass, LaneRole.Drums, LaneRole.Pad })
        {
            var solo = full with
            {
                VocalMuted = true,
                Lanes = full.Lanes.Select(l => l with { Muted = l.Role != role }).ToList(),
            };
            await RenderAndMeasure(engine, song, solo, Path.Combine(song.Folder, $"solo-{role}.wav"), songSeconds, verbose: false, label: role.ToString());
        }
        var vocalOnly = full with { Lanes = full.Lanes.Select(l => l with { Muted = true }).ToList() };
        await RenderAndMeasure(engine, song, vocalOnly, Path.Combine(song.Folder, "solo-Vocal.wav"), songSeconds, verbose: false, label: "Vocal");
        // leave the full mix as the song's project, for opening in FL Studio
        await engine.SyncAsync(song, full, new StepLog());
    }
}

async Task<bool> RenderAndMeasure(FlStudioEngine engine, Song song, SongMix mix, string output, double expectSeconds, bool verbose, string label = "Full")
{
    var log = new StepLog();
    if (verbose) log.Added += s => Console.WriteLine($"  · {s.Tool}: {s.Detail}");
    var flp = await engine.SyncAsync(song, mix, log);
    var sw = Stopwatch.StartNew();
    try
    {
        await engine.RenderAsync(song, output, log);
    }
    catch (Exception e)
    {
        Console.WriteLine($"  {label,-6} RENDER FAILED after {sw.Elapsed.TotalSeconds:0.0}s: {e.Message}");
        return false;
    }
    var buf = WavFile.Read(output);
    var m = buf.Mono();
    double Rms(int a, int b) { double s = 0; for (var i = a; i < b; i++) s += m[i] * m[i]; return b > a ? Math.Sqrt(s / (b - a)) : 0; }
    static string Db(double r) => r <= 1e-9 ? "-inf" : $"{20 * Math.Log10(r):0.0}";
    var bars = (int)Math.Ceiling(buf.Seconds / song.Arrangement.BarSeconds);
    var perBar = Enumerable.Range(0, bars).Select(b =>
    {
        var a = (int)(b * song.Arrangement.BarSeconds * buf.SampleRate);
        var e = Math.Min(m.Length, (int)((b + 1) * song.Arrangement.BarSeconds * buf.SampleRate));
        return Db(Rms(a, e));
    });
    Console.WriteLine($"  {label,-6} {sw.Elapsed.TotalSeconds,5:0.0}s render · {new FileInfo(output).Length / 1024,6} KB · {buf.Seconds:0.00}s (expect {expectSeconds:0.00}+tail) · {buf.SampleRate} Hz · peak {Db(buf.Peak())} dBFS · RMS {Db(Rms(0, m.Length))} dB · per bar [{string.Join(" ", perBar)}]");
    return true;
}
