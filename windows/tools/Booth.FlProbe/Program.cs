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
//   jam <out> [vocal.wav]     a simulated live jam (synthetic singer, or a vocal file): renders what the live band
//                             played to band.wav, then keeps 8 bars as a song through FL Studio

var install = new FlStudioInstall();
var cmd = args.Length > 0 ? args[0] : "templates";
switch (cmd)
{
    case "templates": Templates(); break;
    case "flp": Dump(args[1], FlpProject.Load(args[1])); break;
    case "e2e": await EndToEnd(args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "booth-e2e"), args.Skip(2).ToArray()); break;
    case "jam": await Jam(args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "booth-jam"), args.Length > 2 ? args[2] : null); break;
    default: Console.WriteLine("usage: templates | flp <file> | e2e <out> [genres] | jam <out> [vocal.wav]"); break;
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

async Task Jam(string root, string? vocal)
{
    Directory.CreateDirectory(root);
    var setup = new Booth.Core.Jam.JamSetup { Genre = Genre.Lofi, Bpm = 90 };
    if (vocal is null)
    {
        // a synthetic singer: A minor arpeggios, quiet for 4 bars, louder for 4, silent for 2, back for 6
        vocal = Path.Combine(root, "singer.wav");
        const int rate = 48000;
        var bar = setup.BarSeconds;
        double[] notes = [57, 60, 64, 60, 57, 64, 62, 60];
        var x = new float[(int)(16 * bar * rate)];
        for (var i = 0; i < x.Length; i++)
        {
            var t = (double)i / rate;
            var b = (int)(t / bar);
            var amp = b < 4 ? 0.12 : b < 8 ? 0.45 : b < 10 ? 0 : 0.2;
            var f = 440 * Math.Pow(2, (notes[(int)(t / (bar / 2)) % notes.Length] - 69) / 12);
            x[i] = (float)(amp * (Math.Sin(2 * Math.PI * f * t) + 0.3 * Math.Sin(4 * Math.PI * f * t)));
        }
        WavFile.Write(vocal, new AudioBuffer(rate, [x]), 24);
    }
    var take = Booth.Core.Jam.JamSimulator.Take(vocal, setup);
    foreach (var b in take.Bars)
        Console.WriteLine($"bar {b.Bar,2} {b.Phase,-9} energy {b.Energy} {(b.Chord is { } c && b.Key is { } k ? c.NameIn(k) : "-"),-6} sung {b.Sung.Voiced:0.00} in key {b.Sung.InKey:0.00}");

    // what the live band sounds like, played against the singer's frames
    var band = new Booth.Core.Jam.JamBand(setup, 48000);
    var voice = WavFile.Read(vocal);
    var vx = voice.Mono();
    var lead = (int)(Booth.Core.Jam.JamBand.LeadIn * 48000);
    var audio = new float[lead + (int)(take.Bars.Count * setup.BarSeconds * 48000)];
    var win = new float[1024];
    for (var i = 0; i < audio.Length; i += 480)
    {
        // the singer as the band hears them, a reading every 40 ms
        var at = (int)((long)(i - lead) * voice.SampleRate / 48000);
        if (i % 1920 == 0 && at >= 0 && at + win.Length <= vx.Length)
        {
            Array.Copy(vx, at, win, 0, win.Length);
            var rms = Math.Sqrt(win.Sum(v => (double)v * v) / win.Length);
            var hz = rms > 0.01 ? PitchDetector.Frequency(win, voice.SampleRate) : null;
            band.Hear(new Booth.Core.Jam.JamFrame(hz is { } f ? 69 + 12 * Math.Log2(f / 440) : null, rms));
        }
        band.Render(audio, i, Math.Min(480, audio.Length - i));
    }
    // band plus singer, so you can hear them together
    var mix = new float[audio.Length];
    for (var i = 0; i < mix.Length; i++)
    {
        var at = (long)(i - lead) * voice.SampleRate / 48000;
        mix[i] = 0.8f * audio[i] + (at >= 0 && at < vx.Length ? 0.6f * vx[at] : 0);
    }
    WavFile.Write(Path.Combine(root, "band.wav"), new AudioBuffer(48000, [mix]), 24);
    // the band plans one bar ahead, so it has decided one bar past the end
    Console.WriteLine("Live band: " + string.Join(" ", band.Bars.Take(take.Bars.Count).Select(b => b.Chord is { } c && b.Key is { } k ? $"{c.NameIn(k)}({b.Energy})" : "-")));
    Console.WriteLine($"band.wav: peak {audio.Max(MathF.Abs):0.00}");

    var engine = new FlStudioEngine(install, new FlKit());
    var check = await engine.CheckAsync();
    Console.WriteLine($"Engine check: {check.Ready} · {check.Message}");
    if (!check.Ready) return;
    var producer = new Producer(engine, root);
    var len = Math.Min(8, take.Bars.Count);
    var start = Booth.Core.Jam.JamReview.BestWindow(take.Bars, len);
    var sw = Stopwatch.StartNew();
    var song = await producer.KeepJamAsync(take, start, len, "Probe jam");
    Console.WriteLine($"Kept bars {start}-{start + len - 1} in {sw.Elapsed.TotalSeconds:0.0} s: {song.Arrangement.Key.LongName}, sections {string.Join(", ", song.Arrangement.Sections.Select(x => $"{x.Name}x{x.Bars}"))}");
    foreach (var l in producer.Log.Steps) Console.WriteLine($"  {l.Tool} · {l.Detail}");
    if (song.Versions.LastOrDefault()?.Preview is { } prev && File.Exists(prev))
    {
        var r = WavFile.Read(prev);
        Console.WriteLine($"Preview {prev}: {r.Seconds:0.0} s, peak {r.Peak():0.00}");
    }
}
