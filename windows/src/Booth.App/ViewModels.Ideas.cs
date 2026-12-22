using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Avalonia.Threading;
using Booth.Core;
using Booth.Core.Audio;
using Booth.Core.FLStudio;
using Booth.Core.Ideas;
using Booth.Core.Model;
using Booth.Core.Music;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Booth.App;

/// One answer in a row of choices. Value null = "Let Booth decide".
public sealed partial class IdeaChip(IdeaRow row, object? value, string title) : ObservableObject
{
    public object? Value { get; } = value;
    public string Title { get; } = title;
    [ObservableProperty] bool isSelected;
    [RelayCommand] void Pick() => row.Pick(this);
}

/// Mood, type, ambience, style or genre: its answers, and a lock that holds the answer for all three ideas.
public sealed partial class IdeaRow : ObservableObject
{
    public IdeaField Field { get; }
    public string Title => Field.ToString();
    readonly string about;
    /// Only a locked genre holds for all three ideas, so its line follows the lock.
    public string About => Field != IdeaField.Genre || Value is null ? about
        : Locked ? "All three ideas stay in it" : "The surprise idea may leave it";
    public ObservableCollection<IdeaChip> Chips { get; } = [];
    /// What Booth would pick from the voice alone.
    [ObservableProperty] string hears = "";
    [ObservableProperty] bool locked;

    public IdeaRow(IdeaField field, string about, IEnumerable<(object, string)> answers)
    {
        (Field, this.about) = (field, about);
        Chips.Add(new IdeaChip(this, null, "Let Booth decide") { IsSelected = true });
        foreach (var (v, t) in answers) Chips.Add(new IdeaChip(this, v, t));
    }

    public object? Value => Chips.FirstOrDefault(c => c.IsSelected)?.Value;
    public bool CanLock => Value is not null;
    public bool ShowsHears => Value is null && Hears.Length > 0;
    public string LockLabel => Locked ? "Locked" : "Lock";
    public string LockTip => Locked ? $"All three ideas keep this {Title.ToLowerInvariant()}. Click to let two of them try something else."
                                    : $"Lock it to keep this {Title.ToLowerInvariant()} in all three ideas";

    /// The answer Booth filled in from past songs.
    public object? Usual { get; set; }
    public bool IsUsual => Usual is not null && Equals(Usual, Value);

    public void Pick(IdeaChip chip)
    {
        foreach (var c in Chips) c.IsSelected = c == chip;
        if (chip.Value is null) Locked = false;
        Raise();
    }

    public void Set(object? value, bool isLocked)
    {
        Pick(Chips.FirstOrDefault(c => Equals(c.Value, value)) ?? Chips[0]);
        Locked = isLocked && CanLock;
    }

    [RelayCommand] void ToggleLock() => Locked = CanLock && !Locked;
    partial void OnLockedChanged(bool value) => Raise();
    partial void OnHearsChanged(string value) => Raise();
    void Raise() { foreach (var n in new[] { nameof(About), nameof(CanLock), nameof(ShowsHears), nameof(LockLabel), nameof(LockTip), nameof(IsUsual) }) OnPropertyChanged(n); }
}

/// One of the three ideas, with its own play button.
public sealed partial class IdeaCard(Idea idea, int number, bool chosen, Arrangement song) : ObservableObject
{
    public Idea Idea { get; } = idea;
    public string Number { get; } = number.ToString();
    public string Role => Idea.Role switch
    {
        IdeaRole.Closest => "CLOSEST MATCH", IdeaRole.DifferentFeel => "DIFFERENT FEEL", IdeaRole.Surprise => "SURPRISE", _ => "MORE LIKE THAT",
    };
    public string Title => Idea.Title;
    public string Why => Idea.Why;
    public string Chords => Idea.ChordNames;
    /// "Jazz keys · Warm sub · Dusty kit"
    public string Band => string.Join(" · ", Idea.Lanes.Where(l => !l.Muted && l.Role is not (LaneRole.Click or LaneRole.Vocal)).Select(l => l.Sound));
    public string Facts => string.Join(" · ", new[]
    {
        Idea.Spec.Groove is { } g ? $"{g.Title()} drums" : "No drums", Idea.Spec.Ambience.Title(), $"{Math.Round(song.ExactBpm)} BPM",
    });
    /// This idea is the song now.
    public bool Chosen { get; } = chosen;
    [ObservableProperty] bool playing;
    /// Where the playhead is, 0..100, shared by the three so switching keeps your place.
    [ObservableProperty] double progress;
    public string PlayTip => Playing ? "Stop" : $"Play from the same spot (key {Number})";
    partial void OnPlayingChanged(bool value) => OnPropertyChanged(nameof(PlayTip));
}

