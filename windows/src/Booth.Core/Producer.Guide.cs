using Booth.Core.Audio;
using Booth.Core.Engine;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core;

/// The guided, vocal-first session (port of Guide.swift): the singer brings a voice first, and Booth's roles
/// take turns (audio specialist, mix engineer, producer, composer, master engineer), each offering options
/// to preview before the singer keeps one or skips.
public sealed partial class Producer
{
    readonly Dictionary<Guid, VocalAnalysis> analyses = [];

    /// Start screen → a quiet booth: just a vocal lane (and a backing lane when singing over a song). No click yet.
    public Song StartGuided(string title, string vibe, Genre genre, GuideSource source, bool fresh = false)
    {
        Directory.CreateDirectory(LibraryRoot);
        var mode = source switch { GuideSource.File => "file", GuideSource.OverSong => "overSong", _ => "raw" };
        var (songTitle, auto) = NameFor(title, () => SongNamer.Provisional(mode, vibe, genre, null));
        var name = Library.Slug(songTitle, LibraryRoot);
        var arrangement = Arrangement.For(genre, new MusicalKey(9, true), 120) with
        {
            Sections = [new Section("Take", 1, 64, SectionKind.Verse)],
        };
        var song = new Song
        {
            Title = songTitle,
            AutoNamed = auto,
            Vibe = vibe,
            StartedAs = mode,
            StartedFresh = fresh,
            Folder = Path.Combine(LibraryRoot, name),
            SessionName = name,
            Engine = Engine.Id,
            Arrangement = arrangement,
            Vocal = VocalSound.Preset("Clean"),
            Guide = new GuideState { Source = source },
            VocalCleanup = "raw",
        };
        if (source == GuideSource.OverSong)
            song.Lanes.Add(new Lane { Role = LaneRole.Backing, Sound = "Your backing track", LevelDb = -3 });
        song.Lanes.Add(new Lane { Role = LaneRole.Vocal, Sound = source == GuideSource.File ? "Your vocal file" : "Mic take" });
        Directory.CreateDirectory(song.Folder);
        Library.Save(song);
        Log.Step("session_new", $"{name} · no click yet");
        return song;
    }

    /// Copies the song to sing over into the song folder (as WAV).
    public void SetBacking(Song song, string wav, string? original = null)
    {
        var dir = Path.Combine(song.Folder, "Backing");
        Directory.CreateDirectory(dir);
        var dst = Path.Combine(dir, Path.GetFileNameWithoutExtension(wav) + ".wav");
        if (!string.Equals(Path.GetFullPath(wav), Path.GetFullPath(dst), StringComparison.OrdinalIgnoreCase)) File.Copy(wav, dst, overwrite: true);
        song.BackingFile = dst;
        if (song.Guide is { } g) g.BackingFile = dst;
        Log.Step("track_import_audio", $"Backing · {Path.GetFileName(dst)}");
        ImproveName(song, SongNamer.FromBacking(original ?? wav));
        Library.Save(song);
    }

    // ---------- capture ----------

