using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Booth.Core;
using Booth.Core.Agent;
using Booth.Core.Ardour;
using Booth.Core.Audio;
using Booth.Core.Engine;
using Booth.Core.FLStudio;
using Booth.Core.Memory;
using Booth.Core.Model;
using Booth.Core.Music;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Booth.App;

public enum Screen { Start, Record, Studio, Guide, SoundCheck, Jam, Ideas, Quick }
public enum Sheet { None, Sound, Vocal, Settings, Confirm, Lyrics, Memory }

public static class BoothColors
{
    public static readonly Color Coral = Color.Parse("#FF6A3D");
    public static readonly Color Lilac = Color.Parse("#B9A8FF");
    public static readonly Color Blue = Color.Parse("#7FB2FF");
    public static readonly Color Mist = Color.Parse("#C9C3D1");
    public static readonly Color Mint = Color.Parse("#7EE0A8");
    public static readonly Color Haze = Color.Parse("#9A93A3");

    public static IBrush Lane(LaneRole r) => new SolidColorBrush(r switch
    {
        LaneRole.Vocal => Coral, LaneRole.Keys => Lilac, LaneRole.Bass => Blue, LaneRole.Drums => Mist,
        LaneRole.Pad => Mint, LaneRole.Click => Haze, _ => Color.Parse("#E8C27A"),
    });

    public static string Time(double s)
    {
        var t = Math.Max(0, (int)Math.Floor(s));
        return $"{t / 60}:{t % 60:00}";
    }
}

// ---------- item view models ----------

public partial class Choice<T>(T value, string title) : ObservableObject
{
    public T Value { get; } = value;
    public string Title { get; } = title;
    [ObservableProperty] bool isSelected;
}

public sealed class StartMode(string id, string icon, string title, string text)
{
    public string Id { get; } = id;
    public Geometry Icon { get; } = (Geometry)Avalonia.Application.Current!.FindResource(icon)!;
    public string Title { get; } = title;
    public string Text { get; } = text;
}

public sealed partial class StartModeItem(StartMode mode) : ObservableObject
{
    public StartMode Mode { get; } = mode;
    [ObservableProperty] bool isSelected;
}

public sealed partial class SongItem(Song song, Action<SongItem>? rename = null, Action<SongItem>? delete = null, Action<SongItem>? learn = null, bool learns = true) : ObservableObject
{
    [RelayCommand] void Rename() => rename?.Invoke(this);
    [RelayCommand] void Delete() => delete?.Invoke(this);
    [RelayCommand] void ToggleLearning() => learn?.Invoke(this);
    public string LearnLabel => learns ? "Don't learn from this song" : "Learn from this song";
    public Song Song { get; } = song;
    public string Title => Song.Title;
    public string Subtitle => Song.Subtitle;
    [ObservableProperty] bool isSelected;
    /// Renaming this song in place, in the Start screen's list.
    [ObservableProperty] bool isRenaming;
    [ObservableProperty] string renameText = "";
}

public sealed partial class LaneRow(MainViewModel owner, Lane lane) : ObservableObject
{
    public Lane Lane { get; } = lane;
    public string Title => Lane.Role.Title();
    public string SoundLabel => Lane.Role == LaneRole.Vocal ? Lane.Sound : $"{Lane.Sound} ▾";
    public IBrush Color => BoothColors.Lane(Lane.Role);
    public bool IsVocal => Lane.Role == LaneRole.Vocal;
    public bool CanPickSound => Lane.Role is LaneRole.Keys or LaneRole.Bass or LaneRole.Pad or LaneRole.Drums;
    public int TotalBars => owner.Song?.Arrangement.TotalBars ?? 40;
    public string FxLabel => owner.Song is { VocalEffects: false } ? "Dry" + (Extras > 0 ? $" + {Extras}" : "") : $"FX {4 + Extras}";
    /// Tuning and harmonies count as one effect each.
    int Extras => owner.Song is { Tuning: var t } ? (t.Tunes ? 1 : 0) + (t.Harmonizes ? 1 : 0) : 0;

    /// Bars where the lane plays, as (startBar, bars) spans.
    public IReadOnlyList<(int, int)> Spans
    {
        get
        {
            if (owner.Song is not { } s) return [];
            var a = s.Arrangement;
            var sing = a.Sections.Where(x => x.Kind is not SectionKind.Intro and not SectionKind.Outro);
            return Lane.Role switch
            {
                LaneRole.Vocal => s.Takes.Count == 0 ? [] : s.Guide is not null ? [(1, a.TotalBars)] : sing.Select(x => (x.StartBar, x.Bars)).ToList(),
                LaneRole.Bass => a.Sections.Where(x => x.Kind != SectionKind.Intro).Select(x => (x.StartBar, x.Bars)).ToList(),
                LaneRole.Pad => a.Strings ? a.Sections.Where(x => x.Kind == SectionKind.Chorus).Select(x => (x.StartBar, x.Bars)).ToList() : [],
                _ => [(1, a.TotalBars)],
            };
        }
    }

    /// Slider position 0..100 for -30..+6 dB (same mapping as the Mac's LaneRow).
    public double Position
    {
        get => Math.Clamp((Lane.LevelDb + 30) / 36 * 100, 0, 100);
        set
        {
            var db = Math.Round(value / 100 * 36 - 30);
            if (Math.Abs(Lane.LevelDb - db) < 0.01) return;
            owner.Producer.SetLevel(owner.Song!, Lane.Role, db);
            OnPropertyChanged();
            OnPropertyChanged(nameof(PositionText));
            owner.MarkDirty();
        }
    }
    public string PositionText => $"{(int)Position}";

    public bool Muted => Lane.Muted;

    [RelayCommand]
    void ToggleMute()
    {
        owner.Producer.ToggleMute(owner.Song!, Lane.Role);
        OnPropertyChanged(nameof(Muted));
        owner.MarkDirty();
    }
}

public sealed class VersionTab(SongVersion v, bool current)
{
    public SongVersion Version { get; } = v;
    public string Label => IsCurrent ? $"v{Version.Number} · {Version.Label}" : $"v{Version.Number}";
    public bool IsCurrent { get; } = current;
}

public sealed partial class CompareItem(SongVersion v) : ObservableObject
{
    public SongVersion Version { get; } = v;
    [ObservableProperty] bool playing;
    public string Label => Playing ? $"■ v{Version.Number}" : $"v{Version.Number}";
    partial void OnPlayingChanged(bool value) => OnPropertyChanged(nameof(Label));
}

public sealed class TakeItem(Take t, string note, bool chosen, bool live = false, int? liveScore = null)
{
    public Take Take { get; } = t;
    public string Label => $"T{Take.Number}";
    public string Note { get; } = note;
    public bool Chosen { get; } = chosen;
    public bool Live { get; } = live;
    public int? Score => Live ? liveScore : Take.InKey;
    public string ScoreText => Score is int s ? $"{s}% in key" : "";
    public bool Good => Score >= 80;
}

public sealed class GenreChoice(Genre v, string t) : Choice<Genre>(v, t);
public sealed class StyleChoice(DrumStyle v, string t) : Choice<DrumStyle>(v, t);
public sealed class TextChoice(string v, string t) : Choice<string>(v, t);

public sealed class Bubble(string text, bool mine, string? meta = null)
{
    public string Text { get; } = text;
    public bool Mine { get; } = mine;
    /// Under Booth's replies: what the reply cost ("8.2k tokens · 2 calls · $0.04", or "free").
    public string? Meta { get; } = meta;
    public bool HasMeta => Meta is not null;
}

public sealed partial class GuideOptionItem(GuideOption o, bool inSong) : ObservableObject
{
    public GuideOption Option { get; } = o;
    public string Id => Option.Id;
    public string Title => Option.Title;
    public string Detail => Option.Detail;
    public bool Pick => Option.Pick;
    public string PickLabel => Option.Usual ? "Your usual" : "Booth's pick";
    public bool InSong { get; } = inSong;
    [ObservableProperty] bool isChosen;
    [ObservableProperty] bool isPreviewing;
    public string PreviewLabel => IsPreviewing ? "Stop" : "Preview";
    partial void OnIsPreviewingChanged(bool value) => OnPropertyChanged(nameof(PreviewLabel));
}

public sealed class ChecklistItem(GuideStep step, GuideMark mark, bool now, string detail, bool canVisit = false)
{
    public GuideStep Step { get; } = step;
    /// Click a step to open it: done steps can be redone, in any order.
    public bool CanVisit { get; } = canVisit || now;
    public string Tip => now ? "You're on this step" : canVisit ? (mark == GuideMark.Todo ? "Go to this step" : "Go back and redo this step") : "Needs an earlier step first";
    public string Need => Step.Need();
    public string Detail { get; } = mark == GuideMark.Skipped ? "Skipped" : detail;
    public bool Accepted { get; } = mark == GuideMark.Accepted;
    public bool Skipped { get; } = mark == GuideMark.Skipped;
    public bool Now { get; } = now && mark == GuideMark.Todo;
    /// The step on screen, when it was already done (being redone).
    public bool Current { get; } = now;
    public bool Todo { get; } = mark == GuideMark.Todo && !now;
}

public sealed partial class KitCard(DrumKit kit, bool now, string detail) : ObservableObject
{
    public DrumKit Kit { get; } = kit;
    public string Name => Kit.Name();
    public string Tag => now ? "NOW" : Kit.Tag();
    public string Detail { get; } = detail;
    [ObservableProperty] bool isSelected;
}

public sealed partial class InstrumentCard(InstrumentChoice choice, bool now) : ObservableObject
{
    public InstrumentChoice Choice { get; } = choice;
    public string Name => Choice.Name;
    public string Detail => Choice.Detail;
    public bool Now { get; } = now;
    [ObservableProperty] bool isSelected;
}

/// One kind of instrument in the sound picker. One is open at a time: FL Studio's templates have well over a hundred sounds.
public sealed partial class InstrumentGroup(string title, IReadOnlyList<InstrumentCard> cards) : ObservableObject
{
    public string Title { get; } = title;
    public IReadOnlyList<InstrumentCard> Cards { get; } = cards;
    public string Label => $"{Title} · {Cards.Count}";
    [ObservableProperty] bool isOpen;
}

public sealed partial class FxCard(MainViewModel owner, string id, string name, string plugin, string lo, string hi, string about) : ObservableObject
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public string Plugin { get; } = plugin;
    public string Lo { get; } = lo;
    public string Hi { get; } = hi;
    public string About { get; } = about;
    public bool HasArrow => Id != "space";
    [ObservableProperty] bool isOpen;

    public double Value
    {
        get => owner.FxValue(Id) * 100;
        set { owner.SetFxValue(Id, value / 100); OnPropertyChanged(); OnPropertyChanged(nameof(IsOn)); }
    }
    public bool IsOn => Id == "smooth" || Id == "tone" || owner.FxValue(Id) > 0.01;
    public void Refresh() { OnPropertyChanged(nameof(Value)); OnPropertyChanged(nameof(IsOn)); }

    [RelayCommand] void Open() => owner.ShowFx(this);
}

