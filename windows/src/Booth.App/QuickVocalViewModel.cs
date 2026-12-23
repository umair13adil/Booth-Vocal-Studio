using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Media;
using Avalonia.Threading;
using Booth.Core;
using Booth.Core.Audio;
using Booth.Core.Engine;
using Booth.Core.FLStudio;
using Booth.Core.Model;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Booth.App;

public sealed class SpeakerChoice(Speakers v, string t) : Choice<Speakers>(v, t);

public sealed class QuickTake(Take take, bool chosen)
{
    public Take Take { get; } = take;
    public string Label => $"Take {Take.Number}";
    public string Length => BoothColors.Time(Take.Seconds ?? 0);
    public bool Chosen { get; } = chosen;
}

/// Quick Vocal: drop a beat, sing, pick a sound, listen, export, all on one screen. It has its own Producer and engine, so
/// it never needs or touches the studio program, and it asks no AI anything.
public sealed partial class QuickVocalViewModel : ObservableObject
{
    readonly MainViewModel main;
    readonly DispatcherTimer mixTimer;
    string? recordingFile;
    bool filling, wantsMix;
    CancellationTokenSource? preparing;

    Producer Producer => producer is { } p && p.LibraryRoot == main.Settings.LibraryRoot ? p : producer = new Producer(new StandaloneEngine(), main.Settings.LibraryRoot);
    Producer? producer;
    AudioIO Audio => main.Audio;
    public MicPickerViewModel MicPicker => main.MicPicker;

    [ObservableProperty] Song? song;
    [ObservableProperty] string? busy;
    [ObservableProperty] bool recording;
    [ObservableProperty] bool playing;
    [ObservableProperty] double position;
    [ObservableProperty] string? exported;
    [ObservableProperty] bool dragging;
    /// Listening to the voice as it was sung, to compare. What is saved always has the sound on it.
    [ObservableProperty] bool plain;
    /// FL Studio's templates are on this computer, so Booth can make a project for it.
    [ObservableProperty] bool hasFl;

    public ObservableCollection<QuickTake> Takes { get; } = [];
    public ObservableCollection<TextChoice> Presets { get; } = [];
    /// What to hear the mix on.
    public ObservableCollection<SpeakerChoice> Places { get; } =
        [new(Speakers.Full, "Full sound") { IsSelected = true }, new(Speakers.Phone, "Phone"), new(Speakers.Earbuds, "Earbuds"), new(Speakers.Car, "Car")];

