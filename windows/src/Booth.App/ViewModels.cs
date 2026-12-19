using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Threading;
using Booth.Core;
using Booth.Core.Agent;
using Booth.Core.Ardour;
using Booth.Core.Audio;
using Booth.Core.Engine;
using Booth.Core.FLStudio;
using Booth.Core.Model;
using Booth.Core.Music;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Booth.App;

public enum Screen { Start, Record, Studio, Settings }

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
}

public sealed partial class LaneRow(MainViewModel owner, Lane lane) : ObservableObject
{
    public Lane Lane { get; } = lane;
    public string Title => Lane.Role.Title();
    public string Sound => Lane.Sound;
    public IBrush Color => BoothColors.Lane(Lane.Role);

    public double Level
    {
        get => Lane.LevelDb;
        set
        {
            if (Math.Abs(Lane.LevelDb - value) < 0.01) return;
            owner.Producer.SetLevel(owner.Song!, Lane.Role, Math.Round(value, 1));
            OnPropertyChanged();
            OnPropertyChanged(nameof(LevelText));
            owner.MarkDirty();
        }
    }

    public string LevelText => $"{Lane.LevelDb:+0.0;-0.0;0} dB";

    public bool Muted
    {
        get => Lane.Muted;
        set
        {
            if (Lane.Muted == value) return;
            owner.Producer.ToggleMute(owner.Song!, Lane.Role);
            OnPropertyChanged();
            owner.MarkDirty();
        }
    }
}

public sealed class SongItem(Song song)
{
    public Song Song { get; } = song;
    public string Title => Song.Title;
    public string Subtitle => $"{Song.Subtitle} · {(Song.Engine == "ardour" ? "Ardour" : "FL Studio")}";
}

public sealed class VersionItem(SongVersion v, bool current)
{
    public SongVersion Version { get; } = v;
    public string Title => $"v{v.Number}  {v.Label}";
    public bool IsCurrent { get; } = current;
    public bool HasPreview => v.Preview is { } p && File.Exists(p);
}

public sealed class TakeItem(Take t, bool chosen)
{
    public Take Take { get; } = t;
    public string Title => $"Take {t.Number}";
    public string Note => t.Note;
    public bool Chosen { get; } = chosen;
}

public sealed partial class MainViewModel : ObservableObject
{
    public Settings Settings { get; } = Settings.Load();
    public AudioIO Audio { get; } = new();
    public Producer Producer { get; private set; } = null!;
    public FlStudioInstall FlInstall { get; } = new();

    [ObservableProperty] Screen screen = Screen.Start;
    [ObservableProperty] Song? song;
    [ObservableProperty] string? busy;
    [ObservableProperty] string? error;
    [ObservableProperty] string? summary;
    [ObservableProperty] string engineStatus = "Checking the studio engine";
    [ObservableProperty] bool engineReady;
    [ObservableProperty] bool dirty;
    [ObservableProperty] float inputLevel;

    // new song form
    [ObservableProperty] string newTitle = "";
    [ObservableProperty] string newVibe = "";
    [ObservableProperty] Genre newGenre = Genre.Lofi;
    [ObservableProperty] MusicalKey newKey = new(9, true);
    [ObservableProperty] int newBpm = Genre.Lofi.DefaultBpm();

    // studio controls
    [ObservableProperty] string askText = "";
    [ObservableProperty] string masterStyle = "gentle";
    [ObservableProperty] DrumKit drumKit;
    [ObservableProperty] DrumStyle drumStyle;

    // settings form
    [ObservableProperty] string settingsEngine = "flstudio";
    [ObservableProperty] string settingsFlExe = "";
    [ObservableProperty] string settingsTemplates = "";
    [ObservableProperty] int settingsArdourPort = 4820;
    [ObservableProperty] string settingsLibrary = "";
    [ObservableProperty] bool settingsPreviews = true;
    [ObservableProperty] string settingsApiKey = "";
    [ObservableProperty] string engineDetails = "";