public sealed class Detail(string name, string value)
{
    public string Name { get; } = name;
    public string Value { get; } = value;
}

// ---------- the app ----------

public sealed partial class MainViewModel : ObservableObject
{
    public Settings Settings { get; } = Settings.Load();
    public AudioIO Audio { get; } = new();
    public Producer Producer { get; private set; } = null!;
    public FlStudioInstall FlInstall { get; } = new();
    readonly DispatcherTimer clock;

    [ObservableProperty] Screen screen = Screen.Start;
    [ObservableProperty] Sheet sheet = Sheet.None;
    [ObservableProperty] Song? song;
    [ObservableProperty] string? busy;
    [ObservableProperty] string? error;
    [ObservableProperty] string engineStatus = "Checking the studio engine";
    [ObservableProperty] bool engineReady;
    [ObservableProperty] bool engineOffline = true;
    [ObservableProperty] bool dirty;

    // start form
    /// Empty means Booth names the song (from the vibe, the vocal file, the key...).
    [ObservableProperty] string newTitle = "";
    const string ExampleVibe = "Mellow lo-fi for a rainy night. Soft piano, lazy drums. Keep my voice close and intimate.";
    [ObservableProperty] string newVibe = ExampleVibe;
    [ObservableProperty] Genre newGenre = Genre.Lofi;
    [ObservableProperty] MusicalKey newKey = new(9, true);
    [ObservableProperty] int newBpm = Genre.Lofi.DefaultBpm();
    [ObservableProperty] bool newStrings;
    [ObservableProperty] string startMode = "band";

    // transport
    [ObservableProperty] bool rolling;
    [ObservableProperty] bool recording;
    [ObservableProperty] double positionSeconds;
    [ObservableProperty] string? previewing;
    [ObservableProperty] string askText = "";
    [ObservableProperty] bool thinking;
    [ObservableProperty] string? lastSummary;

    public ObservableCollection<SongItem> Songs { get; } = [];
    public ObservableCollection<GenreChoice> GenreChips { get; } = [];
    public ObservableCollection<StartModeItem> StartModes { get; } = [];
    public ObservableCollection<LaneRow> Lanes { get; } = [];
    public ObservableCollection<VersionTab> VersionTabs { get; } = [];
    public ObservableCollection<CompareItem> Compare { get; } = [];
    public ObservableCollection<TakeItem> Takes { get; } = [];
    public ObservableCollection<StudioStep> Steps { get; } = [];
    public ObservableCollection<Bubble> Transcript { get; } = [];
    public ObservableCollection<GuideOptionItem> GuideOptions { get; } = [];
    public ObservableCollection<ChecklistItem> Checklist { get; } = [];
    public ObservableCollection<KitCard> Kits { get; } = [];
    public ObservableCollection<InstrumentCard> Instruments { get; } = [];
    /// The same cards, by kind: the ones that suit the lane first.
    public ObservableCollection<InstrumentGroup> InstrumentGroups { get; } = [];
    public ObservableCollection<StyleChoice> DrumStyles { get; } = [];
    public ObservableCollection<TextChoice> VocalPresets { get; } = [];
    public ObservableCollection<FxCard> FxChain { get; } = [];
    public ObservableCollection<Detail> FxDetails { get; } = [];
    public ObservableCollection<TextChoice> MasterStyles { get; } = [];

    public MusicalKey[] Keys { get; } = MusicalKey.All.ToArray();
    public OneTap[] OneTaps { get; } = Enum.GetValues<OneTap>();
    public PitchBuffer Pitch => Audio.Pitch;
    /// The mic button on the screens where Booth listens.
    public MicPickerViewModel MicPicker { get; }

    public MainViewModel()
    {
        foreach (var g in GenreInfo.Starters) GenreChips.Add(new GenreChoice(g, g.Title()) { IsSelected = g == NewGenre });
        StartModes.Add(new StartModeItem(new("band", "IconMic", "Record my voice", "Sing to a click and guide chords in the key and tempo above. Booth builds the band around your take.")));
        StartModes.Add(new StartModeItem(new("raw", "IconWaveMic", "Sing it raw", "No click, no chords. Sing your version first; Booth finds the tempo and chords from your voice, step by step.")));
        StartModes.Add(new StartModeItem(new("overSong", "IconMusicList", "Sing over a song", "Drop in a backing track and record on top. Booth takes the tempo from the song.")));
        StartModes.Add(new StartModeItem(new("file", "IconWave", "Use a vocal I have", "Voice memo, WAV, M4A or MP3. Booth listens to it and walks you through the rest.")));
        StartModes.Add(new StartModeItem(new("ideas", "IconSparkles", "Three ideas for my vocal", "Booth studies your voice and makes three different songs around it, from the mood, style and genre you choose. Compare them and keep one.")));
        StartModes.Add(new StartModeItem(new("sheet", "IconMusicList", "From a song sheet", "Paste a song sheet from Gemini, ChatGPT or Claude: key, tempo, rhythm, chords per bar, lyric cues. Booth builds the band to match, runs a sound check, and you record.")));
        StartModes.Add(new StartModeItem(new("jam", "IconSparkle", "Jam live", "Just start singing. Booth's band finds your key and follows you live: chords, groove and energy. Keep the best part as a song.")));
        StartModes[0].IsSelected = true;
        Audio.Level += peak => Dispatcher.UIThread.Post(() => OnMicLevel(peak));
        foreach (var st in Enum.GetValues<DrumStyle>()) DrumStyles.Add(new StyleChoice(st, st.Title()));
        foreach (var p in VocalSound.Presets) VocalPresets.Add(new TextChoice(p.Name, p.Name));
        foreach (var m in Mastering.Styles) MasterStyles.Add(new TextChoice(m, Mastering.Title(m)) { IsSelected = m == "gentle" });
        FxChain.Add(new FxCard(this, "tone", "Tone", "Booth EQ", "Dark", "Bright", "Shapes how bright or full your voice sounds. Booth already tames the low rumble."));
        FxChain.Add(new FxCard(this, "smooth", "Smoothness", "Booth Compressor", "Dynamic", "Even", "Evens out loud and quiet words so every line sits forward in the mix."));
        FxChain.Add(new FxCard(this, "echo", "Echo", "Booth Delay", "Off", "Dreamy", "Repeats the end of your lines in time with the song (quarter notes)."));
        FxChain.Add(new FxCard(this, "space", "Space", "Booth Reverb", "Dry", "Cathedral", "Puts your voice in a room. Small keeps it close and intimate."));

        Jam = new JamViewModel(this);
        InitIdeas();
        ConfigureEngine();
        RefreshSongs();
        FillStart();
        Audio.Stopped += () => Dispatcher.UIThread.Post(() => { if (PlayingInFl) return; Rolling = false; Previewing = null; foreach (var c in Compare) c.Playing = false; });
        clock = new DispatcherTimer(TimeSpan.FromMilliseconds(60), DispatcherPriority.Background, (_, _) => Tick());
        clock.Start();
        LoadSettingsForm();
        volume = Settings.Volume;
        Audio.Volume = (float)(Settings.Volume / 100);
        _ = CheckEngineAsync();
        AudioIO.PreferredMic = Settings.Mic;
        MicPicker = new MicPickerViewModel(this);
        Quick = new QuickVocalViewModel(this);
        Setup = new SetupViewModel(this);
    }

    void Tick()
    {
        var inFl = PlayingInFl;
        if (inFl || Audio.Playing || Audio.Recording)
        {
            if (inFl) TickFlLive();
            else PositionSeconds = Audio.Recording && !Audio.Playing ? recordClock.Elapsed.TotalSeconds : Audio.Position.TotalSeconds - playOffset;
            OnPropertyChanged(nameof(BarText));
            OnPropertyChanged(nameof(TimeText));
            OnPropertyChanged(nameof(Fraction));
            OnPropertyChanged(nameof(SectionName));
            OnPropertyChanged(nameof(TransportText));
            OnPropertyChanged(nameof(LiveTake));
            if (!inFl) KeepLooping();
            RaisePlayer();
        }
    }

    // ---------- derived state ----------

    public bool IsStart => Screen == Screen.Start;
    public bool IsRecord => Screen == Screen.Record;
    public bool IsStudio => Screen == Screen.Studio;
    public bool IsGuide => Screen == Screen.Guide;
    public bool IsJam => Screen == Screen.Jam;
    /// Record, Guide, Studio and Sound check share the song header.
    public bool IsSongScreen => !IsStart && !IsJam && !IsQuick;
    /// Live jamming (its own screen and audio).
    public JamViewModel Jam { get; }
    public bool HasSheet => Sheet is not (Sheet.None or Sheet.Confirm);
    public bool IsSoundSheet => Sheet == Sheet.Sound;
    public bool IsVocalSheet => Sheet == Sheet.Vocal;
    public bool IsLyricsSheet => Sheet == Sheet.Lyrics;
    public bool IsSettingsSheet => Sheet == Sheet.Settings;
    public bool IsBusy => Busy is not null;
    public bool HasError => Error is not null;
    public bool ShowToast => IsStart && (IsBusy || HasError);
    public bool HasSongs => Songs.Count > 0;
    public bool HasTakes => Song?.Takes.Count > 0;
    public bool BandMode => StartMode == "band";
    public string StartLabel => StartMode switch { "jam" => "Start jamming", "file" or "ideas" => "Bring in my vocal", "overSong" => "Choose the song", "sheet" => HasVocalSheet ? "Set up the booth" : "Build the band", _ => "Start singing" };
    public string StringsLabel => NewStrings ? "Strings ✓" : "+ Strings";
    public string BpmText => $"{NewBpm} BPM";
    public string KeyText => $"Key: {NewKey.LongName}";
    public bool CanStart => !IsBusy && (EngineReady || StartMode == "jam") && (StartMode != "sheet" || sheetPlan is not null || HasVocalSheet);
    public string EngineName => Producer.Engine.DisplayName;
    public string OpenInDawLabel => $"Open in {EngineName}";
    public IBrush EngineDot => new SolidColorBrush(EngineReady ? BoothColors.Mint : EngineOffline ? BoothColors.Haze : BoothColors.Coral);
    public string? BusyNote => Busy is not null && Producer.Engine is FlStudioEngine && !Busy.StartsWith("Opening") ? FlStudioInstall.RenderNotice : null;
    public bool HasBusyNote => BusyNote is not null;

