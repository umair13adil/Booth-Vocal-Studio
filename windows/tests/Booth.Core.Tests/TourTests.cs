using Booth.App;
using Booth.Core.Tours;
using Xunit;

namespace Booth.Core.Tests;

public sealed class TourTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "booth-tours-" + Guid.NewGuid());
    string Log => Path.Combine(dir, "tours.json");
    public void Dispose() { if (Directory.Exists(dir)) Directory.Delete(dir, true); }

    /// Features in pull requests that weren't merged yet when this was written. Once one is merged its walkthrough plays by itself;
    /// take its id out of this list then, so a later rename of its button or view is caught.
    static readonly string[] Waiting = ["ideas", "fit", "tuning", "words", "lyrics", "boothsheet", "memory"];

    [Fact]
    public void EveryButtonAndViewNamedByAWalkthroughExists()
    {
        foreach (var t in TourCatalog.All.Where(t => !Waiting.Contains(t.Id)))
        {
            foreach (var c in t.Clicks) Assert.True(TourHost.CommandOf(c.Split('/')[0]) is not null, $"{t.Id}: no {c}Command");
            foreach (var v in t.Views) Assert.True(TourHost.ViewOf(v) is not null, $"{t.Id}: no view {v}");
        }
    }

    [Fact]
    public void WalkthroughsAreWellFormed()
    {
        Assert.Equal(TourCatalog.All.Length, TourCatalog.All.Select(t => t.Id).Distinct().Count());
        Assert.All(TourCatalog.All, t =>
        {
            Assert.InRange(t.Scenes.Length, 2, 3);
            Assert.True(t.Clicks.Length + t.Views.Length > 0);
            Assert.All(t.Scenes, s => { Assert.NotEmpty(s.Labels); Assert.InRange(s.Text.Length, 10, 150); });
        });
        // one button or view, one walkthrough
        var triggers = TourCatalog.All.SelectMany(t => t.Clicks.Concat(t.Views)).ToList();
        Assert.Equal(triggers.Count, triggers.Distinct().Count());
    }

    [Theory]
    [InlineData("PickMode", "raw", "raw")]
    [InlineData("PickMode", "overSong", "over")]
    [InlineData("Master", null, "master")]
    [InlineData("PickMode", null, null)]
    [InlineData("BpmUp", null, null)]
    public void AButtonFindsItsWalkthrough(string command, string? value, string? id) =>
        Assert.Equal(id, TourCatalog.ForClick(command, value)?.Id);

    [Fact]
    public void EachOnePlaysOnceAndThatIsRemembered()
    {
        var log = TourLog.Load(Log);
        Assert.True(log.ShouldPlay("studio"));
        log.MarkSeen("studio");
        Assert.False(TourLog.Load(Log).ShouldPlay("studio"));
        Assert.True(TourLog.Load(Log).ShouldPlay("jam"));
    }

    [Fact]
    public void TurningThemOffStopsAllAndForgettingBringsThemBack()
    {
        var log = TourLog.Load(Log);
        log.MarkSeen("studio");
        log.SetOff(true);
        Assert.False(TourLog.Load(Log).ShouldPlay("jam"));
        log.SetOff(false);
        Assert.False(TourLog.Load(Log).ShouldPlay("studio"));
        log.Forget();
        Assert.True(TourLog.Load(Log).ShouldPlay("studio"));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{\"Seen\":null}")]
    public void ADamagedFileStartsOver(string text)
    {
        Directory.CreateDirectory(dir);
        File.WriteAllText(Log, text);
        Assert.True(TourLog.Load(Log).ShouldPlay("studio"));
    }

    static void Run(TourPlayer p, double seconds) { for (var t = 0.0; t < seconds; t += 0.1) p.Tick(0.1); }

    [Fact]
    public void ItMovesOnByItselfAndWaitsAtTheEnd()
    {
        var p = new TourPlayer(TourCatalog.Find("studio"));
        Run(p, p.Scene.Seconds + 0.2);
        Assert.Equal(1, p.Index);
        Run(p, 60);
        Assert.True(p.IsLast);
        Assert.False(p.Next());
    }

    [Fact]
    public void ItStopsMovingOnceTheSingerTakesOver()
    {
        var p = new TourPlayer(TourCatalog.Find("studio"));
        p.Next();
        p.Back();
        Run(p, 60);
        Assert.Equal(0, p.Index);
        p.Back();
        Assert.Equal(0, p.Index);
    }

    [Fact]
    public void WithAnimationsOffThePictureIsFinishedAndWaits()
    {
        var p = new TourPlayer(TourCatalog.Find("studio"), still: true);
        Run(p, 60);
        Assert.Equal(0, p.Index);
        Assert.Equal(1, p.Drawn);
        Assert.True(p.Next());
    }

    [Fact]
    public void TheWaitingClickRunsOnceAfterSkip()
    {
        var ran = 0;
        var vm = new TourViewModel(TourLog.Load(Log), () => "FL Studio");
        Assert.True(vm.TryPlay(TourCatalog.Find("daw"), () => ran++, still: false));
        Assert.Equal("Open in FL Studio", vm.FeatureName);
        Assert.Equal(0, ran);
        vm.SkipCommand.Execute(null);
        vm.SkipCommand.Execute(null);
        Assert.Equal(1, ran);
        Assert.False(vm.IsOpen);
        Assert.False(vm.TryPlay(TourCatalog.Find("daw"), () => ran++, still: false));   // the next click goes straight through
    }

    [Fact]
    public void GettingOutOfTheWayOfARecordingDoesNotCountAsSeen()
    {
        var vm = new TourViewModel(TourLog.Load(Log), () => "FL Studio");
        vm.TryPlay(TourCatalog.Find("record"), null, still: false);
        vm.Postpone();
        Assert.False(vm.IsOpen);
        Assert.True(vm.TryPlay(TourCatalog.Find("record"), null, still: false));
    }
}
