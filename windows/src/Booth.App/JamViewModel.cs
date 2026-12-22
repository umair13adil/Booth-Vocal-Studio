using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Threading;
using Booth.Core.Jam;
using Booth.Core.Model;
using Booth.Core.Music;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Booth.App;

/// One bar in the chord strip (live) or the timeline (after the jam).
public sealed partial class JamBarItem(JamBar bar) : ObservableObject
{
    public JamBar Bar { get; } = bar;
    public string Chord => Bar.Chord is { } c && Bar.Key is { } k ? c.NameIn(k) : "·";
    public string Number => Bar.Bar.ToString();
    public double Height => Math.Max(6, 70 * JamReview.Score(Bar));
    [ObservableProperty] bool isNow;
    [ObservableProperty] bool isKept;
}

/// A band part on the side panel: activity this bar and a mute.
public sealed partial class JamPartRow(JamViewModel owner, JamPart part) : ObservableObject
{
    public JamPart Part { get; } = part;
    public string Title => Part.Title();
    public IBrush Color => BoothColors.Lane(Part.Role());
    [ObservableProperty] bool muted;
    [ObservableProperty] int activity;   // 0..6 bars of the meter
    public string MuteLabel => Muted ? "Muted" : "Mute";
    public double Opacity => Muted ? 0.3 : 1;
    partial void OnMutedChanged(bool value) { OnPropertyChanged(nameof(MuteLabel)); OnPropertyChanged(nameof(Opacity)); }
    [RelayCommand] void ToggleMute() => owner.ToggleMute(this);
}

/// The Jam screen: sing, and Booth's band follows you. Coral = go; lilac = what the band (Booth) is doing.
public sealed partial class JamViewModel : ObservableObject
{
    readonly MainViewModel main;
    readonly JamAudio audio = new();
    readonly List<DateTime> taps = [];

    public JamViewModel(MainViewModel main)
    {
        this.main = main;
        foreach (var g in GenreInfo.Starters) Genres.Add(new GenreChoice(g, g.Title()) { IsSelected = g == genre });
        foreach (var p in JamPartInfo.All) Parts.Add(new JamPartRow(this, p));
        audio.Frame += (midi, _) => Pitch.Push(midi);
        audio.Level += (peak, seconds) => Dispatcher.UIThread.Post(() => WatchMic(peak, seconds));
    }

    readonly SilentMicWatch watch = new();
    string? silent;

    /// The band can't follow a mic that gives no sound at all, so say it instead of playing on.
    void WatchMic(float peak, double seconds)
    {
        if (!Running) return;
        watch.Feed(peak, seconds);
        if (watch.Silent) { if (silent is null) Error = silent = Mics.SilentNote(AudioIO.MicName); }
        else if (silent is not null) { if (Error == silent) Error = null; silent = null; }
    }

    public ObservableCollection<GenreChoice> Genres { get; } = [];
    public ObservableCollection<JamPartRow> Parts { get; } = [];
    public ObservableCollection<JamBarItem> Strip { get; } = [];      // the last bars, live
    public ObservableCollection<JamBarItem> Timeline { get; } = [];   // the whole jam, after
    public PitchBuffer Pitch { get; } = new();
    public List<KeyChoice> KeyChoices { get; } = [new(null), .. MusicalKey.All.Select(k => new KeyChoice(k))];

    [ObservableProperty] Genre genre = Genre.Lofi;
    [ObservableProperty] int bpm = Genre.Lofi.DefaultBpm();
    [ObservableProperty] KeyChoice keyChoice = new(null);
    [ObservableProperty] bool running;
    [ObservableProperty] bool hold;
    [ObservableProperty] bool keyLocked;
    [ObservableProperty] JamBar? current;
    [ObservableProperty] JamTake? finished;
    [ObservableProperty] int keepStart = 1;
    [ObservableProperty] int keepLength = 8;
    [ObservableProperty] string title = "";   // empty: Booth names it "Jam in <key>"
    [ObservableProperty] string? error;