    public string SongTitle => Song?.Title ?? "";
    public string SongMeta => Song is { } s ? $"{s.Arrangement.Bpm} BPM · {s.Arrangement.Key.Name}" : "";
    public string GenreText => Song?.Arrangement.Genre.Title() ?? "";
    public Arrangement? Arrangement => Song?.Arrangement;
    public IReadOnlyList<Section> Sections => Song?.Arrangement.Sections ?? [];
    public double SongSeconds => Song?.Seconds ?? 1;
    double playOffset;
    readonly System.Diagnostics.Stopwatch recordClock = new();
    public double Fraction => Math.Clamp(PositionSeconds / Math.Max(SongSeconds, 1), 0, 1);
    public int CurrentBar => Song is { } s ? Math.Clamp((int)(PositionSeconds / s.Arrangement.BarSeconds) + 1, 1, s.Arrangement.TotalBars) : 1;
    public string BarText => $"Bar {CurrentBar} of {Song?.Arrangement.TotalBars ?? 40}";
    public string TimeText => BoothColors.Time(PositionSeconds);
    public string TransportText => $"{BoothColors.Time(PositionSeconds)} / {BoothColors.Time(SongSeconds)}";
    public string? SectionName => Song?.Arrangement.Sections.FirstOrDefault(x => CurrentBar >= x.StartBar && CurrentBar < x.EndBar)?.Name;
    public string RecordEyebrow => Recording ? $"RECORDING TAKE {(Song?.Takes.Count ?? 0) + 1}" : Rolling ? "PLAYING" : "READY WHEN YOU ARE";
    public string RecordHint => Rolling || Recording ? "Sing through to the end" : "Press to record from the top";
    public string PitchCaption => $"Coral = your voice · lilac lines = notes of {Song?.Arrangement.Key.LongName ?? ""}";
    public TakeItem? LiveTake => Recording && Song is { } s
        ? new TakeItem(new Take { Number = s.Takes.Count + 1 }, "Recording…", false, live: true, liveScore: Pitch.Score) : null;
    public bool HasLiveTake => Recording;
    public bool NoTakes => !HasTakes && !Recording;
    public string TakesFooter => Producer.Engine is FlStudioEngine
        ? "Booth keeps every take. Tap one to put it in the song; FL Studio gets the processed vocal on its own track."
        : "Ardour keeps every take stacked on the vocal track, newest on top. Open in Ardour to comp lines by hand.";
    public bool Mastered => Song?.Mastered == true;
    public string MasterLine => Mastered ? $"{Mastering.Title(Song?.MasterStyle ?? "gentle")} · peaks at −1 dB" : "One tap: glue + loud, clean export";
    public bool HasSteps => Steps.Count > 0;
    public string StepsTitle => $"Studio steps · last {Math.Min(6, Steps.Count)} of {Steps.Count}";
    public IEnumerable<StudioStep> RecentSteps => Steps.Take(6).Reverse();
    public string LastStep => Steps.FirstOrDefault() is { } s ? $"{s.Tool} · {s.Detail}" : "";
    public bool CanUndo => (Song?.Versions.Count ?? 0) >= 2 && !IsBusy;
    public bool HasCompare => Compare.Count > 0;
    public string AskPlaceholder => "e.g. drums lighter in verse 2";
    public string AgentLine
    {
        get
        {
            if (Settings.Local)
                return Settings.LocalModelId is null ? "Pick a model on this computer in Settings to ask Booth"
                                                     : $"Ask Booth runs on this computer · {LocalModelName} · free";
            var a = Settings.Agent();
            return a.Ready ? $"Ask Booth uses {a.Provider.Name} · {(string.IsNullOrEmpty(a.Model) ? "default model" : a.Model)}"
                           : $"Add a {a.Provider.Name} key in Settings to ask Booth";
        }
    }

    // guide
    public GuideState? Guide => Song?.Guide;
    public string GuideRole => Guide?.Step.Role() ?? "";
    public string GuideStepText => Guide is { } g ? $"Step {(int)g.Step + 1} of {GuideStepInfo.All.Length}" : "";
    public string GuideTitle => Guide?.Step.Title() ?? "";
    public bool GuideCapture => Guide?.Step == GuideStep.Capture;
    public bool GuideChoosing => Guide is { } g && g.Step != GuideStep.Capture;
    public string GuideIntro => Guide is { } g ? (g.Step == GuideStep.Capture ? g.Source.CaptureIntro() : g.Step.Intro()) : "";
    public string? GuideFinding => Guide is { Step: GuideStep.Cleanup or GuideStep.Tempo or GuideStep.Chords } g ? g.Finding : null;
    public bool HasFinding => GuideFinding is not null;
    public bool GuideFromFile => Guide?.Source == GuideSource.File;
    public bool GuideOverSong => Guide?.Source == GuideSource.OverSong;
    public bool GuideRecords => Guide is { } g && g.Source != GuideSource.File;
    public string BackingLabel => Song?.BackingFile is { } b ? $"Backing: {Path.GetFileName(b)}" : "Choose the backing track";
    public bool CanRecordGuide => !(GuideOverSong && Song?.BackingFile is null);
    public string VocalFileLabel => HasTakes ? "Use a different file" : "Choose your vocal file";
    public string GuideRecordHint => Rolling || Recording ? "Sing it your way, then press stop" : "Press to record";
    public string GuideRecordState => Recording ? $"Recording · {BoothColors.Time(PositionSeconds)}" : "No click, no chords. Just you.";
    public bool GuideSkippable => Guide?.Step.Skippable() == true;
    public string GuideSkipLabel => Guide?.Step.SkipLabel() ?? "";
    public string GuideKeepLabel => Guide?.Step == GuideStep.Master ? "Render the whole song and finish"
        : GuideOptions.FirstOrDefault(o => o.IsChosen) is { } o ? $"Keep “{o.Title}” and continue" : "Keep and continue";
    public bool CanKeep => GuideOptions.Any(o => o.IsChosen) && !IsBusy;
    /// The guided session was finished once (the singer came back to redo a step).
    public bool GuideDone => Guide?.Finished == true;
    /// The song was made step by step, so the studio can take the singer back to those steps.
    public bool HasGuide => Song?.Guide is not null;
    /// The step on screen was already kept or skipped: the singer is redoing it.
    public bool GuideRedoing => Guide is { } g && g.Mark(g.Step) != GuideMark.Todo;
    public string RoleIconKey => GuideRole switch
    {
        "Audio specialist" => "IconWave", "Mix engineer" => "IconSliders", "Music producer" => "IconMusicList",
        "Music composer" => "IconSparkle", "Master engineer" => "IconSparkles", _ => "IconMic",
    };
    public Geometry RoleIcon => (Geometry)Avalonia.Application.Current!.FindResource(RoleIconKey)!;

    partial void OnScreenChanging(Screen value) { if (IsQuick) Quick.Stop(); }
    partial void OnScreenChanged(Screen value)
    {
        foreach (var n in new[] { nameof(IsStart), nameof(IsRecord), nameof(IsStudio), nameof(IsGuide), nameof(IsSoundCheck), nameof(IsJam), nameof(IsQuick), nameof(IsSongScreen), nameof(ShowToast) }) OnPropertyChanged(n);
        if (value != Screen.Jam) Jam.Stop();
        if (value == Screen.SoundCheck) ResetSoundCheck();
        if (value is Screen.Record or Screen.Guide or Screen.SoundCheck or Screen.Quick) { Pitch.Key = Song?.Arrangement.Key ?? Pitch.Key; Audio.StartListening(); }
        else Audio.StopListening();
        RaisePlayer();
    }
    partial void OnSheetChanged(Sheet value)
    {
        foreach (var n in new[] { nameof(HasSheet), nameof(IsMemorySheet), nameof(IsSoundSheet), nameof(IsVocalSheet), nameof(IsLyricsSheet), nameof(IsSettingsSheet), nameof(IsConfirmSheet) }) OnPropertyChanged(n);
    }
    partial void OnSongChanged(Song? value)
    {
        LoopPart = null;
        PositionSeconds = 0;
        NowPlaying = "";
        RefreshSong();
        RaiseTokens();
        UpdateAskHint();
        // The mastering style this singer keeps, unless the song has its own.
        var master = value?.MasterStyle ?? (value is null ? null : Memory.TasteFor(value).Master?.Value) ?? "gentle";
        if (MasterStyles.Any(m => m.Value == master)) foreach (var m in MasterStyles) m.IsSelected = m.Value == master;
    }
    partial void OnBusyChanged(string? value)
    {
        foreach (var n in new[] { nameof(IsBusy), nameof(BusyNote), nameof(HasBusyNote), nameof(ShowToast), nameof(CanStart), nameof(CanUndo), nameof(CanKeep), nameof(CanDoUsual), nameof(CanUsePlayer), nameof(CanMakeSheet), nameof(CanEnterBooth), nameof(SoundWait), nameof(SoundWaits), nameof(CanUseSound) })
            OnPropertyChanged(n);
        Jam.EngineChanged();
    }
    partial void OnErrorChanged(string? value) { OnPropertyChanged(nameof(HasError)); OnPropertyChanged(nameof(ShowToast)); }
    partial void OnEngineReadyChanged(bool value) { OnPropertyChanged(nameof(EngineDot)); RaiseMode(); OnPropertyChanged(nameof(CanStart)); Jam.EngineChanged(); }
    partial void OnEngineOfflineChanged(bool value) => OnPropertyChanged(nameof(EngineDot));
    partial void OnRollingChanged(bool value) { if (!value) StopFlLive(); RaisePlayer(); OnPropertyChanged(nameof(PlayBandLabel)); OnPropertyChanged(nameof(RecordEyebrow)); OnPropertyChanged(nameof(RecordHint)); OnPropertyChanged(nameof(GuideRecordHint)); BoothMoved(); }
    partial void OnRecordingChanged(bool value)
    {
        takeWatch.Reset();
        silentTake = null;
        foreach (var n in new[] { nameof(RecordEyebrow), nameof(RecordHint), nameof(GuideRecordHint), nameof(GuideRecordState), nameof(HasLiveTake), nameof(NoTakes), nameof(LiveTake) })
            OnPropertyChanged(n);
        RaisePlayer();
        BoothMoved();
    }
    partial void OnPositionSecondsChanged(double value)
    {
        foreach (var n in new[] { nameof(BarText), nameof(TimeText), nameof(Fraction), nameof(SectionName), nameof(TransportText), nameof(GuideRecordState) })
            OnPropertyChanged(n);
        RefreshCue();
    }
    partial void OnStartModeChanged(string value)
    {
        foreach (var m in StartModes) m.IsSelected = m.Mode.Id == value;
        OnPropertyChanged(nameof(BandMode));
        OnPropertyChanged(nameof(StartLabel));
        OnPropertyChanged(nameof(SheetMode));
        OnPropertyChanged(nameof(NotSheetMode));
        OnPropertyChanged(nameof(CanPickLyrics));
        OnPropertyChanged(nameof(CanStart));
    }
    partial void OnNewGenreChanged(Genre value)
    {
        foreach (var c in GenreChips) c.IsSelected = c.Value == value;
        FillGenre();
    }
    partial void OnNewBpmChanged(int value) => OnPropertyChanged(nameof(BpmText));
    partial void OnNewKeyChanged(MusicalKey value) => OnPropertyChanged(nameof(KeyText));
    partial void OnNewStringsChanged(bool value) => OnPropertyChanged(nameof(StringsLabel));
    partial void OnNewVibeChanged(string value)
    {
        var l = value.ToLowerInvariant();
        foreach (var g in GenreInfo.Starters)
            if (l.Contains(g.Title().ToLowerInvariant()) || (g == Genre.Lofi && l.Contains("lofi"))) { NewGenre = g; break; }
        if (Regex.Match(l, @"(\d{2,3})\s*bpm") is { Success: true } m && int.TryParse(m.Groups[1].Value, out var n)) NewBpm = Math.Clamp(n, 50, 180);
    }

