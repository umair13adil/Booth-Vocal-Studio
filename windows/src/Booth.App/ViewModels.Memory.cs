using System.Collections.ObjectModel;
using Avalonia.Threading;
using Booth.Core;
using Booth.Core.Audio;
using Booth.Core.Memory;
using Booth.Core.Model;
using Booth.Core.Music;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Booth.App;

/// One thing Booth remembers, with its switch.
public sealed partial class MemoryRow(MainViewModel owner, TasteLine line, bool on) : ObservableObject
{
    public TasteField Field => line.Field;
    public string Title => line.Title;
    public string Value => line.Value;
    public string Why => $"From {line.Why}";
    [ObservableProperty] bool isOn = on;
    partial void OnIsOnChanged(bool value) => owner.UseMemoryOf(Field, value);
}

// What Booth remembers: it fills in the start screen, offers to do the guided steps the usual way, and has a page
// where the singer sees all of it and can switch it off or forget it.
public sealed partial class MainViewModel
{
    public BoothMemory Memory { get; } = BoothMemory.Load(Path.Combine(Settings.Folder, "memory.json"));
    public ObservableCollection<MemoryRow> MemoryRows { get; } = [];
    bool hearingVoices;
    bool fillingMemory;
    string? learnedMode;

    Taste Usual => Memory.TasteFor();

    /// Reads the songs again after the list changed.
    void LearnFromSongs()
    {
        Memory.Learn(Songs.Select(s => s.Song));
        RaiseMemory();
        _ = HearVoicesAsync();
    }

    void RaiseMemory()
    {
        foreach (var n in new[]
                 {
                     nameof(HasStartMemory), nameof(StartMemoryLine), nameof(StartMemoryTitle), nameof(MemoryFreshLabel), nameof(MemoryCount), nameof(HasMemoryRows), nameof(NoMemoryRows),
                     nameof(MemoryOn), nameof(MemoryShare), nameof(CanUseHeardRange), nameof(HeardRangeLabel),
                 })
            OnPropertyChanged(n);
    }

    // ---------- the start screen ----------

    /// The singer chose Booth's own starting point for the next song.
    [ObservableProperty] bool startFresh;
    partial void OnStartFreshChanged(bool value) => RaiseMemory();

    public string StartMemoryLine
    {
        get
        {
            var t = Usual;
            var parts = new List<string>();
            if (t.Genre is { } g && GenreInfo.Starters.Contains(g.Value)) parts.Add(g.Value.Title());
            if (t.Bpm(NewGenre) is { } b) parts.Add($"{b.Value} BPM");
            if (t.Key is { } k) parts.Add(k.Value.LongName);
            if (t.Strings(NewGenre) is { Value: true }) parts.Add("strings");
            if (t.Drums(NewGenre) is { } d) parts.Add(d.Value.Name);
            if (t.Vocal(NewGenre) is { } v) parts.Add(v.Value == SongFacts.Dry ? "vocal with no effects" : v.Value.Name == Taste.UsualVocal ? $"Vocal: {Taste.Describe(v.Value).ToLowerInvariant()}" : $"{v.Value.Name} vocal");
            if (t.Tuning is { Value.IsOff: false } u) parts.Add(u.Value.Summary);
            return string.Join(" · ", parts);
        }
    }
    public bool HasStartMemory => StartMemoryLine.Length > 0;
    public string StartMemoryTitle => StartFresh ? "Starting fresh, without your past songs" : "Set up the way you usually work";
    public string MemoryFreshLabel => StartFresh ? "Use my usual setup" : "Start fresh this time";

    /// Fills the start form in from past songs, or with Booth's own defaults for a fresh start.
    void FillStart()
    {
        var t = StartFresh ? Taste.None : Usual;
        fillingMemory = true;
        try
        {
            // The example description would fight with what Booth knows. Anything the singer typed stays.
            if (NewVibe == ExampleVibe && (t.Genre is not null || t.Key is not null)) NewVibe = "";
            if (t.Mode is { } m && StartModes.Any(x => x.Mode.Id == m.Value)) StartMode = learnedMode = m.Value;
            else
            {
                // Only takes back a way of starting that came from memory, not one the singer picked.
                if (learnedMode == StartMode) StartMode = "band";
                learnedMode = null;
            }
            var genre = t.Genre is { } g && GenreInfo.Starters.Contains(g.Value) ? g.Value : StartFresh ? Genre.Lofi : NewGenre;
            NewGenre = genre;
            NewKey = t.Key?.Value ?? (StartFresh ? new MusicalKey(9, true) : NewKey);
        }
        finally { fillingMemory = false; }
        FillGenre();
    }

    /// The tempo and strings that go with the genre on the start form.
    void FillGenre()
    {
        if (fillingMemory) return;
        var t = StartFresh ? Taste.None : Usual;
        NewBpm = Math.Clamp(t.Bpm(NewGenre)?.Value ?? NewGenre.DefaultBpm(), 50, 180);
        if (t.Strings(NewGenre) is { } s) NewStrings = s.Value;
        else if (StartFresh) NewStrings = false;
        RaiseMemory();
    }

    [RelayCommand]
    void ToggleFresh()
    {
        StartFresh = !StartFresh;
        FillStart();
    }

    // ---------- the guided steps ----------

    List<UsualStep> usualSteps = [];
    public bool CanDoUsual => usualSteps.Count > 0 && !IsBusy;
    public bool HasUsualSteps => usualSteps.Count > 0;
    public string UsualStepsLine => usualSteps.Count == 0 ? "" : string.Join(" · ", usualSteps.Select(s => s.Title));
    public string UsualStepsLabel => $"Do {usualSteps.Count} steps my usual way";