    public MicPickerViewModel MicPicker => main.MicPicker;
    public bool Setup => !Running && Finished is null;
    public bool Live => Running;
    public bool Reviewing => Finished is not null;
    public bool NotReviewing => Finished is null;
    public bool CanLockKey => Running && !KeyLocked;
    public bool HasError => Error is not null;
    public bool CanKeep => Finished is not null && !main.IsBusy && main.EngineReady;
    public string BpmText => $"{Bpm} BPM";
    public string JamLabel => Running ? "Stop" : "Jam";
    public string HoldLabel => Hold ? "Holding chord" : "Hold";
    public string Eyebrow => Running ? "BOOTH'S BAND" : Reviewing ? "YOUR JAM" : "READY WHEN YOU ARE";
    public string ChordText => Current is null ? (Reviewing ? "Pick the part to keep" : "Sing anything")
        : Current.Chord is { } c && Current.Key is { } k ? c.NameIn(k) : "Listening";
    public string KeyText => Current?.Key is { } k ? (KeyLocked ? $"Key: {k.LongName}" : $"Hearing {k.LongName}…")
        : Running ? "Listening for your key…" : KeyChoice.Title;
    public string BarText => Current is { } b && Running ? $"Bar {b.Bar} · {EnergyName(b.Energy, b.Phase)}" : "";
    public string PitchCaption => (Current?.Key ?? KeyChoice.Key) is { } k ? $"Coral = your voice · lilac lines = notes of {k.LongName}" : "Coral = your voice";
    public string KeepRangeText => $"Bars {KeepStart}–{KeepStart + KeepLength - 1} · Booth marked your strongest stretch";
    public string KeepNote => main.EngineReady ? $"Booth builds the song in {main.EngineName} with the chords the band played for you."
                                               : "Keeping a jam needs the studio engine. Check Settings.";

    public static string EnergyName(int e, JamPhase p) => p switch
    {
        JamPhase.Listening => "finding your key",
        JamPhase.Vamp => "vamping, come back in",
        _ => new[] { "quiet", "groove", "band", "full band" }[Math.Clamp(e, 0, 3)],
    };

    void Notify(params string[] names) { foreach (var n in names) OnPropertyChanged(n); }
    partial void OnRunningChanged(bool value) => Notify(nameof(Setup), nameof(Live), nameof(JamLabel), nameof(Eyebrow), nameof(CanLockKey), nameof(KeyText), nameof(BarText));
    partial void OnFinishedChanged(JamTake? value) => Notify(nameof(Setup), nameof(Reviewing), nameof(NotReviewing), nameof(Eyebrow), nameof(CanKeep), nameof(ChordText));
    partial void OnCurrentChanged(JamBar? value) => Notify(nameof(ChordText), nameof(KeyText), nameof(BarText), nameof(PitchCaption));
    partial void OnKeyLockedChanged(bool value) => Notify(nameof(KeyText), nameof(CanLockKey));
    partial void OnHoldChanged(bool value) => Notify(nameof(HoldLabel));
    partial void OnBpmChanged(int value) => Notify(nameof(BpmText));
    partial void OnKeyChoiceChanged(KeyChoice value) => Notify(nameof(KeyText), nameof(PitchCaption));
    partial void OnErrorChanged(string? value) => Notify(nameof(HasError));
    partial void OnKeepStartChanged(int value) { MarkKept(); Notify(nameof(KeepRangeText)); }
    partial void OnKeepLengthChanged(int value) { MarkKept(); Notify(nameof(KeepRangeText)); }
    partial void OnGenreChanged(Genre value)
    {
        Bpm = value.DefaultBpm();
        foreach (var g in Genres) g.IsSelected = g.Value == value;
    }
    public void EngineChanged() => Notify(nameof(CanKeep), nameof(KeepNote));

    // ---------- setup ----------

    public void Prepare(Genre g) { if (!Running && Finished is null) Genre = g; }
    [RelayCommand] void PickGenre(GenreChoice g) => Genre = g.Value;
    [RelayCommand] void BpmDown() => Bpm = Math.Max(50, Bpm - 1);
    [RelayCommand] void BpmUp() => Bpm = Math.Min(180, Bpm + 1);
    [RelayCommand]
    void TapTempo()
    {
        var now = DateTime.Now;
        taps.RemoveAll(t => (now - t).TotalSeconds > 3);
        taps.Add(now);
        if (taps.Count < 3) return;
        var gap = (taps[^1] - taps[0]).TotalSeconds / (taps.Count - 1);
        Bpm = Math.Clamp((int)Math.Round(60 / gap), 50, 180);
    }

    // ---------- the jam ----------