    // ---------- engine ----------

    void ConfigureEngine()
    {
        FlInstall.ExeOverride = string.IsNullOrWhiteSpace(Settings.FlExe) ? null : Settings.FlExe;
        FlInstall.ExtraTemplateDirs.Clear();
        if (!string.IsNullOrWhiteSpace(Settings.ExtraTemplates))
            FlInstall.ExtraTemplateDirs.AddRange(Settings.ExtraTemplates.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        IStudioEngine engine = Settings.Engine == "ardour"
            ? new ArdourEngine(new McpClient(new Uri($"http://127.0.0.1:{Settings.ArdourPort}/mcp")))
            : new FlStudioEngine(FlInstall, FlKit.LoadOrDefault(Settings.KitFile));
        Producer = new Producer(engine, Settings.LibraryRoot) { RenderPreviews = Settings.RenderPreviews, Memory = Memory };
        Producer.Log.Added += s => Dispatcher.UIThread.Post(() =>
        {
            Steps.Insert(0, s);
            OnPropertyChanged(nameof(HasSteps)); OnPropertyChanged(nameof(StepsTitle)); OnPropertyChanged(nameof(RecentSteps)); OnPropertyChanged(nameof(LastStep));
        });
        OnPropertyChanged(nameof(EngineName));
        OnPropertyChanged(nameof(OpenInDawLabel));
        OnPropertyChanged(nameof(TakesFooter));
    }

    async Task CheckEngineAsync()
    {
        try
        {
            var check = await Task.Run(() => Producer.Engine.CheckAsync());
            EngineReady = check.Ready;
            EngineOffline = !check.Ready;
            EngineStatus = check.Ready ? (Producer.Engine is FlStudioEngine ? "FL Studio ready" : "Studio engine ready") : check.Message;
        }
        catch (Exception e)
        {
            EngineReady = false;
            EngineOffline = true;
            EngineStatus = Producer.Engine is ArdourEngine ? "Studio engine offline" : e.Message;
        }
        EngineChecked = true;
    }

    void RefreshSongs()
    {
        Songs.Clear();
        foreach (var s in Producer.LoadSongs()) Songs.Add(new SongItem(s, BeginRenameItem, AskDeleteSong, ToggleLearning, !Memory.Ignored.Contains(s.Id)) { IsSelected = s.Id == Song?.Id });
        OnPropertyChanged(nameof(HasSongs));
        RefreshBook();
        LearnFromSongs();
    }

    /// The song changed and no version has it yet. Only a new version (or going back to one) clears this, in Run.
    public void MarkDirty()
    {
        Dirty = true;
        openedInFl = null;
        if (Song is { } s) s.Unrendered = true;
    }

    public void RefreshSong()
    {
        var s = Song;
        Lanes.Clear();
        VersionTabs.Clear();
        Compare.Clear();
        Takes.Clear();
        if (s is not null)
        {
            foreach (var l in s.Lanes.Where(l => l.Role != LaneRole.Click && l.Role != LaneRole.Backing)) Lanes.Add(new LaneRow(this, l));
            if (s.LaneFor(LaneRole.Backing) is { } b) Lanes.Add(new LaneRow(this, b));
            foreach (var v in s.Versions.TakeLast(4)) VersionTabs.Add(new VersionTab(v, v.Number == s.CurrentVersion));
            foreach (var v in s.Versions.Where(v => v.Number != s.CurrentVersion && v.Preview is { } p && File.Exists(p)).TakeLast(3)) Compare.Add(new CompareItem(v));
            var latest = s.Takes.LastOrDefault();
            foreach (var t in s.Takes)
            {
                var chosen = t == s.CurrentTake;
                var note = s.Guide is not null
                    ? (t == latest ? "Latest · Booth uses this one" : "Kept underneath")
                    : chosen ? (t == latest ? "Latest · plays on top" : "In the song") : "Kept underneath";
                if (s.Guide?.Source == GuideSource.File) note = t.Note;
                Takes.Add(new TakeItem(t, WordsNote(s, t) + note, chosen));
            }
            Pitch.Key = s.Arrangement.Key;
        }
        foreach (var item in Songs) item.IsSelected = item.Song.Id == s?.Id;
        RefreshGuide();
        RaiseSongLyrics();
        foreach (var n in new[]
                 {
                     nameof(SongTitle), nameof(SongMeta), nameof(GenreText), nameof(Arrangement), nameof(Sections), nameof(SongSeconds),
                     nameof(HasTakes), nameof(NoTakes), nameof(Mastered), nameof(MasterLine), nameof(CanUndo), nameof(HasCompare),
                     nameof(PitchCaption), nameof(BarText), nameof(TransportText), nameof(Fraction), nameof(VocalFileLabel), nameof(BackingLabel),
                     nameof(CanRecordGuide), nameof(AgentLine), nameof(BandButtonLabel), nameof(BandButtonHint), nameof(LyricsText),
                 })
            OnPropertyChanged(n);
        RaisePlayer();
    }

    void RefreshGuide()
    {
        GuideOptions.Clear();
        Checklist.Clear();
        if (Song is { Guide: { } g } s)
        {
            if (g.Step != GuideStep.Capture)
            {
                var opts = Producer.GuideOptions(s, g.Step);
                g.Applied.TryGetValue(g.Step, out var applied);
                var current = applied is not null && opts.Any(o => o.Id == applied) ? applied : opts.FirstOrDefault(o => o.Pick)?.Id ?? opts.FirstOrDefault()?.Id;
                foreach (var o in opts) GuideOptions.Add(new GuideOptionItem(o, applied == o.Id) { IsChosen = o.Id == current, IsPreviewing = Previewing == o.Id });
            }
            foreach (var st in GuideStepInfo.All)
                Checklist.Add(new ChecklistItem(st, g.Mark(st), g.Step == st, GuideDetail(s, st) ?? st.Role(), Producer.CanVisit(s, st)));
        }
        foreach (var n in new[]
                 {
                     nameof(Guide), nameof(GuideRole), nameof(GuideStepText), nameof(GuideTitle), nameof(GuideCapture), nameof(GuideChoosing),
                     nameof(GuideIntro), nameof(GuideFinding), nameof(HasFinding), nameof(GuideFromFile), nameof(GuideOverSong), nameof(GuideRecords),
                     nameof(GuideSkippable), nameof(GuideSkipLabel), nameof(GuideKeepLabel), nameof(CanKeep), nameof(RoleIcon),
                     nameof(GuideDone), nameof(HasGuide), nameof(GuideRedoing),
                 })
            OnPropertyChanged(n);
        RefreshUsualSteps();
    }

    string? GuideDetail(Song s, GuideStep st)
    {
        var g = s.Guide!;
        if (g.Mark(st) != GuideMark.Accepted) return null;
        var a = s.Arrangement;
        return st switch
        {
            GuideStep.Capture => g.Analysis is { } an ? $"{BoothColors.Time(an.VoiceEnd - an.VoiceStart)} of singing" : null,
            GuideStep.Tempo => $"{a.ExactBpm:0.0} BPM · {a.TotalBars} bars",
            GuideStep.Chords => a.Key.LongName,
            _ => g.Applied.TryGetValue(st, out var id) ? Producer.GuideOptions(s, st).FirstOrDefault(o => o.Id == id)?.Title : null,
        };
    }

    /// Runs one piece of studio work off the UI thread, showing what Booth is doing. False when it failed.
    async Task<bool> Run(string label, Func<CancellationToken, Task> work)
    {
        if (Busy is not null) return false;
        var s = Song;
        var before = (Sound: s?.SoundKey(), Versions: s?.Versions.Count, Current: s?.CurrentVersion);
        Busy = label;
        Error = null;
        try
        {
            await Task.Run(() => work(CancellationToken.None));
            if (Producer.LastSummary is { } sum) LastSummary = sum;
            return true;
        }
        catch (Exception e)
        {
            Error = e.Message;
            return false;
        }
        finally
        {
            Busy = null;
            if (s is not null && s == Song)
            {
                // A change can be made and then not rendered (FL Studio is open): it must not look saved.
                if (s.Versions.Count > before.Versions || s.CurrentVersion != before.Current)
                {
                    s.Unrendered = false;
                    Dirty = false;
                }
                else if (s.SoundKey() != before.Sound) MarkDirty();
            }
            RefreshSong();
            if (Song is { } now) Library.Save(now);
        }
    }

    // ---------- start ----------

    [RelayCommand] void PickGenre(GenreChoice g) => NewGenre = g.Value;
    [RelayCommand] void PickMode(StartModeItem m) => StartMode = m.Mode.Id;
    [RelayCommand] void PickKey(MusicalKey k) => NewKey = k;
    [RelayCommand] void BpmDown() => NewBpm = Math.Max(50, NewBpm - 1);
    [RelayCommand] void BpmUp() => NewBpm = Math.Min(180, NewBpm + 1);
    [RelayCommand] void ToggleStrings() => NewStrings = !NewStrings;
    [RelayCommand] void NewSong() { FlushLyrics(); NewTitle = ""; NewVibe = ""; NewLyrics = null; Song = null; GoHome(); ShowSongs(); StartFresh = false; FillStart(); }

    [RelayCommand]
    async Task Start()
    {
        FlushLyrics();
        var words = CanPickLyrics ? NewLyrics?.Saved : null;
        var title = TitleForNew;
        if (StartMode == "sheet")
        {
            if (sheetPlan is null) { await StartFromVocalSheet(); return; }
            await StartFromSheet();
            return;
        }
        if (StartMode == "ideas")
        {
            StopAll();
            StartIdeas();
            return;
        }
        if (StartMode == "jam")
        {
            StopAll();
            Song = null;
            Jam.Prepare(NewGenre);
            Screen = Screen.Jam;
            return;
        }
        if (StartMode == "band")
        {
            var vibe = NewStrings && !NewVibe.Contains("string", StringComparison.OrdinalIgnoreCase) ? NewVibe + " Add strings." : NewVibe;
            Song? made = null;
            await Run("Setting up the studio", async ct => made = await Producer.StartSongAsync(title, vibe, NewGenre, NewKey, NewBpm, ct, fresh: StartFresh));
            RefreshSongs();
            if (made is null) return;
            Steps.Clear();
            Transcript.Clear();
            LastSummary = $"Your {NewGenre.Title().ToLowerInvariant()} sketch is ready: a click and guide chords in {NewKey.LongName}. Sing when you're ready.";
            PutNewLyrics(made, words);
            Song = made;
            Screen = Screen.Record;
        }
        else
        {
            var source = StartMode switch { "file" => GuideSource.File, "overSong" => GuideSource.OverSong, _ => GuideSource.Raw };
            Steps.Clear();
            Transcript.Clear();
            var guided = Producer.StartGuided(title, NewVibe, NewGenre, source, StartFresh);
            PutNewLyrics(guided, words);
            Song = guided;
            RefreshSongs();
            Screen = Screen.Guide;
            if (source != GuideSource.Raw) PickFileRequested?.Invoke(source == GuideSource.OverSong);
        }
    }

    /// Jam screen → Keep this jam: the kept bars become a song, opened in the Studio.
    public async Task KeepJamAsync(Booth.Core.Jam.JamTake take, int start, int length, string title)
    {
        Song? made = null;
        await Run("Turning your jam into a song", async ct => made = await Producer.KeepJamAsync(take, start, length, title, ct));
        RefreshSongs();
        if (made is null) return;
        Steps.Clear();
        Transcript.Clear();
        Song = made;
        Screen = Screen.Studio;
        Dirty = made.NeedsRender;
    }

    /// The window shows a file picker: true for the backing track, false for the vocal.
    public event Action<bool>? PickFileRequested;
    [RelayCommand] void PickBacking() => PickFileRequested?.Invoke(true);
    [RelayCommand] void PickVocal() => PickFileRequested?.Invoke(false);

    [RelayCommand]
    void OpenSong(SongItem item)
    {
        CloseEditor();
        StopAll();
        Steps.Clear();
        Transcript.Clear();
        LastSummary = null;
        var s = item.Song;
        if (s.IsQuick) { ShowQuick(s); return; }
        Song = s;
        // A song with its band and a take opens in the studio, as you left it: no rebuilding, no AI.
        Screen = ChoosingIdeas(s) ? Screen.Ideas : s.Guide is { Finished: false } ? Screen.Guide : s.BandReady && s.Takes.Count > 0 ? Screen.Studio : Screen.Record;
        Dirty = Screen == Screen.Studio && s.NeedsRender;
        if (Screen == Screen.Studio)
            LastSummary = s.Versions.Count == 0 ? "Your band and take are here. Press play to hear them together."
                : $"Back on v{s.CurrentVersion}. Press play or space to listen.";
        // Moved to another key and not sung again yet: that's what's left to do.
        if (Screen == Screen.Studio && Producer.TakeOutOfKey(s)) { Screen = Screen.Record; TakeKeyClash(s); }
        RefreshCue();
    }

    // ---------- naming ----------

    /// The song header's title turns into a text box: Enter keeps the new name, Escape keeps the old one.
    [ObservableProperty] bool renaming;
    [ObservableProperty] string renameText = "";
    public bool NotRenaming => !Renaming;
    partial void OnRenamingChanged(bool value) => OnPropertyChanged(nameof(NotRenaming));

    [RelayCommand] void BeginRename() { if (Song is { } s) { RenameText = s.Title; Renaming = true; } }
    [RelayCommand] void CancelRename() => Renaming = false;
    [RelayCommand]
    void CommitRename()
    {
        if (Song is { } s) Rename(s, RenameText);
        Renaming = false;
    }

    [RelayCommand]
    void BeginRenameItem(SongItem item)
    {
        foreach (var i in Songs) i.IsRenaming = false;
        item.RenameText = item.Song.Title;
        item.IsRenaming = true;
    }
    [RelayCommand] void CancelRenameItem(SongItem item) => item.IsRenaming = false;
    [RelayCommand]
    void CommitRenameItem(SongItem item)
    {
        item.IsRenaming = false;
        Rename(Song?.Id == item.Song.Id ? Song : item.Song, item.RenameText);
    }

    /// Renames a song any time: just its name in Booth. The song folder and the DAW project keep theirs.
    void Rename(Song s, string text)
    {
        if (text.Trim() == s.Title) return;
        if (!Library.Rename(s, text)) { Error = "A song needs a name. Booth kept the old one."; return; }
        if (Song is { } open && open.Id == s.Id && !ReferenceEquals(open, s)) { open.Title = s.Title; open.AutoNamed = false; }
        RefreshSongs();
        OnPropertyChanged(nameof(SongTitle));
    }

    /// After a file comes in, a song Booth named gets the file's name, if it has a song-like one.
    void ImproveNameFrom(Song s, string? better)
    {
        if (!Producer.ImproveName(s, better)) return;
        RefreshSongs();
        OnPropertyChanged(nameof(SongTitle));
    }

    // ---------- deleting ----------

    /// Asks first, then deletes the song's folder: takes, previews, exports and the DAW project.
    void AskDeleteSong(SongItem item) => AskDelete(item.Song);

    void AskDelete(Song s)
    {
        var daw = s.Engine == "ardour" ? "Ardour session" : "FL Studio project";
        Confirm($"Delete “{s.Title}”?",
            $"This deletes the song's folder for good: your takes, {(s.IsQuick ? "the copy of your beat and exported WAVs" : $"previews, exported WAVs and its {daw}")}. It doesn't go to the Recycle Bin, so it can't be undone.\n\n{s.Folder}",
            "Delete song", () =>
            {
                try
                {
                    var open = Song?.Id == s.Id;
                    if (open) StopAll();
                    Library.Delete(s, Producer.LibraryRoot);
                    Memory.Drop(s.Id);
                    Quick.Forget(s.Id);
                    if (open) { Song = null; Screen = Screen.Start; }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    Error = $"Booth couldn't delete all of “{s.Title}”: {e.Message} If FL Studio has it open, close it and try again.";
                }
                RefreshSongs();
                return Task.CompletedTask;
            }, cancel: "Keep it");
    }

    [RelayCommand] void GoHome()
    {
        // A fresh start is for one song.
        var wasFresh = StartFresh && Screen != Screen.Start;
        Renaming = false; LyricsOpen = false; BoothOpen = false; StopAll(); FlushLyrics(); Sheet = Sheet.None; Screen = Screen.Start; RefreshSongs();
        if (wasFresh) { StartFresh = false; FillStart(); }
    }

    void StopAll()
    {
        if (Recording) ToggleRecord();
        Audio.StopPlayback();
        Rolling = false;
        Previewing = null;
        foreach (var c in Compare) c.Playing = false;
    }

    // ---------- record ----------

    string? recordingFile;

    [RelayCommand]
    void ToggleRecord()
    {
        if (Song is not { } s) return;
        if (Recording || Rolling)
        {
            var wasRecording = Recording;
            Audio.StopRecording();
            Audio.StopPlayback();
            recordClock.Stop();
            Recording = false;
            Rolling = false;
            if (wasRecording && recordingFile is { } f && File.Exists(f))
            {
                var take = Producer.AddTake(s, f);
                take.InKey = Pitch.Score;
                take.Seconds = recordClock.Elapsed.TotalSeconds;
                if (!string.IsNullOrWhiteSpace(s.Lyrics)) take.Lyrics = s.Lyrics;
                Library.Save(s);
                LastSummary = $"Take {s.Takes.Count} saved. Record another, or build your band.";
                _ = SpotStrainAsync(s, take);
            }
            recordingFile = null;
            RefreshSong();
            return;
        }
        if (Producer.GuideOutOfDate(s)) { _ = RecordWithFreshGuide(s); return; }
        recordingFile = Producer.NextTakeFile(s);
        try
        {
            Audio.StartRecording(recordingFile);
            Recording = true;
            Rolling = true;
            PositionSeconds = 0;
            playOffset = 0;
            recordClock.Restart();
            // Band mode sings to the guide (click and chords); over a song, to the backing track.
            var guide = Producer.GuideFile(s);
            if (s.Guide is null && File.Exists(guide)) Audio.Play(guide);
            else if (s.BackingFile is { } b && File.Exists(b)) Audio.Play(b);
            NowPlaying = $"Recording take {s.Takes.Count + 1}";
        }
        catch (Exception e) { Error = e.Message; recordingFile = null; Recording = false; Rolling = false; }
    }

    async Task RecordWithFreshGuide(Song s)
    {
        var screen = Screen;
        if (await GuideReady(s) && Screen == screen && !Recording && !Rolling) ToggleRecord();
    }

    /// Makes sure the band the singer is about to hear is the song as it is now. False when it couldn't be rendered
    /// (the error is on screen) or the singer has left the song meanwhile.
    async Task<bool> GuideReady(Song s)
    {
        if (!Producer.GuideOutOfDate(s)) return true;
        Audio.StopPlayback();   // it may be playing the file that's about to be replaced
        Rolling = false;
        return await Run("Updating the band you sing to", ct => Producer.FreshGuideAsync(s, ct)) && Song == s;
    }

    [RelayCommand]
    async Task ListenBack()
    {
        if (Song is not { } s || TakeKeyClash(s) || !await GuideReady(s)) return;
        string? file = null;
        await Run("Lining up your take", ct => Task.Run(() => file = Producer.ListenBack(s), ct));
        if (file is null) return;
        PlayFile(file, $"Take {s.CurrentTake?.Number} with the {(s.BandReady ? "band" : "guide")}");
    }

    [RelayCommand]
    void ChooseTake(TakeItem t)
    {
        if (Song is not { } s || t.Live) return;
        s.ChosenTake = t.Take.Number;
        Library.Save(s);
        RefreshSong();
        MarkDirty();
        if (t.Take.File is { } f) PlayFile(f, $"Take {t.Take.Number} on its own", 0);
    }

    /// A file the singer picked: their vocal (any format Windows reads), or the song to sing over.
    public void ImportFile(string path, bool backing)
    {
        if (Song is not { } s) return;
        try
        {
            var wav = AudioIO.ToWav(path, Path.Combine(s.Folder, "Imported"));
            WavFile.Read(wav);   // check it's readable before keeping it
            if (backing)
            {
                Producer.SetBacking(s, wav, path);
                RefreshSongs();
                OnPropertyChanged(nameof(SongTitle));
                LastSummary = $"Backing track: {Path.GetFileName(path)}. Record your vocal on top.";
            }
            else
            {
                var dst = Producer.NextTakeFile(s);
                File.Copy(wav, dst, overwrite: true);
                Producer.AddTake(s, dst, Path.GetFileName(path));
                LastSummary = $"Brought in {Path.GetFileName(path)}.";
                ImproveNameFrom(s, SongNamer.FromFile(path));
            }
            RefreshSong();
        }
        catch (Exception e) { Error = e.Message; }
    }

    public string BandButtonLabel => Song?.BandReady == true ? "Mix it in the studio" : "Build my band";
    public string BandButtonHint => Song?.BandReady == true ? "Your band is already here. Booth won't build it again." : "Booth adds keys, bass and drums around your take.";

    [RelayCommand]
    async Task BuildBand()
    {
        if (Song is not { } s || TakeKeyClash(s)) return;
        StopAll();
        if (s.BandReady)
        {
            // The band is already built (or came from a song sheet): just go to the studio. Nothing is rebuilt and no AI is used.
            Producer.UseExistingBand(s);
            Library.Save(s);
            Dirty = s.NeedsRender;
            LastSummary = Dirty ? "Your band and your take are together now. Press play to hear them." : "Back in the studio.";
            Screen = Screen.Studio;
            return;
        }
        await Run("Booth is building your band", ct => Producer.BuildBandAsync(s, ct));
        if (s.BandBuilt) { Screen = Screen.Studio; Dirty = s.NeedsRender; }
    }

    // ---------- guide ----------

    [RelayCommand]
    async Task GuideFinishCapture()
    {
        if (Song is not { } s) return;
        StopAll();
        await Run("Booth is listening to your take", ct => Producer.FinishCaptureAsync(s, ct));
        RefreshSongs();
        OnPropertyChanged(nameof(SongTitle));   // "Voice sketch" may now be "Voice sketch in D minor"
    }

    /// Opens any step from the checklist: back to redo one, or ahead to one that's ready.
    [RelayCommand]
    void GoToStep(ChecklistItem item)
    {
        if (Song is not { } s || IsBusy) return;
        StopAll();
        if (Producer.GuideGoTo(s, item.Step))
        {
            Screen = Screen.Guide;
            RefreshSong();
        }
    }

    /// Studio → the guided steps, to redo one. The song stays as it is until a step is kept again.
    [RelayCommand]
    void OpenGuide()
    {
        if (Song is not { Guide: { } g } s) return;
        StopAll();
        if (g.Step == GuideStep.Capture && g.Mark(GuideStep.Capture) == GuideMark.Accepted) Producer.GuideGoTo(s, GuideStep.Cleanup);
        Screen = Screen.Guide;
        RefreshSong();
    }

    /// Guide → back to the studio, for a song that was finished before.
    [RelayCommand]
    void BackToStudio()
    {
        if (Song is not { } s) return;
        StopAll();
        Screen = Screen.Studio;
        Dirty = s.NeedsRender;
        RefreshSong();
    }

    [RelayCommand]
    void ChooseOption(GuideOptionItem o)
    {
        foreach (var x in GuideOptions) x.IsChosen = x == o;
        OnPropertyChanged(nameof(GuideKeepLabel));
        OnPropertyChanged(nameof(CanKeep));
    }

    [RelayCommand]
    async Task PreviewOption(GuideOptionItem o)
    {
        if (Song is not { } s) return;
        ChooseOption(o);
        if (Previewing == o.Id) { StopAll(); RefreshGuide(); return; }
        StopAll();
        string? file = null;
        await Run("Rendering a preview", async ct => file = await Producer.GuidePreviewAsync(s, o.Id, ct));
        if (file is null) return;
        playOffset = 0;
        Audio.Play(file);
        Previewing = o.Id;
        RefreshGuide();
    }

    [RelayCommand]
    async Task KeepOption()
    {
        if (Song is not { } s || GuideOptions.FirstOrDefault(o => o.IsChosen) is not { } o) return;
        StopAll();
        var last = s.Guide?.Step == GuideStep.Master;
        var done = await Run(last ? $"Rendering the whole song{(Producer.Engine is FlStudioEngine ? " in FL Studio" : "")} and mastering it" : "Locking it in",
            ct => Producer.GuideAcceptAsync(s, o.Id, ct));
        if (done && last && s.Guide?.Finished == true) { Screen = Screen.Studio; LastSummary = "Your track is finished and exported. Keep shaping it here, or go back to any step."; }
    }

    [RelayCommand]
    async Task SkipStep()
    {
        if (Song is not { } s) return;
        StopAll();
        var last = s.Guide?.Step == GuideStep.Master;
        var done = await Run(last ? "Rendering the whole song and exporting it" : $"Skipping {s.Guide?.Step.Title().ToLowerInvariant()}", ct => Producer.GuideSkipAsync(s, ct));
        if (done && last && s.Guide?.Finished == true) { Screen = Screen.Studio; LastSummary = "Your track is exported. Keep shaping it here, or go back to any step."; }
    }

    // ---------- studio ----------

    [RelayCommand]
    async Task TogglePlay()
    {
        if (Rolling) { StopAll(); return; }
        if (Song is not { } s) return;
        // Changes FL hasn't got yet can only be heard by rendering them.
        if ((!Dirty || openedInFl == s.Id) && await TryPlayInFl(s)) return;
        var v = s.Versions.FirstOrDefault(x => x.Number == s.CurrentVersion);
        if (v?.Preview is not { } p || !File.Exists(p) || Dirty)
        {
            var label = Dirty ? "mix" : "preview";
            // When it can't be rendered, say so rather than play the version without the change.
            if (!await Run("Rendering what you hear", ct => Producer.CommitVersionAsync(s, label, ct))) return;
            v = s.Versions.FirstOrDefault(x => x.Number == s.CurrentVersion);
            if (v?.Preview is not { } p2 || !File.Exists(p2)) { Error ??= "Turn on previews in Settings to play the song here."; return; }
        }
        PlayFile(v!.Preview!, $"v{v.Number} · {v.Label}");
    }

    [RelayCommand]
    async Task PlayFromTop()
    {
        StopAll();
        PositionSeconds = 0;
        OnPropertyChanged(nameof(TransportText));
        OnPropertyChanged(nameof(Fraction));
        await TogglePlay();
    }

    [RelayCommand]
    void CompareWith(CompareItem c)
    {
        if (c.Playing) { StopAll(); return; }
        var at = PositionSeconds;
        StopAll();
        if (c.Version.Preview is not { } p || !File.Exists(p)) return;
        PlayFile(p, $"Comparing v{c.Version.Number} · {c.Version.Label}", at);
        c.Playing = true;
    }

    [RelayCommand]
    async Task OneTapChange(OneTap change)
    {
        if (Song is not { } s) return;
        StopAll();
        await Run(change.Title(), ct => Producer.OneTapAsync(s, change, ct));
    }

    [RelayCommand]
    async Task SaveMix()
    {
        if (Song is not { } s) return;
        await Run("Saving your mix", ct => Producer.CommitVersionAsync(s, "mix", ct));
    }

    [RelayCommand]
    async Task RestoreVersion(VersionTab v)
    {
        if (Song is not { } s || v.IsCurrent) return;
        StopAll();
        await Run($"Going back to v{v.Version.Number}", ct => Producer.RestoreAsync(s, v.Version, ct));
    }

    [RelayCommand] void KeepIt() => LastSummary = null;

    [RelayCommand]
    async Task Undo()
    {
        if (Song is not { } s) return;
        StopAll();
        await Run("Undoing", ct => Producer.UndoAsync(s, ct));
    }

    /// Ask Booth. Before anything goes to the AI, Booth checks: can it do or answer this itself (free)?
    /// Is the monthly budget used up? Is it a redo, a repeat, or unusually big? Then it asks first.
    [RelayCommand]
    async Task Ask()
    {
        if (Song is not { } s || string.IsNullOrWhiteSpace(AskText) || IsBusy) return;
        var prompt = AskText.Trim();
        // On this computer there are no tokens to save: anything Booth can't do itself goes straight to the local model.
        if (Settings.Local && prompt.Length >= 3 && AskGuard.Local(prompt, s) is null)
        {
            AskText = "";
            await SendLocalAsk(s, prompt);
            return;
        }
        var agent = Settings.Agent();
        var check = AskGuard.Check(prompt, s, Usage, Budget, BoothAgent.Estimate(Producer, s, prompt), AgentPrice, DateTime.Now);
        switch (check.Verdict)
        {
            case AskVerdict.Local:
                AskText = "";
                Transcript.Add(new Bubble(prompt, true));
                await RunLocal(check.Local!);
                Transcript.Add(new Bubble(check.Local!.Say, false, "Free · Booth did this itself, no AI used"));
                LastSummary = null;
                return;
            case AskVerdict.Block:
                Transcript.Add(new Bubble($"{check.Title}. {check.Message}", false, "Not sent · 0 tokens"));
                return;
        }
        if (!agent.Ready)
        {
            Error = agent.Provider.NeedsKey ? $"Add your {agent.Provider.Name} API key in Settings to use Ask Booth." : "Pick a model in Settings to use Ask Booth.";
            return;
        }
        if (check.Verdict == AskVerdict.Confirm)
        {
            Confirm(check.Title, check.Message, check.ConfirmLabel, async () => { AskText = ""; await SendAsk(s, prompt, agent); }, "Don't send");
            return;
        }
        AskText = "";
        await SendAsk(s, prompt, agent);
    }

    [RelayCommand] void PickMaster(TextChoice m) { foreach (var x in MasterStyles) x.IsSelected = x == m; }

    [RelayCommand]
    async Task Master()
    {
        if (Song is not { } s) return;
        if (s.Mastered)
        {
            Confirm("Master the song again?",
                $"This song is already mastered ({Mastering.Title(s.MasterStyle ?? "gentle")}). Mastering again renders the whole song and replaces the exported file. It doesn't use any AI.",
                "Master again", DoMaster);
            return;
        }
        await DoMaster();
    }

    async Task DoMaster()
    {
        if (Song is not { } s) return;
        StopAll();
        var style = MasterStyles.FirstOrDefault(m => m.IsSelected)?.Value ?? "gentle";
        string? file = null;
        await Run("Mastering", async ct => file = await Producer.MasterAsync(s, style, ct));
        if (file is not null && OperatingSystem.IsWindows())
            System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{file}\"");
    }

