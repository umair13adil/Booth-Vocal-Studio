using Avalonia.Media;
using Booth.Core;
using Booth.Core.Agent;
using Booth.Core.Model;
using Booth.Core.Music;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Booth.App;

// The player bar (always at the bottom of a song), song parts, Booth's token meter and budget checks,
// and the "are you sure?" sheet.
public sealed partial class MainViewModel
{
    // ---------- player ----------

    [ObservableProperty] double volume = 100;
    [ObservableProperty] bool outputMuted;
    [ObservableProperty] Section? loopPart;
    [ObservableProperty] string nowPlaying = "";

    public bool ShowPlayer => (IsStudio || IsRecord) && Song is not null;
    public bool CanUsePlayer => !Recording && !IsBusy;
    /// Length of what's playing (a take or a preview), else the song.
    public double PlayerLength => PlayingInFl && flLive!.Length > 1 ? flLive.Length : Audio.Playing && Audio.Length.TotalSeconds > 1 ? Audio.Length.TotalSeconds : SongSeconds;
    public double PlayerFraction => Math.Clamp(PositionSeconds / Math.Max(PlayerLength, 1), 0, 1);
    public string PlayerElapsed => BoothColors.Time(PositionSeconds);
    public string PlayerTotal => BoothColors.Time(PlayerLength);
    public string PlayerRemaining => "-" + BoothColors.Time(Math.Max(0, PlayerLength - PositionSeconds));
    public Section? PartNow => Song?.Arrangement.Sections.FirstOrDefault(x => CurrentBar >= x.StartBar && CurrentBar < x.EndBar);
    public string PartText => PartNow is { } p ? $"{p.Name} · bar {CurrentBar} of {Song?.Arrangement.TotalBars}" : BarText;
    public string NowPlayingText
    {
        get
        {
            var what = NowPlaying.Length > 0 ? NowPlaying : DefaultPlayLabel;
            return Recording ? NowPlaying : Rolling ? what : PositionSeconds > 0.5 ? $"Paused · {what}" : what;
        }
    }
    string DefaultPlayLabel => Screen switch
    {
        Screen.Record => HasTakes ? $"Your take {Song?.CurrentTake?.Number} with the {(Song?.BandReady == true ? "band" : "guide")}" : "The guide: click and chords",
        _ => Song?.Current is { } v ? $"v{v.Number} · {v.Label}" : "Your song",
    };
    public bool Looping => LoopPart is not null;
    public string LoopLabel => LoopPart is { } p ? $"Looping {p.Name}" : "Loop part";
    public string VolumeText => OutputMuted ? "Muted" : $"{(int)Volume}%";
    public IReadOnlyList<Section> Parts => Song?.Arrangement.Sections ?? [];

    void RaisePlayer()
    {
        foreach (var n in new[]
                 {
                     nameof(ShowPlayer), nameof(CanUsePlayer), nameof(PlayerLength), nameof(PlayerFraction), nameof(PlayerElapsed), nameof(PlayerTotal),
                     nameof(PlayerRemaining), nameof(PlayerBarSeconds), nameof(PartNow), nameof(PartText), nameof(NowPlayingText), nameof(Looping), nameof(LoopLabel), nameof(Parts),
                 })
            OnPropertyChanged(n);
    }

    partial void OnVolumeChanged(double value)
    {
        Audio.Volume = OutputMuted ? 0 : (float)(value / 100);
        Settings.Volume = value;
        OnPropertyChanged(nameof(VolumeText));
    }
    partial void OnOutputMutedChanged(bool value) { Audio.Volume = value ? 0 : (float)(Volume / 100); OnPropertyChanged(nameof(VolumeText)); }
    partial void OnLoopPartChanged(Section? value) => RaisePlayer();
    partial void OnNowPlayingChanged(string value) => OnPropertyChanged(nameof(NowPlayingText));

    /// Starts a file from where the playhead is (or from the top once it's at the end), with a label for the player.
    void PlayFile(string file, string label, double from = double.NaN)
    {
        var at = double.IsNaN(from) ? PositionSeconds : from;
        StopFlLive();
        playOffset = 0;
        Audio.Play(file, TimeSpan.FromSeconds(at >= SongSeconds - 0.5 ? 0 : Math.Max(0, at)));
        if (at >= SongSeconds - 0.5) PositionSeconds = 0;
        Rolling = true;
        NowPlaying = label;
        RaisePlayer();
    }

