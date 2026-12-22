namespace Booth.Core.Tours;

/// Plays the scenes of one walkthrough: moves on by itself until the singer takes over with Back, Next or a dot.
public sealed class TourPlayer(Tour tour, bool still = false)
{
    /// The picture finishes drawing after this long, then holds until the scene ends.
    public const double DrawSeconds = 4.8;

    public Tour Tour { get; } = tour;
    /// Animations are turned off in Windows: show each finished picture and wait for the singer.
    public bool Still { get; } = still;
    public int Index { get; private set; }
    public double Time { get; private set; }
    public bool Auto { get; private set; } = !still;

    public TourScene Scene => Tour.Scenes[Index];
    public bool IsLast => Index == Tour.Scenes.Length - 1;
    /// How much of the picture is drawn, 0..1. It draws again each time the scene comes round.
    public double Drawn => Still ? 1 : Math.Min(1, Time % Scene.Seconds / DrawSeconds);

    /// True when the scene changed.
    public bool Tick(double seconds)
    {
        if (Still) return false;
        Time += Math.Clamp(seconds, 0, 0.25);   // a stall must not jump over a scene
        if (!Auto || IsLast || Time < Scene.Seconds) return false;
        Show(Index + 1);
        return true;
    }

    /// False when there is nothing after this scene.
    public bool Next()
    {
        if (IsLast) return false;
        GoTo(Index + 1);
        return true;
    }

    public void Back() => GoTo(Index - 1);

    public void GoTo(int index)
    {
        Auto = false;
        Show(Math.Clamp(index, 0, Tour.Scenes.Length - 1));
    }

    void Show(int index) { Index = index; Time = 0; }
}