    [RelayCommand]
    async Task OpenInDaw()
    {
        if (Song is not { } s) return;
        StopAll();
        if (Dirty || s.Versions.Count == 0) { await Run("Saving your mix", ct => Producer.CommitVersionAsync(s, "mix", ct)); }
        var unsaved = Dirty;
        var opened = await Run($"Opening {EngineName}", async ct =>
        {
            // Not rendered (FL is already open), but the project can still have the changes.
            if (unsaved) await Producer.Engine.SyncAsync(s, Producer.Mix(s), Producer.Log, ct);
            await Producer.Engine.OpenInDawAsync(s, ct);
        });
        if (!opened) return;
        openedInFl = Producer.Engine is FlStudioEngine ? s.Id : null;
        if (unsaved)
            LastSummary = $"The song is open in {EngineName} with your latest changes. Booth couldn't render them yet, so they aren't saved as a version.";
        else if (Producer.Engine is FlStudioEngine)
            LastSummary = $"The song is open in FL Studio. {(FlLiveSetUp ? "Once it has loaded, Play in Booth plays it there. " : "")}Close FL Studio before asking Booth for more changes, so Booth can render.";
    }

    [RelayCommand]
    void OpenFolder()
    {
        if (Song is { } s && OperatingSystem.IsWindows()) System.Diagnostics.Process.Start("explorer.exe", $"\"{s.Folder}\"");
    }