    /// The big play button: whatever this screen plays (the studio's mix, or on Record your take with the band).
    [RelayCommand]
    async Task PlayPause()
    {
        if (Recording || Song is not { } s) return;
        if (Rolling) { StopAll(); RaisePlayer(); return; }
        if (Screen == Screen.Studio) { await TogglePlay(); return; }
        if (HasTakes) { await ListenBack(); return; }
        if (!await GuideReady(s)) return;
        var guide = Producer.GuideFile(s);
        if (File.Exists(guide)) PlayFile(guide, "The guide: click and chords");
        else if (s.BackingFile is { } b && File.Exists(b)) PlayFile(b, "Your backing track");
        else Error = "Nothing to play yet. Record a take first.";
    }

    [RelayCommand] void SkipBack() => SeekSeconds(PositionSeconds - 10);
    [RelayCommand] void SkipForward() => SeekSeconds(PositionSeconds + 10);

    /// Jumps to the start of this part, or to the part before when you're already at its start.
    [RelayCommand]
    void PrevPart()
    {
        if (Song is not { } s) return;
        var bar = s.Arrangement.BarSeconds;
        var now = PartNow;
        var startOfNow = now is null ? 0 : (now.StartBar - 1) * bar;
        if (now is not null && PositionSeconds - startOfNow > 2) { SeekSeconds(startOfNow); return; }
        var prev = s.Arrangement.Sections.LastOrDefault(x => (x.StartBar - 1) * bar < startOfNow - 0.01);
        SeekSeconds(prev is null ? 0 : (prev.StartBar - 1) * bar);
    }

    [RelayCommand]
    void NextPart()
    {
        if (Song is not { } s) return;
        var bar = s.Arrangement.BarSeconds;
        var next = s.Arrangement.Sections.FirstOrDefault(x => (x.StartBar - 1) * bar > PositionSeconds + 0.05);
        if (next is not null) SeekSeconds((next.StartBar - 1) * bar);
    }

    [RelayCommand]
    void JumpToPart(Section part)
    {
        if (Song is not { } s) return;
        if (LoopPart is not null && LoopPart != part) LoopPart = part;
        SeekSeconds((part.StartBar - 1) * s.Arrangement.BarSeconds);
    }

    /// Loops the part under the playhead until you press it again.
    [RelayCommand] void ToggleLoop() => LoopPart = LoopPart is null ? PartNow ?? Song?.Arrangement.Sections.FirstOrDefault() : null;
    [RelayCommand] void ToggleOutputMute() => OutputMuted = !OutputMuted;
    [RelayCommand] void VolumeUp() { OutputMuted = false; Volume = Math.Min(100, Volume + 10); }
    [RelayCommand] void VolumeDown() => Volume = Math.Max(0, Volume - 10);

    public double PlayerBarSeconds => Song?.Arrangement.BarSeconds ?? 2;
    [RelayCommand] void SeekTo(double f) => SeekFraction(f);

    /// From the song map: 0..1 along the song.
    public void SeekFraction(double f) => SeekSeconds(Math.Clamp(f, 0, 1) * PlayerLength);

    public void SeekSeconds(double s)
    {
        if (Recording) return;
        s = Math.Clamp(s, 0, Math.Max(0, PlayerLength - 0.1));
        if (PlayingInFl) flLive!.Seek(s);
        else if (Audio.Playing) Audio.Seek(TimeSpan.FromSeconds(s));
        PositionSeconds = s;
        RaisePlayer();
    }

    /// Called by the clock: keeps a looped part looping.
    void KeepLooping()
    {
        if (LoopPart is not { } p || Song is not { } s || !(Audio.Playing || PlayingInFl)) return;
        var bar = s.Arrangement.BarSeconds;
        var start = (p.StartBar - 1) * bar;
        var end = (p.EndBar - 1) * bar;
        // FL hears about the jump a moment later than Booth's own player does.
        if (PositionSeconds >= end - (PlayingInFl ? 0.1 : 0.03) || PositionSeconds < start - 0.5) SeekSeconds(start);
    }

