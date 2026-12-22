using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Booth.Core.Model;

namespace Booth.App;

public sealed class MicItem(string name, bool isSelected)
{
    public string Name { get; } = name;
    public bool IsSelected { get; } = isSelected;
}

/// The one place that picks Booth's microphone: behind the mic button on every screen that listens
/// (Views/MicButton), and used by the setup assistant.
public sealed partial class MicPickerViewModel : ObservableObject
{
    readonly MainViewModel main;
    /// The mic was opened only to show its level in the list (the Jam screen opens its own when the jam starts).
    bool openedForLevel;

    public ObservableCollection<MicItem> Mics { get; } = [];
    [ObservableProperty] string name = AudioIO.MicName;
    [ObservableProperty] string? note;
    /// Mics that are switched off in Windows: missing from the list, so the singer is told why.
    [ObservableProperty] string? offNote;
    readonly SilentMicWatch watch = new(2);
    bool open;
    public double Level => main.MicLevel;

    public MicPickerViewModel(MainViewModel main)
    {
        this.main = main;
        main.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.MicLevel)) OnPropertyChanged(nameof(Level));
            if (e.PropertyName == nameof(MainViewModel.Recording)) RaiseLocked();
        };
        main.Jam.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(JamViewModel.Running)) RaiseLocked(); };
    }

    /// A take stays on the mic it started with.
    public bool Locked => main.Recording || main.Audio.Recording || main.Jam.Running;
    public bool CanPick => !Locked;
    public string Tip => Locked ? "Stop first, then switch the mic" : "Switch the mic";
    void RaiseLocked() { OnPropertyChanged(nameof(Locked)); OnPropertyChanged(nameof(CanPick)); OnPropertyChanged(nameof(Tip)); }

    /// The list opened: look for mics plugged in or pulled out since, and let the level move.
    public void Opened()
    {
        if (Locked) return;
        if (Name != AudioIO.MicName && main.Audio.Listening) Reopen();
        if (!main.Audio.Listening)
        {
            main.Audio.StartListening();
            openedForLevel = main.Audio.Listening;
        }
        open = true;
        Refresh();
    }

    public void Closed()
    {
        open = false;
        if (openedForLevel && !Locked) { main.Audio.StopListening(); main.MicLevel = 0; }
        openedForLevel = false;
    }

    /// Every reading of the mic while the list is open: says so when nothing at all comes in.
    public void Heard(float peak, double seconds)
    {
        if (!open || !main.Audio.Listening) return;
        watch.Feed(peak, seconds);
        Note = watch.Silent ? Booth.Core.Model.Mics.SilentNote(Name) : null;
    }

    [RelayCommand]
    void OpenSoundSettings()
    {
        try { AudioIO.OpenRecordingDevices(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { main.Error = "Booth couldn't open Windows' sound settings"; }
    }

    [RelayCommand] void PickItem(MicItem item) => Pick(item.Name);

    public void Pick(string mic)
    {
        if (Locked) return;
        AudioIO.PreferredMic = main.Settings.Mic = mic;
        main.Settings.Save();
        Reopen();
        Refresh();
    }

    void Reopen()
    {
        var wasListening = main.Audio.Listening;
        main.Audio.StopListening();
        main.MicSwitched();
        // It may have been closed only because the last one picked couldn't be opened.
        if (wasListening || Note is not null) main.Audio.StartListening();
    }

    void Refresh()
    {
        Name = AudioIO.MicName;
        watch.Reset();
        OffNote = Booth.Core.Model.Mics.OffNote(AudioIO.DisabledMics());
        Mics.Clear();
        foreach (var m in AudioIO.Mics()) Mics.Add(new MicItem(m, m == Name));
        Note = Mics.Count == 0 ? "Booth can't find a microphone. Plug one in, then open this list again."
            : !main.Audio.Listening ? "Windows won't let Booth use this mic. Another app may be holding it, or it's switched off in Windows' privacy settings."
            : null;
    }
}