    /// Listens to the take: where the singing is, the tempo, the key and how in tune it is.
    public Task FinishCaptureAsync(Song song, CancellationToken ct = default) => Task.Run(() =>
    {
        if (song.Guide is not { } g) return;
        var take = song.CurrentTake?.File ?? throw new InvalidOperationException("Record or bring in a vocal first.");
        var a = VocalAnalyzer.Analyze(take);
        // Over a song, the backing track has the steadier beat, and its harmony decides the key.
        if (g.BackingFile is { } b && File.Exists(b))
        {
            var beat = VocalAnalyzer.Analyze(b);
            if (beat.Tempos.Count > 0) a = a with { Tempos = beat.Tempos };
            if (beat.Keys.Count > 0) a = a with { Keys = beat.Keys };
            g.BackingSeconds = beat.Duration;
        }
        analyses[song.Id] = a;
        g.Analysis = a;
        var first = g.Mark(GuideStep.Capture) != GuideMark.Accepted;
        // Coming back with a different take: its timing and notes are new, so the tempo and chords are worked
        // out again. Everything else the singer kept (cleanup, sound, band, mix) stays.
        var newTake = !first && !string.Equals(g.VocalFile, take, StringComparison.OrdinalIgnoreCase);
        if (newTake)
            foreach (var st in new[] { GuideStep.Tempo, GuideStep.Chords })
            {
                g.Marks[st] = GuideMark.Todo;
                g.Applied.Remove(st);
            }
        g.VocalFile = take;
        g.Finding = $"I heard {a.Summary} About {a.InTune}% of your notes land on the key.";
        g.Marks[GuideStep.Capture] = GuideMark.Accepted;
        g.Step = g.Mark(GuideStep.Cleanup) == GuideMark.Todo ? GuideStep.Cleanup : NextStep(song, GuideStep.Capture);
        if (a.Keys.Count > 0 && (first || newTake)) song.Arrangement = song.Arrangement with { Key = a.Keys[0].Key };
        // Sung raw with no name: "Voice sketch" becomes "Voice sketch in D minor" once Booth knows the key.
        if (g.Source == GuideSource.Raw && song.Title.StartsWith("Voice sketch") && a.Keys.Count > 0)
            ImproveName(song, $"Voice sketch in {a.Keys[0].Key.LongName}");
        foreach (var t in song.Takes) t.InKey ??= a.InTune;
        Log.Step("analyse", a.Summary);
        Library.Save(song);
    }, ct);

    /// The analysis with its pitch frames (measured again after a restart, since pitch isn't saved).
    VocalAnalysis? Analysis(Song song)
    {
        if (analyses.TryGetValue(song.Id, out var a)) return a;
        var g = song.Guide;
        if (g?.Analysis is null || g.VocalFile is not { } f || !File.Exists(f)) return g?.Analysis;
        var fresh = VocalAnalyzer.Analyze(f);
        a = g.Analysis with { Pitch = fresh.Pitch, Energy = fresh.Energy, Onset = fresh.Onset, FrameSeconds = fresh.FrameSeconds };
        analyses[song.Id] = a;
        return a;
    }

    // ---------- options per step ----------

    public List<GuideOption> GuideOptions(Song song, GuideStep step) =>
        song.Guide is null ? StockOptions(song, step) : Personal(song, step, StockOptions(song, step));

