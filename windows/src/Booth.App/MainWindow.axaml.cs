using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace Booth.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        // Tunnel so the player keys work wherever focus is, except while typing.
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
    }

    /// Player shortcuts: Space play/pause, ←/→ 10 s, Shift+←/→ part, Home top, L loop, M mute, ↑/↓ volume, Esc close.
    void OnKey(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        if (vm.FitOpen) { if (e.Key == Key.Escape) { vm.CloseFitCommand.Execute(null); e.Handled = true; } return; }
        if (e.Key == Key.Escape && (vm.HasSheet || vm.IsConfirmSheet)) { vm.CloseSheetCommand.Execute(null); e.Handled = true; return; }
        if (vm.LyricsOpen) { if (e.Key == Key.Escape) { vm.CloseLyricsCommand.Execute(null); e.Handled = true; } return; }
        if (FocusManager?.GetFocusedElement() is TextBox or AutoCompleteBox or NumericUpDown or ComboBox) return;
        // Three ideas: 1, 2 and 3 switch between them at the same spot.
        if (vm.IsIdeas && !vm.HasSheet && !vm.IsConfirmSheet && e.KeyModifiers == KeyModifiers.None && e.Key is (>= Key.D1 and <= Key.D3) or (>= Key.NumPad1 and <= Key.NumPad3))
        {
            vm.PlayIdeaNumber(e.Key >= Key.NumPad1 ? e.Key - Key.NumPad0 : e.Key - Key.D0);
            e.Handled = true;
            return;
        }
        if (!vm.ShowPlayer || vm.HasSheet || vm.IsConfirmSheet || e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Alt)) return;
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        switch (e.Key)
        {
            case Key.Space: vm.PlayPauseCommand.Execute(null); break;
            case Key.Left when shift: vm.PrevPartCommand.Execute(null); break;
            case Key.Right when shift: vm.NextPartCommand.Execute(null); break;
            case Key.Left: vm.SkipBackCommand.Execute(null); break;
            case Key.Right: vm.SkipForwardCommand.Execute(null); break;
            case Key.Home: vm.SeekSeconds(0); break;
            case Key.L: vm.ToggleLoopCommand.Execute(null); break;
            case Key.M: vm.ToggleOutputMuteCommand.Execute(null); break;
            case Key.Up: vm.VolumeUpCommand.Execute(null); break;
            case Key.Down: vm.VolumeDownCommand.Execute(null); break;
            default: return;
        }
        e.Handled = true;
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        (DataContext as MainViewModel)?.FlushLyrics();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is MainViewModel vm) vm.PickFileRequested += backing => _ = PickAsync(vm, backing);
    }

    async Task PickAsync(MainViewModel vm, bool backing)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = backing ? "Choose the song to sing over" : "Choose your vocal",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Audio") { Patterns = ["*.wav", "*.mp3", "*.m4a", "*.aac", "*.flac", "*.wma"] }],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) vm.ImportFile(path, backing);
    }
}