    public ObservableCollection<SongItem> Songs { get; } = [];
    public ObservableCollection<LaneRow> Lanes { get; } = [];
    public ObservableCollection<VersionItem> Versions { get; } = [];
    public ObservableCollection<TakeItem> Takes { get; } = [];
    public ObservableCollection<StudioStep> Steps { get; } = [];

    public Genre[] Genres { get; } = GenreInfo.All;
    public MusicalKey[] Keys { get; } = MusicalKey.All.ToArray();
    public DrumKit[] Kits { get; } = Enum.GetValues<DrumKit>();
    public DrumStyle[] DrumStyles { get; } = Enum.GetValues<DrumStyle>();
    public string[] MasterStyles { get; } = Mastering.Styles;
    public string[] EngineIds { get; } = ["flstudio", "ardour"];
    public OneTap[] OneTaps { get; } = Enum.GetValues<OneTap>();
    public VocalSound[] VocalPresets { get; } = VocalSound.Presets;

    public bool IsStart => Screen == Screen.Start;
    public bool IsRecord => Screen == Screen.Record;
    public bool IsStudio => Screen == Screen.Studio;
    public bool IsSettings => Screen == Screen.Settings;
    public bool HasSong => Song is not null;
    public bool IsBusy => Busy is not null;
    public bool HasError => Error is not null;
    public bool HasSummary => !string.IsNullOrEmpty(Summary);
    public bool BandBuilt => Song?.BandBuilt == true;
    public bool HasTakes => Song?.Takes.Count > 0;

