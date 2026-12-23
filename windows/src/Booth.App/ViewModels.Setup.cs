using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Media;
using Avalonia.Threading;
using Booth.Core;
using Booth.Core.Agent;
using Booth.Core.Audio;
using Booth.Core.Model;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Booth.App;

public sealed class SetupStepItem(SetupStep step, string title, bool done, bool now)
{
    public SetupStep Step { get; } = step;
    public string Title { get; } = title;
    public bool Done { get; } = done;
    public bool Now { get; } = now;
}

/// One line of the last page: what works, or what's left and the page to do it on.
public sealed class SetupResult(SetupStep step, string title, string text, bool ok)
{
    public SetupStep Step { get; } = step;
    public string Title { get; } = title;
    public string Text { get; } = text;
    public bool Ok { get; } = ok;
}

/// The setup assistant: opens by itself the first time Booth runs, and from Settings any time.
/// Every page can be passed without finishing it, and what's picked is saved at once.
public sealed partial class SetupViewModel : ObservableObject
{
    readonly MicCheck mic = new();
    bool fillingMics;

    /// The Ask Booth page uses the same form as Settings.
    public MainViewModel Main { get; }

    [ObservableProperty] bool isOpen;
    [ObservableProperty] SetupStep step;
    public ObservableCollection<SetupStepItem> Steps { get; } = [];
    public ObservableCollection<SetupResult> Results { get; } = [];

    public SetupViewModel(MainViewModel main)
    {
        Main = main;
        main.Audio.Level += peak => Dispatcher.UIThread.Post(() => OnLevel(peak));
        main.PropertyChanged += (_, e) =>
        {
            if (!IsOpen) return;
            if (e.PropertyName is nameof(MainViewModel.EngineReady) or nameof(MainViewModel.EngineStatus)) RaiseStudio();
            if (e.PropertyName is nameof(MainViewModel.Downloading) or nameof(MainViewModel.AgentLine)) RefreshResults();
        };
        if (SetupInfo.ShouldOpen(main.Settings.SetupDone, !main.Settings.IsNew, main.HasSongs))
        {
            main.Settings.SetupDone = false;   // until it's finished or skipped, so closing Booth halfway carries on here
            Open(SetupInfo.Resume(main.Settings.SetupStep));
        }
    }

    public void Open(SetupStep at)
    {
        // Run again from Settings: Booth never sends them back into it by itself.
        Main.Settings.SetupDone ??= true;
        IsOpen = true;
        Go(at);
    }

    void Go(SetupStep to)
    {
        if (Step == SetupStep.Sound) LeaveSound();
        Step = to;
        Main.Settings.SetupStep = to.ToString();
        Main.Settings.Save();

        Steps.Clear();
        foreach (var s in SetupInfo.All) Steps.Add(new SetupStepItem(s, Title(s), s < to && Works(s), s == to));
        if (to == SetupStep.Studio) RaiseStudio();
        if (to == SetupStep.Sound) EnterSound();
        if (to == SetupStep.Ask) EnterAsk();
        if (to == SetupStep.Ready) RefreshResults();
        foreach (var n in new[] { nameof(IsWelcome), nameof(IsStudio), nameof(IsSound), nameof(IsAsk), nameof(IsReady), nameof(CanGoBack), nameof(NextLabel) })
            OnPropertyChanged(n);
    }

    /// A page only gets its tick when what it sets up works, not just for being passed.
    bool Works(SetupStep s) => s switch
    {
        SetupStep.Studio => StudioReady, SetupStep.Sound => MicPassed && HeardSound, SetupStep.Ask => AskReady, _ => true,
    };

    static string Title(SetupStep s) => s switch
    {
        SetupStep.Welcome => "Welcome", SetupStep.Studio => "Your studio", SetupStep.Sound => "Mic and headphones",
        SetupStep.Ask => "Ask Booth", _ => "Ready",
    };

    public bool IsWelcome => Step == SetupStep.Welcome;
    public bool IsStudio => Step == SetupStep.Studio;
    public bool IsSound => Step == SetupStep.Sound;
    public bool IsAsk => Step == SetupStep.Ask;
    public bool IsReady => Step == SetupStep.Ready;
    public bool CanGoBack => Step != SetupStep.Welcome;
    public string NextLabel => Step switch { SetupStep.Welcome => "Set up Booth", SetupStep.Ready => "Make my first song", _ => "Continue" };