    [RelayCommand]
    void ToggleJam()
    {
        if (Running) { Stop(); return; }
        Error = null;
        watch.Reset();
        silent = null;
        Finished = null;
        Strip.Clear();
        Timeline.Clear();
        Pitch.Clear();
        Pitch.Key = KeyChoice.Key ?? new MusicalKey(0, false);
        Hold = false;
        Current = null;
        var setup = new JamSetup { Genre = Genre, Bpm = Bpm, Key = KeyChoice.Key };
        var folder = Path.Combine(main.Producer.LibraryRoot, ".jams");
        var file = Path.Combine(folder, $"jam {DateTime.Now:yyyy-MM-dd HH-mm-ss}.wav");
        try
        {
            audio.Start(setup, file, bar => Dispatcher.UIThread.Post(() => OnBar(bar)), Parts.Where(p => p.Muted).Select(p => p.Part));
            KeyLocked = setup.Key is not null;
            Running = true;
        }
        catch (Exception e)
        {
            audio.Stop();
            Error = e.Message;
        }
    }

    void OnBar(JamBar bar)
    {
        if (!Running) return;
        Current = bar;
        KeyLocked = audio.Band?.KeyLocked ?? KeyLocked;
        if (bar.Key is { } k) Pitch.Key = k;
        foreach (var s in Strip) s.IsNow = false;
        Strip.Add(new JamBarItem(bar) { IsNow = true });
        while (Strip.Count > 12) Strip.RemoveAt(0);
        foreach (var p in Parts) p.Activity = p.Muted ? 0 : Math.Min(6, (bar.Notes(p.Part).Count + 2) / 3);
    }

    public void Stop()
    {
        if (!Running) return;
        var band = audio.Band;
        audio.Stop();
        Running = false;
        foreach (var p in Parts) p.Activity = 0;
        if (band is null || audio.VocalFile is null) return;
        // the last bar was only planned: keep the bars the singer actually heard to the end
        var bars = band.Bars;
        if (bars.Count > 1) bars.RemoveAt(bars.Count - 1);
        Current = null;
        if (!bars.Any(b => b.Chord is not null))
        {
            Error = "Sing a little longer so Booth can find your key.";
            return;
        }
        Finished = new JamTake(band.Setup, bars, audio.VocalFile, audio.VocalLead);
        foreach (var b in bars) Timeline.Add(new JamBarItem(b));
        SetLength(bars.Count >= 16 ? 16 : 8);
    }

    [RelayCommand] void ToggleHold() { Hold = !Hold; audio.Band?.SetHold(Hold); }
    [RelayCommand] void Build() => audio.Band?.Build();
    [RelayCommand] void Drop() => audio.Band?.Drop();
    [RelayCommand] void LockKey() { audio.Band?.LockKey(); KeyLocked = true; }

    public void ToggleMute(JamPartRow row)
    {
        row.Muted = !row.Muted;
        audio.Band?.SetMuted(row.Part, row.Muted);
    }

    // ---------- after the jam ----------

    [RelayCommand] void Length8() => SetLength(8);
    [RelayCommand] void Length16() => SetLength(16);
    [RelayCommand] void Length32() => SetLength(32);

    void SetLength(int n)
    {
        if (Finished is not { } t) return;
        var len = Math.Min(n, t.Bars.Count);
        KeepLength = len;
        KeepStart = JamReview.BestWindow(t.Bars, len);
    }

    [RelayCommand]
    void PickBar(JamBarItem item)
    {
        if (Finished is not { } t) return;
        KeepStart = Math.Clamp(item.Bar.Bar - KeepLength / 2, 1, Math.Max(1, t.Bars.Count - KeepLength + 1));
    }

    void MarkKept()
    {
        foreach (var b in Timeline) b.IsKept = b.Bar.Bar >= KeepStart && b.Bar.Bar < KeepStart + KeepLength;
    }

    [RelayCommand] void JamAgain() { Finished = null; Timeline.Clear(); ToggleJam(); }

    [RelayCommand]
    async Task Keep()
    {
        if (Finished is not { } t) return;
        await main.KeepJamAsync(t, KeepStart, KeepLength, Title);
    }

    [RelayCommand] void Back() { Stop(); Finished = null; Timeline.Clear(); main.GoHomeCommand.Execute(null); }
}

/// "Auto" or a fixed key, for the Jam screen's key picker.
public sealed record KeyChoice(MusicalKey? Key)
{
    public string Title => Key is null ? "Key: Auto" : $"Key: {Key.LongName}";
}