    public QuickVocalViewModel(MainViewModel main)
    {
        this.main = main;
        foreach (var p in VocalSound.QuickPresets) Presets.Add(new TextChoice(p.Name, p.Name));
        // Moving a slider while listening: the mix is made again once the slider rests.
        mixTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => { mixTimer!.Stop(); _ = RemixWhilePlaying(); });
        mixTimer.Stop();
        Audio.Stopped += () => Dispatcher.UIThread.Post(OnPlaybackEnded);
        main.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.PositionSeconds) && (Playing || Recording)) Position = Audio.Position.TotalSeconds;
            if (e.PropertyName == nameof(MainViewModel.EngineReady)) RaiseOn();
            if (e.PropertyName == nameof(MainViewModel.MicLevel)) { OnPropertyChanged(nameof(MicLevel)); OnPropertyChanged(nameof(MicBrush)); }
        };
    }

    // ---------- what's on screen ----------

    public string Title => Song?.Title ?? "Quick Vocal";
    public bool HasBeat => Song is not null;
    public bool NoBeat => !HasBeat;
    public bool HasTakes => Song?.Takes.Count > 0;
    public bool IsBusy => Busy is not null;
    public bool CanUse => !IsBusy && !Recording;
    public bool CanRecord => HasBeat && !IsBusy;
    /// Steps 3 to 5 need a take.
    public bool CanShape => HasTakes && !Recording;
    public bool CanMix => HasTakes && CanUse;
    public string BeatName => Song?.BackingFile is { } b ? Path.GetFileNameWithoutExtension(b) : "";
    public string BeatLength => BoothColors.Time(BeatSeconds) + (Song?.BeatKey is { } k ? $" · sounds like {k.LongName}" : "");
    double BeatSeconds { get; set; }
    public string OtherBeatLabel => HasTakes ? "New song with another beat" : "Use another beat";
    public double MicLevel => main.MicLevel;
    public IBrush MicBrush => main.MicBrush;
    public string RecordLabel => Recording ? "Stop" : HasTakes ? "Record another take" : "Record";
    public string RecordHint => Recording ? "Recording. Sing through to the end, or press Stop."
        : NoBeat ? "Add a beat first." : "Put headphones on, so the beat stays out of your mic. Recording starts with the beat.";
    public string PlayLabel => Playing ? "Stop" : "Listen to the mix";
    public string TimeText => $"{BoothColors.Time(Position)} / {BoothColors.Time(BeatSeconds)}";
    public double Fraction => Math.Clamp(Position / Math.Max(1, BeatSeconds), 0, 1);
    public bool HasExported => Exported is not null;
    public string ExportedText => Exported is { } f ? $"Saved {Path.GetFileName(f)}" : "";
    public string TimingText => Timing == 0 ? "As recorded" : $"{Math.Abs(Timing):0} ms {(Timing > 0 ? "later" : "earlier")}";
    public bool WithSound => !Plain;
    public bool CleanRoom
    {
        get => Song?.VocalCleanup == "clean";
        set
        {
            if (filling || Song is not { } s || value == CleanRoom) return;
            s.VocalCleanup = value ? "clean" : "rumble";
            Changed();
        }
    }
    public bool CanOpenFl => CanMix && HasFl;
    public bool CanOpenStudio => CanMix && main.EngineReady;
    /// Why the way on to a music program is closed, if it is.
    public string OnwardHint => (HasFl, main.EngineReady) switch
    {
        (true, true) => "Your quick song stays here as it is.",
        (true, false) => $"The studio isn't ready: {main.EngineStatus}.",
        (false, true) => "Booth can't find FL Studio here. The stems open in any music program.",
        _ => "These need FL Studio on this PC. The stems open in any music program.",
    };
    void RaiseOn() { foreach (var n in new[] { nameof(CanOpenFl), nameof(CanOpenStudio), nameof(OnwardHint) }) OnPropertyChanged(n); }
    public string BalanceText => Math.Abs(Balance) < 0.5 ? "Even" : Balance > 0 ? "Voice up" : "Beat up";

    void Raise()
    {
        foreach (var n in new[]
                 {
                     nameof(Title), nameof(HasBeat), nameof(NoBeat), nameof(HasTakes), nameof(IsBusy), nameof(CanUse), nameof(CanRecord), nameof(CanShape),
                     nameof(CanMix), nameof(BeatName), nameof(BeatLength), nameof(OtherBeatLabel), nameof(RecordLabel), nameof(RecordHint), nameof(PlayLabel),
                     nameof(TimeText), nameof(Fraction), nameof(Bpm), nameof(Tone), nameof(Warmth), nameof(CleanRoom), nameof(Smooth), nameof(Echo), nameof(Space), nameof(Balance),
                     nameof(BalanceText), nameof(Timing), nameof(TimingText),
                 })
            OnPropertyChanged(n);
        RaiseOn();
    }

    partial void OnPlainChanged(bool value) => OnPropertyChanged(nameof(WithSound));
    partial void OnHasFlChanged(bool value) => RaiseOn();
    partial void OnBusyChanged(string? value) => Raise();
    partial void OnPlayingChanged(bool value) { main.Rolling = value || Recording; Raise(); }
    partial void OnRecordingChanged(bool value) { main.Recording = value; main.Rolling = value || Playing; Raise(); }
    partial void OnPositionChanged(double value) { OnPropertyChanged(nameof(TimeText)); OnPropertyChanged(nameof(Fraction)); }
    partial void OnExportedChanged(string? value) { OnPropertyChanged(nameof(HasExported)); OnPropertyChanged(nameof(ExportedText)); }

    partial void OnSongChanged(Song? value)
    {
        BeatSeconds = value?.BackingFile is { } b && File.Exists(b) ? WavFile.DurationSeconds(b) : 0;
        Position = 0;
        Exported = null;
        Plain = false;
        Refresh();
    }

    void Refresh()
    {
        Takes.Clear();
        if (Song is { } s) foreach (var t in s.Takes) Takes.Add(new QuickTake(t, t == s.CurrentTake));
        foreach (var p in Presets) p.IsSelected = p.Value == Song?.Vocal.Name;
        // Filling the sliders in is not the singer moving them.
        filling = true;
        try { Raise(); } finally { filling = false; }
    }

    // ---------- opening and leaving ----------

    public void Open(Song? s)
    {
        Stop();
        Song = s;
        Refresh();
        _ = LookForFl();
    }

    async Task LookForFl() => HasFl = await Task.Run(() =>
    {
        try { return main.FlInstall.Templates().Count > 0; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { return false; }
    });

    /// The song was deleted.
    public void Forget(Guid id) { if (Song?.Id == id) Song = null; }

    /// Off to another screen: a take that is being recorded is kept.
    public void Stop()
    {
        if (Recording) FinishTake();
        wantsMix = false;
        mixTimer.Stop();
        preparing?.Cancel();
        Audio.StopPlayback();
        Audio.Speakers = Speakers.Full;   // everything else in Booth is heard as it is
        Playing = false;
    }

    // ---------- 1. the beat ----------

    public static readonly string[] AudioFiles = [".wav", ".mp3", ".m4a", ".aac", ".flac", ".wma"];
    public static bool IsAudio(string path) => AudioFiles.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// A file dropped in or picked. A beat for a song that already has takes starts a new song: they were sung to the old one.
    public async Task UseBeat(string path)
    {
        if (!CanUse) return;
        if (!IsAudio(path)) { main.Error = "Booth can't use that file. Drop in an MP3, WAV or M4A."; return; }
        Stop();
        var old = HasTakes ? null : Song;
        var tmp = Path.Combine(Path.GetTempPath(), "booth-beat-" + Guid.NewGuid().ToString("N"));
        Song? made = null;
        var p = Producer;
        var ok = await Work("Getting your beat ready", () => Task.Run(() =>
        {
            try
            {
                made = p.StartQuick(AudioIO.ToWav(path, tmp), path);
                var (bpm, key) = Producer.HearBeat(made);
                if (bpm is { } b) p.SetQuickTempo(made, b);
                if (key is not null) (made.BeatKey, made.Arrangement) = (key, made.Arrangement with { Key = key });
                if (old is not null) (made.Vocal, made.VocalCleanup) = (old.Vocal, old.VocalCleanup);
                Library.Save(made);
            }
            finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); }
        }));
        if (!ok || made is null) return;
        // The beat was changed before anything was sung: the first song was only a start.
        if (old is not null) try { Library.Delete(old, Producer.LibraryRoot); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { }
        Song = made;
    }

    /// The tempo the echo follows. The singer can correct what Booth heard.
    public decimal? Bpm
    {
        get => Song is { } s ? (decimal)Math.Round(s.Arrangement.ExactBpm, 1) : null;
        set
        {
            if (filling || Song is not { } s || value is not { } v || Math.Abs((double)v - s.Arrangement.ExactBpm) < 0.05) return;
            Producer.SetQuickTempo(s, (double)v);
            Changed();
        }
    }

    // ---------- 2. takes ----------

    [RelayCommand]
    void Record()
    {
        if (Recording) { FinishTake(); return; }
        if (!CanRecord || Song is not { BackingFile: { } beat } s) return;
        Stop();
        if (!File.Exists(beat)) { main.Error = "Booth can't find this song's beat. Start a new song with it."; return; }
        recordingFile = Producer.NextQuickRecording(s);
        try
        {
            Audio.StartRecording(recordingFile);
            Audio.Play(beat);
        }
        catch (Exception e)
        {
            Audio.StopRecording();
            Audio.StopPlayback();
            recordingFile = null;
            main.Error = e.Message;
            return;
        }
        Position = 0;
        Exported = null;
        Recording = true;
    }

    void FinishTake()
    {
        var lag = Audio.TakeLag ?? 0;
        Audio.StopRecording();
        Audio.StopPlayback();
        Recording = false;
        Position = 0;
        var file = recordingFile;
        recordingFile = null;
        if (Song is not { } s || file is null || !File.Exists(file)) return;
        try
        {
            if (WavFile.DurationSeconds(file) < 1) { File.Delete(file); return; }   // pressed twice by mistake
            Producer.AddQuickTake(s, file, lag, main.Settings.QuickNudgeMs / 1000);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { main.Error = $"Booth couldn't save that take: {e.Message}"; }
        Refresh();
    }

    void OnPlaybackEnded()
    {
        if (Audio.Playing) return;
        if (Recording) FinishTake();   // the beat is over
        else if (Playing) { wantsMix = false; Playing = false; Position = 0; }
    }

    [RelayCommand]
    void ChooseTake(QuickTake t)
    {
        if (!CanUse || Song is not { } s) return;
        s.ChosenTake = t.Take.Number;
        Refresh();
        Changed();
    }

    /// Milliseconds the voice is moved: more than 0 is later. Bluetooth headphones play late in a way Windows doesn't report,
    /// and the same setup is as late every time, so new takes start from the last one set.
    public double Timing
    {
        get => (Song?.CurrentTake?.Nudge ?? 0) * 1000;
        set
        {
            if (filling || Song?.CurrentTake is not { } t || Math.Abs(value - Timing) < 0.5) return;
            t.Nudge = value / 1000;
            main.Settings.QuickNudgeMs = value;
            OnPropertyChanged(nameof(TimingText));
            Changed();
        }
    }

    // ---------- 3. the sound ----------

    [RelayCommand]
    void PickPreset(TextChoice p)
    {
        if (!CanShape || Song is not { } s) return;
        Producer.SetVocal(s, VocalSound.QuickPresets.First(q => q.Name == p.Value));
        Plain = false;
        Refresh();
        Changed();
    }

    /// Clarity on screen. The first slider moved on a song from before there was Warmth sets that close to what it had.
    public double Tone { get => Vocal.Tone * 100; set => Shape(v => v with { Tone = value / 100, Warmth = v.WarmthNow }); }
    public double Warmth { get => Vocal.WarmthNow * 100; set => Shape(v => v with { Warmth = value / 100 }); }
    public double Smooth { get => Vocal.Smooth * 100; set => Shape(v => v with { Smooth = value / 100 }); }
    public double Echo { get => Vocal.Echo * 100; set => Shape(v => v with { Echo = value / 100 }); }
    public double Space { get => Vocal.Space * 100; set => Shape(v => v with { Space = value / 100 }); }
    VocalSound Vocal => Song?.Vocal ?? VocalSound.QuickPresets[0];

    void Shape(Func<VocalSound, VocalSound> change)
    {
        if (filling || Song is not { } s) return;
        var v = change(s.Vocal);
        if (Same(v, s.Vocal)) return;
        Producer.SetVocal(s, v with { Name = "Custom" });
        foreach (var p in Presets) p.IsSelected = false;
        Plain = false;   // or the change couldn't be heard
        Changed();
    }
    static bool Same(VocalSound a, VocalSound b) => Math.Abs(a.Tone - b.Tone) < 1e-6 && Math.Abs(a.WarmthNow - b.WarmthNow) < 1e-6 &&
        Math.Abs(a.Smooth - b.Smooth) < 1e-6 && Math.Abs(a.Echo - b.Echo) < 1e-6 && Math.Abs(a.Space - b.Space) < 1e-6;

    public double Balance
    {
        get => Song is { } s ? Producer.QuickBalance(s) : 0;
        set
        {
            if (filling || Song is not { } s || Math.Abs(value - Balance) < 0.05) return;
            Producer.SetQuickBalance(s, value);
            OnPropertyChanged(nameof(BalanceText));
            Changed();
        }
    }

    /// Something that changes the mix: what plays now is out of date.
    void Changed()
    {
        Exported = null;
        preparing?.Cancel();
        mixTimer.Stop();
        mixTimer.Start();
    }

    /// Once the sliders rest: keep the song, and if the singer is listening, carry on from the same spot with the new sound.
    async Task RemixWhilePlaying()
    {
        if (Song is not { } s || Recording) return;
        if (IsBusy) { mixTimer.Start(); return; }
        Library.Save(s);
        main.Settings.Save();
        if (!Playing) return;
        await PlayMix(carryOn: true);
    }

    // ---------- 4. listen, 5. export ----------

    [RelayCommand]
    async Task Play()
    {
        if (Playing) { Stop(); Position = 0; return; }
        if (CanMix) await PlayMix(carryOn: false);
    }

    [RelayCommand] Task HearSound() => Compare(false);
    [RelayCommand] Task HearPlain() => Compare(true);

    /// Switches between the voice with its sound and as sung, at the same spot in the song.
    async Task Compare(bool toPlain)
    {
        if (!CanMix) return;
        var was = Plain;
        Plain = toPlain;
        if (!Playing || was != toPlain) await PlayMix(carryOn: Playing);
    }

    [RelayCommand]
    async Task PickPlace(SpeakerChoice place)
    {
        foreach (var p in Places) p.IsSelected = p == place;
        if (Playing) Audio.Speakers = place.Value;
        else if (CanMix) await PlayMix(carryOn: false);
    }

    async Task PlayMix(bool carryOn)
    {
        if (Song is not { } s) return;
        wantsMix = true;   // until something else stops it
        string? file = null;
        await Work("Mixing your song", async () => file = await Producer.QuickMixAsync(s, plain: Plain));
        if (!wantsMix || Song != s) return;
        if (file is null) { Stop(); return; }
        // Listening goes on while the new mix is made, so carry on from where it is by now.
        Audio.Play(file, carryOn ? TimeSpan.FromSeconds(Audio.Heard) : TimeSpan.Zero);
        Audio.Speakers = Places.First(p => p.IsSelected).Value;
        Playing = Audio.Playing;
        if (Playing) _ = PrepareOther(s, !Plain);
    }

    /// Makes the mix to compare with while the singer listens, so switching to it doesn't take a wait.
    async Task PrepareOther(Song s, bool other)
    {
        preparing?.Cancel();
        var stop = preparing = new CancellationTokenSource();
        try { await Producer.QuickMixAsync(s, stop.Token, other); }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException) { }   // said when they ask for it
    }

    [RelayCommand] Task Export() => SaveAs("Saving your song", s => Producer.QuickExportAsync(s));
    [RelayCommand] Task ExportMp3() => SaveAs("Saving your MP3", s => Producer.QuickExportAsync(s, ext: ".mp3", convert: AudioIO.ToMp3));
    [RelayCommand] Task ExportStems() => SaveAs("Saving your stems", s => Producer.QuickStemsAsync(s));

    async Task SaveAs(string label, Func<Song, Task<string>> save)
    {
        if (!CanMix || Song is not { } s) return;
        Stop();
        string? file = null;
        await Work(label, async () => file = await save(s));
        if (Song == s) Exported = file;
    }

    // ---------- on to a music program ----------

    [RelayCommand]
    async Task OpenInFl()
    {
        if (!CanOpenFl || Song is not { } s) return;
        Stop();
        var fl = new FlStudioEngine(main.FlInstall, FlKit.LoadOrDefault(Settings.KitFile));
        Song? project = null;
        await Work("Making an FL Studio project", async () => project = await Producer.QuickToFlAsync(s, fl));
        if (project is null) return;
        if (Song == s) Exported = FlStudioEngine.ProjectFile(project);
        try { await fl.OpenInDawAsync(project); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        { main.Error = $"The project is saved, but Booth couldn't open FL Studio. It is here: {FlStudioEngine.ProjectFile(project)}"; }
    }

    [RelayCommand]
    async Task OpenInStudio()
    {
        if (!CanOpenStudio || Song is not { } s) return;
        Stop();
        Song? made = null;
        await Work("Moving your song to the studio", async () => made = await main.Producer.FromQuickAsync(s));
        if (made is null) return;
        if (main.IsQuick && Song == s) main.ShowFromQuick(made); else main.ShowNewSongs();
    }

    [RelayCommand]
    void ShowExport()
    {
        if (Exported is not { } f || !OperatingSystem.IsWindows()) return;
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{f}\"") { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { main.Error = $"Your song is here: {f}"; }
    }

    async Task<bool> Work(string label, Func<Task> work)
    {
        if (IsBusy) return false;
        Busy = label;
        main.Error = null;
        try { await work(); return true; }
        catch (Exception e) { main.Error = e.Message; return false; }
        finally { Busy = null; }
    }

    [RelayCommand] void PickBeat() => PickBeatRequested?.Invoke();
    /// The window shows a file picker.
    public event Action? PickBeatRequested;
    [RelayCommand] void Home() => main.GoHomeCommand.Execute(null);
}