    partial void OnScreenChanged(Screen value)
    {
        foreach (var n in new[] { nameof(IsStart), nameof(IsRecord), nameof(IsStudio), nameof(IsSettings) }) OnPropertyChanged(n);
    }
    partial void OnSongChanged(Song? value) { OnPropertyChanged(nameof(HasSong)); OnPropertyChanged(nameof(BandBuilt)); }
    /// Under the busy label: with FL Studio, a render opens and closes FL's window by itself.
    public string? BusyNote => Busy is not null && Producer.Engine is FlStudioEngine && !Busy.StartsWith("Opening")
        ? FlStudioInstall.RenderNotice : null;
    public bool HasBusyNote => BusyNote is not null;
    partial void OnBusyChanged(string? value)
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(BusyNote));
        OnPropertyChanged(nameof(HasBusyNote));
    }
    partial void OnErrorChanged(string? value) => OnPropertyChanged(nameof(HasError));
    partial void OnSummaryChanged(string? value) => OnPropertyChanged(nameof(HasSummary));
    [RelayCommand] void DismissError() => Error = null;

    public string EngineName => Producer.Engine.DisplayName;
    public string OpenInDawLabel => $"Open in {EngineName}";
    public string EngineNotes => Producer.Engine.Features.Notes;
    public bool CanRecord => Audio.IsWindows;
    public string RecordButtonLabel => Audio.Recording ? "Stop" : "Record a take";

    public MainViewModel()
    {
        ConfigureEngine();
        LoadSettingsForm();
        RefreshSongs();
        Audio.Level += l => Dispatcher.UIThread.Post(() => InputLevel = l);
        _ = CheckEngineAsync();
    }

    void ConfigureEngine()
    {
        FlInstall.ExeOverride = string.IsNullOrWhiteSpace(Settings.FlExe) ? null : Settings.FlExe;
        FlInstall.ExtraTemplateDirs.Clear();
        if (!string.IsNullOrWhiteSpace(Settings.ExtraTemplates))
            FlInstall.ExtraTemplateDirs.AddRange(Settings.ExtraTemplates.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        IStudioEngine engine = Settings.Engine == "ardour"
            ? new ArdourEngine(new McpClient(new Uri($"http://127.0.0.1:{Settings.ArdourPort}/mcp")))
            : new FlStudioEngine(FlInstall, FlKit.LoadOrDefault(Settings.KitFile));
        Producer = new Producer(engine, Settings.LibraryRoot) { RenderPreviews = Settings.RenderPreviews };
        Producer.Log.Added += s => Dispatcher.UIThread.Post(() => Steps.Insert(0, s));
        OnPropertyChanged(nameof(EngineName));
        OnPropertyChanged(nameof(OpenInDawLabel));
        OnPropertyChanged(nameof(EngineNotes));
    }

    async Task CheckEngineAsync()
    {
        try
        {
            var check = await Task.Run(() => Producer.Engine.CheckAsync());
            EngineReady = check.Ready;
            EngineStatus = check.Message;
            EngineDetails = string.Join("\n", check.Details);
        }
        catch (Exception e)
        {
            EngineReady = false;
            EngineStatus = e.Message;
        }
    }

    void RefreshSongs()
    {
        Songs.Clear();
        foreach (var s in Producer.LoadSongs()) Songs.Add(new SongItem(s));
    }

    partial void OnNewGenreChanged(Genre value) => NewBpm = value.DefaultBpm();

    public void MarkDirty() => Dirty = true;

    void RefreshSong()
    {
        var s = Song;
        Lanes.Clear();
        Versions.Clear();
        Takes.Clear();
        if (s is null) return;
        foreach (var l in s.Lanes.Where(l => l.Role != LaneRole.Click || !s.BandBuilt)) Lanes.Add(new LaneRow(this, l));
        foreach (var v in Enumerable.Reverse(s.Versions)) Versions.Add(new VersionItem(v, v.Number == s.CurrentVersion));
        foreach (var t in Enumerable.Reverse(s.Takes)) Takes.Add(new TakeItem(t, t == s.CurrentTake));
        DrumKit = s.Arrangement.Kit;
        DrumStyle = s.Arrangement.DrumStyle;
        OnPropertyChanged(nameof(SongSubtitle));
        OnPropertyChanged(nameof(BandBuilt));
        OnPropertyChanged(nameof(HasTakes));
        OnPropertyChanged(nameof(Sections));
    }

    public string SongSubtitle => Song is { } s ? $"{s.Arrangement.Genre.Title()} · {s.Subtitle}" : "";
    public string Sections => Song is { } s
        ? string.Join("   ", s.Arrangement.Sections.Select(x => $"{x.Name} ({x.Bars})"))
        : "";

    /// Runs one piece of studio work off the UI thread, with the busy overlay and error banner.
    async Task Run(string label, Func<CancellationToken, Task> work)
    {
        if (Busy is not null) return;
        Busy = label;
        Error = null;
        try
        {
            await Task.Run(() => work(CancellationToken.None));
            Summary = Producer.LastSummary ?? Summary;
        }
        catch (Exception e)
        {
            Error = e.Message;
        }
        finally
        {
            Busy = null;
            RefreshSong();
            if (Song is { } s) Library.Save(s);
        }
    }

    // ---------- start ----------

    [RelayCommand]
    async Task StartSong()
    {
        Song? made = null;
        await Run("Setting up the studio", async ct =>
            made = await Producer.StartSongAsync(NewTitle, NewVibe, NewGenre, NewKey, NewBpm, ct));
        if (made is null)
        {
            // The song folder exists even when the engine failed: open it so the singer can retry.
            RefreshSongs();
            return;
        }
        Song = made;
        Summary = $"Your {NewGenre.Title().ToLowerInvariant()} sketch is ready: a click and guide chords in {NewKey.LongName}. Sing when you're ready.";
        RefreshSongs();
        RefreshSong();
        Screen = Screen.Record;
    }

    [RelayCommand]
    void OpenSong(SongItem item)
    {
        Song = item.Song;
        Steps.Clear();
        Summary = null;
        RefreshSong();
        Screen = Song.BandBuilt ? Screen.Studio : Screen.Record;
    }

    [RelayCommand] void GoHome() { Audio.StopPlayback(); Screen = Screen.Start; RefreshSongs(); }
    [RelayCommand] void GoRecord() => Screen = Screen.Record;
    [RelayCommand] void GoStudio() => Screen = Screen.Studio;

    // ---------- record ----------

    string? recordingFile;

    [RelayCommand]
    void ToggleRecord()
    {
        if (Song is not { } s) return;
        if (Audio.Recording)
        {
            Audio.StopRecording();
            Audio.StopPlayback();
            if (recordingFile is { } f && File.Exists(f)) Producer.AddTake(s, f);
            recordingFile = null;
            Summary = $"Take {s.Takes.Count} saved. Record another, or build your band.";
            RefreshSong();
        }
        else
        {
            recordingFile = Producer.NextTakeFile(s);
            try
            {
                Audio.StartRecording(recordingFile);
                var guide = Producer.GuideFile(s);
                if (File.Exists(guide)) Audio.Play(guide);
            }
            catch (Exception e) { Error = e.Message; recordingFile = null; }
        }
        OnPropertyChanged(nameof(RecordButtonLabel));
    }

    [RelayCommand] void PlayGuide() { if (Song is { } s) Audio.Play(Producer.GuideFile(s)); }
    [RelayCommand] void StopAudio() => Audio.StopPlayback();
    [RelayCommand] void PlayTake(TakeItem t) { if (t.Take.File is { } f) Audio.Play(f); }

    [RelayCommand]
    void ChooseTake(TakeItem t)
    {
        if (Song is not { } s) return;
        s.ChosenTake = t.Take.Number;
        Library.Save(s);
        RefreshSong();
        MarkDirty();
    }

    /// "Use a vocal I have": copies the file in as a take.
    public void ImportVocal(string path)
    {
        if (Song is not { } s) return;
        try
        {
            var dst = Producer.NextTakeFile(s);
            if (!path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Booth reads WAV files. Export your vocal as WAV first.");
            WavFile.Read(path);   // check it's readable before keeping it
            File.Copy(path, dst, overwrite: true);
            Producer.AddTake(s, dst, Path.GetFileName(path));
            Summary = $"Brought in {Path.GetFileName(path)} as take {s.Takes.Count}.";
            RefreshSong();
        }
        catch (Exception e) { Error = e.Message; }
    }

    [RelayCommand]
    async Task BuildBand()
    {
        if (Song is not { } s) return;
        await Run("Booth is building your band", ct => Producer.BuildBandAsync(s, ct));
        if (s.BandBuilt) { Screen = Screen.Studio; Dirty = false; }
    }

    // ---------- studio ----------

    [RelayCommand]
    async Task OneTapChange(OneTap change)
    {
        if (Song is not { } s) return;
        await Run(change.Title(), ct => Producer.OneTapAsync(s, change, ct));
        Dirty = false;
    }

    [RelayCommand]
    async Task SetVocal(VocalSound v)
    {
        if (Song is not { } s) return;
        Producer.SetVocal(s, v);
        await Run("Shaping your vocal", ct => Producer.CommitVersionAsync(s, $"vocal: {v.Name.ToLowerInvariant()}", ct));
        Summary = $"Your vocal now has the {v.Name.ToLowerInvariant()} sound.";
        Dirty = false;
    }

    [RelayCommand]
    async Task ApplyDrums()
    {
        if (Song is not { } s) return;
        var a = s.Arrangement;
        Producer.SetDrums(s, DrumKit, DrumStyle, a.Swing, a.Feel, a.Fills);
        await Run("Changing the drums", ct => Producer.CommitVersionAsync(s, $"{DrumKit.Name().ToLowerInvariant()}, {DrumStyle.Title().ToLowerInvariant()}", ct));
        Dirty = false;
    }

    [RelayCommand]
    async Task SaveMix()
    {
        if (Song is not { } s) return;
        await Run("Saving your mix", ct => Producer.CommitVersionAsync(s, "mix", ct));
        Dirty = false;
    }

    [RelayCommand]
    void PlayVersion(VersionItem v)
    {
        if (v.Version.Preview is { } p && File.Exists(p)) Audio.Play(p);
        else Error = "This version has no preview yet. Turn on previews in Settings.";
    }

    [RelayCommand]
    async Task RestoreVersion(VersionItem v)
    {
        if (Song is not { } s) return;
        await Run($"Going back to v{v.Version.Number}", ct => Producer.RestoreAsync(s, v.Version, ct));
    }

    [RelayCommand]
    async Task Ask()
    {
        if (Song is not { } s || string.IsNullOrWhiteSpace(AskText)) return;
        var key = BoothAgent.ApiKey(Settings.ApiKey);
        if (key is null) { Error = "Add your Anthropic API key in Settings to use Ask Booth."; return; }
        var prompt = AskText.Trim();
        string? reply = null;
        await Run("Booth is on it", async ct =>
        {
            var (text, changes) = await BoothAgent.AskAsync(key, Producer, s, prompt,
                (tool, detail) => Dispatcher.UIThread.Post(() => Steps.Insert(0, new StudioStep(tool, detail))), ct);
            reply = text;
            if (changes > 0) await Producer.CommitVersionAsync(s, prompt.Length > 40 ? prompt[..40].ToLowerInvariant() : prompt.ToLowerInvariant(), ct);
        });
        if (reply is not null) { Summary = reply; AskText = ""; }
    }

    [RelayCommand]
    async Task Master()
    {
        if (Song is not { } s) return;
        string? file = null;
        await Run("Mastering", async ct => file = await Producer.MasterAsync(s, MasterStyle, ct));
        if (file is not null && OperatingSystem.IsWindows())
            System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{file}\"");
    }

    [RelayCommand]
    async Task OpenInDaw()
    {
        if (Song is not { } s) return;
        await Run($"Opening {EngineName}", ct => Producer.Engine.OpenInDawAsync(s, ct));
        if (Producer.Engine is FlStudioEngine)
            Summary = "The song is open in FL Studio. Close FL Studio before asking Booth for more changes, so Booth can render.";
    }

    [RelayCommand]
    void OpenFolder()
    {
        if (Song is { } s && OperatingSystem.IsWindows()) System.Diagnostics.Process.Start("explorer.exe", $"\"{s.Folder}\"");
    }

    // ---------- settings ----------

    void LoadSettingsForm()
    {
        SettingsEngine = Settings.Engine;
        SettingsFlExe = Settings.FlExe ?? "";
        SettingsTemplates = Settings.ExtraTemplates ?? "";
        SettingsArdourPort = Settings.ArdourPort;
        SettingsLibrary = Settings.LibraryRoot;
        SettingsPreviews = Settings.RenderPreviews;
        SettingsApiKey = "";
    }

    [RelayCommand] void OpenSettings() { LoadSettingsForm(); Screen = Screen.Settings; }

    [RelayCommand]
    async Task SaveSettings()
    {
        Settings.Engine = SettingsEngine;
        Settings.FlExe = string.IsNullOrWhiteSpace(SettingsFlExe) ? null : SettingsFlExe.Trim();
        Settings.ExtraTemplates = string.IsNullOrWhiteSpace(SettingsTemplates) ? null : SettingsTemplates.Trim();
        Settings.ArdourPort = SettingsArdourPort;
        Settings.LibraryRoot = string.IsNullOrWhiteSpace(SettingsLibrary) ? Library.DefaultRoot : SettingsLibrary.Trim();
        Settings.RenderPreviews = SettingsPreviews;
        if (!string.IsNullOrWhiteSpace(SettingsApiKey)) Settings.ApiKey = SettingsApiKey;
        Settings.Save();
        ConfigureEngine();
        RefreshSongs();
        await CheckEngineAsync();
        Screen = Song is null ? Screen.Start : Song.BandBuilt ? Screen.Studio : Screen.Record;
    }

    [RelayCommand] Task RecheckEngine() => CheckEngineAsync();
}
