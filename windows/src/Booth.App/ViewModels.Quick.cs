using Avalonia.Media;
using Booth.Core.Model;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Booth.App;

// The two ways to work in Booth: Quick Vocal (a beat and a voice, nothing to install) and the studio (everything else).
public sealed partial class MainViewModel
{
    public QuickVocalViewModel Quick { get; }
    public bool IsQuick => Screen == Screen.Quick;

    /// The start screen offers Quick Vocal instead of the studio's ways to start.
    public bool QuickMode => Settings.AppMode == "quick";
    public bool StudioMode => !QuickMode;
    [ObservableProperty] bool engineChecked;
    partial void OnEngineCheckedChanged(bool value) => RaiseMode();
    /// No studio program answers and the singer hasn't picked a way to work yet: point at the one that needs none.
    public bool SuggestQuick => Settings.AppMode is null && EngineChecked && !EngineReady;
    public string StudioStatus => QuickMode ? "Quick Vocal works offline" : EngineStatus;
    public IBrush StudioDot => QuickMode ? new SolidColorBrush(BoothColors.Mint) : EngineDot;

    void RaiseMode()
    {
        foreach (var n in new[] { nameof(QuickMode), nameof(StudioMode), nameof(SuggestQuick), nameof(StudioStatus), nameof(StudioDot) }) OnPropertyChanged(n);
    }
    partial void OnEngineStatusChanged(string value) => RaiseMode();

    void SetMode(string mode)
    {
        Settings.AppMode = mode;
        Settings.Save();
        RaiseMode();
    }

    [RelayCommand] void UseQuickMode() => SetMode("quick");
    [RelayCommand] void UseStudioMode() => SetMode("studio");

    [RelayCommand] void OpenQuick() => ShowQuick(null);

    void ShowQuick(Song? s)
    {
        if (IsBusy) return;
        FlushLyrics();
        StopAll();
        Song = null;
        Quick.Open(s);
        Screen = Screen.Quick;
    }

    /// The setup assistant's shortcut: no studio program, no AI, straight to a beat.
    internal void StartInQuick()
    {
        SetMode("quick");
        OpenQuick();
    }

    internal void ShowNewSongs() => RefreshSongs();

    /// A quick song goes on in the studio, as a song of its own.
    internal void ShowFromQuick(Song made)
    {
        StopAll();
        Steps.Clear();
        Transcript.Clear();
        RefreshSongs();
        Song = made;
        Screen = Screen.Studio;
        Dirty = made.NeedsRender;
        LastSummary = "Your beat and your voice are in the studio. Press play to hear them. To add chords or a band, use “Redo a step” at the top.";
    }

    /// A beat dropped on the window, or picked on the start screen.
    public async Task DropBeat(string path)
    {
        if (!IsQuick) { if (!IsStart || !QuickMode) return; ShowQuick(null); }
        if (IsQuick) await Quick.UseBeat(path);
    }
    public bool TakesDrops => !Setup.IsOpen && !Tours.IsOpen && !HasSheet && !IsConfirmSheet && (IsQuick ? Quick.CanUse : IsStart && QuickMode && !IsBusy);

    // Settings
    [ObservableProperty] string settingsMode = "studio";
    public bool SettingsQuick => SettingsMode == "quick";
    public bool SettingsStudio => !SettingsQuick;
    partial void OnSettingsModeChanged(string value) { OnPropertyChanged(nameof(SettingsQuick)); OnPropertyChanged(nameof(SettingsStudio)); }
    [RelayCommand] void PickSettingsMode(string mode) => SettingsMode = mode;
}