    /// What Booth offers anyone, before it knows the singer.
    List<GuideOption> StockOptions(Song song, GuideStep step)
    {
        var a = song.Guide?.Analysis;
        var arr = song.Arrangement;
        switch (step)
        {
            case GuideStep.Cleanup:
            {
                var quiet = (a?.Peak ?? 1) < 0.3;
                return
                [
                    new("raw", "Keep it raw", "Exactly as you sang it."),
                    new("level", "Even out the level", quiet ? "Your take is quiet. I'd bring it up to a healthy level." : "Brings the whole take to a healthy level.", quiet),
                    new("rumble", "Level + cut the rumble", "Also filters out low hum and mic thumps below 90 Hz.", !quiet),
                ];
            }
            case GuideStep.Sound:
            {
                var pick = arr.Genre.Recipe().Vocal;
                return VocalSound.Presets.Select(p => new GuideOption(p.Name, p.Name, VocalSoundInfo.Blurb(p.Name), p.Name == pick))
                    .Append(new GuideOption("dry", "No effects", "Your dry voice, nothing added.")).ToList();
            }
            case GuideStep.Tempo:
            {
                var o = new List<GuideOption>();
                var tempos = a?.Tempos ?? [];
                for (var i = 0; i < tempos.Count; i++)
                {
                    var t = tempos[i];
                    if (i > 0 && t.Confidence <= 0.08) continue;
                    o.Add(new($"t:{t.Bpm.ToString(System.Globalization.CultureInfo.InvariantCulture)}", $"{Math.Round(t.Bpm)} BPM",
                        i == 0 ? "Best match for how you phrase. Listen with the click." : $"Another feel that fits ({(int)(t.Confidence * 100)}% as strong).", i == 0));
                }
                if (tempos.Count > 0)
                {
                    var best = tempos[0].Bpm;
                    bool Has(double bpm) => o.Any(x => Math.Abs(BpmOf(x.Id) - bpm) < 3);
                    if (best < 80 && !Has(best * 2)) o.Add(new(Id(best * 2), $"{Math.Round(best * 2)} BPM", "Double time: twice as many beats."));
                    if (best > 130 && !Has(best / 2)) o.Add(new(Id(best / 2), $"{Math.Round(best / 2)} BPM", "Half time: a slower, wider feel."));
                }
                if (o.Count == 0)
                    o.Add(new(Id(arr.Genre.DefaultBpm()), $"{arr.Genre.DefaultBpm()} BPM",
                        $"I couldn't hear a steady beat, so this is a {arr.Genre.Title().ToLowerInvariant()} default.", true));
                return o;
            }
            case GuideStep.Chords:
            {
                if (a is null || a.Keys.Count == 0) return [];
                var first = a.Keys[0].Key;
                var combos = new List<(MusicalKey, ChordFinder.Style, bool)>
                {
                    (first, ChordFinder.Style.Follow, true), (first, ChordFinder.Style.Simple, false), (first, ChordFinder.Style.Rich, false),
                };
                if (a.Keys.Count > 1) combos.Add((a.Keys[1].Key, ChordFinder.Style.Follow, false));
                return combos.Select(c =>
                {
                    var (k, style, pick) = c;
                    var names = CompactNames(SuggestedChords(song, k, style), k);
                    var label = style switch
                    {
                        ChordFinder.Style.Follow => k == first ? "Follows your melody" : $"Follows your melody in {k.LongName}",
                        ChordFinder.Style.Simple => "Simple and open",
                        _ => "Richer, with 7ths",
                    };
                    return new GuideOption($"c:{k.Root}:{(k.Minor ? 1 : 0)}:{style.ToString().ToLowerInvariant()}", label, $"{k.LongName} · {names}", pick);
                }).ToList();
            }
            case GuideStep.Band:
            {
                var o = new List<GuideOption> { new("keys", "Just keys", "Piano chords under your voice. Nothing else.") };
                // The song's own style first, then the singer's usual one, then the ones close to it.
                var usual = TasteFor(song).Genre?.Value ?? arr.Genre;
                foreach (var g in new[] { arr.Genre, usual }.Concat(arr.Genre.Recipe().Neighbours).Concat(GenreInfo.All).Distinct())
                    o.Add(new($"g:{g}", $"{g.Title()} band",
                        $"{g.KeysSound()}, bass and a {g.DefaultKit().Name().ToLowerInvariant()} ({g.DefaultDrums().Title().ToLowerInvariant()}).", g == arr.Genre));
                o.Add(new("full", "Full band + strings", "Your genre's band with a string pad on the choruses."));
                return o;
            }
            case GuideStep.Mix:
                return
                [
                    new("forward", "Vocal up front", "Your voice clearly on top, band a step back.", true),
                    new("balanced", "Balanced", "Voice and band at equal weight."),
                    new("tucked", "Tucked in", "Voice sits inside the band, like a lo-fi record."),
                ];
            case GuideStep.Master:
                return
                [
                    new("gentle", "Gentle polish", "Light glue, peaks at −1 dB. Keeps your dynamics.", true),
                    new("loud", "Loud and punchy", "Firmer compression for streaming playlists."),
                    new("warm", "Soft and warm", "Barely touched, a little quieter, very natural."),
                ];
            default:
                return [];
        }
    }