    // ---------- sound picker sheet ----------

    [ObservableProperty] LaneRole soundRole;
    [ObservableProperty] double swing;
    [ObservableProperty] double feel;
    [ObservableProperty] double fills;
    Arrangement? auditionUndo;
    bool soundNeedsFlClosed;
    public bool SoundIsDrums => SoundRole == LaneRole.Drums;
    public string SoundTitle => SoundRole == LaneRole.Drums ? "Drum sound" : $"{SoundRole.Title()} sound";
    public string SoundIntro => SoundRole == LaneRole.Drums
        ? "Pick a kit and how the drummer plays. Preview renders your chorus with it; nothing changes until you press Use."
        : $"Instruments {EngineName} has on this PC. Pick one to swap it in.";
    /// Why a new sound can't go into the song right now. At the top, because the busy note covers the bottom of the sheet.
    public string? SoundWait => IsBusy ? "Booth is still working on the last change. You can use a new sound when it's done."
        : soundNeedsFlClosed ? "FL Studio is open. Save your work there and close it, so Booth can put the new sound in your song."
        : null;
    public bool SoundWaits => SoundWait is not null;
    public bool CanUseSound => !IsBusy && (SoundIsDrums || Instruments.Any(i => i.IsSelected));
    public string SoundFooter => Producer.Engine is FlStudioEngine ? "From the instruments in FL Studio's templates on this PC." : "From the instruments Ardour found on this PC.";
    public string UseLabel => SoundRole == LaneRole.Drums
        ? $"Use {Kits.FirstOrDefault(k => k.IsSelected)?.Name ?? "this kit"}"
        : Instruments.FirstOrDefault(i => i.IsSelected) is { } i ? $"Use {i.Name}" : "Use this sound";