public sealed partial class IdeaTempoChip(double bpm, string title, string tip, bool on) : ObservableObject
{
    public double Bpm { get; } = bpm;
    public string Title { get; } = title;
    public string Tip { get; } = tip;
    public bool IsSelected { get; } = on;
}

// "Three ideas for my vocal": bring a vocal, check what Booth heard, say what you want (or don't), compare three.
public sealed partial class MainViewModel
{
    public ObservableCollection<IdeaRow> IdeaRows { get; } = [];
    public ObservableCollection<IdeaCard> IdeaCards { get; } = [];
    public ObservableCollection<IdeaTempoChip> IdeaTempos { get; } = [];
    public ObservableCollection<MusicalKey> IdeaKeys { get; } = [];
    MusicalKey? ideaKey;
    Guid? ideaRowsFor;
    bool listenWhenPicked;
    double ideaPosition;

    void InitIdeas()
    {
        static IEnumerable<(object, string)> All<T>(Func<T, string> title) where T : struct, Enum => Enum.GetValues<T>().Select(v => ((object)v, title(v)));
        IdeaRows.Add(new IdeaRow(IdeaField.Mood, "How it should feel", All<Mood>(m => m.ToString())));
        IdeaRows.Add(new IdeaRow(IdeaField.Type, "How big the production is", All<Production>(p => p.Title())));
        IdeaRows.Add(new IdeaRow(IdeaField.Ambience, "The space around your voice", All<Ambience>(a => a.Title())));
        IdeaRows.Add(new IdeaRow(IdeaField.Style, "How the band plays", All<Feel>(f => f.Title())));
        IdeaRows.Add(new IdeaRow(IdeaField.Genre, "The kind of song it becomes", All<Genre>(g => g.Title())));
        PropertyChanged += OnIdeasDependency;
    }