    [RelayCommand]
    void Next()
    {
        if (Step == SetupStep.Ready) { Close(); return; }
        if (Step == SetupStep.Ask) KeepAsk();
        Go(Step + 1);
    }

    [RelayCommand] void Back() { if (CanGoBack) Go(Step - 1); }
    /// Quick Vocal needs none of the pages: it checks the mic on its own screen.
    [RelayCommand] void UseQuick() { Close(); Main.StartInQuick(); }
    [RelayCommand] void Visit(SetupResult r) => Go(r.Step);

    /// Finished or skipped: either way Booth doesn't open it by itself again.
    [RelayCommand]
    void Close()
    {
        if (Step == SetupStep.Sound) LeaveSound();
        Main.Settings.SetupDone = true;
        Main.Settings.SetupStep = null;
        Main.Settings.Save();
        IsOpen = false;
    }

    // ---------- studio ----------

    [ObservableProperty] bool checkingStudio;
    public bool UsesFl => Main.Settings.Engine != "ardour";
    public bool UsesArdour => !UsesFl;
    public bool StudioReady => Main.EngineReady;
    public bool NeedsFl => UsesFl && !StudioReady;
    public string StudioTitle => (UsesFl, StudioReady) switch
    {
        (true, true) => "FL Studio is ready",
        (true, false) => Main.FlInstall.FindExe() is null ? "Booth can't find FL Studio" : "Booth can't find FL Studio's templates",
        (false, true) => "Ardour is ready",
        _ => "Ardour isn't answering",
    };
    public string StudioText => (UsesFl, StudioReady) switch
    {
        (true, true) => $"{Main.FlInstall.FindExe()}\nBooth plays the band with FL's own instruments. Keep FL Studio closed while Booth works; Booth opens it for a moment and closes it again.",
        (true, false) => Main.FlInstall.FindExe() is { } exe
            ? $"{exe}\nBooth builds songs from the templates that come with FL Studio, and there are none next to this program. Choose the FL64.exe inside your FL Studio folder, or install FL Studio again."
            : "Booth needs FL Studio 20.7 or newer on this PC. If it's installed somewhere unusual, choose its FL64.exe. The free trial can't reopen every project, so a registered FL Studio is safest.",
        (false, true) => "Booth builds and plays the band in the open Ardour session.",
        _ => $"Open a session in Booth's Ardour with its MCP control surface switched on (port {Main.Settings.ArdourPort}), then look again.",
    };

    void RaiseStudio()
    {
        foreach (var n in new[] { nameof(UsesFl), nameof(UsesArdour), nameof(StudioReady), nameof(NeedsFl), nameof(StudioTitle), nameof(StudioText) })
            OnPropertyChanged(n);
        RefreshResults();
    }

    [RelayCommand] Task PickEngine(string engine) { Main.Settings.Engine = engine; return CheckStudio(); }

    public Task UseFlExe(string path) { Main.Settings.FlExe = path; Main.Settings.Engine = "flstudio"; return CheckStudio(); }

    [RelayCommand]
    async Task CheckStudio()
    {
        CheckingStudio = true;
        Main.Settings.Save();
        await Main.ReloadEngineAsync();
        CheckingStudio = false;
        RaiseStudio();
    }

    [RelayCommand] void GetFl() => OpenLink("https://www.image-line.com/fl-studio-download");
    [RelayCommand] void MicPrivacy() => OpenLink("ms-settings:privacy-microphone");
    [RelayCommand] void SoundSettings() => OpenLink("ms-settings:sound");