    [RelayCommand]
    async Task OpenSound(LaneRow lane)
    {
        if (Song is not { } s || !lane.CanPickSound) return;
        StopAll();
        Error = null;   // its toast would sit on the Use button
        SoundRole = lane.Lane.Role;
        var a = s.Arrangement;
        auditionUndo = a;
        Kits.Clear();
        foreach (var k in Enum.GetValues<DrumKit>())
            Kits.Add(new KitCard(k, k == a.Kit, Producer.Engine is FlStudioEngine ? "FL Studio kit from its templates" : "Booth Drums (Lua, built in)") { IsSelected = k == a.Kit });
        foreach (var d in DrumStyles) d.IsSelected = d.Value == a.DrumStyle;
        Swing = a.Swing * 100; Feel = a.Feel * 100; Fills = a.Fills * 100;
        Instruments.Clear();
        InstrumentGroups.Clear();
        OpenGroup = null;
        soundNeedsFlClosed = Producer.Engine is FlStudioEngine && FlStudioInstall.IsRunning();
        foreach (var n in new[] { nameof(SoundIsDrums), nameof(SoundTitle), nameof(SoundIntro), nameof(SoundFooter), nameof(SoundWait), nameof(SoundWaits), nameof(UseLabel), nameof(CanUseSound) }) OnPropertyChanged(n);
        Sheet = Sheet.Sound;
        if (SoundRole != LaneRole.Drums)
        {
            try
            {
                var list = await Task.Run(() => Producer.Engine.InstrumentsAsync(SoundRole));
                var now = list.FirstOrDefault(c => c.Id == lane.Lane.PluginId) ?? list.FirstOrDefault(c => c.Name == lane.Lane.Sound);
                foreach (var (kind, sounds) in InstrumentKinds.Grouped(SoundRole, list))
                {
                    var cards = sounds.Select(c => new InstrumentCard(c, c == now) { IsSelected = c == now }).ToList();
                    foreach (var c in cards) Instruments.Add(c);
                    InstrumentGroups.Add(new InstrumentGroup(kind.Title(), cards));
                }
                if ((InstrumentGroups.FirstOrDefault(g => g.Cards.Any(c => c.Now)) ?? InstrumentGroups.FirstOrDefault()) is { } open) PickInstrumentGroup(open);
                OnPropertyChanged(nameof(UseLabel));
                OnPropertyChanged(nameof(CanUseSound));
            }
            catch (Exception e) { Error = e.Message; }
        }
    }

    [RelayCommand] void PickKit(KitCard k) { foreach (var x in Kits) x.IsSelected = x == k; OnPropertyChanged(nameof(UseLabel)); }
    [RelayCommand] void PickStyle(StyleChoice d) { foreach (var x in DrumStyles) x.IsSelected = x == d; }
    [ObservableProperty] InstrumentGroup? openGroup;
    [RelayCommand] void PickInstrumentGroup(InstrumentGroup g) { foreach (var x in InstrumentGroups) x.IsOpen = x == g; OpenGroup = g; }
    [RelayCommand] void PickInstrument(InstrumentCard c) { foreach (var x in Instruments) x.IsSelected = x == c; OnPropertyChanged(nameof(UseLabel)); OnPropertyChanged(nameof(CanUseSound)); }

    void ApplyDrumChoice(Song s)
    {
        var kit = Kits.FirstOrDefault(k => k.IsSelected)?.Kit ?? s.Arrangement.Kit;
        var style = DrumStyles.FirstOrDefault(d => d.IsSelected)?.Value ?? s.Arrangement.DrumStyle;
        Producer.SetDrums(s, kit, style, Swing / 100, Feel / 100, Fills / 100);
    }

    [RelayCommand]
    async Task AuditionDrums()
    {
        if (Song is not { } s) return;
        StopAll();
        ApplyDrumChoice(s);
        string? file = null;
        await Run("Rendering your chorus with this kit", async ct => file = await Producer.PreviewChorusAsync(s, ct));
        if (file is not null) PlayFile(file, $"Preview: your chorus with the {s.Arrangement.Kit.Name().ToLowerInvariant()}", 0);
    }

    [RelayCommand]
    void CancelSound()
    {
        StopAll();
        if (Song is { } s && auditionUndo is { } a) { s.Arrangement = a; if (s.LaneFor(LaneRole.Drums) is { } d) d.Sound = a.Kit.Name(); }
        Sheet = Sheet.None;
    }

    [RelayCommand]
    async Task UseSound()
    {
        if (Song is not { } s || IsBusy) return;
        StopAll();
        Sheet = Sheet.None;
        if (SoundRole == LaneRole.Drums)
        {
            ApplyDrumChoice(s);
            MarkDirty();
            RefreshSong();   // the new name shows now, not after the render
            var label = $"{s.Arrangement.Kit.Name().ToLowerInvariant()}, {s.Arrangement.DrumStyle.Title().ToLowerInvariant()}";
            await Run("Changing the drums", ct => Producer.CommitVersionAsync(s, label, ct));
        }
        else if (Instruments.FirstOrDefault(i => i.IsSelected) is { } pick)
        {
            Producer.SetInstrument(s, SoundRole, pick.Choice);
            MarkDirty();
            RefreshSong();
            await Run($"Putting {pick.Name} in your song. You hear it when this is done", ct => Producer.CommitVersionAsync(s, $"{SoundRole.Title().ToLowerInvariant()} on {pick.Name}", ct));
        }
    }

    // ---------- vocal sound sheet ----------

    VocalSound fxSound = VocalSound.Presets[0];
    VocalSound? fxUndo;
    VocalSound? usualVocal;
    [ObservableProperty] FxCard? openFx;
    public string FxSoundName => fxSound.Name;
    public bool FxCustom => fxSound.Name.StartsWith("Custom");
    public string FxTip
    {
        get
        {
            if (fxSound.Space > 0.6) return "Lots of space can blur fast lyrics. Try a little echo instead to keep words clear.";
            if (fxSound.Smooth < 0.3) return "Your quiet lines may get lost under the band. A bit more smoothness helps them sit forward.";
            if ((Song?.Arrangement.Genre ?? Genre.Lofi) == Genre.Lofi) return "For lo-fi, a darker tone and a small room keep your voice close and intimate.";
            return "Start from a preset, then nudge one slider at a time and listen.";
        }
    }

    public double FxValue(string id) => id switch { "tone" => fxSound.Tone, "smooth" => fxSound.Smooth, "echo" => fxSound.Echo, _ => fxSound.Space };

    public void SetFxValue(string id, double v)
    {
        var name = fxSound.Name.StartsWith("Custom") ? fxSound.Name : $"Custom · {fxSound.Name}";
        fxSound = id switch
        {
            "tone" => fxSound with { Tone = v, Name = name },
            "smooth" => fxSound with { Smooth = v, Name = name },
            "echo" => fxSound with { Echo = v, Name = name },
            _ => fxSound with { Space = v, Name = name },
        };
        foreach (var p in VocalPresets) p.IsSelected = false;
        RefreshFx(cards: false);
    }

    public void ShowFx(FxCard c)
    {
        foreach (var x in FxChain) x.IsOpen = x == c;
        OpenFx = c;
        RefreshFx(cards: false);
    }

    void RefreshFx(bool cards = true)
    {
        if (cards) foreach (var c in FxChain) c.Refresh();
        FxDetails.Clear();
        var t = fxSound.Tone; var c2 = fxSound.Smooth;
        switch (OpenFx?.Id)
        {
            case "tone":
                FxDetails.Add(new("Low shelf", $"{-4 - 4 * (1 - t):+0.0;-0.0} dB")); FxDetails.Add(new("Presence", $"{(t - 0.35) * 8:+0.0;-0.0} dB")); FxDetails.Add(new("Air", $"{(t - 0.45) * 12:+0.0;-0.0} dB"));
                break;
            case "smooth":
                FxDetails.Add(new("Threshold", $"{-10 - 20 * c2:0} dB")); FxDetails.Add(new("Ratio", $"{1.5 + 4.5 * c2:0.0}:1")); FxDetails.Add(new("Makeup", $"+{1 + 7 * c2:0.0} dB"));
                break;
            case "echo":
                FxDetails.Add(new("Time", "1/4")); FxDetails.Add(new("Feedback", $"{(0.15 + 0.45 * fxSound.Echo) * 100:0}%")); FxDetails.Add(new("Mix", $"{45 * fxSound.Echo:0}%"));
                break;
            default:
                FxDetails.Add(new("Room", $"{0.7 + 0.28 * fxSound.Space:0.00}")); FxDetails.Add(new("Blend", $"{(0.04 + 0.6 * fxSound.Space) * 100:0}%"));
                break;
        }
        foreach (var n in new[] { nameof(FxSoundName), nameof(FxCustom), nameof(FxTip) }) OnPropertyChanged(n);
    }

    [RelayCommand]
    void OpenVocal()
    {
        if (Song is not { } s) return;
        StopAll();
        fxSound = s.Vocal;
        fxUndo = s.Vocal;
        OpenTuning(s);
        // The singer's own sound sits next to the presets, when it isn't one of them.
        if (VocalPresets.FirstOrDefault(p => p.Value == Taste.UsualVocal) is { } old) VocalPresets.Remove(old);
        usualVocal = Memory.TasteFor(s).Vocal(s.Arrangement.Genre)?.Value is { Name: Taste.UsualVocal } mine ? mine : null;
        if (usualVocal is not null) VocalPresets.Insert(0, new TextChoice(Taste.UsualVocal, Taste.UsualVocal));
        foreach (var p in VocalPresets) p.IsSelected = p.Value == fxSound.Name;
        ShowFx(FxChain[3]);
        RefreshFx();
        Sheet = Sheet.Vocal;
    }

    [RelayCommand]
    void PickPreset(TextChoice p)
    {
        fxSound = p.Value == Taste.UsualVocal && usualVocal is { } mine ? mine : VocalSound.Preset(p.Value);
        foreach (var x in VocalPresets) x.IsSelected = x == p;
        RefreshFx();
    }