    /// The rest of the app doesn't need to know about this screen: it follows the shared state from here.
    void OnIdeasDependency(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(HasTakes): RefreshIdeas(); break;   // raised each time the song on screen is refreshed
            case nameof(Screen): OnPropertyChanged(nameof(IsIdeas)); RefreshIdeas(); break;
            case nameof(Busy) or nameof(Recording) or nameof(Rolling): RaiseIdeas(); break;
            case nameof(StartMode): OnPropertyChanged(nameof(ShowsVibe)); break;
            case nameof(Previewing): foreach (var c in IdeaCards) c.Playing = Previewing == "idea:" + c.Idea.Id; RaiseIdeas(); break;
            case nameof(PositionSeconds) when IsIdeas && Previewing?.StartsWith("idea:") == true:
                ideaPosition = PositionSeconds;
                foreach (var c in IdeaCards) c.Progress = Ideas is { ClipSeconds: > 0 } s ? Math.Clamp(ideaPosition / s.ClipSeconds * 100, 0, 100) : 0;
                break;
        }
    }

    IdeasState? Ideas => Song?.Ideas;
    public bool IsIdeas => Screen == Screen.Ideas;
    /// The vibe box, genre and key don't apply to a song sheet, or to ideas (which ask on their own screen).
    public bool ShowsVibe => NotSheetMode && StartMode != "ideas";
    static bool ChoosingIdeas(Song s) => s.Ideas is { Chosen: null } && s.Guide is { Finished: false };

    /// Booth has listened to the take that's in the song now.
    public bool IdeasHeard => Ideas is { Traits: not null } i && i.Take == Song?.CurrentTake?.Number;
    public bool IdeasNeedVocal => !IdeasHeard;
    public bool IdeasWaiting => IdeasHeard && IdeaCards.Count == 0;
    public bool HasIdeas => IdeasHeard && IdeaCards.Count > 0;
    public bool CanListenIdeas => HasTakes && !Recording && !IsBusy;
    public bool CanMakeIdeas => IdeasHeard && !Recording && !IsBusy;
    public bool IdeasGridOpen => Ideas is { GridFixed: false };
    public bool IdeasGridFixed => Ideas is { GridFixed: true };
    /// Songs that already play get their "Three ideas" button in the studio.
    public bool CanHaveIdeas => Song is { } s && Producer.CanHaveIdeas(s);
    public bool IdeasFromStudio => Song?.Versions.Count > 0;
    public string IdeaVocalLine => Song?.CurrentTake is { } t ? (string.IsNullOrEmpty(t.Note) ? $"Take {t.Number}" : t.Note) : "";
    public string IdeaRecordLabel => Recording ? $"Stop · {BoothColors.Time(PositionSeconds)}" : HasTakes ? "Sing it again" : "Sing it now";

    public string IdeaHeardLine
    {
        get
        {
            if (Ideas?.Traits is not { } t) return "";
            var pace = t.NotesPerSecond > 3.5 ? "lots of notes" : t.LongNotes > 0.5 ? "long, held notes" : "an even pace";
            var parts = new List<string> { $"{t.Phrases.Count} {(t.Phrases.Count == 1 ? "line" : "lines")}", $"{NoteName(t.LowNote)} to {NoteName(t.HighNote)}", pace };
            if (t.Brightness is { } b) parts.Add(b > 0.6 ? "a bright tone" : b < 0.3 ? "a dark tone" : "a warm tone");
            if (t.DynamicsDb > 14) parts.Add("big swells");
            return string.Join(" · ", parts);
        }
    }
    public bool IdeaNoisy => IdeasHeard && Ideas?.Traits?.Noisy == true;
    public string IdeaPartsLine => Ideas is { } i ? i.PartsFound ? "Booth found the chorus: the tune that comes back." : "No tune came back clearly, so the parts are every 8 bars." : "";
    public string IdeaTempoLine => Song is { } s ? $"{Math.Round(s.Arrangement.ExactBpm)} BPM · {s.Arrangement.Key.LongName} · from your song" : "";
    public bool IdeaFreeTime => Ideas?.FreeTime == true;
    public string IdeaClickLabel => Previewing == "idea-click" ? "Stop" : "Check it with a click";
    public MusicalKey? IdeaKey
    {
        get => ideaKey;
        set
        {
            if (value is null || value == ideaKey || Song is not { } s) return;
            ideaKey = value;
            StopAll();
            Producer.SetIdeaKey(s, value);
            RefreshSong();
        }
    }
    public string IdeasMakeLabel => HasIdeas ? SameIdeaChoices ? "Three new ideas" : "Make three ideas again" : "Make three ideas";
    bool SameIdeaChoices => Ideas is { } i && IdeaChoicesNow() is var c && c with { Locked = i.Choices.Locked } == i.Choices && c.Locked.SequenceEqual(i.Choices.Locked.Order());
    public string IdeasTitle => HasIdeas ? "Which one is your song?" : IdeasHeard ? "What should it become?" : "Bring your vocal";
    public string IdeasIntro => HasIdeas ? $"The same {Math.Round(Ideas!.ClipSeconds)} seconds of your song, three ways, all equally loud. Switch while it plays and it keeps your place. Keys 1, 2 and 3 work too."
        : IdeasHeard ? "Check what Booth heard, pick what you already know you want, and leave the rest to Booth. You get three different ideas to compare."
        : "Just your voice: no music behind it. Booth listens for your tempo, key, range and phrasing, then makes three different songs around it.";
    public string IdeasNote => Producer.Engine is FlStudioEngine ? "FL Studio renders them, so close it first if it's open." : $"{EngineName} renders them.";

    static string NoteName(double midi) => ((int)Math.Round(midi)) is var n ? $"{new[] { "C", "C♯", "D", "E♭", "E", "F", "F♯", "G", "A♭", "A", "B♭", "B" }[((n % 12) + 12) % 12]}{n / 12 - 1}" : "";

    IdeaChoices IdeaChoicesNow()
    {
        T? Of<T>(IdeaField f) where T : struct => IdeaRows.First(r => r.Field == f).Value as T?;
        return new IdeaChoices
        {
            Mood = Of<Mood>(IdeaField.Mood), Type = Of<Production>(IdeaField.Type), Ambience = Of<Ambience>(IdeaField.Ambience),
            Style = Of<Feel>(IdeaField.Style), Genre = Of<Genre>(IdeaField.Genre),
            Locked = IdeaRows.Where(r => r.Locked).Select(r => r.Field).Order().ToList(),
        };
    }

    void RefreshIdeas()
    {
        if (!IsIdeas) { OnPropertyChanged(nameof(CanHaveIdeas)); return; }
        var state = Ideas;
        if (ideaRowsFor != Song?.Id)
        {
            ideaRowsFor = Song?.Id;
            ideaPosition = 0;
            var c = state?.Choices ?? new IdeaChoices();
            static object? Of(IdeaChoices? c, IdeaField f) => f switch { IdeaField.Mood => c?.Mood, IdeaField.Type => c?.Type, IdeaField.Ambience => c?.Ambience, IdeaField.Style => c?.Style, _ => c?.Genre };
            foreach (var r in IdeaRows)
            {
                r.Usual = Of(state?.Usual, r.Field);
                r.Set(Of(c, r.Field), c.Locked.Contains(r.Field));
            }
        }
        foreach (var r in IdeaRows)
            r.Hears = !IdeasHeard || state?.Heard is not { } h ? "" : r.Field switch
            {
                IdeaField.Mood => h.Mood.ToString(), IdeaField.Type => h.Type.Title(), IdeaField.Ambience => h.Ambience.Title(), IdeaField.Style => h.Style.Title(), _ => h.Genre.Title(),
            };

        IdeaTempos.Clear();
        var keys = new List<MusicalKey>();
        if (Song is { } s && IdeasHeard && IdeasGridOpen)
        {
            foreach (var o in Producer.IdeaTempos(s))
            {
                var bpm = double.Parse(o.Id[2..], CultureInfo.InvariantCulture);
                IdeaTempos.Add(new IdeaTempoChip(bpm, o.Title, o.Detail, Math.Abs(bpm - s.Arrangement.ExactBpm) < 0.01));
            }
            keys = Producer.IdeaKeys(s);
            if (!keys.Contains(s.Arrangement.Key)) keys.Insert(0, s.Arrangement.Key);
        }
        if (!keys.SequenceEqual(IdeaKeys))
        {
            // The drop-down forgets its answer when its list changes: clear it first, so setting it again counts.
            ideaKey = null;
            OnPropertyChanged(nameof(IdeaKey));
            IdeaKeys.Clear();
            foreach (var k in keys) IdeaKeys.Add(k);
        }
        ideaKey = keys.Count > 0 ? Song!.Arrangement.Key : null;

        IdeaCards.Clear();
        if (Song is { } song && IdeasHeard)
            foreach (var (i, n) in state!.Ideas.Select((i, n) => (i, n)).Where(x => x.i.Clip is { } f && File.Exists(f)))
                IdeaCards.Add(new IdeaCard(i, n + 1, i.Id == state.Chosen, song.Arrangement)
                {
                    Playing = Previewing == "idea:" + i.Id, Progress = state.ClipSeconds > 0 ? Math.Clamp(ideaPosition / state.ClipSeconds * 100, 0, 100) : 0,
                });
        RaiseIdeas();

        if (listenWhenPicked && HasTakes && !IdeasHeard && !IsBusy)
        {
            listenWhenPicked = false;
            Dispatcher.UIThread.Post(() => ListenIdeasCommand.Execute(null));
        }
    }

    void RaiseIdeas()
    {
        foreach (var n in new[]
                 {
                     nameof(IdeasHeard), nameof(IdeasNeedVocal), nameof(IdeasWaiting), nameof(HasIdeas), nameof(CanListenIdeas), nameof(CanMakeIdeas), nameof(IdeasGridOpen),
                     nameof(IdeasGridFixed), nameof(CanHaveIdeas), nameof(IdeasFromStudio), nameof(IdeaVocalLine), nameof(IdeaRecordLabel), nameof(IdeaHeardLine), nameof(IdeaNoisy),
                     nameof(IdeaPartsLine), nameof(IdeaTempoLine), nameof(IdeaFreeTime), nameof(IdeaClickLabel), nameof(IdeaKey), nameof(IdeasMakeLabel), nameof(IdeasTitle), nameof(IdeasIntro), nameof(IdeasNote),
                 })
            OnPropertyChanged(n);
    }

    // ---------- getting here ----------

    /// Start screen → "Three ideas for my vocal": asks for the file straight away.
    void StartIdeas()
    {
        Steps.Clear();
        Transcript.Clear();
        LastSummary = null;
        Song = Producer.StartIdeas(NewTitle, StartFresh);
        RefreshSongs();
        Screen = Screen.Ideas;
        PickIdeaVocal();
    }

    /// Studio → three ideas for the take in this song. The song stays as it is until one of them is kept.
    [RelayCommand]
    async Task OpenIdeas()
    {
        if (Song is not { } s || IsBusy || !CanHaveIdeas) return;
        StopAll();
        s.Ideas ??= new IdeasState();
        Screen = Screen.Ideas;
        if (!IdeasHeard) await ListenIdeas();
    }

    /// Back to the finished song, exactly as it was left.
    [RelayCommand]
    void CloseIdeas()
    {
        StopAll();
        Screen = Screen.Studio;
        RefreshSong();
    }

    // ---------- the vocal ----------

    [RelayCommand]
    void PickIdeaVocal()
    {
        StopAll();
        listenWhenPicked = true;
        PickVocal();
    }

    [RelayCommand]
    void RecordIdeaVocal()
    {
        listenWhenPicked = false;
        if (!Recording) StopAll();
        ToggleRecord();
        // The microphone is only on while recording here.
        if (!Recording) Audio.StopListening();
        RaiseIdeas();
    }

    [RelayCommand]
    async Task ListenIdeas()
    {
        if (Song is not { } s || !HasTakes) return;
        StopAll();
        await Run("Booth is listening closely to your vocal", ct => Producer.ListenForIdeasAsync(s, ct));
        RefreshSongs();
        OnPropertyChanged(nameof(SongTitle));
    }

    [RelayCommand]
    async Task PickIdeaTempo(IdeaTempoChip t)
    {
        if (Song is not { } s || t.IsSelected || IsBusy) return;
        StopAll();
        ideaPosition = 0;
        await Run($"Lining your vocal up at {t.Title}", ct => Task.Run(() => Producer.SetIdeaTempo(s, t.Bpm), ct));
    }

    [RelayCommand]
    void ToggleFreeTime()
    {
        if (Song is not { } s || IsBusy) return;
        StopAll();
        Producer.SetFreeTime(s, !IdeaFreeTime);
        RefreshSong();
    }

    [RelayCommand]
    async Task IdeaClick()
    {
        if (Song is not { } s) return;
        if (Previewing == "idea-click") { StopAll(); return; }
        StopAll();
        string? file = null;
        await Run("Adding a click to your vocal", ct => Task.Run(() => file = Producer.IdeaClickPreview(s), ct));
        if (file is null) return;
        playOffset = 0;
        Audio.Play(file);
        Rolling = true;
        Previewing = "idea-click";
    }

    // ---------- the ideas ----------

    [RelayCommand] Task MakeIdeas() => MakeIdeasFor(null);
    [RelayCommand] Task MoreLikeIdea(IdeaCard c) => MakeIdeasFor(c);

    async Task MakeIdeasFor(IdeaCard? like)
    {
        if (Song is not { } s || !CanMakeIdeas) return;
        StopAll();
        var choices = IdeaChoicesNow();
        var what = like is null ? "Making three ideas" : $"Making three more like “{like.Title}”";
        var done = false;
        await Run(what, async ct =>
        {
            try
            {
                await Producer.MakeIdeasAsync(s, choices, like?.Idea, n => Dispatcher.UIThread.Post(() =>
                {
                    if (!done && IsBusy) Busy = n < 3 ? $"{what} · {n} of 3 rendered" : $"{what} · matching how loud they are";
                }), ct);
            }
            finally { done = true; }
        });
        ideaPosition = 0;
        RefreshIdeas();
    }

    /// Plays an idea from wherever the last one was, so the same bar can be compared.
    [RelayCommand]
    void PlayIdea(IdeaCard c)
    {
        if (IsBusy || Recording || c.Idea.Clip is not { } file || !File.Exists(file)) return;
        var stop = c.Playing;
        var at = ideaPosition;
        StopAll();
        if (stop) return;
        if (at >= (Ideas?.ClipSeconds ?? 0) - 0.5) at = 0;
        playOffset = 0;
        Audio.Play(file, TimeSpan.FromSeconds(at));
        PositionSeconds = at;
        Rolling = true;
        Previewing = "idea:" + c.Idea.Id;
    }

    public void PlayIdeaNumber(int n) { if (n >= 1 && n <= IdeaCards.Count) PlayIdea(IdeaCards[n - 1]); }

    [RelayCommand]
    async Task UseIdea(IdeaCard c)
    {
        if (Song is not { } s || IsBusy) return;
        StopAll();
        var before = s.Versions.Count;
        await Run($"Making “{c.Title}” your song", ct => Producer.UseIdeaAsync(s, c.Idea, ct));
        if (s.Versions.Count == before) return;
        Dirty = false;
        PositionSeconds = 0;
        RefreshSongs();
        Screen = Screen.Studio;
        RefreshSong();
    }
}