    void OpenLink(string link)
    {
        try { Process.Start(new ProcessStartInfo(link) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { Main.Error = $"Booth couldn't open {link}"; }
    }

    // ---------- mic and headphones ----------

    public ObservableCollection<string> Mics { get; } = [];
    [ObservableProperty] string? selectedMic;
    [ObservableProperty] string? offNote;
    [ObservableProperty] double level;
    [ObservableProperty] bool micOpen;
    [ObservableProperty] bool playedSound;
    [ObservableProperty] bool heardSound;

    public bool MicPassed => mic.Passed;
    public bool MicBlocked => IsSound && (!MicOpen || mic.State == MicState.NoSignal);
    public IBrush MicBrush => new SolidColorBrush(mic.State == MicState.TooLoud ? BoothColors.Coral : Level > 0.1 ? BoothColors.Mint : BoothColors.Haze);
    public string MicText => Mics.Count == 0 ? "Booth can't find a microphone. Plug one in and press Look again."
        : !MicOpen ? "Windows won't let Booth use this microphone. Another app may be holding it, or it's switched off in Windows' privacy settings."
        : mic.State switch
        {
            MicState.NoSignal when SelectedMic is { } m && Booth.Core.Model.Mics.IsVirtual(m) => Booth.Core.Model.Mics.SilentNote(m),
            MicState.NoSignal => "Nothing at all is coming in. The mic may be muted, or switched off for desktop apps in Windows' privacy settings.",
            MicState.TooLoud => "Too loud: it may distort. Turn the input gain down or step back a little.",
            MicState.Good => "Sounds good. Keep this distance from the mic.",
            MicState.Quiet => "A bit quiet. Come closer or turn the input gain up.",
            _ => "Sing a line at full voice.",
        };

    void EnterSound() => LookForMics();

    [RelayCommand]
    void LookForMics()
    {
        fillingMics = true;
        Mics.Clear();
        foreach (var m in AudioIO.Mics()) Mics.Add(m);
        SelectedMic = Mics.Contains(AudioIO.PreferredMic ?? "") ? AudioIO.PreferredMic : Mics.ElementAtOrDefault(Booth.Core.Model.Mics.Pick(Mics, null));
        OffNote = Booth.Core.Model.Mics.OffNote(AudioIO.DisabledMics());
        fillingMics = false;
        ListenAgain();
    }

    partial void OnSelectedMicChanged(string? value)
    {
        if (fillingMics || value is null) return;
        Main.MicPicker.Pick(value);
        ListenAgain();
    }

    void ListenAgain()
    {
        mic.Reset();
        Level = 0;
        Main.Audio.StopListening();
        Main.Audio.StartListening();
        MicOpen = Main.Audio.Listening;
        RaiseMic();
    }

    void OnLevel(float peak)
    {
        if (!IsOpen || !IsSound) return;
        Level = peak;
        mic.Feed(peak);
        RaiseMic();
    }

    void RaiseMic()
    {
        foreach (var n in new[] { nameof(MicPassed), nameof(MicBlocked), nameof(MicBrush), nameof(MicText) }) OnPropertyChanged(n);
    }

    void LeaveSound()
    {
        Main.Audio.StopListening();
        Main.Audio.StopPlayback();
    }

    [RelayCommand]
    void PlaySound()
    {
        try
        {
            var file = Path.Combine(Path.GetTempPath(), "booth-test-sound.wav");
            Main.Audio.StopPlayback();
            WavFile.Write(file, SetupInfo.TestSound());
            Main.Audio.Play(file);
            PlayedSound = true;
        }
        catch (Exception e) { Main.Error = $"Booth couldn't play a sound: {e.Message}"; }
    }

    [RelayCommand] void HeardIt() => HeardSound = true;

    // ---------- Ask Booth ----------

    /// "local", "cloud", or "later".
    [ObservableProperty] string askChoice = "later";
    public bool AskLocal => AskChoice == "local";
    public bool AskCloud => AskChoice == "cloud";
    public bool AskLater => AskChoice == "later";
    partial void OnAskChoiceChanged(string value)
    {
        foreach (var n in new[] { nameof(AskLocal), nameof(AskCloud), nameof(AskLater) }) OnPropertyChanged(n);
    }

    bool AskReady => Main.Settings.Local ? Main.Settings.LocalModelId is not null : Main.Settings.Agent().Ready;

    void EnterAsk()
    {
        if (Main.Downloading) return;
        Main.PrepareAskForm();
        AskChoice = AskReady ? Main.Settings.AiMode : "later";
    }

    [RelayCommand]
    void PickAsk(string choice)
    {
        AskChoice = choice;
        if (choice != "later") Main.PickAiModeCommand.Execute(choice);
    }

    /// Downloads the picked model; Ask Booth starts using it when it's done, even if setup was closed by then.
    [RelayCommand(AllowConcurrentExecutions = false)]
    async Task DownloadModel()
    {
        // Unless they went for the cloud in the meantime.
        if (await Main.DownloadForSetupAsync() && AskLocal) Main.UseLocalModel();
    }

    void KeepAsk()
    {
        // Only something that works replaces what Ask Booth uses now.
        if (AskLocal && !Main.Downloading && Main.SettingsLocalModel is not null) Main.UseLocalModel();
        if (AskCloud && Main.CloudFormReady) Main.KeepAskForm();
    }

    // ---------- ready ----------

    void RefreshResults()
    {
        Results.Clear();
        Results.Add(new(SetupStep.Studio, StudioTitle, StudioReady ? "The band can play." : "You can still jam live without it. Songs need it.", StudioReady));
        Results.Add(new(SetupStep.Sound, MicPassed ? "Microphone works" : "Microphone not checked", MicPassed ? SelectedMic ?? "" : "Sing into it once, so your first take isn't lost to a muted mic.", MicPassed));
        Results.Add(new(SetupStep.Sound, HeardSound ? "Headphones work" : "Headphones not checked", HeardSound ? "Wear them while you record, so the band stays out of your mic." : "Play the test sound to make sure you'll hear the band.", HeardSound));
        Results.Add(Main.Downloading
            ? new(SetupStep.Ask, "Ask Booth is downloading its AI", "Carry on: Booth starts using it when it's done, as long as you keep Booth open. Settings shows the progress.", false)
            : new(SetupStep.Ask, AskReady ? "Ask Booth is set up" : "Ask Booth is off for now", AskReady ? Main.AgentLine : "Everything except typed requests works without it.", AskReady));
        OnPropertyChanged(nameof(ReadyTitle));
    }

    public string ReadyTitle => StudioReady ? "You're ready to sing" : "Almost there";
}

// What the assistant needs from the rest of the app.
public sealed partial class MainViewModel
{
    /// A way to report what an AI wrote, which the Microsoft Store asks of apps with AI. Booth sends nothing itself.
    [RelayCommand] void ReportAi() => OpenPage("https://github.com/umair13adil/booth/issues/new?title=AI%20answer");
    [RelayCommand] void OpenPrivacy() => OpenPage("https://github.com/umair13adil/booth/blob/main/docs/PRIVACY.md");

    void OpenPage(string link)
    {
        try { Process.Start(new ProcessStartInfo(link) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { Error = $"Booth couldn't open {link}"; }
    }

    public SetupViewModel Setup { get; }

    [RelayCommand]
    void RunSetup()
    {
        if (IsBusy) return;
        StopAll();
        Sheet = Sheet.None;
        Setup.Open(SetupStep.Welcome);
    }

    internal async Task ReloadEngineAsync()
    {
        ConfigureEngine();
        await CheckEngineAsync();
    }

    internal void PrepareAskForm() => LoadSettingsForm();

    internal void KeepAskForm()
    {
        StoreAiForm();
        Settings.Save();
        SettingsApiKey = "";
        OnPropertyChanged(nameof(KeyWatermark));
        RaiseTokens();
        OnPropertyChanged(nameof(AgentLine));
    }

    /// A provider picked in the form that has what it needs: a key typed now, saved before or in the environment.
    internal bool CloudFormReady =>
        new AgentSettings(SettingsProvider, string.IsNullOrWhiteSpace(SettingsApiKey) ? Settings.KeyFor(SettingsProvider) : SettingsApiKey.Trim(),
            SettingsModel, ProviderIsCustom ? SettingsBaseUrl : null).Ready;

    internal Task<bool> DownloadForSetupAsync() => DownloadPickedAsync();

    /// Ask Booth uses the local model picked in the form. Leaves the rest of the form alone.
    internal void UseLocalModel()
    {
        if (SettingsLocalModel is not { } m) return;
        Settings.AiMode = SettingsAiMode = "local";
        Settings.LocalModelId = m.Id;
        Settings.LocalModelLabel = m.Label;
        Settings.Save();
        RaiseTokens();
        OnPropertyChanged(nameof(AgentLine));
    }
}