    [RelayCommand]
    async Task ListenVocal()
    {
        if (Song is not { } s) return;
        if (Rolling) { StopAll(); return; }
        (string File, double Start)? r = null;
        var sound = fxSound;
        var tuning = CurrentTuning;
        await Run("Shaping your vocal", ct => Task.Run(() => r = Producer.PreviewVocal(s, sound, tuning), ct));
        if (r is { } x) { playOffset = 0; Audio.Play(x.File, TimeSpan.FromSeconds(x.Start)); Rolling = true; }
    }

    [RelayCommand]
    async Task VocalDone()
    {
        if (Song is not { } s) return;
        StopAll();
        Sheet = Sheet.None;
        var tuned = CurrentTuning != s.Tuning;
        var shaped = fxUndo != fxSound || (!tuned && !s.VocalEffects);
        if (!shaped && !tuned) return;
        // Only tuning changed: a dry vocal stays dry.
        if (shaped) Producer.SetVocal(s, fxSound);
        Producer.SetTuning(s, CurrentTuning);
        var name = fxSound.Name.ToLowerInvariant();
        var label = shaped && tuned ? $"vocal: {name}, {s.Tuning.Summary}" : shaped ? $"vocal: {name}" : s.Tuning.Summary;
        var before = s.Versions.Count;
        await Run("Shaping your vocal", ct => Producer.CommitVersionAsync(s, label, ct));
        if (s.Versions.Count == before)
        {
            // Not rendered (FL Studio was open, say): the last preview still has the old vocal, so Play must make a new one.
            MarkDirty();
            Library.Save(s);
            LastSummary = "Your vocal change is kept, but it isn't in the song yet. Press play to try again.";
            return;
        }
        LastSummary = (shaped ? $"Your vocal now has the {name} sound" : "Your vocal is updated") + (tuned ? $": {s.Tuning.Summary}." : ".");
        Dirty = false;
    }

    [RelayCommand]
    void CloseSheet()
    {
        if (Sheet == Sheet.Confirm) { ConfirmNo(); return; }
        StopAll();
        if (Sheet == Sheet.Sound) CancelSound();
        Sheet = Sheet.None;
    }

    // ---------- settings sheet ----------

    [ObservableProperty] string settingsEngine = "flstudio";
    [ObservableProperty] string settingsFlExe = "";
    [ObservableProperty] string settingsTemplates = "";
    [ObservableProperty] int settingsArdourPort = 4820;
    [ObservableProperty] string settingsLibrary = "";
    [ObservableProperty] bool settingsPreviews = true;
    [ObservableProperty] LlmProvider settingsProvider = LlmProvider.All[0];
    [ObservableProperty] string settingsApiKey = "";
    [ObservableProperty] string settingsModel = "";
    [ObservableProperty] string settingsBaseUrl = "";
    [ObservableProperty] string? modelsNote;
    [ObservableProperty] decimal? settingsBudgetK = 300;
    [ObservableProperty] decimal? settingsConfirmK = 40;
    [ObservableProperty] bool settingsStopAtBudget = true;
    [ObservableProperty] string settingsEffort = "medium";
    public bool EffortLow => SettingsEffort == "low";
    public bool EffortMedium => SettingsEffort == "medium";
    public bool EffortHigh => SettingsEffort == "high";
    public string EffortNote => SettingsEffort switch
    {
        "low" => "Light: quickest and cheapest. Good for mix moves and simple changes.",
        "high" => "Deep: thinks harder about arrangement ideas. Uses noticeably more tokens.",
        _ => "Normal: a good balance for most asks.",
    };
    partial void OnSettingsEffortChanged(string value)
    {
        foreach (var n in new[] { nameof(EffortLow), nameof(EffortMedium), nameof(EffortHigh), nameof(EffortNote) }) OnPropertyChanged(n);
    }
    [RelayCommand] void PickEffort(string e) => SettingsEffort = e;
    public string SettingsUsageText => TokenMonthText;
    public string SettingsPriceNote
    {
        get
        {
            var price = Pricing.For(SettingsProvider.Id, SettingsModel);
            return price is null
                ? "Booth counts tokens for this provider but doesn't know its prices, so it shows tokens only."
                : $"{(string.IsNullOrWhiteSpace(SettingsModel) ? BoothAgent.Model : SettingsModel)}: ${price.Input:0.##} per million tokens in, ${price.Output:0.##} out. Booth's estimate, check your provider's bill for the real amount.";
        }
    }
    void RaiseSettingsUsage() { OnPropertyChanged(nameof(SettingsUsageText)); OnPropertyChanged(nameof(SettingsPriceNote)); }
    partial void OnSettingsModelChanged(string value) => OnPropertyChanged(nameof(SettingsPriceNote));
    public ObservableCollection<string> ModelChoices { get; } = [];
    public LlmProvider[] Providers { get; } = LlmProvider.All;
    public bool SettingsFl => SettingsEngine == "flstudio";
    public bool SettingsArdour => SettingsEngine == "ardour";
    public bool ProviderIsCustom => SettingsProvider.Id == "custom";
    public bool ProviderNeedsKey => SettingsProvider.NeedsKey;
    public string KeyWatermark => Settings.HasSavedKey(SettingsProvider) ? "Saved (encrypted). Type to replace." : $"{SettingsProvider.Name} API key";
    public string ProviderHelp
    {
        get
        {
            var p = SettingsProvider;
            var env = string.IsNullOrEmpty(p.EnvVar) ? "" : $" Booth also reads {p.EnvVar}.";
            var why = p.Kind == ProviderKind.Anthropic ? " Booth was built and tested with Claude." : " Works with any model there that supports tool calling.";
            return $"{p.KeyHelp.TrimEnd('.')}.{env}{why}";
        }
    }
    public string EngineDetails { get; private set; } = "";

    partial void OnSettingsEngineChanged(string value) { OnPropertyChanged(nameof(SettingsFl)); OnPropertyChanged(nameof(SettingsArdour)); }
    partial void OnSettingsProviderChanged(LlmProvider value)
    {
        SettingsModel = Settings.ModelFor(value);
        SettingsApiKey = "";
        ModelChoices.Clear();
        if (value.DefaultModel.Length > 0) ModelChoices.Add(value.DefaultModel);
        ModelsNote = null;
        foreach (var n in new[] { nameof(ProviderIsCustom), nameof(ProviderNeedsKey), nameof(KeyWatermark), nameof(ProviderHelp) }) OnPropertyChanged(n);
    }

    void LoadSettingsForm()
    {
        SettingsEngine = Settings.Engine;
        SettingsMode = Settings.AppMode ?? "studio";
        SettingsFlExe = Settings.FlExe ?? "";
        SettingsTemplates = Settings.ExtraTemplates ?? "";
        SettingsArdourPort = Settings.ArdourPort;
        SettingsLibrary = Settings.LibraryRoot;
        SettingsPreviews = Settings.RenderPreviews;
        SettingsBaseUrl = Settings.BaseUrl ?? "";
        SettingsProvider = LlmProvider.Find(Settings.Provider);
        OnSettingsProviderChanged(SettingsProvider);
        SettingsBudgetK = Settings.MonthlyTokens / 1000;
        SettingsConfirmK = Settings.ConfirmAboveTokens / 1000;
        SettingsStopAtBudget = Settings.StopAtBudget;
        SettingsEffort = Settings.AskEffort;
        SettingsAiMode = Settings.AiMode;
        if (SettingsLocalModel?.Id != Settings.LocalModelId) SettingsLocalModel = LocalModels.FirstOrDefault(m => m.Id == Settings.LocalModelId);
        if (AiLocal && !DetectingLocal) _ = DetectLocal();
        RaiseSettingsUsage();
    }

    [RelayCommand] void UseFl() => SettingsEngine = "flstudio";
    [RelayCommand] void UseArdour() => SettingsEngine = "ardour";

    [RelayCommand]
    void OpenSettings()
    {
        LoadSettingsForm();
        EngineDetails = EngineStatus;
        OnPropertyChanged(nameof(EngineDetails));
        Sheet = Sheet.Settings;
    }

    [RelayCommand]
    async Task LoadModels()
    {
        var key = string.IsNullOrWhiteSpace(SettingsApiKey) ? Settings.KeyFor(SettingsProvider) : SettingsApiKey.Trim();
        var s = new AgentSettings(SettingsProvider, key, SettingsModel, ProviderIsCustom ? SettingsBaseUrl : null);
        ModelsNote = "Asking for the model list…";
        try
        {
            var models = await OpenAiCompatible.ModelsAsync(s);
            ModelChoices.Clear();
            foreach (var m in models) ModelChoices.Add(m);
            ModelsNote = $"{models.Count} models. Pick one that supports tool calling.";
        }
        catch (Exception e) { ModelsNote = e.Message; }
    }

    /// Where Ask Booth runs, from the form to Settings (the Settings sheet and the setup assistant share the form).
    void StoreAiForm()
    {
        Settings.Provider = SettingsProvider.Id;
        Settings.Models[SettingsProvider.Id] = SettingsModel.Trim();
        Settings.BaseUrl = string.IsNullOrWhiteSpace(SettingsBaseUrl) ? null : SettingsBaseUrl.Trim();
        if (!string.IsNullOrWhiteSpace(SettingsApiKey)) Settings.SetKey(SettingsProvider, SettingsApiKey);
        Settings.AiMode = SettingsAiMode;
        if (SettingsLocalModel is { } lm) { Settings.LocalModelId = lm.Id; Settings.LocalModelLabel = lm.Label; }
    }

    [RelayCommand]
    async Task SaveSettings()
    {
        FlushLyrics();
        Settings.Engine = SettingsEngine;
        if (SettingsMode != (Settings.AppMode ?? "studio")) Settings.AppMode = SettingsMode;
        Settings.FlExe = string.IsNullOrWhiteSpace(SettingsFlExe) ? null : SettingsFlExe.Trim();
        Settings.ExtraTemplates = string.IsNullOrWhiteSpace(SettingsTemplates) ? null : SettingsTemplates.Trim();
        Settings.ArdourPort = SettingsArdourPort;
        Settings.LibraryRoot = string.IsNullOrWhiteSpace(SettingsLibrary) ? Library.DefaultRoot : SettingsLibrary.Trim();
        Settings.RenderPreviews = SettingsPreviews;
        StoreAiForm();
        Settings.MonthlyTokens = (long)Math.Max(0, SettingsBudgetK ?? 0) * 1000;
        Settings.ConfirmAboveTokens = (long)Math.Max(0, SettingsConfirmK ?? 0) * 1000;
        Settings.StopAtBudget = SettingsStopAtBudget;
        Settings.AskEffort = SettingsEffort;
        Settings.Save();
        RaiseTokens();
        RaiseMode();
        SettingsApiKey = "";
        ConfigureEngine();
        RefreshSongs();
        OnPropertyChanged(nameof(AgentLine));
        Sheet = Sheet.None;
        await CheckEngineAsync();
    }

    [RelayCommand]
    void ForgetKey()
    {
        Settings.SetKey(SettingsProvider, null);
        Settings.Save();
        OnPropertyChanged(nameof(KeyWatermark));
        OnPropertyChanged(nameof(AgentLine));
    }

    [RelayCommand] Task RecheckEngine() => CheckEngineAsync();
    [RelayCommand] void DismissError() => Error = null;
}