    void RefreshUsualSteps()
    {
        usualSteps = Song is { Guide: not null } s ? Producer.UsualSteps(s) : [];
        foreach (var n in new[] { nameof(CanDoUsual), nameof(HasUsualSteps), nameof(UsualStepsLine), nameof(UsualStepsLabel) }) OnPropertyChanged(n);
    }

    [RelayCommand]
    async Task DoUsual()
    {
        if (Song is not { } s || !CanDoUsual) return;
        StopAll();
        await Run("Setting it up your usual way", ct => Producer.DoUsualAsync(s, ct));
    }

    // ---------- the voice ----------

    /// Measures takes Booth hasn't listened to yet, one at a time in the background, newest first. Waits while the singer is recording.
    async Task HearVoicesAsync()
    {
        if (hearingVoices) return;
        hearingVoices = true;
        try
        {
            var learned = false;
            foreach (var s in Songs.Select(i => i.Song).Take(12).ToList())
            {
                if (Memory.Unheard(s) is not { } take) continue;
                while (Recording || IsBusy || Jam.Running) await Task.Delay(1000);
                VoiceFacts? v = null;
                try { v = await Task.Run(() => Producer.HearVoice(s, take)); }
                catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException) { }
                // The singer may have switched this off, or deleted the song, while Booth was listening.
                if (Memory.Unheard(s) != take) continue;
                // A take with no singing in it is noted too, so Booth doesn't listen to it again every time.
                Memory.Voices[s.Id] = v ?? new VoiceFacts(Path.GetFileName(take), 0, 0, 0, 0, 0, null);
                learned = true;
            }
            if (!learned) return;
            Memory.Save();
            Memory.Learn(Songs.Select(s => s.Song));
            RaiseMemory();
            if (Sheet == Sheet.Memory) RefreshMemoryRows();
        }
        finally { hearingVoices = false; }
    }

    /// The range check can start from the notes Booth has heard in past songs.
    public bool CanUseHeardRange => !HasMyRange && Usual.Range is not null;
    public string HeardRangeLabel => Usual.Range is { } r ? $"Use {r.Value.Name}, from {r.Why}" : "";
    [RelayCommand]
    void UseHeardRange()
    {
        if (Usual.Range is not { } r) return;
        SaveRange(r.Value);
        RaiseMemory();
    }

    // ---------- the page ----------

    public bool IsMemorySheet => Sheet == Sheet.Memory;
    public bool HasMemoryRows => MemoryRows.Count > 0;
    public bool NoMemoryRows => MemoryRows.Count == 0;
    public string MemoryCount => Memory.Facts.Count switch
    {
        0 => "Nothing yet. Booth starts to notice your habits once two songs have something in common.",
        1 => "One song so far. Booth starts to notice your habits once two songs have something in common.",
        var n => $"Worked out from {n} songs. The newest and the finished ones count most.",
    };

    public bool MemoryOn
    {
        get => Memory.On;
        set
        {
            if (Memory.On == value) return;
            Memory.On = value;
            MemoryChanged();
            if (value) _ = HearVoicesAsync();
        }
    }

    public bool MemoryShare
    {
        get => Memory.ShareWithCloud;
        set { if (Memory.ShareWithCloud != value) { Memory.ShareWithCloud = value; MemoryChanged(); } }
    }

    internal void UseMemoryOf(TasteField f, bool on)
    {
        if (on ? !Memory.Off.Remove(f) : !Memory.Off.Add(f)) return;
        // Off means off: how the voice measured isn't kept either.
        if (f == TasteField.Voice && !on) { Memory.Voices.Clear(); LearnFromSongs(); }
        MemoryChanged();
        if (f == TasteField.Voice && on) _ = HearVoicesAsync();
    }

    void MemoryChanged()
    {
        try { Memory.Save(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error = $"Booth couldn't save that: {e.Message}"; }
        FillStart();
        RefreshUsualSteps();
        RaiseTokens();
    }

    void RefreshMemoryRows()
    {
        MemoryRows.Clear();
        foreach (var l in Memory.Everything.Lines()) MemoryRows.Add(new MemoryRow(this, l, !Memory.Off.Contains(l.Field)));
        // Switched off and not worked out any more (the voice): still there to switch back on.
        if (Memory.Off.Contains(TasteField.Voice) && MemoryRows.All(r => r.Field != TasteField.Voice))
            MemoryRows.Add(new MemoryRow(this, new TasteLine(TasteField.Voice, "Your voice", "Not remembered", "nothing"), false));
        RaiseMemory();
    }

    [RelayCommand]
    void OpenMemory()
    {
        StopAll();
        RefreshMemoryRows();
        Sheet = Sheet.Memory;
    }

    [RelayCommand]
    void ForgetEverything() => Confirm("Forget everything about how you work?",
        "Booth forgets your habits, your measured range and how your voice sounds, and stops learning from the songs you've made so far. Your songs stay exactly as they are. Booth starts to learn again from your next songs.",
        "Forget it all", () =>
        {
            Memory.Forget(Songs.Select(s => s.Song));
            Settings.VoiceRange = null;
            Settings.Save();
            StartFresh = false;
            RefreshSongs();
            FillStart();
            RefreshMemoryRows();
            return Task.CompletedTask;
        }, cancel: "Keep it");

    /// Right-click a song: leave it out (someone else sang it, say), or let Booth learn from it again.
    void ToggleLearning(SongItem item)
    {
        Memory.SetIgnored(item.Song, !Memory.Ignored.Contains(item.Song.Id));
        RefreshSongs();
        FillStart();
    }
}
