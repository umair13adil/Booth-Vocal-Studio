using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Booth.App.Views;
using Booth.Core.Tours;

namespace Booth.App;

/// Watches the window for the first use of each feature and plays its walkthrough (Booth.Core/Tours/TourCatalog.cs).
/// It works from outside: it recognises buttons by their command and screens by their view, so features don't need to know about it.
public sealed class TourHost
{
    /// For a text box that is the feature itself: the walkthrough to play when it's first clicked into.
    public static readonly AttachedProperty<string?> FeatureProperty = AvaloniaProperty.RegisterAttached<TourHost, Control, string?>("Feature");
    public static string? GetFeature(Control c) => c.GetValue(FeatureProperty);
    public static void SetFeature(Control c, string? v) => c.SetValue(FeatureProperty, v);

    readonly Window window;
    readonly DispatcherTimer frames;
    readonly Stopwatch watch = new();
    readonly Dictionary<ICommand, string> commands = [];
    List<(UserControl View, Tour Tour)>? views;
    MainViewModel? vm;
    IInputElement? focusBefore;
    bool checkQueued;

    /// Create this after the window adds its own key handler: on the way down, a window's newest handler runs first.
    public TourHost(Window window)
    {
        this.window = window;
        frames = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => Frame());
        frames.Stop();
        window.AddHandler(InputElement.KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        window.AddHandler(Button.ClickEvent, OnClick, RoutingStrategies.Bubble);
        window.AddHandler(InputElement.GotFocusEvent, OnFocus, RoutingStrategies.Bubble);
        window.Activated += (_, _) => QueueCheck();
        window.DataContextChanged += (_, _) => Attach();
    }

    void Attach()
    {
        if (window.DataContext is not MainViewModel m || m == vm) return;
        vm = m;
        commands.Clear();
        foreach (var name in TourCatalog.All.SelectMany(t => t.Clicks).Select(c => c.Split('/')[0]).Distinct())
            if (CommandOf(name)?.GetValue(m) is ICommand c) commands[c] = name;
        m.PropertyChanged += OnMain;
        m.Tours.PropertyChanged += OnTours;
        foreach (var t in TourCatalog.All.Where(Exists))
            m.Tours.Library.Add(new TourItem(t.Name.Replace("{daw}", "your studio program"), () => m.Tours.Replay(t, Still)));
    }

    public static System.Reflection.PropertyInfo? CommandOf(string name) => typeof(MainViewModel).GetProperty(name + "Command");
    public static Type? ViewOf(string name) => typeof(TourHost).Assembly.GetType("Booth.App.Views." + name);
    /// This build has the feature.
    public static bool Exists(Tour t) => t.Clicks.Any(c => CommandOf(c.Split('/')[0]) is not null) || t.Views.Any(v => ViewOf(v) is not null);

    // ---------- when to play ----------

    void OnMain(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.Recording) && vm!.Recording) vm.Tours.Postpone();
        if (e.PropertyName == nameof(MainViewModel.PositionSeconds)) return;   // many times a second while playing
        QueueCheck();
    }

    /// Once the screen has settled: several properties change together.
    void QueueCheck()
    {
        if (checkQueued) return;
        checkQueued = true;
        Dispatcher.UIThread.Post(() => { checkQueued = false; CheckViews(); }, DispatcherPriority.Background);
    }

    void CheckViews()
    {
        if (vm is null || vm.Tours.IsOpen || !window.IsActive || !Free) return;
        views ??= window.GetLogicalDescendants().OfType<UserControl>()
            .Select(v => (v, TourCatalog.ForView(v.GetType().Name))).Where(x => x.Item2 is not null).Select(x => (x.v, x.Item2!)).ToList();
        // The one on top: sheets come after screens in the window.
        if (views.LastOrDefault(x => x.View.IsEffectivelyVisible) is { View: not null } top) vm.Tours.TryPlay(top.Tour, null, Still);
    }

    /// Never over a take, a question that needs an answer, or the setup assistant.
    bool Free => vm is { Recording: false, Rolling: false, IsConfirmSheet: false } && !SetupOpen;
    bool SetupOpen => window.GetLogicalDescendants().OfType<UserControl>().Any(v => v.GetType().Name == "SetupView" && v.IsEffectivelyVisible);

    /// The button's own command runs after this event, unless it's handled: hold it until the walkthrough closes.
    void OnClick(object? sender, RoutedEventArgs e)
    {
        if (vm is null || vm.Tours.IsOpen || vm.Recording || e.Source is not Button { Command: { } command } b) return;
        if (!commands.TryGetValue(command, out var name) || SetupOpen) return;
        var parameter = b.CommandParameter;
        if (TourCatalog.ForClick(name, (parameter as StartModeItem)?.Mode.Id) is not { } tour) return;
        e.Handled = vm.Tours.TryPlay(tour, () => { if (command.CanExecute(parameter)) command.Execute(parameter); }, Still);
    }

    void OnFocus(object? sender, GotFocusEventArgs e)
    {
        if (vm is null || vm.Tours.IsOpen || !Free || (e.Source as Visual)?.FindAncestorOfType<TextBox>(true) is not { } box || GetFeature(box) is not { } id) return;
        vm.Tours.TryPlay(TourCatalog.Find(id), null, Still);
    }

    // ---------- while it's open ----------

    void OnTours(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(TourViewModel.IsOpen)) return;
        if (vm!.Tours.IsOpen)
        {
            focusBefore = window.FocusManager?.GetFocusedElement();
            watch.Restart();
            frames.Start();
            Dispatcher.UIThread.Post(() => Overlay?.FocusNext(), DispatcherPriority.Input);
        }
        else
        {
            frames.Stop();
            focusBefore?.Focus();
            focusBefore = null;
            QueueCheck();
        }
    }

    TourView? Overlay => window.GetLogicalDescendants().OfType<TourView>().FirstOrDefault();

    void Frame()
    {
        var dt = watch.Elapsed.TotalSeconds;
        watch.Restart();
        if (window.IsActive) vm?.Tours.Tick(dt);   // waits while the singer is in another window, such as a file picker
    }

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (vm?.Tours is not { IsOpen: true } t || e.Key is Key.Tab or Key.LeftShift or Key.RightShift) return;
        switch (e.Key)
        {
            case Key.Escape: t.SkipCommand.Execute(null); break;
            case Key.Left: if (t.CanGoBack) t.BackCommand.Execute(null); break;
            case Key.Right: if (t.NextLabel == "Next") t.NextCommand.Execute(null); break;
            case Key.Enter or Key.Space:
                if (window.FocusManager?.GetFocusedElement() is Button { Command: { } c } b && Overlay?.IsLogicalAncestorOf(b) == true) c.Execute(b.CommandParameter);
                else t.NextCommand.Execute(null);
                break;
        }
        e.Handled = true;   // nothing behind it may react
    }

    /// Windows Settings > Accessibility > Visual effects > Animation effects is off.
    static bool Still => OperatingSystem.IsWindows() && SystemParametersInfo(0x1042, 0, out var on, 0) && on == 0;

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SystemParametersInfo(uint action, uint param, out int value, uint flags);
}