    // ---------- tokens ----------

    public UsageLedger Usage { get; } = UsageLedger.Load(Path.Combine(Settings.Folder, "usage.json"));
    Budget Budget => new(Settings.MonthlyTokens, Settings.ConfirmAboveTokens, Settings.StopAtBudget);
    [ObservableProperty] string askHint = "";
    [ObservableProperty] bool askHintFree;

    Price? AgentPrice { get { var a = Settings.Agent(); return Pricing.For(a.Provider.Id, a.Model); } }
    public double TokenFraction => Budget.MonthlyTokens <= 0 ? 0 : Math.Clamp((double)Usage.Month(DateTime.Now).Total / Budget.MonthlyTokens, 0, 1);
    public IBrush TokenBrush => new SolidColorBrush(TokenFraction >= 0.9 ? BoothColors.Coral : TokenFraction >= 0.7 ? Color.Parse("#E8C27A") : BoothColors.Lilac);
    public string TokenChip
    {
        get
        {
            var used = Usage.Month(DateTime.Now).Total;
            return Budget.MonthlyTokens > 0 ? $"{TokenUse.Short(used)} / {TokenUse.Short(Budget.MonthlyTokens)}" : TokenUse.Short(used);
        }
    }
    public string TokenMonthText
    {
        get
        {
            var now = DateTime.Now;
            var used = Usage.Month(now);
            var cost = Pricing.Money(Usage.MonthCost(now));
            var left = Budget.MonthlyTokens > 0 ? $" · {TokenUse.Short(Usage.Left(Budget, now))} left" : "";
            return $"AI this month: {TokenUse.Short(used.Total)} tokens in {Usage.MonthAsks(now)} asks{(cost.Length > 0 ? $" · {cost}" : "")}{left}";
        }
    }
    public string SongTokenText
    {
        get
        {
            if (Song is not { } s) return "";
            var t = Usage.ForSong(s.Id).Total;
            if (t == 0) return "This song hasn't used any AI yet.";
            var cost = Pricing.Money(Usage.SongCost(s.Id));
            return $"This song: {TokenUse.Short(t)} tokens{(cost.Length > 0 ? $" · {cost}" : "")}";
        }
    }
    public string BudgetTip => "One-tap changes, sliders, sounds, playback and mastering never use AI. Only Ask Booth, Help me write and making a booth sheet do.";

    void RaiseTokens()
    {
        foreach (var n in new[] { nameof(TokenFraction), nameof(TokenBrush), nameof(TokenChip), nameof(TokenMonthText), nameof(SongTokenText), nameof(PrivacyLine), nameof(PrivacyLocal) })
            OnPropertyChanged(n);
    }

    partial void OnAskTextChanged(string value) => UpdateAskHint();

    /// Live hint under the Ask box: free when Booth can do it itself, else a token estimate.
    void UpdateAskHint()
    {
        if (Song is not { } s || string.IsNullOrWhiteSpace(AskText)) { AskHint = ""; AskHintFree = false; return; }
        if (AskGuard.Local(AskText, s) is { } local)
        {
            AskHint = local.Kind == LocalKind.Answer ? "Free: Booth knows this, no AI needed" : "Free: Booth does this itself, no AI needed";
            AskHintFree = true;
            return;
        }
        if (Settings.Local)
        {
            AskHint = $"Free: runs on this computer ({LocalModelName}), no tokens";
            AskHintFree = true;
            return;
        }
        var (lo, hi) = BoothAgent.Estimate(Producer, s, AskText);
        var cost = Pricing.Money(Pricing.Cost(new TokenUse(hi * 4 / 5, hi / 5), AgentPrice));
        AskHint = $"About {TokenUse.Short(lo)}–{TokenUse.Short(hi)} tokens{(cost.Length > 0 ? $" (up to {cost})" : "")}";
        AskHintFree = false;
    }

