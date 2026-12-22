using System.Collections.ObjectModel;
using Booth.Core.Tours;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Booth.App;

public sealed partial class TourDot(int index) : ObservableObject
{
    public int Index { get; } = index;
    public string Tip => $"Part {Index + 1}";
    /// 0..1 of this scene played.
    [ObservableProperty] double fill;
}

/// The walkthrough on screen: one feature explained in a few animated scenes, the first time it's used.
public sealed partial class TourViewModel(TourLog log, Func<string> daw) : ObservableObject
{
    TourPlayer? player;
    Action? then;
    /// Opened from Settings: seeing it again says nothing about first use.
    bool replay;

    [ObservableProperty] bool isOpen;
    public ObservableCollection<TourDot> Dots { get; } = [];
    /// The walkthroughs this build can play, for the list in Settings.
    public ObservableCollection<TourItem> Library { get; } = [];

    /// Walkthroughs play on first use. Saved at once, like everything here.
    public bool Enabled
    {
        get => !log.Off;
        set { if (value == Enabled) return; log.SetOff(!value); OnPropertyChanged(); }
    }

    public Tour? Tour => player?.Tour;
    public string FeatureName => Words(player?.Tour.Name);
    public string Title => Words(player?.Scene.Title);
    public string Text => Words(player?.Scene.Text);
    public TourArt Art => player?.Scene.Art ?? default;
    public IReadOnlyList<string> Labels => player?.Scene.Labels.Select(Words).ToArray() ?? [];
    public double Drawn => player?.Drawn ?? 0;
    public bool CanGoBack => player is { Index: > 0 };
    public string NextLabel => player?.IsLast == true ? "Got it" : "Next";
    public string? ThenText => then is null ? null : Words(player?.Tour.Then);
    public bool HasThen => !string.IsNullOrEmpty(ThenText);
    public bool CanTurnOff => !replay;

    string Words(string? s) => (s ?? "").Replace("{daw}", daw());

    /// Plays the walkthrough if this is the first use. `after` runs once it's finished or skipped.
    public bool TryPlay(Tour tour, Action? after, bool still)
    {
        if (IsOpen || !log.ShouldPlay(tour.Id)) return false;
        Open(tour, after, still, again: false);
        return true;
    }

    public void Replay(Tour tour, bool still) { if (!IsOpen) Open(tour, null, still, again: true); }

    void Open(Tour tour, Action? after, bool still, bool again)
    {
        player = new TourPlayer(tour, still);
        then = after;
        replay = again;
        Dots.Clear();
        for (var i = 0; i < tour.Scenes.Length; i++) Dots.Add(new TourDot(i));
        RaiseScene();
        IsOpen = true;
    }

    /// Called for every frame while it's open.
    public void Tick(double seconds)
    {
        if (player is null) return;
        if (player.Tick(seconds)) RaiseScene();
        else RaiseFrame();
    }

    [RelayCommand] void Next() { if (player?.Next() == true) RaiseScene(); else Close(); }
    [RelayCommand] void Back() { player?.Back(); RaiseScene(); }
    [RelayCommand] void Visit(TourDot d) { player?.GoTo(d.Index); RaiseScene(); }
    [RelayCommand] void Skip() => Close();
    [RelayCommand] void TurnOff() { Enabled = false; Close(); }
    [RelayCommand] void ShowAllAgain() { log.Forget(); OnPropertyChanged(nameof(Enabled)); }

    /// Recording started by itself while this was opening: get out of the way, and play another time.
    public void Postpone() { if (IsOpen && then is null) Close(seen: false); }

    void Close(bool seen = true)
    {
        if (!IsOpen || player is null) return;
        if (seen && !replay) log.MarkSeen(player.Tour.Id);
        var go = then;
        then = null;
        IsOpen = false;
        go?.Invoke();
    }

    void RaiseScene()
    {
        foreach (var n in new[] { nameof(Tour), nameof(FeatureName), nameof(Title), nameof(Text), nameof(Art), nameof(Labels), nameof(CanGoBack), nameof(NextLabel), nameof(ThenText), nameof(HasThen), nameof(CanTurnOff) })
            OnPropertyChanged(n);
        RaiseFrame();
    }

    void RaiseFrame()
    {
        if (player is null) return;
        foreach (var d in Dots)
            d.Fill = d.Index < player.Index ? 1 : d.Index > player.Index ? 0 : player.Auto ? Math.Min(1, player.Time / player.Scene.Seconds) : 1;
        OnPropertyChanged(nameof(Drawn));
    }
}

/// A walkthrough in the Settings list: click to watch it again.
public sealed class TourItem(string name, Action play)
{
    public string Name { get; } = name;
    public IRelayCommand PlayCommand { get; } = new RelayCommand(play);
}

public sealed partial class MainViewModel
{
    TourViewModel? tours;
    public TourViewModel Tours => tours ??= new(TourLog.Load(Path.Combine(Settings.Folder, "tours.json")), () => EngineName);
}