    static string Id(double bpm) => "t:" + bpm.ToString(System.Globalization.CultureInfo.InvariantCulture);
    static double BpmOf(string id) =>
        double.TryParse(id.AsSpan(2), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0;

    internal static string CompactNames(List<Chord> chords, MusicalKey key)
    {
        var names = new List<string>();
        foreach (var c in chords.Take(48))
        {
            var n = c.NameIn(key);
            if (names.Count == 0 || names[^1] != n) names.Add(n);
            if (names.Count == 6) break;
        }
        return string.Join(" → ", names);
    }

    /// Chords per bar from the sung melody; bar i starts at i*bar - vocal offset in the take file.
    public List<Chord> SuggestedChords(Song song, MusicalKey key, ChordFinder.Style style)
    {
        if (Analysis(song) is not { Pitch.Length: > 0 } a) return [];
        var bar = song.Arrangement.BarSeconds;
        var offset = song.VocalOffsetSeconds;
        var profiles = ChordFinder.BarProfiles(a, song.Arrangement.TotalBars, i => i * bar - offset, bar);
        return ChordFinder.Chords(profiles, key, style);
    }

    // ---------- the beat grid ----------

    /// Sets the tempo and slides the take so a sung beat lands on a bar line, with at least one bar of lead-in.
    public void AlignTake(Song song, double bpm)
    {
        if (song.Guide is not { } g || (Analysis(song) ?? g.Analysis) is not { } a) return;
        var guess = a.Tempos.OrderBy(t => Math.Abs(t.Bpm - bpm)).FirstOrDefault();
        var beat = 60 / bpm;
        var barLen = 4 * beat;
        var phase = guess?.FirstBeat ?? a.VoiceStart;
        if (guess is not null && Math.Abs(guess.Bpm - bpm) / bpm > 0.05) phase = a.VoiceStart;   // half/double time: anchor on the voice
        var k = Math.Round((a.VoiceStart - phase) / beat);
        var firstBeat = Math.Max(0, phase + k * beat);
        // A free vocal gets at least one bar of lead-in; over a backing track the song stays where it is.
        var minBars = g.Source == GuideSource.OverSong ? 0 : 1;
        var target = barLen * Math.Max(minBars, Math.Ceiling(firstBeat / barLen));
        var newStart = target - firstBeat;
        song.VocalOffsetSeconds = newStart;
        var lead = Math.Max(1, (int)Math.Round(target / barLen));
        g.LeadBars = lead;
        var end = Math.Max(a.VoiceEnd, g.BackingSeconds ?? 0);
        var lastSung = (int)Math.Ceiling((newStart + end) / barLen);
        song.Arrangement = song.Arrangement with
        {
            Tempo = bpm, Bpm = (int)Math.Round(bpm), Sections = VocalForm.Sections(lead, Math.Max(lead + 1, lastSung)),
        };
        Log.Step("session_set_tempo", $"{bpm:0.0} BPM");
        Log.Step("region_move", "Vocal · first sung beat on a bar line");
        EnsureLane(song, LaneRole.Click, "Click", -8);
    }

    static Lane EnsureLane(Song song, LaneRole role, string sound, double level)
    {
        if (song.LaneFor(role) is { } l) return l;
        var lane = new Lane { Role = role, Sound = sound, LevelDb = level };
        song.Lanes.Add(lane);
        return lane;
    }

    static void SetMute(Song song, LaneRole role, bool muted)
    {
        if (song.LaneFor(role) is { } l) l.Muted = muted;
    }

    // ---------- apply an option ----------

    public void GuideApply(Song song, GuideStep step, string option)
    {
        if (song.Guide is not { } g) return;
        switch (step)
        {
            case GuideStep.Cleanup:
                song.VocalCleanup = option;
                Log.Step("region_normalize", option == "raw" ? "Vocal · as sung" : option == "level" ? "Vocal · −3 dB peak" : "Vocal · −3 dB peak, rumble filter at 90 Hz");
                break;
            case GuideStep.Sound:
                if (option == "dry") song.VocalEffects = false;
                else { song.Vocal = UsualSound(option) ?? VocalSound.Preset(option); song.VocalEffects = true; }
                Log.Step("vocal_chain", option == "dry" ? "Vocal effects off (dry)" : song.Vocal.Name);
                break;
            case GuideStep.Tempo:
                AlignTake(song, BpmOf(option));
                // Chords were picked bar by bar on the old grid: pick them again on the new one, same style.
                if (g.Applied.TryGetValue(GuideStep.Chords, out var chords) && chords.StartsWith("c:"))
                    GuideApply(song, GuideStep.Chords, chords);
                SetMute(song, LaneRole.Click, false);
                break;
            case GuideStep.Chords:
            {
                var parts = option.Split(':');
                if (parts.Length != 4 || !int.TryParse(parts[1], out var root) || !Enum.TryParse<ChordFinder.Style>(parts[3], true, out var style)) return;
                var key = new MusicalKey(root, parts[2] == "1");
                song.Arrangement = song.Arrangement with { Key = key, CustomChords = SuggestedChords(song, key, style) };
                EnsureLane(song, LaneRole.Keys, song.Arrangement.Genre.KeysSound(), -6);
                SetMute(song, LaneRole.Keys, false);
                SetMute(song, LaneRole.Click, true);
                Log.Step("midi_note_import", $"Keys · chords in {key.LongName}");
                break;
            }
            case GuideStep.Band:
            {
                var a = song.Arrangement;
                if (option.StartsWith("g:") && Enum.TryParse<Genre>(option[2..], out var genre))
                {
                    var own = Arrangement.For(genre, a.Key, a.Bpm);
                    // Another style brings its own timing; the same one keeps what the singer set.
                    if (genre != a.Genre) a = a with { Swing = own.Swing, Feel = own.Feel };
                    a = a with { Genre = genre, DrumStyle = own.DrumStyle, Kit = own.Kit, Strings = false };
                }
                else if (option == "full") a = a with { Strings = true };
                else if (option == "keys") a = a with { Strings = false };
                song.Arrangement = a;
                var band = option != "keys";
                if (band)
                {
                    EnsureLane(song, LaneRole.Bass, "Warm sub", -7);
                    EnsureLane(song, LaneRole.Drums, a.Kit.Name(), -5).Sound = a.Kit.Name();
                }
                var keys = EnsureLane(song, LaneRole.Keys, a.Genre.KeysSound(), -6);
                if (keys.PluginId is null) keys.Sound = a.Genre.KeysSound();   // an instrument the singer picked stays
                if (a.Strings) EnsureLane(song, LaneRole.Pad, "Soft strings", -12);
                SetMute(song, LaneRole.Bass, !band);
                SetMute(song, LaneRole.Drums, !band);
                SetMute(song, LaneRole.Pad, !a.Strings);
                SetMute(song, LaneRole.Keys, false);
                SetMute(song, LaneRole.Click, true);
                Log.Step("midi_note_import", band ? $"Band · {a.Genre.Title()}{(a.Strings ? " + strings" : "")}" : "Band · just keys");
                break;
            }
            case GuideStep.Mix:
            {
                var levels = option switch
                {
                    "balanced" => new Dictionary<LaneRole, double> { [LaneRole.Vocal] = 0, [LaneRole.Keys] = -6, [LaneRole.Bass] = -7, [LaneRole.Drums] = -5, [LaneRole.Pad] = -12, [LaneRole.Backing] = -3 },
                    "tucked" => new() { [LaneRole.Vocal] = -3, [LaneRole.Keys] = -5, [LaneRole.Bass] = -6, [LaneRole.Drums] = -6, [LaneRole.Pad] = -11, [LaneRole.Backing] = -2 },
                    _ => new() { [LaneRole.Vocal] = 1, [LaneRole.Keys] = -8, [LaneRole.Bass] = -9, [LaneRole.Drums] = -7, [LaneRole.Pad] = -14, [LaneRole.Backing] = -5 },
                };
                foreach (var (role, db) in levels) SetLevel(song, role, db);
                Log.Step("track_set_fader", $"Mix · {option}");
                break;
            }
            case GuideStep.Master:
                song.MasterStyle = option;
                Log.Step("master", Mastering.Title(option));
                break;
        }
        g.Applied[step] = option;
        Library.Save(song);
    }

    void GuideSkipDefault(Song song, GuideStep step)
    {
        switch (step)
        {
            case GuideStep.Cleanup: GuideApply(song, step, "raw"); break;
            case GuideStep.Sound: GuideApply(song, step, "dry"); break;
            case GuideStep.Chords: SetMute(song, LaneRole.Keys, true); break;
            case GuideStep.Band:
                foreach (var r in new[] { LaneRole.Bass, LaneRole.Drums, LaneRole.Pad }) SetMute(song, r, true);
                break;
            case GuideStep.Mix: GuideApply(song, step, "balanced"); break;
            case GuideStep.Master: song.MasterStyle = null; break;
        }
    }

    // ---------- preview, accept, skip ----------

    /// About 22 seconds around where the singing starts.
    (double Start, double Length) PreviewWindow(Song song)
    {
        var a = song.Guide?.Analysis;
        return (Math.Max(0, song.VocalOffsetSeconds + (a?.VoiceStart ?? 0) - 2), 22);
    }

    /// Applies the option and renders a short preview of the song with it. Vocal-only steps (cleanup, sound,
    /// tempo) are rendered by Booth itself in a second; steps with instruments go through the engine, which
    /// renders only the preview's few bars (never the whole song) and reuses a clip it already made.
    public async Task<string> GuidePreviewAsync(Song song, string option, CancellationToken ct = default)
    {
        if (song.Guide is not { } g) throw new InvalidOperationException("No guided session.");
        var step = g.Step;
        GuideApply(song, step, option);
        var folder = Path.Combine(song.Folder, "Booth previews", "guide");
        Directory.CreateDirectory(folder);
        var safe = new string($"{step}-{option}".Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' ? c : '_').ToArray());
        var output = Path.Combine(folder, safe + ".wav");
        var (start, length) = PreviewWindow(song);
        AudioBuffer clip;
        if (step is GuideStep.Cleanup or GuideStep.Sound or GuideStep.Tempo)
        {
            clip = await Task.Run(() => LocalMix(song, start, length, click: step == GuideStep.Tempo), ct);
        }
        else
        {
            if (!Engine.Features.HeadlessRender) throw new InvalidOperationException($"{Engine.DisplayName} can't render previews from Booth.");
            var mix = Mix(song);
            await Engine.SyncAsync(song, mix, Log, ct);
            var part = Path.Combine(folder, "clip.wav");
            await Engine.RenderClipAsync(song, mix, start, length, part, Log, ct);
            clip = WavFile.Read(part);
            if (step == GuideStep.Master) clip = Mastering.Process(clip, option);
            else clip.NormalizePeak(-1);
        }
        WavFile.Write(output, clip, 16);
        Log.Step("session_export", $"preview · {GuideOptions(song, step).FirstOrDefault(o => o.Id == option)?.Title ?? option}");
        Library.Save(song);
        return output;
    }

    static AudioBuffer Slice(AudioBuffer b, double start, double length) => MixWindow.Slice(b, start, length);

    /// The processed vocal (and backing), optionally with a click on the beat grid, mixed by Booth.
    AudioBuffer LocalMix(Song song, double start, double length, bool click)
    {
        var vocalFile = ProcessedVocal(song) ?? throw new InvalidOperationException("Record or bring in a vocal first.");
        var vocal = WavFile.Read(vocalFile);
        var rate = vocal.SampleRate;
        var n = (int)(length * rate);
        var outL = new float[n];
        var outR = new float[n];
        void Add(AudioBuffer src, double at, float gain)
        {
            var srcL = src.Channels[0];
            var srcR = src.Channels.Length > 1 ? src.Channels[1] : srcL;
            for (var i = 0; i < n; i++)
            {
                var t = (start + (double)i / rate - at) * src.SampleRate;
                var j = (int)t;
                if (j < 0 || j >= src.Length) continue;
                outL[i] += srcL[j] * gain;
                outR[i] += srcR[j] * gain;
            }
        }
        Add(vocal, song.VocalOffsetSeconds, 1f);
        if (song.BackingFile is { } b && File.Exists(b) && song.LaneFor(LaneRole.Backing) is not { Muted: true })
            Add(WavFile.Read(b), song.VocalOffsetSeconds, (float)Math.Pow(10, (song.LaneFor(LaneRole.Backing)?.LevelDb ?? -3) / 20));
        if (click)
        {
            var beat = 60 / song.Arrangement.ExactBpm;
            var first = Math.Ceiling(start / beat);
            for (var k = first; k * beat < start + length; k++)
            {
                var at = (int)((k * beat - start) * rate);
                var accent = ((long)k % 4) == 0;
                var f = accent ? 1600.0 : 1000.0;
                for (var i = 0; i < rate * 0.04 && at + i < n; i++)
                {
                    var env = Math.Exp(-i / (rate * 0.008));
                    var v = (float)(Math.Sin(2 * Math.PI * f * i / rate) * env * (accent ? 0.5 : 0.35));
                    outL[at + i] += v;
                    outR[at + i] += v;
                }
            }
        }
        var mix = new AudioBuffer(rate, [outL, outR]);
        mix.NormalizePeak(-1);
        return mix;
    }

    /// "Listen back": the latest take over the guide (click and chords), or on its own when there is no guide.
    public string ListenBack(Song song)
    {
        var take = song.CurrentTake?.File ?? throw new InvalidOperationException("Record a take first.");
        var raw = WavFile.Read(take);
        var guide = GuideFile(song);
        var parts = new List<(AudioBuffer, float)> { (raw, 1f) };
        if (File.Exists(guide)) parts.Add((WavFile.Read(guide), 0.7f));
        if (song.BackingFile is { } b && File.Exists(b)) parts.Add((WavFile.Read(b), 0.6f));
        var rate = raw.SampleRate;
        var n = parts.Max(p => (int)((double)p.Item1.Length / p.Item1.SampleRate * rate));
        var l = new float[n];
        var r = new float[n];
        foreach (var (buf, gain) in parts)
        {
            var cl = buf.Channels[0];
            var cr = buf.Channels.Length > 1 ? buf.Channels[1] : cl;
            for (var i = 0; i < n; i++)
            {
                var j = (int)((double)i / rate * buf.SampleRate);
                if (j >= buf.Length) break;
                l[i] += cl[j] * gain;
                r[i] += cr[j] * gain;
            }
        }
        var mix = new AudioBuffer(rate, [l, r]);
        mix.NormalizePeak(-1);
        var output = Path.Combine(BoothFolder(song), "listen.wav");
        WavFile.Write(output, mix, 16);
        return output;
    }

    /// The chosen take with a vocal sound on it (for the Vocal sound sheet), and where to start listening: the
    /// first line, or the first line with harmonies. `tuning` is the song's own when not given.
    public (string File, double Start) PreviewVocal(Song song, VocalSound sound, VocalTuning? tuning = null)
    {
        var take = song.CurrentTake?.File ?? throw new InvalidOperationException("Record a take first.");
        var (processed, firstHarmony) = ShapeVocal(song, take, sound, tuning ?? song.Tuning, Options(song, 0) with { Effects = true });
        var output = Path.Combine(BoothFolder(song), "Vocal", "preview.wav");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        WavFile.Write(output, processed, 16);
        var start = firstHarmony ?? song.Guide?.Analysis?.VoiceStart ?? 0;
        return (output, Math.Max(0, start - 0.5));
    }

    /// Renders the song as it stands (without saving a version) and returns about 16 seconds of the first chorus.
    public async Task<string> PreviewChorusAsync(Song song, CancellationToken ct = default)
    {
        if (!Engine.Features.HeadlessRender) throw new InvalidOperationException($"{Engine.DisplayName} can't render previews from Booth.");
        var mix = Mix(song);
        await Engine.SyncAsync(song, mix, Log, ct);
        var folder = Path.Combine(song.Folder, "Booth previews");
        Directory.CreateDirectory(folder);
        var a = song.Arrangement;
        var chorus = a.Sections.FirstOrDefault(s => s.Kind == SectionKind.Chorus) ?? a.Sections[0];
        var part = Path.Combine(folder, "audition.wav");
        await Engine.RenderClipAsync(song, mix, (chorus.StartBar - 1) * a.BarSeconds, Math.Min(16, chorus.Bars * a.BarSeconds), part, Log, ct);
        var clip = WavFile.Read(part);
        clip.NormalizePeak(-1);
        var output = Path.Combine(folder, "audition-chorus.wav");
        WavFile.Write(output, clip, 16);
        return output;
    }

    public async Task GuideAcceptAsync(Song song, string option, CancellationToken ct = default)
    {
        if (song.Guide is not { } g) return;
        var step = g.Step;
        if (!g.Applied.TryGetValue(step, out var applied) || applied != option) GuideApply(song, step, option);
        g.Marks[step] = GuideMark.Accepted;
        if (step == GuideStep.Tempo) BringBackGridSteps(g);
        await AfterStepAsync(song, step, ct);
    }

    public async Task GuideSkipAsync(Song song, CancellationToken ct = default)
    {
        if (song.Guide is not { } g || !g.Step.Skippable()) return;
        var step = g.Step;
        GuideSkipDefault(song, step);
        g.Marks[step] = GuideMark.Skipped;
        g.Applied[step] = "skip";
        if (step == GuideStep.Tempo)
        {
            // No grid: no chords or band either; it stays a vocal-only track. These are skipped for the singer
            // (no "skip" of their own), so finding a tempo later brings them back.
            foreach (var st in new[] { GuideStep.Chords, GuideStep.Band, GuideStep.Mix })
            {
                if (st == GuideStep.Mix && g.Source == GuideSource.OverSong) continue;
                GuideSkipDefault(song, st);
                g.Marks[st] = GuideMark.Skipped;
                g.Applied.Remove(st);
            }
        }
        await AfterStepAsync(song, step, ct);
    }

    /// After the singer keeps a tempo, steps that were skipped only because there was no tempo are open again.
    static void BringBackGridSteps(GuideState g)
    {
        foreach (var st in new[] { GuideStep.Chords, GuideStep.Band, GuideStep.Mix })
            if (g.Mark(st) == GuideMark.Skipped && !g.Applied.ContainsKey(st)) g.Marks[st] = GuideMark.Todo;
    }

    // ---------- moving between steps ----------

    /// Whether the singer can open a step now. Every step needs the take; chords and the band need a tempo.
    /// Steps already done can always be opened again to redo them.
    public static bool CanVisit(Song song, GuideStep step)
    {
        if (song.Guide is not { } g) return false;
        if (step == GuideStep.Capture) return true;
        if (g.Mark(GuideStep.Capture) != GuideMark.Accepted) return false;
        if (step is GuideStep.Chords or GuideStep.Band) return g.Mark(GuideStep.Tempo) == GuideMark.Accepted;
        return true;
    }

    /// Opens a step, done or not, in any order. Keeping or skipping it then moves on to the next step that
    /// still needs doing, and Master (which renders the whole song) comes last.
    public bool GuideGoTo(Song song, GuideStep step)
    {
        if (song.Guide is not { } g || !CanVisit(song, step)) return false;
        g.Step = step;
        Library.Save(song);
        return true;
    }

    /// The step after `step` that still needs doing, wrapping round to earlier ones. Master when all are done.
    static GuideStep NextStep(Song song, GuideStep step)
    {
        var g = song.Guide!;
        var all = GuideStepInfo.All;
        for (var i = 1; i < all.Length; i++)
        {
            var st = all[((int)step + i) % all.Length];
            if (st is GuideStep.Capture or GuideStep.Master) continue;
            if (g.Mark(st) == GuideMark.Todo && CanVisit(song, st)) return st;
        }
        return GuideStep.Master;
    }

    async Task AfterStepAsync(Song song, GuideStep step, CancellationToken ct)
    {
        var g = song.Guide!;
        switch (step)
        {
            case GuideStep.Tempo:
                SetMute(song, LaneRole.Click, true);
                if (g.Mark(GuideStep.Tempo) == GuideMark.Accepted)
                    Log.Step("markers_add", string.Join(" · ", song.Arrangement.Sections.Select(s => s.Name)));
                break;
            case GuideStep.Band:
                // No full render here: previews render only a few bars. The whole song is rendered once, at the end.
                song.BandBuilt = g.Mark(GuideStep.Band) == GuideMark.Accepted || song.BandBuilt;
                break;
            case GuideStep.Master:
                await FinishGuideAsync(song, ct);
                return;
        }
        g.Step = NextStep(song, step);
        Library.Save(song);
    }

    /// Every requirement is met (accepted or skipped): commit the finished version and export the track.
    async Task FinishGuideAsync(Song song, CancellationToken ct)
    {
        var g = song.Guide!;
        g.Finished = true;
        if (g.Mark(GuideStep.Tempo) == GuideMark.Skipped && g.Analysis is { } a)
        {
            // No grid: the song is exactly the take.
            var bars = (int)Math.Ceiling((song.VocalOffsetSeconds + Math.Max(a.Duration, g.BackingSeconds ?? 0)) / song.Arrangement.BarSeconds) + 1;
            song.Arrangement = song.Arrangement with { Sections = [new Section("Take", 1, bars, SectionKind.Verse)] };
        }
        song.BandBuilt = true;
        // The only full-length render of the guided session: the version's preview doubles as the mixdown to master.
        var v = await CommitVersionAsync(song, "finished", ct);
        await MasterAsync(song, song.MasterStyle ?? "none", ct, v.Preview);
    }
}