    async Task RunLocal(LocalAction a)
    {
        if (Song is not { } s) return;
        switch (a.Kind)
        {
            case LocalKind.Play: if (!Rolling) await PlayPause(); break;
            case LocalKind.Stop: StopAll(); RaisePlayer(); break;
            case LocalKind.FromTop: await PlayFromTop(); break;
            case LocalKind.Undo: if (CanUndo) await Undo(); break;
            case LocalKind.Level when a.Lane is { } r: Producer.SetLevel(s, r, a.Db); RefreshSong(); MarkDirty(); Library.Save(s); break;
            case LocalKind.Mute or LocalKind.Unmute when a.Lane is { } r:
                if (s.LaneFor(r) is { } l && l.Muted != (a.Kind == LocalKind.Mute)) Producer.ToggleMute(s, r);
                RefreshSong(); MarkDirty(); Library.Save(s); break;
            case LocalKind.OneTap when a.Tap is { } t: await OneTapChange(t); break;
        }
    }

    /// Counts what a cloud AI call used towards the month's budget, and returns what it cost (null when the price isn't known).
    double? LogUsage(Song s, AgentSettings agent, string prompt, TokenUse use, int calls, int songVersion)
    {
        var cost = Pricing.Cost(use, Pricing.For(agent.Provider.Id, agent.Model));
        Usage.Add(new UsageEntry
        {
            SongId = s.Id, Song = s.Title, Provider = agent.Provider.Id, Model = string.IsNullOrWhiteSpace(agent.Model) ? BoothAgent.Model : agent.Model,
            Prompt = prompt, Input = use.Input, Output = use.Output, CacheRead = use.CacheRead,
            CacheWrite = use.CacheWrite, Calls = calls, Cost = cost, SongVersion = songVersion,
        });
        return cost;
    }

    async Task SendAsk(Song s, string prompt, AgentSettings agent)
    {
        Transcript.Add(new Bubble(prompt, true));
        Thinking = true;
        AgentResult? result = null;
        var versionBefore = s.CurrentVersion;
        StopAll();
        await Run("Booth is on it", async ct =>
        {
            result = await BoothAgent.AskAsync(agent, Producer, s, prompt, (_, _) => { }, Settings.AskEffort, ct);
            if (result.Changes > 0) await Producer.CommitVersionAsync(s, prompt.Length > 40 ? prompt[..40].ToLowerInvariant() : prompt.ToLowerInvariant(), ct);
        });
        Thinking = false;
        if (result is not null)
        {
            var money = Pricing.Money(LogUsage(s, agent, prompt, result.Usage, result.Calls, versionBefore));
            Transcript.Add(new Bubble(result.Reply, false,
                $"{TokenUse.Short(result.Usage.Total)} tokens · {result.Calls} call{(result.Calls == 1 ? "" : "s")}{(money.Length > 0 ? $" · {money}" : "")}"));
            LastSummary = null;
        }
        RaiseTokens();
    }

    [RelayCommand]
    void ClearUsage()
    {
        Confirm("Clear the AI usage history?", "Booth forgets what Ask Booth has used so far, and the monthly meter starts again from zero. Your songs don't change.",
            "Clear history", () => { Usage.Clear(); RaiseTokens(); RaiseSettingsUsage(); return Task.CompletedTask; });
    }

    // ---------- "are you sure?" ----------

    [ObservableProperty] string confirmTitle = "";
    [ObservableProperty] string confirmText = "";
    [ObservableProperty] string confirmLabel = "";
    [ObservableProperty] string confirmCancelLabel = "Cancel";
    Func<Task>? confirmAction;
    Sheet sheetBeforeConfirm;

    public bool IsConfirmSheet => Sheet == Sheet.Confirm;

    /// Shows an "are you sure?" card; `action` runs only when the singer says yes.
    public void Confirm(string title, string text, string label, Func<Task> action, string cancel = "Cancel")
    {
        ConfirmTitle = title;
        ConfirmText = text;
        ConfirmLabel = label;
        ConfirmCancelLabel = cancel;
        confirmAction = action;
        sheetBeforeConfirm = Sheet == Sheet.Confirm ? Sheet.None : Sheet;
        Sheet = Sheet.Confirm;
    }

    [RelayCommand]
    async Task ConfirmYes()
    {
        var a = confirmAction;
        confirmAction = null;
        Sheet = sheetBeforeConfirm;
        if (a is not null) await a();
    }

    [RelayCommand]
    void ConfirmNo()
    {
        confirmAction = null;
        Sheet = sheetBeforeConfirm;
    }
}
